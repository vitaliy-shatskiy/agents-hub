using System.Net;
using System.Text;
using System.Text.Json;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The owner confirms an agent-created project from the site; idempotent.</summary>
public sealed class GraphqlProjectConfirmTests
{
    private const string Confirm = "mutation($id: ID!) { confirmProject(id: $id) { key confirmed colourSlot } }";

    private static readonly ChangeContext Agent = new("s-agent", null, null, "codex", 3);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConfirmProject_AgentCreated_ConfirmedWithNextSlot_TwiceNoNewRow()
    {
        await using var dev = await TaskHub.StartAsync();
        var ubt = TaskHub.Ubt(dev);
        var made = await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "AG", "Agent made"), Agent,
            Ct);
        Assert.False(made.Confirmed);
        Assert.Null(made.ColourSlot);
        using var site = await SiteSession.SignInAsync(dev);
        var id = await ProjectIdAsync(site, "AG");
        var rows = dev.Scalar("SELECT count(*) FROM log_Change WHERE Entity = 'project'");

        var confirmed = (await site.QueryAsync(Confirm, new { id }))?["data"]?["confirmProject"];
        Assert.True(confirmed?["confirmed"]?.GetValue<bool>());
        Assert.Equal(2, confirmed?["colourSlot"]?.GetValue<int>()); // DM holds 1
        // the change feed carries both rows: the owner's confirmation over the site, the slot as the hub
        Assert.Equal(rows + 2, dev.Scalar("SELECT count(*) FROM log_Change WHERE Entity = 'project'"));
        Assert.Equal("hub",
            dev.Text("SELECT Agent FROM log_Change WHERE Entity = 'project' ORDER BY Seq DESC LIMIT 1"));
        Assert.Equal("owner",
            dev.Text("SELECT Agent FROM log_Change WHERE Entity = 'project' ORDER BY Seq DESC LIMIT 1 OFFSET 1"));
        Assert.Matches("^site:[0-9a-f]{16}$",
            dev.Text("SELECT Session FROM log_Change WHERE Entity = 'project' ORDER BY Seq DESC LIMIT 1 OFFSET 1"));

        var all = dev.Scalar("SELECT count(*) FROM log_Change");
        var again = await site.QueryAsync(Confirm, new { id });
        Assert.Null(again?["errors"]);
        Assert.Equal(2, again?["data"]?["confirmProject"]?["colourSlot"]?.GetValue<int>());
        Assert.Equal(all, dev.Scalar("SELECT count(*) FROM log_Change"));
    }

    [Fact]
    public async Task ConfirmProject_SignedOutOrNotTheOwner_Refused()
    {
        await using var dev = await TaskHub.StartAsync();
        var ubt = TaskHub.Ubt(dev);
        await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "AG", "Agent made"), Agent, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        var id = await ProjectIdAsync(site, "AG");
        var rows = dev.Scalar("SELECT count(*) FROM log_Change");

        using (var anonymous = dev.TcpClient())
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await dev.GraphqlAsync(anonymous,
                JsonSerializer.Serialize(new { query = Confirm, variables = new { id } }))).Status);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await site.SendAsync(Confirm, new { id }, false)).Status);
        // an agent (the CLI, a replay) never confirms its own project
        await Assert.ThrowsAsync<RefusedException>(() => ubt.ConfirmProjectAsync("AG", Agent, Ct));
        Assert.Equal(rows, dev.Scalar("SELECT count(*) FROM log_Change"));
        Assert.False((await ubt.ProjectsAsync(Ct)).Single(p => p.Key == "AG").Confirmed);
    }

    [Fact]
    public async Task ConfirmProject_Unknown_NotFound()
    {
        await using var dev = await TaskHub.StartAsync();
        using var site = await SiteSession.SignInAsync(dev);
        var known = await ProjectIdAsync(site, "DM");
        var body = await site.QueryAsync(Confirm, new { id = Swap(known, "DM", "NOPE") });
        Assert.Equal("NOT_FOUND", body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
    }

    private static async Task<string> ProjectIdAsync(SiteSession site, string key)
    {
        return (await site.QueryAsync("{ projects { edges { node { id key } } } }"))!["data"]!["projects"]!["edges"]!
            .AsArray()
            .Single(e => e!["node"]!["key"]!.GetValue<string>() == key)!["node"]!["id"]!.GetValue<string>();
    }

    /// <summary>The node id of another key: the id is the key in a Relay envelope (plain or base64).</summary>
    private static string Swap(string id, string key, string other)
    {
        if (id.Contains(key, StringComparison.Ordinal))
            return id.Replace(key, other, StringComparison.Ordinal);
        var plain = Encoding.UTF8.GetString(
            Convert.FromBase64String(id.PadRight(id.Length + (4 - id.Length % 4) % 4, '=')));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(plain.Replace(key, other, StringComparison.Ordinal)));
    }
}
