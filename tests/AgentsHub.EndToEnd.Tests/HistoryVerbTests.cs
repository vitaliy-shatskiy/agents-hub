using System.Text.Json.Nodes;

namespace AgentsHub.EndToEnd.Tests;

/// <summary><c>aghub history</c>: a task's changes with their provenance.</summary>
public sealed class HistoryVerbTests : IDisposable
{
    private const string SiteSession = "site:0123456789abcdef";

    private readonly string _localAppData =
        Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_localAppData))
            Directory.Delete(_localAppData, true);
    }

    [Fact]
    public async Task History_ShowsSiteProvenance()
    {
        await using var hub = await TestHub.WithTasksAsync(1);
        var task = (await hub.Client.ShowAsync(new ShowRequest { Envelope = TestHub.Owner, Refs = { "DM-1" } },
            cancellationToken: Ct)).Items[0].Task;
        // gRPC refuses a site session, so the owner's write gets the site's provenance stamped in the log afterwards
        await hub.Client.UpdateAsync(new UpdateRequest
        {
            Envelope = new Envelope { Agent = "owner", Session = "owner-cli", Cwd = TestHub.RepoPath }, Ref = "DM-1",
            ExpectedRevision = task.Revision, Priority = "P1"
        }, cancellationToken: Ct);
        hub.Sql("UPDATE log_Change SET Session = 'site:0123456789abcdef' WHERE Session = 'owner-cli'");

        var (exit, json, error) = await AghubAsync(hub.PipeName, "history", "DM-1", "--json");
        Assert.True(exit == 0, error);
        var newest = JsonNode.Parse(json)!["entries"]![0]!;
        Assert.Equal("owner", newest["agent"]?.GetValue<string>());
        Assert.Equal(SiteSession, newest["session"]?.GetValue<string>());
        var change = newest["changes"]!.AsArray().Single(c => c!["field"]!.GetValue<string>() == "priority")!;
        Assert.Equal("P2", change["from"]?.GetValue<string>());
        Assert.Equal("P1", change["to"]?.GetValue<string>());

        var (_, toon, _) = await AghubAsync(hub.PipeName, "history", "1");
        Assert.StartsWith("history[", toon, StringComparison.Ordinal);
        Assert.Contains("{at,by,session,field,from,to,text}:", toon, StringComparison.Ordinal);
        Assert.Contains($",owner,\"{SiteSession}\",priority,P2,P1,", toon,
            StringComparison.Ordinal); // a colon quotes the cell
    }

    [Fact]
    public async Task History_Paged_MoreLine()
    {
        await using var hub = await TestHub.WithTasksAsync(1);
        for (var i = 1; i <= 4; i++)
            await hub.Client.NoteAsync(new NoteRequest { Envelope = TestHub.Owner, Ref = "DM-1", Text = $"note {i}" },
                cancellationToken: Ct);

        var (exit, first, error) = await AghubAsync(hub.PipeName, "history", "DM-1", "--limit", "2");
        Assert.True(exit == 0, error);
        Assert.Contains(",note 4\n", first, StringComparison.Ordinal);
        Assert.Contains(",note 3\n", first, StringComparison.Ordinal);
        var more = first.Split('\n').Single(l => l.StartsWith("more: ", StringComparison.Ordinal));
        Assert.StartsWith("more: 3 not shown - aghub history DM-1 --limit 2", more, StringComparison.Ordinal);
        var before = more[(more.IndexOf("--before ", StringComparison.Ordinal) + "--before ".Length)..];

        var (_, second, _) = await AghubAsync(hub.PipeName, "history", "DM-1", "--limit", "2", "--before", before);
        Assert.Contains(",note 2\n", second, StringComparison.Ordinal);
        Assert.Contains(",note 1\n", second, StringComparison.Ordinal);
        Assert.DoesNotContain("note 3", second, StringComparison.Ordinal);
        Assert.Contains("more: older changes not shown", second, StringComparison.Ordinal);

        var last = (await AghubAsync(hub.PipeName, "history", "DM-1", "--limit", "2", "--before", NextBefore(second)))
            .Out;
        Assert.DoesNotContain("more:", last, StringComparison.Ordinal); // the creation, the end
        Assert.StartsWith("history[1]{", last, StringComparison.Ordinal);
    }

    private static string NextBefore(string output)
    {
        var more = output.Split('\n').Single(l => l.StartsWith("more: ", StringComparison.Ordinal));
        return more[(more.IndexOf("--before ", StringComparison.Ordinal) + "--before ".Length)..];
    }

    private Task<(int Exit, string Out, string Error)> AghubAsync(string pipeName, params string[] args)
    {
        var info = AghubRunner.Info(pipeName, _localAppData);
        foreach (var a in args)
            info.ArgumentList.Add(a);
        info.ArgumentList.Add("--cwd");
        info.ArgumentList.Add(TestHub.RepoPath);
        return AghubRunner.RunHereAsync(info);
    }
}
