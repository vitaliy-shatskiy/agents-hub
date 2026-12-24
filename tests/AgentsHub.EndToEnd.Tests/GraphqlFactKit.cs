using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Graph.Indexing;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Helpers of the GraphqlFact test classes.</summary>
internal static class GraphqlFactKit
{
    internal const string FactsQuery =
        "query($f: FactFilterInput!, $o: FactOrder, $n: Int, $a: String) { facts(filter: $f, orderBy: $o, first: $n, after: $a) "
        + "{ totalCount pageInfo { hasNextPage endCursor } edges { cursor group orderKey { stale updatedAt rowId ordinal } "
        + "node { id rowId displayId text freshness staleReasons owner type } } } }";

    internal const string SourceQuery =
        "query($d: String!) { fact(displayId: $d, scope: { project: \"DM\" }) { freshness sourceChanges { path repository "
        + "commits { hash subject } commitsTotal hunks { text matched collapsed position } terms problem } } }";

    internal static readonly string? GitPath = (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(d => Path.Combine(d.Trim('"'), OperatingSystem.IsWindows() ? "git.exe" : "git"))
        .FirstOrDefault(p => Path.IsPathFullyQualified(p) && File.Exists(p));

    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static IMemoryService MemoryOf(MemoryHub h)
    {
        return h.Services.GetRequiredService<IMemoryService>();
    }

    internal static async Task<(long Org, long Project)> ProjectAsync(MemoryHub h, string key)
    {
        var p = (await h.Services.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single(x => string.Equals(x.Key, key, StringComparison.Ordinal));
        return (p.OrgId, p.Id);
    }

    internal static async Task<long> OrgAsync(MemoryHub h, string name)
    {
        return (await h.Services.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => string.Equals(o.Name, name, StringComparison.Ordinal)).Id;
    }

    internal static async Task<List<FactView>> AddAsync(MemoryHub h, string project, int n, string text = "fact",
        FactType type = FactType.Project, string? card = null)
    {
        var (org, pid) = await ProjectAsync(h, project);
        var added = new List<FactView>();
        for (var i = 1; i <= n; i++)
            added.Add(await MemoryOf(h).AddFactAsync(new NewFact(org, pid, type, $"{text} {i}", Card: card),
                ChangeContext.Owner, Ct));
        return added;
    }

    internal static async Task<JsonNode> FactsAsync(MemoryHub h, object filter, string? order = null, int? first = null,
        string? after = null)
    {
        var body = await h.QueryAsync(FactsQuery, Vars(("f", filter), ("o", order), ("n", first), ("a", after)));
        NoErrors(body);
        return body!["data"]!["facts"]!;
    }

    /// <summary>Variables without the ones not given: an explicit null would override an argument's default.</summary>
    internal static Dictionary<string, object> Vars(params (string Name, object? Value)[] values)
    {
        return values.Where(v => v.Value is not null).ToDictionary(v => v.Name, v => v.Value!, StringComparer.Ordinal);
    }

    internal static void NoErrors(JsonNode? body)
    {
        Assert.True(body?["errors"] is null, body?["errors"]?.ToJsonString());
    }

    internal static JsonArray Edges(JsonNode connection)
    {
        return connection["edges"]!.AsArray();
    }

    internal static string? Code(JsonNode? body)
    {
        return body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>();
    }

    internal static string? Message(JsonNode? body)
    {
        return body?["errors"]?[0]?["message"]?.GetValue<string>();
    }

    internal static long Seq(MemoryHub h)
    {
        return h.Hub.Scalar("SELECT coalesce(max(Seq), 0) FROM log_Change");
    }

    internal static Task FlipEveryDirectoryAsync(MemoryHub h)
    {
        return h.Services.GetRequiredService<HubWriter>().WriteAsync(ChangeContext.Hub, async (scope, c) =>
        {
            var db = scope.Db<MemoryDbContext>();
            foreach (var directory in await db.Directories.ToListAsync(c))
                directory.State = DirectoryState.Flipped;
            return await db.SaveChangesAsync(c);
        }, Ct);
    }

    internal static string Git(string dir, DateTimeOffset? at, params string[] args)
    {
        return TestGit.Checked(GitPath!, dir, args, at);
    }

    internal static string Commit(string repo, DateTimeOffset at, string message, string path, string text)
    {
        var full = Path.Combine(repo, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        Git(repo, null, "add", "--", path);
        Git(repo, at, "-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false", "commit", "-q", "-m",
            message);
        return Git(repo, null, "rev-parse", "HEAD").Trim();
    }

    internal static string Lines(int count, Func<int, string> line)
    {
        return string.Concat(Enumerable.Range(1, count).Select(i => line(i) + "\n"));
    }

    /// <summary>A verified fact citing a file that a later commit changed, marked stale by the indexer.</summary>
    internal static async Task<(MemoryHub Hub, FactView Fact, string Hash, CountingHistory History)>
        StaleCitingFactAsync(string factText, Func<int, string> v1,
            Func<int, string> v2)
    {
        if (GitPath is null)
            Assert.Skip("git is not installed here");
        CountingHistory? history = null;
        var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Args = [$"--Graph:GitPath={GitPath}"],
            Configure = b =>
            {
                GitTestContainer.Use(b.Services);
                var original = b.Services.Last(d => d.ServiceType == typeof(ISourceHistory));
                b.Services.Remove(original);
                b.Services.AddSingleton<ISourceHistory>(s =>
                    history = new CountingHistory((ISourceHistory)original.ImplementationFactory!(s)));
            }
        });
        try
        {
            var repo = h.Root("personal-repo");
            var now = h.Hub.Time.GetUtcNow();
            Git(repo, null, "init", "-q");
            GitTestContainer.Grant(repo);
            Commit(repo, now.AddHours(-2), "first", Path.Combine("src", "Config.cs"), Lines(40, v1));
            var cited = Path.Combine(repo, "src", "Config.cs");
            var (org, pid) = await ProjectAsync(h, "DM");
            var actions = h.Services.GetRequiredService<MemoryActions>();
            var fact = await actions.AddFactAsync(
                new NewFact(org, pid, FactType.Project, factText.Replace("{file}", cited, StringComparison.Ordinal)),
                null,
                ChangeContext.Owner, Ct);
            var indexer = h.Services.GetRequiredService<IIndexer>();
            await indexer.IndexAsync(new IndexRequest([]), ChangeContext.Owner, Ct);
            await MemoryOf(h).MarkVerifiedAsync(fact.Id, now, ChangeContext.Owner, Ct);
            var hash = Commit(repo, now.AddMinutes(5), "second", Path.Combine("src", "Config.cs"), Lines(40, v2));
            await indexer.IndexAsync(new IndexRequest([]), ChangeContext.Owner, Ct);
            Assert.True((await MemoryOf(h).GetFactAsync(new FactRef(fact.Id), Ct)).IsStale,
                "the indexer did not mark the citing fact stale");
            _ = h.Services.GetRequiredService<ISourceHistory>();
            return (h, fact, hash, history!);
        }
        catch
        {
            await h.DisposeAsync();
            throw;
        }
    }

    /// <summary>A conflict row as the import writes one.</summary>
    internal static Task SeedConflictAsync(MemoryHub h, long orgId, long cardId, long? hubFact, long? fileFact,
        string hubText = "hub words", string fileText = "file words")
    {
        return h.Services.GetRequiredService<HubWriter>().WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            db.Conflicts.Add(new FileConflict
            {
                OrgId = orgId, CardId = cardId, HubFactId = hubFact, FileFactId = fileFact, HubText = hubText,
                FileText = fileText,
                Notice = FileConflict.FileEditApplied, DetectedAt = s.Now
            });
            return await db.SaveChangesAsync(c);
        }, Ct);
    }

    internal static Task<long> CardRowAsync(MemoryHub h, string slug)
    {
        return h.Services.GetRequiredService<HubReader>()
            .ReadAsync<MemoryDbContext, long>(
                (db, c) => db.Cards.Where(k => k.Slug == slug).Select(k => k.Id).SingleAsync(c), Ct);
    }

    internal static async Task<string> CardIdAsync(MemoryHub h, object scope, string slug)
    {
        var body = await h.QueryAsync(
            "query($s: FactScopeInput!) { memoryCards(scope: $s) { totalCount items { id slug facts owner } } }",
            new { s = scope });
        NoErrors(body);
        return body!["data"]!["memoryCards"]!["items"]!.AsArray()
            .Single(c => string.Equals(c!["slug"]!.GetValue<string>(), slug, StringComparison.Ordinal))!["id"]!.GetValue<string>();
    }

    /// <summary>A source history that counts its reads.</summary>
    internal sealed class CountingHistory(ISourceHistory inner) : ISourceHistory
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        /// <summary>Thrown by every read when set.</summary>
        public Exception? Fail { get; set; }

        public Task<SourceChange> ChangesSinceAsync(string filePath, DateTimeOffset since,
            IReadOnlyCollection<string> repositories,
            IReadOnlyList<string> terms, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            if (Fail is { } fail)
                throw fail;
            return inner.ChangesSinceAsync(filePath, since, repositories, terms, ct);
        }
    }
}
