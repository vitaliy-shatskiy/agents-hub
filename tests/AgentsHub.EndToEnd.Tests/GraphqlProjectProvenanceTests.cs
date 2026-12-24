using System.Globalization;
using System.Text.Json.Nodes;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     Who created a project and when, from its creation log row. One hub for the class: each test reads only its own
///     project; the test that counts every project starts its own hub.
/// </summary>
public sealed class GraphqlProjectProvenanceTests(SharedTaskHub shared) : IClassFixture<SharedTaskHub>
{
    private const string Projects = "{ projects { edges { node { key createdAt createdBy { at agent session } } } } }";

    private static readonly ChangeContext Agent = new("s-agent", null, null, "codex", 3);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Project_AgentCreated_CreatedByTheAgentAndSession()
    {
        var dev = shared.Hub;
        await TaskHub.Ubt(dev)
            .AddProjectAsync(new NewProject("Personal", DataClass.Personal, "AG1", "Agent made"), Agent, Ct);
        using var site = await SiteSession.SignInAsync(dev);

        var node = (await NodesAsync(site))["AG1"];
        Assert.Equal("codex", node["createdBy"]?["agent"]?.GetValue<string>());
        Assert.Equal("s-agent", node["createdBy"]?["session"]?.GetValue<string>());
        var row = dev.Scalar(
            "SELECT At FROM log_Change WHERE Entity = 'project' AND Op = 'create' AND EntityId = (SELECT Id FROM ubt_Project WHERE Key = 'AG1')");
        Assert.Equal(row, Millis(node["createdAt"]));
        Assert.Equal(row, Millis(node["createdBy"]?["at"]));
    }

    [Fact]
    public async Task Project_OwnerCreated_CreatedByTheOwner()
    {
        var dev = shared.Hub;
        using var site = await SiteSession.SignInAsync(dev);

        var node = (await NodesAsync(site))["DM"];
        Assert.Equal("owner", node["createdBy"]?["agent"]?.GetValue<string>());
        Assert.Equal(
            dev.Scalar(
                "SELECT At FROM log_Change WHERE Entity = 'project' AND Op = 'create' AND EntityId = (SELECT Id FROM ubt_Project WHERE Key = 'DM')"),
            Millis(node["createdAt"]));
    }

    [Fact]
    public async Task Project_NoCreationRow_NullCreatedBy_ItsOldestRowTime()
    {
        var dev = shared.Hub;
        var ubt = TaskHub.Ubt(dev);
        await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "AG2", "Agent made"), Agent, Ct);
        await ubt.ConfirmProjectAsync("AG2", ChangeContext.Owner, Ct);
        var id = dev.Scalar("SELECT Id FROM ubt_Project WHERE Key = 'AG2'");
        using (var c = HubDb.Open(new HubDbOptions { Path = dev.DataPath }, false))
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM log_Change WHERE Entity = 'project' AND Op = 'create' AND EntityId = $id";
            cmd.Parameters.AddWithValue("$id", id);
            Assert.Equal(1, cmd.ExecuteNonQuery());
        }

        using var site = await SiteSession.SignInAsync(dev);

        var nodes = await NodesAsync(site);
        Assert.Null(nodes["AG2"]["createdBy"]);
        Assert.Equal(dev.Scalar("SELECT min(At) FROM log_Change WHERE ProjectId = $id", ("$id", id)),
            Millis(nodes["AG2"]["createdAt"]));
        Assert.Equal("owner", nodes["DM"]["createdBy"]?["agent"]?.GetValue<string>());
    }

    [Fact]
    public async Task Project_OldestRowIsATask_CreatedAtTheTaskRow_NullCreatedBy()
    {
        var dev = shared.Hub;
        await TaskHub.Ubt(dev)
            .AddProjectAsync(new NewProject("Personal", DataClass.Personal, "AG3", "Agent made"), Agent, Ct);
        await TaskHub.ManyAsync(dev, 1, "AG3");
        var id = dev.Scalar("SELECT Id FROM ubt_Project WHERE Key = 'AG3'");
        using (var c = HubDb.Open(new HubDbOptions { Path = dev.DataPath }, false))
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM log_Change WHERE Entity = 'project' AND EntityId = $id";
            cmd.Parameters.AddWithValue("$id", id);
            Assert.True(cmd.ExecuteNonQuery() > 0);
        }

        var task = dev.Scalar("SELECT Seq FROM log_Change WHERE ProjectId = $id ORDER BY Seq LIMIT 1", ("$id", id));
        Assert.Equal("task", dev.Text("SELECT Entity FROM log_Change WHERE Seq = $seq", ("$seq", task)));
        Assert.NotEqual(id, dev.Scalar("SELECT EntityId FROM log_Change WHERE Seq = $seq", ("$seq", task)));
        using var site = await SiteSession.SignInAsync(dev);

        var nodes = await NodesAsync(site);
        Assert.Null(nodes["AG3"]["createdBy"]);
        Assert.Equal(dev.Scalar("SELECT At FROM log_Change WHERE Seq = $seq", ("$seq", task)),
            Millis(nodes["AG3"]["createdAt"]));
    }

    [Fact]
    public async Task Project_NoLogRowAtAll_NullCreatedAtAndCreatedBy()
    {
        var dev = shared.Hub;
        await TaskHub.Ubt(dev)
            .AddProjectAsync(new NewProject("Personal", DataClass.Personal, "AG4", "Agent made"), Agent, Ct);
        var id = dev.Scalar("SELECT Id FROM ubt_Project WHERE Key = 'AG4'");
        using (var c = HubDb.Open(new HubDbOptions { Path = dev.DataPath }, false))
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM log_Change WHERE ProjectId = $id OR (Entity = 'project' AND EntityId = $id)";
            cmd.Parameters.AddWithValue("$id", id);
            Assert.True(cmd.ExecuteNonQuery() > 0);
        }

        using var site = await SiteSession.SignInAsync(dev);

        var nodes = await NodesAsync(site);
        Assert.Null(nodes["AG4"]["createdAt"]);
        Assert.Null(nodes["AG4"]["createdBy"]);
        Assert.NotNull(nodes["DM"]["createdAt"]);
    }

    [Fact]
    public async Task Projects_Twenty_OneLogRead()
    {
        CountingProxy<IUbtService>? calls = null;
        await using var dev = await TaskHub.StartAsync(b => calls = CountingProxy.Replace<IUbtService>(b.Services));
        var ubt = TaskHub.Ubt(dev);
        for (var i = 1; i < 20; i++)
            await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, $"P{i:00}", $"Project {i}"),
                i % 2 == 0 ? Agent : ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(dev);
        calls!.Reset();

        var nodes = await NodesAsync(site);
        Assert.Equal(20, nodes.Count);
        Assert.All(nodes.Values, n => Assert.NotNull(n["createdBy"]?["agent"]));
        Assert.Equal("codex", nodes["P02"]["createdBy"]?["agent"]?.GetValue<string>());
        Assert.Equal(1, calls["ProjectCreationsAsync"]);
    }

    private static async Task<Dictionary<string, JsonNode>> NodesAsync(SiteSession site)
    {
        var body = await site.QueryAsync(Projects);
        Assert.Null(body?["errors"]);
        return body!["data"]!["projects"]!["edges"]!.AsArray().Select(e => e!["node"]!)
            .ToDictionary(n => n["key"]!.GetValue<string>());
    }

    private static long Millis(JsonNode? at)
    {
        return DateTimeOffset.Parse(at!.GetValue<string>(), CultureInfo.InvariantCulture)
            .ToUnixTimeMilliseconds();
    }
}
