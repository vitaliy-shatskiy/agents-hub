using AgentsHub.Graph;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Atlas;

public sealed partial class AtlasService
{
    public const int MaxScenarios = 200;

    // keyed by scope; a new generation is another key
    private readonly Dictionary<string, (long Generation, IReadOnlyList<NodeView> Scenarios)> _scenarios =
        new(StringComparer.Ordinal);

    public async Task<IReadOnlyList<NodeView>> ScenariosAsync(AtlasScope scope, int limit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MaxScenarios);
        var orgs = Orgs(scope);
        var generation = (await LatestAsync(orgs, scope.HiddenSources, ct).ConfigureAwait(false))?.Id ?? 0;
        IReadOnlyList<NodeView>? first = null;
        lock (_homeLock)
        {
            if (_scenarios.TryGetValue(scope.Key, out var hit) && hit.Generation == generation)
                first = hit.Scenarios;
        }

        if (first is null)
        {
            // scenarios are the only kind, so the node cap counts them alone. yagni: past 2,000 the cap (by id)
            // comes before the key order
            var def = AtlasViews.Def(AtlasView.Dynamic);
            var set = await Seen(scope).ParsedSetNarrowedAsync(def.Origins, [NodeKinds.Scenario], def.OriginKinds, orgs,
                AtlasViews.NodeCap, 1, ct,
                scope.Admit, AtlasViews.Fields(AtlasView.Dynamic)).ConfigureAwait(false);
            first =
            [
                .. set.Nodes.Select(n => n.Node).OrderBy(n => n.Ref.Key, StringComparer.Ordinal).Take(MaxScenarios)
            ];
            // scenarios change only with a generation
            lock (_homeLock)
            {
                _scenarios[scope.Key] = (generation, first);
            }
        }

        return [.. first.Take(limit)];
    }
}