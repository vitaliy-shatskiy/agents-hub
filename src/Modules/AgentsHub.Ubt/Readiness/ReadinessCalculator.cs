using AgentsHub.Ubt.Domain;

namespace AgentsHub.Ubt.Readiness;

public sealed record Edge(long From, long To, string Type);

public static class ReadinessCalculator
{
    private static bool Closed(ItemStatus s)
    {
        return s is ItemStatus.Done or ItemStatus.Dropped;
    }

    // dependency pairs: (dependent, dependency, kind)
    internal static IEnumerable<(long Dependent, long On, string Kind)> Deps(IEnumerable<Edge> edges)
    {
        foreach (var e in edges)
            switch (e.Type)
            {
                case LinkTypes.Blocks or LinkTypes.ConditionalBlocks: yield return (e.To, e.From, "blocker"); break;
                case LinkTypes.ParentChild: yield return (e.To, e.From, "parent"); break;
                case LinkTypes.WaitsFor: yield return (e.From, e.To, "blocker"); break;
            }
    }

    /// <exception cref="LinkCycleException">The edges hold a parent-child cycle (old data; new links refuse it).</exception>
    public static IReadOnlyDictionary<long, bool> Compute(IReadOnlyDictionary<long, ItemStatus> status,
        IReadOnlyList<Edge> edges)
    {
        var deps = Deps(edges).Where(d => status.ContainsKey(d.Dependent) && status.ContainsKey(d.On))
            .ToLookup(d => d.Dependent);
        var result = new Dictionary<long, bool>(status.Count);
        // expanded but not yet computed: the current parent path, so meeting one of them again is a cycle
        var visiting = new HashSet<long>();
        foreach (var start in status.Keys)
        {
            if (result.ContainsKey(start)) continue;
            var stack = new Stack<(long Id, bool Expanded)>();
            stack.Push((start, false));
            while (stack.Count > 0)
            {
                var (id, expanded) = stack.Pop();
                if (result.ContainsKey(id)) continue;
                if (!expanded)
                {
                    stack.Push((id, true));
                    visiting.Add(id);
                    foreach (var d in deps[id].Where(d => d.Kind == "parent" && !result.ContainsKey(d.On)))
                    {
                        if (visiting.Contains(d.On))
                            throw new LinkCycleException(d.On, id, LinkTypes.ParentChild);
                        stack.Push((d.On, false));
                    }

                    continue;
                }

                visiting.Remove(id);
                result[id] = !Closed(status[id]) && deps[id].Any(d =>
                    d.Kind == "blocker" ? !Closed(status[d.On]) : result.GetValueOrDefault(d.On));
            }
        }

        return result;
    }

    public static bool WouldCreateCycle(IReadOnlyList<Edge> edges, Edge candidate)
    {
        if (!LinkTypes.AffectsReadiness(candidate.Type)) return false;
        var all = Deps(edges.Append(candidate)).ToLookup(d => d.Dependent, d => d.On);
        var (dependent, on, _) = Deps([candidate]).Single();
        // cycle iff 'on' already depends (transitively) on 'dependent'
        var seen = new HashSet<long>();
        var stack = new Stack<long>([on]);
        while (stack.Count > 0)
        {
            var x = stack.Pop();
            if (x == dependent) return true;
            if (!seen.Add(x)) continue;
            foreach (var y in all[x]) stack.Push(y);
        }

        return false;
    }

    /// <param name="showStatus">False for a blocker whose status the caller may not see: its line names it without the status.</param>
    public static IReadOnlyList<string> Explain(long taskId, IReadOnlyDictionary<long, ItemStatus> status,
        IReadOnlyList<Edge> edges, Func<long, string> displayId,
        Func<long, bool>? showStatus = null)
    {
        var blocked = Compute(status, edges);
        return Deps(edges).Where(d => d.Dependent == taskId)
            .Where(d => d.Kind == "blocker" ? !Closed(status[d.On]) : blocked.GetValueOrDefault(d.On))
            .Select(d => d.Kind != "blocker" ? $"parent {displayId(d.On)} is blocked"
                : showStatus?.Invoke(d.On) ?? true ? $"blocked by {displayId(d.On)} ({status[d.On]})"
                : $"blocked by {displayId(d.On)}")
            .ToList();
    }
}