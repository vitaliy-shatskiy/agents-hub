using System.Net;
using System.Security.Claims;
using System.Text.Json;
using AgentsHub.Core;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The site's task writes: revision-checked, with site provenance.</summary>
public sealed class GraphqlTaskMutationTests(SharedTaskHub shared) : IClassFixture<SharedTaskHub>
{
    private const string Fields = "rowId displayId title status revision labels";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Mutation_StaleRevision_ConflictWithCurrent()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var task = await TaskHub.Ubt(dev).CreateTaskAsync(new NewTask(p, "the title"), ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var id = await IdAsync(site, $"{p}-1");
        var body = await site.QueryAsync(
            "mutation($id: ID!, $r: Long!) { updateTask(id: $id, revision: $r, patch: { title: \"other\" }) { title } }",
            new { id, r = task.Revision - 1 });
        var error = body?["errors"]?[0];
        Assert.Equal("CONFLICT", error?["extensions"]?["code"]?.GetValue<string>());
        Assert.Equal(task.Id, error?["extensions"]?["id"]?.GetValue<long>());
        Assert.Equal(task.Revision,
            error?["extensions"]?["revision"]?.GetValue<long>()); // the current one, to show and refetch
        Assert.Equal("the title", (await TaskHub.Ubt(dev).GetTaskAsync(TaskRef.Parse($"{p}-1"), Ct)).Title);
        // positive control: the current revision writes
        var ok = await site.QueryAsync(
            "mutation($id: ID!, $r: Long!) { updateTask(id: $id, revision: $r, patch: { title: \"other\" }) { title revision } }",
            new { id, r = task.Revision });
        Assert.Equal("other", ok?["data"]?["updateTask"]?["title"]?.GetValue<string>());
    }

