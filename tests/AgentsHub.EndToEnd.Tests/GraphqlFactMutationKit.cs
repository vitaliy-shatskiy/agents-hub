using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Memory;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Scheduling;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Shared by the GraphqlFactMutation test classes.</summary>
internal static class GraphqlFactMutationKit
{
    internal const string Kettle =
        "---\nname: kettle\ndescription: The kettle\nmetadata:\n  type: project\n---\n\nThe kettle is in the kitchen.\n";

    internal const string Update =
        "mutation($id: ID!, $r: Long!, $p: FactPatchInput!, $s: FactScopeInput!) { updateFact(id: $id, revision: $r, patch: $p, scope: $s) "
        + "{ fact { displayId text kind revision } superseded { displayId validTo } } }";

    internal const string Supersede =
        "mutation($id: ID!, $r: Long!, $t: String!, $s: FactScopeInput!) { supersedeFact(id: $id, revision: $r, text: $t, scope: $s) "
        + "{ fact { displayId text } superseded { displayId } } }";

    internal const string Retire =
        "mutation($id: ID!, $r: Long!, $s: FactScopeInput!) { retireFact(id: $id, revision: $r, reason: \"gone\", scope: $s) "
        + "{ fact { displayId freshness retireReason } leftCards } }";

    internal const string WorkTerm = "--Memory:WorkTerms:Contoso=Acme";

    internal const string Resolve =
        "mutation($id: ID!, $k: ConflictKeep!, $r: Long!) { resolveConflict(id: $id, keep: $k, revision: $r) { fact { displayId text } notWritten } }";

    internal const string ReadCard =
        "mutation($c: ID!) { readCardFile(card: $c, scope: { project: \"DM\" }) { changed file { equal firstDifference { reason } "
        + "spans { fact { text } } } } }";

    internal static readonly ChangeContext Agent = new("s-agent", null, null, "claude", null);

    internal static readonly object Cs = new { project = "DM" };
    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The scheduler is on, as a flip needs: its memory rescan catches up missed pings.</summary>
    internal static MemoryHubOptions KettleCard(MemoryHubOptions? more = null)
    {
        return new MemoryHubOptions
        {
            Args = ["--Scheduling:Enabled=true", .. more?.Args ?? []],
            Configure = more?.Configure,
            Cards = new Dictionary<string, IReadOnlyList<(string, string)>> { ["personal"] = [("kettle.md", Kettle)] }
        };
    }

    internal static IMemoryService MemoryOf(MemoryHub h)
    {
        return h.Services.GetRequiredService<IMemoryService>();
    }

    internal static MemoryActions Actions(MemoryHub h)
    {
        return h.Services.GetRequiredService<MemoryActions>();
    }

    internal static string KettlePath(MemoryHub h)
    {
        return Path.Combine(h.Root("personal"), "kettle.md");
    }

