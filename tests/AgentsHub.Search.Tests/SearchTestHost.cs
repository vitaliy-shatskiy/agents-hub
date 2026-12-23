using System.Numerics.Tensors;
using AgentsHub.Graph;
using AgentsHub.Graph.Persistence;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Search.Embeddings;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Search.Tests;

public sealed class SearchTestHost : IAsyncDisposable
{
    public static readonly CancellationToken None = CancellationToken.None;

    private SearchTestHost(TempHubDb db)
    {
        Db = db;
        Ubt = new UbtService(db.Writer, db.Reader, db.Time);
        Memory = new MemoryService(db.Writer, db.Reader, Ubt, WorkTermMatcher.None, time: db.Time);
        Graph = new GraphService(db.Writer, db.Reader, Ubt);
        Store = new FactEmbeddingStore(db.Writer, db.Reader);
    }

    public TempHubDb Db { get; }
    public UbtService Ubt { get; }
    public MemoryService Memory { get; }
    public GraphService Graph { get; }
    public FactEmbeddingStore Store { get; }
    public long Personal { get; private set; }
    public long Work { get; private set; }
    public long Home { get; private set; }
    public long Garden { get; private set; }
    public long Acme { get; private set; }

    public static IReadOnlyList<HubContextSpec> UbtAndMemory { get; } =
    [
        HubContextSpec.For<UbtDbContext>(o => new UbtDbContext(o), true),
        HubContextSpec.For<MemoryDbContext>(o => new MemoryDbContext(o), true)
    ];

    public static IReadOnlyList<HubContextSpec> AllContexts { get; } =
        [.. UbtAndMemory, HubContextSpec.For<GraphDbContext>(o => new GraphDbContext(o), true)];

    /// <summary>
    ///     The UBT FTS and the Memory derived objects, ensured and checked as the hub start does; one instance for both sets,
    ///     so each
    ///     set keys one template.
    /// </summary>
    public static DerivedSpec Derived { get; } = new(EnsureDerivedAsync, MissingDerivedAsync);

    public ValueTask DisposeAsync()
    {
        return Db.DisposeAsync();
    }

    private static async Task EnsureDerivedAsync(SqliteConnection c, CancellationToken ct)
    {
        await FtsSchema.EnsureAsync(c, ct);
        await MemoryDb.EnsureDerivedAsync(c, ct);
    }

    private static async Task<IReadOnlyList<string>> MissingDerivedAsync(SqliteConnection c, CancellationToken ct)
    {
        return [.. await FtsSchema.MissingAsync(c, ct), .. await MemoryDb.MissingDerivedAsync(c, ct)];
    }

