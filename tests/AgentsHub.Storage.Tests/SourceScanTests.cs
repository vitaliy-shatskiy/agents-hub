namespace AgentsHub.Storage.Tests;

public class SourceScanTests
{
    private static readonly string Src = Path.Combine(RepoRoot.Find(), "src");

    private static readonly string Storage =
        $"{Path.DirectorySeparatorChar}AgentsHub.Storage{Path.DirectorySeparatorChar}";

    private static readonly string Migrations = $"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}";

    private static IEnumerable<string> Sources()
    {
        return Directory.EnumerateFiles(Src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(Src, f).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"));
    }

    private static IEnumerable<string> OutsideStorage()
    {
        return Sources().Where(f => !f.Contains(Storage) && !f.Contains(Migrations));
    }

    private static List<string> Hits(IEnumerable<string> files, Regex pattern, Func<Match, bool>? keep = null)
    {
        return
        [
            .. files.SelectMany(f =>
            {
                var text = File.ReadAllText(f);
                return pattern.Matches(text).Where(m => keep?.Invoke(m) ?? true)
                    .Select(m =>
                        $"{Path.GetRelativePath(Src, f)}:{text.AsSpan(0, m.Index).Count('\n') + 1}: {m.Value}");
            })
        ];
    }

    // D67: ExecuteUpdate, ExecuteDelete and ExecuteSql* bypass SaveChanges and so the change log; their Async forms included
    [Fact]
    public void BulkApis_AreBannedOutsideStorage()
    {
        var hits = Hits(OutsideStorage(), new Regex(@"\bExecute(Update|Delete|Sql)\w*"));
        Assert.True(hits.Count == 0, string.Join('\n', hits));
    }

    // D67: the change log is append-only; no statement in src rewrites, removes or reshapes its rows, and no context exposes it as a set a change tracker could delete from
    [Fact]
    public void ChangeLog_IsNeverUpdatedOrDeleted()
    {
        var hits = Hits(Sources(), new Regex(
            @"\b(UPDATE(\s+OR\s+\w+)?|DELETE\s+FROM|REPLACE\s+INTO|DROP\s+TABLE(\s+IF\s+EXISTS)?|ALTER\s+TABLE)\s+(\w+\.)?[""`\[]?log_Change\b|\bSet<ChangeRow>|\bDbSet<ChangeRow>",
            RegexOptions.IgnoreCase));
        Assert.True(hits.Count == 0, string.Join('\n', hits));
    }

    // D67: log rows are written only by Storage (the interceptor, or a HubWriter bulk method), never by module code
    [Fact]
    public void ChangeLog_IsWrittenOnlyInsideStorage()
    {
        var hits = Hits(OutsideStorage(),
            new Regex(@"\bINSERT(\s+OR\s+\w+)?\s+INTO\s+(\w+\.)?[""`\[]?log_Change\b", RegexOptions.IgnoreCase));
        Assert.True(hits.Count == 0, string.Join('\n', hits));
    }

    // D67: module code changes logged tables only through SaveChanges; raw SQL may write only the derived, rebuildable FTS tables
    [Fact]
    public void RawSqlWrites_ToHubTables_AreBannedOutsideStorage()
    {
        var write = new Regex(
            @"\b(INSERT(\s+OR\s+\w+)?\s+INTO|REPLACE\s+INTO|UPDATE(\s+OR\s+\w+)?|DELETE\s+FROM)\s+(\w+\.)?[""`\[]?(?<table>(log|sys|ubt|sess)_\w+)",
            RegexOptions.IgnoreCase);
        var hits = Hits(OutsideStorage(), write,
            m => !m.Groups["table"].Value.EndsWith("Fts", StringComparison.OrdinalIgnoreCase));
        Assert.True(hits.Count == 0, string.Join('\n', hits));
    }

    // D66, D67: one writer connection; modules reach hub.db only through HubWriter and HubReader, never a connection of their own
    [Fact]
    public void HubConnections_AreOpenedOnlyInsideStorage()
    {
        var hits = Hits(OutsideStorage(), new Regex(@"\bHubDb\.Open\(|\bnew\s+SqliteConnection\("));
        Assert.True(hits.Count == 0, string.Join('\n', hits));
    }
}