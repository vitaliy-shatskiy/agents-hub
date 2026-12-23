using System.Reflection;
using AgentsHub.Atlas.Domain;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Atlas.Tests;

/// <summary>Each view of each pushed organisation is checked against its newest push; a check that cannot run is recorded as not run, never as a pass.</summary>
public sealed class SourceCheckTests
{
    private const string Source = "C:/home/settings.json";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AtlasSourceChecks Checks(AtlasTestHost h)
    {
        return new AtlasSourceChecks(h.Db.Writer, h.Db.Reader, h.Generations);
    }

    private static async Task PushSettingsAsync(AtlasTestHost h)
    {
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(new NodeRef(NodeKinds.File, Source), Source)],
            ChangeContext.Owner, Ct);
        await h.Graph.SetFingerprintAsync(new NodeRef(NodeKinds.File, Source), "a", ChangeContext.Owner, Ct);
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        var slot = new AtlasSlot(h.Personal, "parser:settings-hooks", Source,
            [new EdgeDraft(new NodeRef("hook", "Stop:x"), "runs", new NodeRef("script", "/t/a.js"))], []);
        await h.Generations.IngestAsync(h.Graph, new AtlasSnapshot([], [slot], 0, [], [], [], null, h.Personal), 0, 0,
            ChangeContext.Owner, Ct);
    }

    private static string Show(AtlasSourceCheckView c)
    {
        return $"{c.View} {c.Outcome} {c.SourcesChanged}";
    }

    [Fact]
    public async Task Check_ASourceChangedAfterThePush_ItsViewsSayChanged_TheRestUnchanged()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushSettingsAsync(h);
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        await h.Graph.SetFingerprintAsync(new NodeRef(NodeKinds.File, Source), "b", ChangeContext.Owner, Ct);

        var checks = await Checks(h).CheckAsync(h.Graph, Ct);

        Assert.Equal(
        [
            "Landscape changed 1", "Project unchanged 0", "Dynamic unchanged 0", "Deployment unchanged 0",
            "DataModel unchanged 0", "Matrix unchanged 0", "Decisions unchanged 0", "Hooks changed 1"
        ], checks.Select(Show), StringComparer.Ordinal);
        Assert.All(checks, c => Assert.Equal(h.Personal, c.OrgId));
        var (page, more) = await Checks(h).PageAsync([h.Personal], null, 50, Ct);
        Assert.False(more);
        Assert.Equal(checks.Select(Show).Reverse(), page.Select(Show), StringComparer.Ordinal);
        Assert.Empty((await Checks(h).PageAsync([h.Work], null, 50, Ct)).Items);
    }

    [Fact]
    public async Task Check_TwoOrganisations_EachAgainstItsOwnNewestPush()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushSettingsAsync(h);
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        await h.Graph.SetFingerprintAsync(new NodeRef(NodeKinds.File, Source), "b", ChangeContext.Owner, Ct);
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        await h.Generations.RecordAsync(new AtlasGenerationDraft(AtlasGeneration.ByPush, h.Db.Time.GetUtcNow(),
            new Dictionary<long, AtlasOrgCounts> { [h.Work] = AtlasOrgCounts.Zero }, 0, 0), ChangeContext.Owner, Ct);

        var checks = await Checks(h).CheckAsync(h.Graph, Ct);

        Assert.Equal(2 * AtlasViews.All.Count, checks.Count);
        Assert.Equal(["Landscape changed 1", "Hooks changed 1"],
            checks.Where(c => c.OrgId == h.Personal && string.Equals(c.Outcome, AtlasSourceCheck.Changed, StringComparison.Ordinal)).Select(Show),
            StringComparer.Ordinal);
        Assert.All(checks.Where(c => c.OrgId == h.Work), c => Assert.Equal(AtlasSourceCheck.Unchanged, c.Outcome));
    }

    [Fact]
    public async Task Check_NoPushToCompareWith_NotRun_NeverUnchanged()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await h.Generations.RecordRefreshAsync(h.Db.Time.GetUtcNow(), [h.Work], new AtlasOrgCounts(1, 1, 0, 0, 0), 0,
            0, ChangeContext.Hub);

        var checks = await Checks(h).CheckAsync(h.Graph, Ct);

        Assert.Equal(AtlasViews.All.Count, checks.Count);
        Assert.All(checks, c =>
        {
            Assert.Equal((AtlasSourceCheck.NotRun, 0, h.Work), (c.Outcome, c.SourcesChanged, c.OrgId));
            Assert.Equal("no push of this organisation to check against", c.Reason);
        });
    }

    [Fact]
    public async Task Check_TheReadFails_NotRunWithItsReason()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushSettingsAsync(h);
        var failing = DispatchProxy.Create<IGraphService, FailingSourceRead>();
        ((FailingSourceRead)failing).Inner = h.Graph;

        var checks = await Checks(h).CheckAsync(failing, Ct);

        Assert.All(checks, c => Assert.Equal((AtlasSourceCheck.NotRun, "the store is gone"), (c.Outcome, c.Reason)));
    }
}
