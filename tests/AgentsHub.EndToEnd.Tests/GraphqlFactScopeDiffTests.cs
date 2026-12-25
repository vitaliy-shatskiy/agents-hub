using AgentsHub.Core.Graphql;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;
using static AgentsHub.EndToEnd.Tests.GraphqlFactScopeKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Names inside a stale reason, a history row and a junctioned root are said only inside the scope.</summary>
public sealed class GraphqlFactScopeDiffTests
{
    // a stale reason whose source holds "; " must not be cut in two, sending one half as it is
    [Fact]
    public async Task StaleReason_SourceWithASemicolon_RedactedWhole()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var k1 = CardFingerprinter.NodeKey(s.Cards["shared-a"].Path);
        var hidden = CardFingerprinter.NodeKey(Path.Combine(h.Root("second"), "plans; drafts", "notes.md"));
        await MemoryOf(h).MarkStaleAsync([s[Shared].Id], $"{hidden} gone; {k1} changed", ChangeContext.Hub, Ct);
        const string Query =
            "query($l: String!, $s: FactScopeInput!) { fact(displayId: $l, scope: $s) { staleReasons } }";

        var wk = await h.QueryAsync(Query, new { l = s[Shared].DisplayId, s = new { project = "WK" } });
        var p2 = await h.QueryAsync(Query, new { l = s[Shared].DisplayId, s = new { project = P2 } });

        NoErrors(wk);
        NoErrors(p2);
        Assert.Equal($"(outside this scope) gone; {k1} changed",
            Assert.Single(wk!["data"]!["fact"]!["staleReasons"]!.AsArray())!.GetValue<string>());
        Assert.Equal($"{hidden} gone; (outside this scope) changed",
            Assert.Single(p2!["data"]!["fact"]!["staleReasons"]!.AsArray())!.GetValue<string>());
    }

    // a history row's organisation or project diff as raw ids would name one the scope does not see
    [Fact]
    public async Task History_OrganisationAndProjectDiffs_NamedInTheScope_OrRedacted()
    {
        var s = await SeedAsync();
        await using var h = s.Hub;
        var (personal, acme, p2, wk) = (await OrgAsync(h, MemoryHub.PersonalOrg), await OrgAsync(h, MemoryHub.WorkOrg),
            await ProjectAsync(h, P2),
            await ProjectAsync(h, MemoryHub.WorkProject));
        var moved = await MemoryOf(h).AddFactAsync(new NewFact(personal, null, FactType.User, "The moved fact."),
            ChangeContext.Owner, Ct);
        await WriteAsync(h, async db =>
        {
            var f = await db.Facts.SingleAsync(x => x.Id == moved.Id, Ct);
            (f.OrgId, f.ProjectId, f.Revision) = (acme, p2, f.Revision + 1);
        });
        await WriteAsync(h, async db =>
        {
            var f = await db.Facts.SingleAsync(x => x.Id == moved.Id, Ct);
            (f.ProjectId, f.Revision) = (wk, f.Revision + 1);
        });
        const string Query =
            "query($d: String!, $s: FactScopeInput!) { fact(displayId: $d, scope: $s) { history { edges { node { changes { field from to } } } } } }";

        async Task<List<(string Field, string? From, string? To)>> DiffsAsync(object scope)
        {
            var body = await h.QueryAsync(Query, new { d = moved.DisplayId, s = scope });
            NoErrors(body);
            return
            [
                .. body!["data"]!["fact"]!["history"]!["edges"]!.AsArray()
                    .SelectMany(e => e!["node"]!["changes"]!.AsArray())
                    .Select(c => (c!["field"]!.GetValue<string>(), c["from"]?.GetValue<string>(),
                        c["to"]?.GetValue<string>()))
                    .Where(c => c.Item1 is "orgId" or "projectId")
            ];
        }

        var (inWk, inAcme) = (await DiffsAsync(new { project = "WK" }), await DiffsAsync(new { org = "Acme" }));

        // newest first: the move to WK, then the move to Acme and P2
        const string Out = SiteScopes.Redacted;

        static string Line((string Field, string? From, string? To) c)
        {
            return $"{c.Field}: {c.From ?? "-"} > {c.To ?? "-"}";
        }

        Assert.Equal([$"projectId: {Out} > WK", "orgId: Personal > Acme", $"projectId: - > {Out}"],
            inWk.OrderBy(c => c.From is null ? 2 : c.Field == "orgId" ? 1 : 0).Select(Line));
        Assert.Equal(["projectId: P2 > WK", $"orgId: {Out} > Acme", "projectId: - > P2"],
            inAcme.OrderBy(c => c.From is null ? 2 : c.Field == "orgId" ? 1 : 0).Select(Line));
    }

    // a root configured through a junction: a stale reason names a file by its real path, the root by its link
    [Fact]
    public async Task StaleReason_FileOfAJunctionedRootOutsideTheScope_Redacted()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("junctions are a Windows thing");
        var junction = new ExtraRoot("jtarget", MemoryHub.WorkOrg, P2,
            Configured: folder => Path.Combine(Path.GetDirectoryName(folder)!, "jlink"));
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Projects = [new NewProject(MemoryHub.WorkOrg, DataClass.Work, P2, "Second project")],
            ExtraRoots = [junction],
            BeforeStart = hub => TestLinks.Junction(hub.ConfiguredPath(junction), hub.Root("jtarget"))
        });
        var fact = await MemoryOf(h).AddFactAsync(
            new NewFact(await OrgAsync(h, MemoryHub.WorkOrg), null, FactType.Reference,
                "The org rule cites a P2 note."),
            ChangeContext.Owner, Ct);
        var real = CardFingerprinter.NodeKey(Path.Combine(h.Root("jtarget"), "notes.txt"));
        await MemoryOf(h).MarkStaleAsync([fact.Id], $"{real} changed", ChangeContext.Hub, Ct);
        const string Query =
            "query($d: String!, $s: FactScopeInput!) { fact(displayId: $d, scope: $s) { staleReasons } }";

        var wk = await h.QueryAsync(Query, new { d = fact.DisplayId, s = new { project = "WK" } });
        var p2 = await h.QueryAsync(Query, new { d = fact.DisplayId, s = new { project = P2 } });

        NoErrors(wk);
        NoErrors(p2);
        Assert.Equal("(outside this scope) changed",
            Assert.Single(wk!["data"]!["fact"]!["staleReasons"]!.AsArray())!.GetValue<string>());
        Assert.Equal($"{real} changed",
            Assert.Single(p2!["data"]!["fact"]!["staleReasons"]!.AsArray())!.GetValue<string>());
    }
}
