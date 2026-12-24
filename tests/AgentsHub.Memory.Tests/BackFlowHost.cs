using System.Security.Cryptography;
using AgentsHub.Graph;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Paths;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class BackFlowHost : IAsyncDisposable
{
    public const string Index = "# Memory\n\n- [Kettle](kettle.md) — the kitchen kettle\n";
    public static readonly CancellationToken None = CancellationToken.None;

    /// <summary>An LF card with line endings fixed in code: a raw literal takes this file's checkout endings, and the tests compare bytes.</summary>
    public static readonly string Kettle = """
                                           ---
                                           name: kettle
                                           description: The kettle
                                           metadata:
                                             type: feedback
                                           ---

                                           # Kettle

                                           Descale the kettle every month with citric acid.
                                           **Why:** the water is hard here.

                                           - Fill it to the line before boiling.
                                           - Never boil it dry.

                                           """.ReplaceLineEndings("\n");

    private BackFlowHost()
    {
    }

    public TempHubDb Db { get; private set; } = null!;
    public UbtService Ubt { get; private set; } = null!;
    public MemoryService Memory { get; private set; } = null!;
    public MemoryImporter Importer { get; private set; } = null!;
    public BackFlowService BackFlow { get; private set; } = null!;
    public MemoryDirectories Directories { get; private set; } = null!;
    public MemoryImportOptions Options { get; private set; } = null!;
    public Generator Generator { get; private set; } = null!;
    public long Personal { get; private set; }
    public long Work { get; private set; }

    public string Root => Path.Combine(Tree, "personal", "memory");

    public string Other => Path.Combine(Tree, "other", "memory");

    public string Tree { get; } = Directory.CreateTempSubdirectory("aghub-backflow-").FullName;

    /// <summary>What the periodic rescan check answers the flip: null = the rescan runs.</summary>
    public string? RescanMissing { get; set; }

    public async ValueTask DisposeAsync()
    {
        BackFlow?.Dispose();
        Directories?.Dispose();
        if (Db is not null)
            await Db.DisposeAsync();
        TempDirs.DeleteTree(Tree);
    }

    public static async Task<BackFlowHost> CreateAsync(IReadOnlyDictionary<string, string>? files = null,
        bool secondRoot = false, string secondOrg = "Personal", IReadOnlyDictionary<string, string>? terms = null,
        IWorkTermMatcher? matcher = null)
    {
        var host = new BackFlowHost();
        Directory.CreateDirectory(host.Root);
        foreach (var (name, text) in files ?? new Dictionary<string, string>
        { ["kettle.md"] = Kettle, ["MEMORY.md"] = Index })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(host.Root, name))!);
            File.WriteAllText(Path.Combine(host.Root, name), text);
        }

        if (secondRoot)
            Directory.CreateDirectory(host.Other);
        host.Db = await TempHubDb.CreateAsync(MemoryTestHost.WithGraph, null, MemoryTestHost.Derived);
        host.Ubt = new UbtService(host.Db.Writer, host.Db.Reader, host.Db.Time);
        matcher ??= terms is null ? WorkTermMatcher.None : new WorkTermMatcher(terms);
        host.Memory = new MemoryService(host.Db.Writer, host.Db.Reader, host.Ubt, matcher, time: host.Db.Time);
        var graph = new GraphService(host.Db.Writer, host.Db.Reader, host.Ubt);
        host.Personal = await host.Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, None);
        host.Importer = new MemoryImporter(host.Db.Writer, host.Db.Reader, host.Ubt, graph, matcher,
            [new TaskIdParser(), new PathParser(), new CommitParser(), new CardLinkParser()]);
        host.Work = await host.Ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, None);
        IReadOnlyList<MemoryRoot> roots = secondRoot
            ? [new MemoryRoot(host.Root, "Personal", null), new MemoryRoot(host.Other, secondOrg, null)]
            : [new MemoryRoot(host.Root, "Personal", null)];
        host.Options = new MemoryImportOptions(roots, false) { Configured = roots };
        host.Generator = new Generator(host.Db.Writer, host.Db.Reader, host.Ubt);
        host.BackFlow = new BackFlowService(host.Db.Reader, host.Importer, host.Generator, roots, TimeProvider.System);
        host.Directories = new MemoryDirectories(host.Db.Writer, host.Db.Reader, host.Importer, host.Generator, roots,
            new Rescan(host));
        return host;
    }

    public Task<MemoryImportReport> ImportAsync()
    {
        return Importer.ImportAsync(Options, ChangeContext.Owner, None);
    }

    public string PathOf(string name)
    {
        return Path.Combine(Root, name);
    }

    public Task<BackFlowResult> ChangedAsync(string name)
    {
        return BackFlow.FileChangedAsync(PathOf(name), ChangeContext.Hub, None);
    }

    public Task<T> ReadAsync<T>(Func<MemoryDbContext, Task<T>> read)
    {
        return Db.Reader.ReadAsync<MemoryDbContext, T>((db, _) => read(db), None);
    }

    public async Task<int> LogCountAsync()
    {
        return (await Db.LogAsync()).Count;
    }

    public Task<List<(long Id, string Text)>> FactsAsync(string name)
    {
        var real = RealPaths.Resolve(PathOf(name));
        return ReadAsync(async db => (await (from c in db.Cards
                                             where c.RealPath == real
                                             join cf in db.CardFacts on c.Id equals cf.CardId
                                             where !cf.IsRemoved
                                             join f in db.Facts on cf.FactId equals f.Id
                                             orderby cf.Ordinal
                                             select new { f.Id, Text = cf.TextVariant ?? f.Text }).ToListAsync()).Select(x => (x.Id, x.Text)).ToList());
    }

    public async Task<long> FactIdAsync(string text)
    {
        return await ReadAsync(db =>
            db.Facts.Where(f => f.Text == text && f.ValidTo == null).Select(f => f.Id).SingleAsync());
    }

    public Task<string> RenderAsync(string name)
    {
        var real = RealPaths.Resolve(PathOf(name));
        return ReadAsync(async db =>
        {
            var card = await db.Cards.SingleAsync(c => c.RealPath == real);
            var live = (await (from cf in db.CardFacts
                               where cf.CardId == card.Id && !cf.IsRemoved
                               join f in db.Facts on cf.FactId equals f.Id
                               orderby cf.Ordinal
                               select new { cf, f }).ToListAsync()).Select(x => (x.cf, x.f)).ToList();
            return StoredCards.Render(card, live);
        });
    }

    public async Task<FactView> UpdateAsync(long factId, string text)
    {
        var fact = await Memory.GetFactAsync(new FactRef(factId), None);
        var next = await Memory.UpdateFactAsync(new FactRef(factId), new FactPatch(text), fact.Revision,
            ChangeContext.Hub, None);
        await Directories.WriteCardsAsync(next.Cards, ChangeContext.Hub, None);
        return next;
    }

    public Task<int> GeneratedRowsAsync()
    {
        return ReadAsync(db => db.GeneratedFiles.CountAsync());
    }

    public static string Hash(string path)
    {
        return Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
    }

    public IReadOnlyList<string> StrayFiles()
    {
        return
        [
            .. Directory.GetFiles(Tree, "*",
                    new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
                .Where(f => !f.EndsWith(".md", StringComparison.Ordinal))
        ];
    }

    public Task SetTextInDbAsync(long factId, string text)
    {
        return Db.Writer.WriteAsync(ChangeContext.Owner, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var fact = await db.Facts.SingleAsync(f => f.Id == factId, ct);
            fact.Text = text;
            fact.NormalizedHash = FactNormalizer.Hash(text, fact.Why, fact.HowToApply);
            await db.SaveChangesAsync(ct);
            return 0;
        }, None);
    }

    public static bool TryLink(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private sealed class Rescan(BackFlowHost host) : IRescanSchedule
    {
        public Task<string?> MissingAsync(CancellationToken ct)
        {
            return Task.FromResult(host.RescanMissing);
        }
    }
}