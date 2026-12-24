using System.Globalization;
using AgentsHub.Memory;
using AgentsHub.Search.Embeddings;
using AgentsHub.Storage;
using AgentsHub.Ubt;

namespace AgentsHub.Search;

public sealed record TaskDuplicate(string DisplayId, string Title, float Cosine);

/// <summary><see cref="NotRun"/> says why the check did not run (the add goes through); <c>Unchecked</c> how many live tasks have no vector yet.</summary>
public sealed record TaskNearCheck(IReadOnlyList<TaskDuplicate> Duplicates, string? NotRun, string? Unchecked = null)
{
    public static TaskNearCheck None { get; } = new([], null);
}

/// <summary>
/// The duplicate check on an agent's task add (D52): the new task's vector against the live tasks of the same project,
/// with the rare-token veto of <see cref="NearDuplicates.DecideAll"/>. No LLM; fails open like <see cref="NearDuplicates"/>.
/// </summary>
public sealed class TaskNearDuplicates
{
    /// <summary>Calibrated on a small set of known duplicate task pairs: precision 0.80, recall 0.67.</summary>
    public const double DefaultThreshold = 0.82;

    public const int Shown = 3;

    /// <summary>The index also holds closed tasks, so read the most it answers (k up to 50) before dropping them.</summary>
    private const int Nearest = 50;

    private readonly TimeSpan _cap;
    private readonly IVectorIndex? _index;
    private readonly IEmbeddingModel? _model;

    private readonly TaskEmbeddingStore _store;
    private readonly double _threshold;
    private readonly TimeProvider _time;

