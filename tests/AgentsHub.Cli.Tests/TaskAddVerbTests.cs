namespace AgentsHub.Cli.Tests;

public sealed class TaskAddVerbTests
{
    [Fact]
    public async Task Add_ForceAndFrom_Carried_LinkAndNotRunPrinted()
    {
        var hub = new FakeHub();
        hub.Replies["Add"] = _ => new AddReply
        {
            Task = new TaskInfo { DisplayId = "DM-9" }, DiscoveredFrom = "DM-3", NearCheckNotRun = "the worker is down"
        };

        var forced = await hub.RunAsync("add", "--title", "t", "--force", "--from", "DM-3");
        await hub.RunAsync("add", "--title", "t");
        hub.Replies["Add"] = _ => new AddReply
        {
            Task = new TaskInfo { DisplayId = "DM-10" },
            NearCheckUnchecked = "1 live task(s) of DM added or changed since the last embed run were not compared"
        };
        var partial = await hub.RunAsync("add", "--title", "u");

        Assert.Equal(
            (0, "created: DM-9\ndiscovered from: DM-3\nthe near-duplicate check did not run: the worker is down\n", ""),
            forced);
        var (first, second) = ((AddRequest)hub.Calls[0].Request, (AddRequest)hub.Calls[1].Request);
        Assert.Equal((true, true, "DM-3"), (first.Force, first.HasDiscoveredFrom, first.DiscoveredFrom));
        Assert.Equal((false, false), (second.Force, second.HasDiscoveredFrom));
        Assert.Equal(
            (0,
                "created: DM-10\nthe near-duplicate check: 1 live task(s) of DM added or changed since the last embed run were not compared\n",
                ""), partial);
    }
}