    public static async Task<SearchTestHost> CreateAsync()
    {
        var db = await TempHubDb.CreateAsync(AllContexts, null, Derived);
        var h = new SearchTestHost(db);
        h.Personal = await h.Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, None);
        h.Work = await h.Ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, None);
        h.Home = (await h.Ubt.CreateProjectAsync(h.Personal, "HOME", "Home", ChangeContext.Owner, None)).Id;
        h.Garden = (await h.Ubt.CreateProjectAsync(h.Personal, "GARDEN", "Garden", ChangeContext.Owner, None)).Id;
        h.Acme = (await h.Ubt.CreateProjectAsync(h.Work, "ACME", "Acme", ChangeContext.Owner, None)).Id;
        return h;
    }

    public Task<TaskView> TaskAsync(string project, string title)
    {
        return Ubt.CreateTaskAsync(new NewTask(project, title), ChangeContext.Owner, None);
    }

    public Task<FactView> FactAsync(long org, long? project, string text)
    {
        return Memory.AddFactAsync(new NewFact(org, project, FactType.Feedback, text), ChangeContext.Owner, None);
    }

    public Task CardAsync(string realPath, params FactView[] facts)
    {
        return Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var cut = realPath.LastIndexOfAny(['/', '\\']);
            var (path, file) = (realPath[..cut], realPath[(cut + 1)..]);
            var dir = db.Directories.FirstOrDefault(d => d.Path == path) ?? db.Directories.Add(new MemoryDirectory
            {
                OrgId = Personal, Path = path, RealPath = path, HasIndex = true, State = DirectoryState.Flipped
            }).Entity;
            var card = db.Cards.Add(new Card
            {
                OrgId = Personal, RealPath = realPath, Slug = Path.GetFileNameWithoutExtension(file), ContentHash = "h",
                ImportedAt = s.Now
            }).Entity;
            await db.SaveChangesAsync(ct);
            db.CardVisibilities.Add(new CardVisibility
            { CardId = card.Id, DirectoryId = dir.Id, OrgId = Personal, FileName = file });
            for (var i = 0; i < facts.Length; i++)
                db.CardFacts.Add(new CardFact
                { CardId = card.Id, FactId = facts[i].Id, OrgId = facts[i].OrgId, Ordinal = i });
            await db.SaveChangesAsync(ct);
            return 0;
        }, None);
    }

    public async Task EmbedAsync(IEmbeddingModel model)
    {
        var refresh = new EmbeddingRefresh(Store, model, new NoEco());
        while (await refresh.RunOnceAsync(32, None) > 0)
        {
        }
    }

    public HybridSearchService Search(IEmbeddingModel? model = null, IVectorIndex? index = null,
        HybridSearchOptions? options = null)
    {
        return new HybridSearchService(Ubt, Memory, Graph, new RankFusion(), Db.Time,
            index ?? (model is null ? null : new ExactIndex(Store, model.Info.Name)), model, options);
    }

    private sealed class NoEco : IEcoSignal
    {
        public bool Paused => false;
    }
}

public sealed class ExactIndex(IFactEmbeddingStore store, string model) : IVectorIndex
{
    public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct)
    {
        return SearchAsync(query, k, null, ct);
    }

    public async Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k,
        IReadOnlyCollection<long>? orgIds, CancellationToken ct)
    {
        return
        [
            .. (await store.AllAsync(model, ct)).Where(v => orgIds is null || orgIds.Contains(v.OrgId))
            .Select(v =>
                new VectorHit(v.FactId, TensorPrimitives.Dot(query.Span, v.Vector.Span)))
            .OrderByDescending(h => h.Score).ThenBy(h => h.FactId).Take(k)
        ];
    }

    public async Task<int> CountAsync(CancellationToken ct)
    {
        return (await store.AllAsync(model, ct)).Count;
    }

    public void Invalidate()
    {
    }
}

/// <summary>
///     A model that places texts by topic words: each topic is one axis, written as its words joined by <c>|</c> (synonyms
///     share the
///     axis); a text's vector is the normalised sum of its words' axes (case-insensitive, punctuation ignored), or the
///     last axis when it holds
///     none. Throws <see cref="EmbeddingUnavailableException" />
///     while <see cref="Down" />.
/// </summary>
public sealed class TopicModel(params string[] topics) : IEmbeddingModel
{
    public bool Down { get; set; }

    public List<EmbedRole> Roles { get; } = [];

    public EmbeddingModelInfo Info { get; } = new("topic-model-1", topics.Length + 1, 512);

    public Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
        CancellationToken ct)
    {
        Roles.Add(role);
        if (Down)
            throw new EmbeddingUnavailableException("the worker is down");
        return Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>([.. texts.Select(Vector)]);
    }

    private ReadOnlyMemory<float> Vector(string text)
    {
        var v = new float[Info.Dimensions];
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string([.. w.Where(char.IsLetter)]));
        foreach (var w in words)
        {
            var i = Array.FindIndex(topics, t => t.Split('|').Contains(w, StringComparer.OrdinalIgnoreCase));
            if (i >= 0)
                v[i] += 1;
        }

        if (v.All(x => x == 0))
            v[^1] = 1;
        var norm = MathF.Sqrt(v.Sum(x => x * x));
        return v.Select(x => x / norm).ToArray();
    }
}