    /// <param name="model">Null while none is configured: the check does not run.</param>
    /// <param name="index">The vector index over the task vectors of <paramref name="model"/>.</param>
    public TaskNearDuplicates(TaskEmbeddingStore store, IEmbeddingModel? model, IVectorIndex? index,
        double threshold = DefaultThreshold,
        TimeSpan? cap = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (threshold is <= 0 or > 1 || double.IsNaN(threshold))
            throw new ArgumentOutOfRangeException(nameof(threshold), "the threshold is a cosine in (0, 1]");
        _store = store;
        _model = model;
        _index = index;
        _threshold = threshold;
        _cap = cap ?? NearDuplicates.DefaultCap;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The live tasks of <paramref name="projectKey" /> that a new task of this title and description nearly repeats.</summary>
    public async Task<TaskNearCheck> FindAsync(string projectKey, string title, string? description,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(projectKey);
        ArgumentNullException.ThrowIfNull(title);
        if (_model is null || _index is null)
            return new TaskNearCheck([], "no embedding model is configured on this hub (Embedding:Enabled)");
        using var timeout = new CancellationTokenSource(_cap, _time);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            return await FindCoreAsync(projectKey, TaskEmbeddingStore.EmbeddingText(title, description), _model, _index,
                    limit.Token)
                .WaitAsync(_cap, _time, ct).ConfigureAwait(false);
        }
        catch (EmbeddingUnavailableException ex)
        {
            return new TaskNearCheck([], ex.Message);
        }
        catch (Exception ex) when (ex is TimeoutException ||
                                   (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return new TaskNearCheck([],
                string.Create(CultureInfo.InvariantCulture, $"it took longer than {_cap.TotalSeconds:0.#} s"));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                       or ArgumentException)
        {
            return new TaskNearCheck([], "the vector index failed: " + ex.Message);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // anything else (a database read, a bug): the add goes through and says why; only the caller's cancellation propagates
            return new TaskNearCheck([], $"the check failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task<TaskNearCheck> FindCoreAsync(string projectKey, string text, IEmbeddingModel model,
        IVectorIndex index, CancellationToken ct)
    {
        // an unknown project: the create refuses it, with its own message
        if (await _store.ProjectIdAsync(projectKey, ct).ConfigureAwait(false) is not { } projectId)
            return TaskNearCheck.None;
        if (await index.CountAsync(ct).ConfigureAwait(false) == 0)
            return new TaskNearCheck([], "no task vectors yet (the embed job has not run)");
        // a task changed since the last embed run has no vector yet: the reply counts these
        var missing = await _store.UnembeddedAsync(model.Info.Name, projectId, ct).ConfigureAwait(false);
        var none = new TaskNearCheck([], null, missing == 0
            ? null
            : string.Create(CultureInfo.InvariantCulture,
                $"{missing} live task(s) of {projectKey} added or changed since the last embed run were not compared"));
        var vector = (await model.EmbedAsync([text], EmbedRole.Passage, ct).ConfigureAwait(false))[0];
        // the task index keys rows by project where the fact index keys by organisation
        var hits = await index.SearchAsync(vector, Nearest, [projectId], ct).ConfigureAwait(false);
        if (hits.Count == 0)
            return none;
        // the index knows liveness as of its last build: the task itself says whether it still pairs with the new one
        var tasks = (await _store.TasksAsync([.. hits.Select(h => h.FactId)], ct).ConfigureAwait(false))
            .Where(t => TaskEmbeddingStore.IsLive(t.Status) && t.ProjectId == projectId).ToDictionary(t => t.Id);
        var candidates = hits.Where(h => tasks.ContainsKey(h.FactId))
            .Select(h => new NearCandidate(h.FactId, tasks[h.FactId].Text, h.Score)).ToList();
        if (candidates.Count == 0)
            return none;
        var tokens = NearDuplicates.Tokens(text);
        var wanted = candidates.SelectMany(c => NearDuplicates.Tokens(c.Text).SymmetricExcept(tokens))
            .ToHashSet(StringComparer.Ordinal);
        var counts = wanted.ToDictionary(t => t, _ => 0, StringComparer.Ordinal);
        foreach (var live in await _store.LiveTextsAsync(projectId, ct).ConfigureAwait(false))
            foreach (var t in NearDuplicates.Tokens(live))
                if (counts.TryGetValue(t, out var n))
                    counts[t] = n + 1;
        var found = NearDuplicates.DecideAll(tokens, candidates, _threshold, t => counts.GetValueOrDefault(t))
            .Take(Shown)
            .Select(d => new TaskDuplicate(tasks[d.FactId].DisplayId, tasks[d.FactId].Title, d.Cosine)).ToList();
        return found.Count == 0 ? none : none with { Duplicates = found };
    }
}

/// <summary>Task vectors in the shape of the fact store: a task id as the fact id, its project as the organisation.</summary>
public sealed class TaskVectorStore(TaskEmbeddingStore store) : IFactEmbeddingStore
{
    public async Task<IReadOnlyList<PendingEmbedding>> PendingAsync(string model, int limit, CancellationToken ct)
    {
        return
        [
            .. (await store.PendingAsync(model, limit, ct).ConfigureAwait(false)).Select(p =>
                new PendingEmbedding(p.TaskId, p.Text, p.TextHash))
        ];
    }

    public Task SaveAsync(string model, IReadOnlyList<(PendingEmbedding Fact, ReadOnlyMemory<float> Vector)> vectors,
        ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(vectors);
        return store.SaveAsync(model, [.. vectors.Select(v => (Task(v.Fact), v.Vector))], ctx, ct);
    }

    public Task SkipAsync(string model, IReadOnlyList<PendingEmbedding> facts, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return store.SkipAsync(model, [.. facts.Select(Task)], ctx, ct);
    }

    public async Task<IReadOnlyList<StoredVector>> AllAsync(string model, CancellationToken ct)
    {
        return
        [
            .. (await store.AllAsync(model, ct).ConfigureAwait(false)).Select(v =>
                new StoredVector(v.TaskId, v.ProjectId, v.Vector))
        ];
    }

    public async Task<DateTimeOffset?> NewestAsync(string model, CancellationToken ct)
    {
        return (await store.VersionAsync(model, ct).ConfigureAwait(false)).Newest;
    }

    public async Task<EmbeddingVersion> VersionAsync(string model, CancellationToken ct)
    {
        var v = await store.VersionAsync(model, ct).ConfigureAwait(false);
        return v.Newest is null ? EmbeddingVersion.None : new EmbeddingVersion(v.Newest, 0, v.Rows);
    }

    private static PendingTaskText Task(PendingEmbedding p)
    {
        return new PendingTaskText(p.FactId, p.Text, p.TextHash);
    }
}