    [Theory]
    [InlineData("updateTask(id: $id, patch: { title: \"x\" }) { rowId }")]
    [InlineData("setTaskStatus(id: $id, status: DONE) { rowId }")]
    [InlineData("setTaskLabel(id: $id, label: \"xy\", present: true) { rowId }")]
    [InlineData("addTaskNote(id: $id, text: \"n\", key: \"k\") { rowId }")]
    [InlineData("addTaskLink(id: $id, other: \"DM-2\", type: \"blocks\") { rowId }")]
    [InlineData("removeTaskLink(id: $id, linkId: 1) { rowId }")]
    [InlineData("closeAsDuplicate(id: $id, original: \"DM-2\") { rowId }")]
    [InlineData("answerWaiting(id: $id, note: \"n\", outcome: DONE) { rowId }")]
    [InlineData("releaseTask(id: $id) { rowId }")]
    public async Task EverySingleWrite_RequiresRevision(string mutation)
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 2, p);
        await TaskHub.Ubt(dev).AddLinkAsync(TaskRef.Parse($"{p}-1"), TaskRef.Parse($"{p}-2"), "relates",
            ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var id = await IdAsync(site, $"{p}-1");
        var rows = dev.Scalar("SELECT count(*) FROM log_Change");
        var body = await site.QueryAsync(
            $"mutation($id: ID!) {{ {mutation.Replace("DM-2", $"{p}-2", StringComparison.Ordinal)} }}", new { id });
        Assert.NotNull(body?["errors"]?[0]);
        Assert.Contains("revision", body["errors"]![0]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Null(body["data"]);
        Assert.Equal(rows, dev.Scalar("SELECT count(*) FROM log_Change"));
    }

    [Fact]
    public async Task Bulk_StalePair_ConflictNamesStaleIds()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 5, p);
        using var site = await SiteSession.SignInAsync(dev);
        var seen = new List<(string Id, long Revision)>();
        foreach (var d in new[] { $"{p}-3", $"{p}-4", $"{p}-5" })
            seen.Add(await AtAsync(site, d));
        // an agent changes the task after it was read
        var cs4 = await ubt.GetTaskAsync(TaskRef.Parse($"{p}-4"), Ct);
        cs4 = await ubt.UpdateTaskAsync(TaskRef.Parse($"{p}-4"), new TaskPatch("agent's"), cs4.Revision,
            new ChangeContext("s", null, null, "codex", 1), Ct);
        Assert.NotEqual(cs4.Id, cs4.Revision); // the extension names the task, never its revision
        var rows = dev.Scalar("SELECT count(*) FROM log_Change");

        var body = await site.QueryAsync(
            "mutation($t: [TaskAtInput!]!) { setTasksPriority(tasks: $t, priority: P0) { rowId } }",
            new { t = seen.Select(s => new { id = s.Id, revision = s.Revision }) });
        var error = body?["errors"]?[0];
        Assert.Equal("CONFLICT", error?["extensions"]?["code"]?.GetValue<string>());
        var stale = Assert.Single(error!["extensions"]!["stale"]!.AsArray());
        Assert.Equal(cs4.Id, stale!["id"]?.GetValue<long>());
        Assert.Equal($"{p}-4", stale["displayId"]?.GetValue<string>());
        Assert.Equal(cs4.Revision, stale["revision"]?.GetValue<long>());
        Assert.Equal(rows, dev.Scalar("SELECT count(*) FROM log_Change"));
        foreach (var d in new[] { $"{p}-3", $"{p}-4", $"{p}-5" })
            Assert.Equal(Priority.P2, (await ubt.GetTaskAsync(TaskRef.Parse(d), Ct)).Priority);
    }

    [Fact]
    public async Task Bulk_Over100_Refused()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 1, p);
        using var site = await SiteSession.SignInAsync(dev);
        var (id, revision) = await AtAsync(site, $"{p}-1");
        var body = await site.QueryAsync(
            "mutation($t: [TaskAtInput!]!) { setTasksPriority(tasks: $t, priority: P0) { rowId } }",
            new { t = Enumerable.Repeat(new { id, revision }, UbtService.MaxBulk + 1) });
        Assert.Equal("REFUSED", body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        Assert.Equal(UbtService.MaxBulk,
            (await site.QueryAsync("{ taskLimits { bulk } }"))?["data"]?["taskLimits"]?["bulk"]?.GetValue<int>());
        // positive control: the cap itself is taken
        var ok = await site.QueryAsync(
            "mutation($t: [TaskAtInput!]!) { setTasksPriority(tasks: $t, priority: P0) { rowId } }",
            new { t = Enumerable.Repeat(new { id, revision }, UbtService.MaxBulk) });
        Assert.Null(ok?["errors"]);
    }

    [Fact]
    public async Task Provenance_IsOwnerAndSiteSession()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 1, p);
        using var site = await SiteSession.SignInAsync(dev);
        var (id, revision) = await AtAsync(site, $"{p}-1");
        var body = await site.QueryAsync(
            "mutation($id: ID!, $r: Long!) { updateTask(id: $id, revision: $r, patch: { priority: P1 }) { priority } }",
            new { id, r = revision });
        Assert.Equal("P1", body?["data"]?["updateTask"]?["priority"]?.GetValue<string>());
        var session = dev.Text("SELECT Session FROM log_Change WHERE Entity = 'task' ORDER BY Seq DESC LIMIT 1");
        Assert.Matches("^site:[0-9a-f]{16}$", session);
        Assert.Equal("owner", dev.Text("SELECT Agent FROM log_Change WHERE Entity = 'task' ORDER BY Seq DESC LIMIT 1"));
        // another sign-in writes under its own session
        using var other = await SiteSession.SignInAsync(dev);
        var (_, r2) = await AtAsync(other, $"{p}-1");
        await other.QueryAsync(
            "mutation($id: ID!, $r: Long!) { updateTask(id: $id, revision: $r, patch: { priority: P3 }) { priority } }",
            new { id, r = r2 });
        var second = dev.Text("SELECT Session FROM log_Change WHERE Entity = 'task' ORDER BY Seq DESC LIMIT 1");
        Assert.Matches("^site:[0-9a-f]{16}$", second);
        Assert.NotEqual(session, second, StringComparer.Ordinal);
    }

    [Fact]
    public async Task CreateTask_SameKeyTwice_OneTask()
    {
        await using var dev = await TaskHub.StartAsync();
        using var site = await SiteSession.SignInAsync(dev);
        const string Create =
            "mutation($k: String!) { createTask(input: { project: \"DM\", title: \"once\", priority: P1, acceptance: \"AC1\", labels: [\"xy\"] }, key: $k) { " +
            Fields + " } }";
        var first = (await site.QueryAsync(Create, new { k = "k1" }))?["data"]?["createTask"];
        var again = (await site.QueryAsync(Create, new { k = "k1" }))?["data"]?["createTask"];
        Assert.NotNull(first?["rowId"]);
        Assert.Equal(first?["rowId"]?.GetValue<long>(), again?["rowId"]?.GetValue<long>());
        Assert.Equal(1, (await TaskHub.Ubt(dev).CountTasksAsync(new TaskFilter(), Ct)).Total);
        // another key is another task
        Assert.NotEqual(first?["rowId"]?.GetValue<long>(),
            (await site.QueryAsync(Create, new { k = "k2" }))?["data"]?["createTask"]?["rowId"]?.GetValue<long>());
    }

    [Fact]
    public async Task CreateTask_Owner_NoByAgentLabel()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        using var site = await SiteSession.SignInAsync(dev);
        var task = (await site.QueryAsync("mutation { createTask(input: { project: \"" + p +
                                          "\", title: \"mine\", labels: [\"xy\"] }, key: \"a\") { " + Fields +
                                          " } }"))?["data"]?["createTask"];
        Assert.Equal(["xy"], task!["labels"]!.AsArray().Select(l => l!.GetValue<string>()), StringComparer.Ordinal);
        Assert.Equal("owner", dev.Text("SELECT Agent FROM log_Change WHERE Entity = 'task' ORDER BY Seq DESC LIMIT 1"));
    }

    [Fact]
    public async Task SetStatus_Blocked_Refused()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 1, p);
        using var site = await SiteSession.SignInAsync(dev);
        var (id, revision) = await AtAsync(site, $"{p}-1");
        var body = await site.QueryAsync(
            "mutation($id: ID!, $r: Long!) { setTaskStatus(id: $id, revision: $r, status: BLOCKED) { status } }",
            new { id, r = revision });
        Assert.Equal("REFUSED", body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        Assert.Equal("Blocked comes from links: add a blocks link instead",
            body?["errors"]?[0]?["message"]?.GetValue<string>());
        var bulk = await site.QueryAsync(
            "mutation($t: [TaskAtInput!]!) { setTasksStatus(tasks: $t, status: BLOCKED) { status } }",
            new { t = new[] { new { id, revision } } });
        Assert.Equal("REFUSED", bulk?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        var deferred =
            await site.QueryAsync(
                "mutation($t: [TaskAtInput!]!) { setTasksStatus(tasks: $t, status: DEFERRED) { status } }",
                new { t = new[] { new { id, revision } } });
        Assert.Equal("REFUSED", deferred?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        Assert.Equal(ItemStatus.Open, (await TaskHub.Ubt(dev).GetTaskAsync(TaskRef.Parse($"{p}-1"), Ct)).Status);
    }

    [Fact]
    public async Task SetStatus_DeferredWithoutDate_Refused_WithDate_Deferred()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 1, p);
        using var site = await SiteSession.SignInAsync(dev);
        var (id, revision) = await AtAsync(site, $"{p}-1");
        const string Defer =
            "mutation($id: ID!, $r: Long!, $u: DateTime) { setTaskStatus(id: $id, revision: $r, status: DEFERRED, deferUntil: $u) { status deferUntil } }";
        var none = await site.QueryAsync(Defer, new { id, r = revision, u = (DateTimeOffset?)null });
        Assert.Equal("REFUSED", none?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        Assert.Equal("Deferred needs a date", none?["errors"]?[0]?["message"]?.GetValue<string>());
        var until = dev.Time.GetUtcNow().AddDays(3);
        var done = (await site.QueryAsync(Defer, new { id, r = revision, u = until }))?["data"]?["setTaskStatus"];
        Assert.Equal("DEFERRED", done?["status"]?.GetValue<string>());
        var stored = await TaskHub.Ubt(dev).GetTaskAsync(TaskRef.Parse($"{p}-1"), Ct);
        Assert.Equal(ItemStatus.Deferred, stored.Status);
        Assert.Equal(until.ToUnixTimeMilliseconds(), stored.DeferUntil?.ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task CloseAsDuplicate_DroppedAndLinked()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 2, p);
        using var site = await SiteSession.SignInAsync(dev);
        var (id, revision) = await AtAsync(site, $"{p}-2");
        var task = (await site.QueryAsync(
            "mutation($id: ID!, $r: Long!) { closeAsDuplicate(id: $id, revision: $r, original: \"" + p +
            "-1\") { status closedReason links { items { type outgoing otherDisplayId } } } }",
            new { id, r = revision }))?["data"]?["closeAsDuplicate"];
        Assert.Equal("DROPPED", task?["status"]?.GetValue<string>());
        Assert.Equal($"duplicate of {p}-1", task?["closedReason"]?.GetValue<string>());
        var link = task?["links"]?["items"]?[0];
        Assert.Equal("duplicates", link?["type"]?.GetValue<string>());
        Assert.True(link?["outgoing"]?.GetValue<bool>());
        Assert.Equal($"{p}-1", link?["otherDisplayId"]?.GetValue<string>());
    }

    [Fact]
    public async Task AnswerWaiting_MovesOut_UnblocksDependents()
    {
        await using var dev = await TaskHub.StartAsync();
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 2);
        await ubt.SetLabelAsync(TaskRef.Parse("DM-1"), "needs-owner", true,
            new ChangeContext("s", null, null, "codex", 1), Ct);
        await ubt.AddLinkAsync(TaskRef.Parse("DM-1"), TaskRef.Parse("DM-2"), "blocks", ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        Assert.Equal(1,
            (await site.QueryAsync("{ waitingForMe { totalCount } }"))?["data"]?["waitingForMe"]?["totalCount"]
            ?.GetValue<int>());
        var (id, revision) = await AtAsync(site, "DM-1");
        var answered = (await site.QueryAsync(
            "mutation($id: ID!, $r: Long!) { answerWaiting(id: $id, revision: $r, note: \"Go with 8080.\", outcome: DONE) { status waitingForOwner labels } }",
            new { id, r = revision }))?["data"]?["answerWaiting"];
        Assert.Equal("DONE", answered?["status"]?.GetValue<string>());
        Assert.False(answered?["waitingForOwner"]?.GetValue<bool>());
        Assert.Equal(0,
            (await site.QueryAsync("{ waitingForMe { totalCount } }"))?["data"]?["waitingForMe"]?["totalCount"]
            ?.GetValue<int>());
        Assert.Equal("OPEN",
            (await site.QueryAsync("{ task(displayId: \"DM-2\") { status } }"))?["data"]?["task"]?["status"]
            ?.GetValue<string>());
        Assert.Contains(await ubt.NotesAsync(TaskRef.Parse("DM-1"), Ct), n => string.Equals(n.Text, "Go with 8080.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AddLink_Cycle_Refused()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 2, p);
        await TaskHub.Ubt(dev).AddLinkAsync(TaskRef.Parse($"{p}-1"), TaskRef.Parse($"{p}-2"), "blocks",
            ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var (id, revision) = await AtAsync(site, $"{p}-2");
        var rows = dev.Scalar("SELECT count(*) FROM log_Change");
        var body = await site.QueryAsync(
            "mutation($id: ID!, $r: Long!) { addTaskLink(id: $id, revision: $r, other: \"" + p +
            "-1\", type: \"blocks\") { rowId } }", new { id, r = revision });
        Assert.Equal("REFUSED", body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        Assert.Contains("cycle", body?["errors"]?[0]?["message"]?.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(rows, dev.Scalar("SELECT count(*) FROM log_Change"));
    }

    // the card adds an incoming link: the revision checked is the card's task's, not the other's
    [Fact]
    public async Task AddLink_Incoming_ChecksTheCardsRevision()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        var ubt = TaskHub.Ubt(dev);
        await TaskHub.ManyAsync(dev, 2, p);
        var cs1 = await ubt.GetTaskAsync(TaskRef.Parse($"{p}-1"), Ct);
        await ubt.UpdateTaskAsync(TaskRef.Parse($"{p}-1"), new TaskPatch("moved on"), cs1.Revision, ChangeContext.Owner,
            Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var (id, revision) = await AtAsync(site, $"{p}-2");
        var link = "mutation($id: ID!, $r: Long!) { addTaskLink(id: $id, revision: $r, other: \"" + p +
                   "-1\", type: \"blocks\", outgoing: false) { displayId status } }";
        var stale = await site.QueryAsync(link, new { id, r = revision - 1 });
        Assert.Equal("CONFLICT", stale?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        var linked = (await site.QueryAsync(link, new { id, r = revision }))?["data"]?["addTaskLink"];
        Assert.Equal($"{p}-2", linked?["displayId"]?.GetValue<string>());
        Assert.Equal("BLOCKED", linked?["status"]?.GetValue<string>());
        Assert.Equal(
            new LinkView(Assert.Single(await ubt.LinksAsync(TaskRef.Parse($"{p}-2"), Ct)).Id, $"{p}-1", $"{p}-2",
                "blocks"),
            Assert.Single(await ubt.LinksAsync(TaskRef.Parse($"{p}-2"), Ct)));
    }

    [Fact]
    public async Task Mutation_WithoutHeader_403_OverTaskMutation()
    {
        var dev = shared.Hub;
        var p = await shared.ProjectAsync();
        await TaskHub.ManyAsync(dev, 1, p);
        using var site = await SiteSession.SignInAsync(dev);
        var (id, revision) = await AtAsync(site, $"{p}-1");
        var rows = dev.Scalar("SELECT count(*) FROM log_Change");
        const string Update =
            "mutation($id: ID!, $r: Long!) { updateTask(id: $id, revision: $r, patch: { title: \"x\" }) { title } }";
        var (status, _) = await site.SendAsync(Update, new { id, r = revision }, false);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(rows, dev.Scalar("SELECT count(*) FROM log_Change"));
        Assert.Equal("task 1", (await TaskHub.Ubt(dev).GetTaskAsync(TaskRef.Parse($"{p}-1"), Ct)).Title);
        // positive control: with the header it writes
        Assert.Equal(HttpStatusCode.OK, (await site.SendAsync(Update, new { id, r = revision })).Status);
    }

    [Fact]
    public async Task Mutation_NoCookieOrExpiredCookie_401_NothingWritten()
    {
        await using var dev = await TaskHub.StartAsync();
        await TaskHub.ManyAsync(dev, 1);
        using var site = await SiteSession.SignInAsync(dev);
        var (id, revision) = await AtAsync(site, "DM-1");
        var rows = dev.Scalar("SELECT count(*) FROM log_Change");
        const string Update =
            "mutation($id: ID!, $r: Long!) { updateTask(id: $id, revision: $r, patch: { title: \"x\" }) { title } }";
        var body = JsonSerializer.Serialize(new { query = Update, variables = new { id, r = revision } });
        using (var anonymous = dev.TcpClient())
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await dev.GraphqlAsync(anonymous, body)).Status);
        }

        dev.Time.Advance(TimeSpan.FromHours(12) + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await site.SendAsync(Update, new { id, r = revision })).Status);
        Assert.Equal(rows, dev.Scalar("SELECT count(*) FROM log_Change"));
        Assert.Equal("task 1", (await TaskHub.Ubt(dev).GetTaskAsync(TaskRef.Parse("DM-1"), Ct)).Title);
        // positive control: a fresh sign-in writes
        using var fresh = await SiteSession.SignInAsync(dev);
        Assert.Equal("x",
            (await fresh.QueryAsync(Update, new { id, r = revision }))?["data"]?["updateTask"]?["title"]
            ?.GetValue<string>());
    }

    [Fact]
    public async Task Mutation_SignedInWithoutSessionClaim_Refused_NothingWritten()
    {
        await using var dev = await TaskHub.StartAsync();
        await TaskHub.ManyAsync(dev, 1);
        var cookies = new CookieContainer();
        using var http = dev.TcpClient(cookies);
        using var passkey = new SoftPasskey();
        Assert.Equal(HttpStatusCode.NoContent, await dev.EnrollAsync(http, passkey));
        var task =
            (await dev.GraphqlAsync(http, Json("{ task(displayId: \"DM-1\") { id revision } }", null))).Body?["data"]?
            ["task"];
        var (id, revision) = (task!["id"]!.GetValue<string>(), task["revision"]!.GetValue<long>());
        const string Update =
            "mutation($id: ID!, $r: Long!) { updateTask(id: $id, revision: $r, patch: { title: \"x\" }) { title } }";
        const string Create =
            "mutation { createTask(input: { project: \"DM\", title: \"keyed\" }, key: \"k\") { rowId } }";

        WithoutClaim(dev, cookies, SiteChangeContext.SessionClaim);
        var (_, viewer) = await dev.GraphqlAsync(http, Json("{ viewer { name } }", null));
        Assert.Equal("owner", viewer?["data"]?["viewer"]?["name"]?.GetValue<string>()); // still signed in
        var rows = dev.Scalar("SELECT count(*) FROM log_Change");
        foreach (var (query, variables) in new (string, object?)[]
                     { (Update, new { id, r = revision }), (Create, null) })
        {
            var (status, body) = await dev.GraphqlAsync(http, Json(query, variables));
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("REFUSED", body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
            Assert.Contains("Sign in again", body?["errors"]?[0]?["message"]?.GetValue<string>(),
                StringComparison.Ordinal);
        }

        Assert.Equal(rows, dev.Scalar("SELECT count(*) FROM log_Change"));
        Assert.Equal("task 1", (await TaskHub.Ubt(dev).GetTaskAsync(TaskRef.Parse("DM-1"), Ct)).Title);
    }

    private static string Json(string query, object? variables)
    {
        return JsonSerializer.Serialize(new { query, variables });
    }

    /// <summary>Re-issues the sign-in cookie without <paramref name="claim" />, sealed with the hub's own keys.</summary>
    private static void WithoutClaim(LiveHubFixture hub, CookieContainer cookies, string claim)
    {
        var options = hub.App.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        var cookie = cookies.GetCookies(new Uri(hub.Origin)).Single(c => string.Equals(c.Name, options.Cookie.Name, StringComparison.Ordinal));
        var ticket = options.TicketDataFormat.Unprotect(cookie.Value) ??
                     throw new InvalidOperationException("the cookie did not unprotect");
        var identity = (ClaimsIdentity)ticket.Principal.Identity!;
        Assert.NotNull(identity.FindFirst(claim)); // positive control: it was there
        identity.RemoveClaim(identity.FindFirst(claim));
        cookie.Value =
            options.TicketDataFormat.Protect(new AuthenticationTicket(ticket.Principal, ticket.Properties,
                ticket.AuthenticationScheme));
    }

    private static async Task<string> IdAsync(SiteSession site, string displayId)
    {
        return (await AtAsync(site, displayId)).Id;
    }

    private static async Task<(string Id, long Revision)> AtAsync(SiteSession site, string displayId)
    {
        var task = (await site.QueryAsync("query($d: String!) { task(displayId: $d) { id revision } }",
                       new { d = displayId }))?["data"]?["task"]
                   ?? throw new InvalidOperationException($"no {displayId}");
        return (task["id"]!.GetValue<string>(), task["revision"]!.GetValue<long>());
    }
}
