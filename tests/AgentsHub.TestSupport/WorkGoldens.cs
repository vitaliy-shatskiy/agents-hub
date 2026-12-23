namespace AgentsHub.TestSupport;

/// <summary>
/// The work counters' goldens. A speed regression is caught by counting work (rpcs, git processes, database reads), never by the wall clock:
/// a count over its golden fails, and a count under it fails too and asks for the golden to be lowered.
/// </summary>
public static class WorkGoldens
{
    private static readonly Dictionary<string, int> Table = new(StringComparer.Ordinal)
    {
        // per hook verb, one run of its HookParityCases case against the fake hub: the rpcs the hub receives and the git processes started
        ["hook session-start: rpcs"] = 2,
        ["hook session-start: git starts"] = 1,
        ["hook prompt: rpcs"] = 3,
        ["hook prompt: git starts"] = 0,
        ["hook pre-tool: rpcs"] = 2,
        ["hook pre-tool: git starts"] = 0,
        ["hook post-tool: rpcs"] = 2,
        ["hook post-tool: git starts"] = 0,
        ["hook end: rpcs"] = 1,
        ["hook end: git starts"] = 0,
        ["hook subagent-start: rpcs"] = 2,
        ["hook subagent-start: git starts"] = 0,
        // the wide fact page's read transactions: successors come with their rows and a conflict with its sides' rows, each in its own loader batch; the same count for a page of 30 and of 100
        ["graphql facts wide page 30 rows: reads"] = 17,
        ["graphql facts wide page 100 rows: reads"] = 17,
        // the task list page of 100 rows: one query and one provenance read for the page, never one per row
        ["graphql tasks page: QueryTasksAsync"] = 1,
        ["graphql tasks page: ProvenanceAsync"] = 1,
        ["graphql tasks page: GetTaskAsync"] = 0,
        ["graphql tasks page: ExplainBlockedAsync"] = 0
    };

    public static string? Problem(string counter, int actual)
    {
        if (!Table.TryGetValue(counter, out var golden))
            return $"{counter}: no golden - add it to WorkGoldens at {actual}";
        if (actual > golden)
            return $"{counter}: {actual}, over its golden {golden} - more work per run than before";
        return actual < golden
            ? $"{counter}: {actual}, under its golden {golden} - less work: update the golden in WorkGoldens to {actual}"
            : null;
    }

    public static void Check(string counter, int actual)
    {
        if (Problem(counter, actual) is { } problem)
            throw new InvalidOperationException(problem);
    }
}