    internal static async Task<(long Org, long Project)> ProjectAsync(MemoryHub h, string key)
    {
        var p = (await h.Services.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single(x => x.Key == key);
        return (p.OrgId, p.Id);
    }

    internal static async Task<FactView> AddAsync(MemoryHub h, string project, string text, string? checkId = null,
        string? checkArgs = null)
    {
        var (org, pid) = await ProjectAsync(h, project);
        return await MemoryOf(h)
            .AddFactAsync(new NewFact(org, pid, FactType.Project, text, CheckId: checkId, CheckArgs: checkArgs),
                ChangeContext.Owner, Ct);
    }

    internal static Task<FactView> FactAsync(MemoryHub h, long id)
    {
        return MemoryOf(h).GetFactAsync(new FactRef(id), Ct);
    }

    internal static async Task<FactView> KettleFactAsync(MemoryHub h)
    {
        return await FactAsync(h, await h.Services.GetRequiredService<HubReader>().ReadAsync<MemoryDbContext, long>(
            (db, c) => db.Facts.Where(f => f.Text == "The kettle is in the kitchen." && f.ValidTo == null)
                .Select(f => f.Id).SingleAsync(c), Ct));
    }

    internal static async Task<(string Id, long Revision)> NodeAsync(MemoryHub h, string displayId, object scope)
    {
        var body = await h.QueryAsync(
            "query($d: String!, $s: FactScopeInput!) { fact(displayId: $d, scope: $s) { id revision } }",
            new { d = displayId, s = scope });
        NoErrors(body);
        var fact = body!["data"]!["fact"]!;
        return (fact["id"]!.GetValue<string>(), fact["revision"]!.GetValue<long>());
    }

    internal static void NoErrors(JsonNode? body)
    {
        Assert.True(body?["errors"] is null, body?["errors"]?.ToJsonString());
    }

    internal static string? Code(JsonNode? body)
    {
        return body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>();
    }

    internal static string? Message(JsonNode? body)
    {
        return body?["errors"]?[0]?["message"]?.GetValue<string>();
    }

    internal static long LogRows(MemoryHub h)
    {
        return h.Hub.Scalar("SELECT count(*) FROM log_Change");
    }

    /// <summary>Switched after a successful memory rescan, the flip's gate.</summary>
    internal static async Task FlipPersonalAsync(MemoryHub h)
    {
        var rescan = await h.Services.GetRequiredService<IHubJobs>()
            .RunNowAsync("memory-rescan", ChangeContext.Owner, Ct);
        Assert.True(rescan.Ok, rescan.Detail);
        await h.Services.GetRequiredService<IMemoryDirectories>()
            .FlipAsync(h.Root("personal"), ChangeContext.Owner, Ct);
    }

    /// <summary>
    ///     The switched kettle card as the file-wins rule leaves it: the hub's wording retired, the file's fact in the card,
    ///     and the open conflict between them.
    /// </summary>
    internal static async Task<(string Id, long Revision, FactView Hub, FactView File)> BothSidesAsync(MemoryHub h)
    {
        await FlipPersonalAsync(h);
        var file = await KettleFactAsync(h);
        var hub = await MemoryOf(h)
            .AddFactAsync(new NewFact(file.OrgId, file.ProjectId, file.Type, "The kettle is on the hob."), Agent, Ct);
        await MemoryOf(h).RetireFactAsync(new FactRef(hub.Id), FileConflict.FileEditApplied, Agent, Ct);
        var card = await h.Services.GetRequiredService<HubReader>().ReadAsync<MemoryDbContext, long>(
            (db, c) => db.Cards.Where(k => k.Slug == "kettle").Select(k => k.Id).SingleAsync(c), Ct);
        await h.Services.GetRequiredService<HubWriter>().WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            db.Conflicts.Add(new FileConflict
            {
                OrgId = file.OrgId, CardId = card, HubFactId = hub.Id, FileFactId = file.Id, HubText = hub.Text,
                FileText = file.Text,
                Notice = FileConflict.FileEditApplied, DetectedAt = s.Now
            });
            return await db.SaveChangesAsync(c);
        }, Ct);
        var body = await h.QueryAsync(
            "query { memoryConflicts(scope: { project: \"DM\" }) { id revision kind choices } }");
        NoErrors(body);
        var conflict = Assert.Single(body!["data"]!["memoryConflicts"]!.AsArray())!;
        Assert.Equal("both", conflict["kind"]!.GetValue<string>());
        Assert.Equal(["FILE", "DATABASE"], conflict["choices"]!.AsArray().Select(c => c!.GetValue<string>()));
        return (conflict["id"]!.GetValue<string>(), conflict["revision"]!.GetValue<long>(), hub, file);
    }

    internal static async Task<string> CardIdAsync(MemoryHub h, string slug)
    {
        var body = await h.QueryAsync("query { memoryCards(scope: { project: \"DM\" }) { items { id slug } } }");
        NoErrors(body);
        return body!["data"]!["memoryCards"]!["items"]!.AsArray()
            .Single(c => c!["slug"]!.GetValue<string>() == slug)!["id"]!.GetValue<string>();
    }

    /// <summary>Remembers whether each call was forced.</summary>
    internal sealed class RecordingBackFlow(IBackFlow inner) : IBackFlow
    {
        public List<bool> Forced { get; } = [];

        public Task<BackFlowResult> FileChangedAsync(string path, ChangeContext ctx, CancellationToken ct,
            bool force = false)
        {
            lock (Forced)
            {
                Forced.Add(force);
            }

            return inner.FileChangedAsync(path, ctx, ct, force);
        }

        public Task<IReadOnlyList<BackFlowResult>> RescanAsync(ChangeContext ctx, CancellationToken ct)
        {
            return inner.RescanAsync(ctx, ct);
        }
    }
}
