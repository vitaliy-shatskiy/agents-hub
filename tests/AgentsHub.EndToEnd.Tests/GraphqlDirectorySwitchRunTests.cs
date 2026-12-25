using AgentsHub.Core;
using AgentsHub.Core.Graphql;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlDirectoryKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Each test runs a hub of its own.</summary>
public sealed class GraphqlDirectorySwitchRunTests
{
    [Fact]
    public async Task SwitchProgress_SubscribeLate_GetsCurrentStep()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");
        var grant = await SwitchGrantAsync(h, row);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SetAfterGate(h, async _ =>
        {
            reached.TrySetResult();
            // the hold outlives the request's abort on purpose: the switch goes on without its caller
            await release.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
        });
        var switching = SwitchAsync(h, row, grant);
        await reached.Task.WaitAsync(TestTimeouts.Hang, Ct);

        using var socket = await SubscribeAsync(h, Id(row));
        var first = (await NextAsync(socket))["payload"]!["data"]!["directorySwitch"]!;
        release.SetResult();
        var rest = await StepsAsync(socket);

        Assert.Equal((2, 4, "keep the originals in the hub"),
            (first["step"]!.GetValue<int>(), first["of"]!.GetValue<int>(), first["name"]!.GetValue<string>()));
        Assert.Equal([3, 4, 4], rest.Select(s => s["step"]!.GetValue<int>()));
        Assert.True(rest[^1]["done"]!.GetValue<bool>());
        NoErrors(await switching);
        SetAfterGate(h, null);
    }

    [Fact]
    public async Task Switch_Refused_GrantSpent_NothingChanged()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");
        var card = Path.Combine(h.Root("personal"), "kettle.md");
        await File.WriteAllTextAsync(card, Kettle.Replace("kitchen", "pantry", StringComparison.Ordinal), Ct);
        var grant = await SwitchGrantAsync(h, row);
        var rows = h.Hub.Scalar("SELECT count(*) FROM log_Change");

        var refused = await SwitchAsync(h, row, grant);

        Assert.Equal("REFUSED", Code(refused));
        Assert.Contains("kettle.md", Message(refused), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(rows, h.Hub.Scalar("SELECT count(*) FROM log_Change"));
        Assert.Equal("SHADOW", State(await RowAsync(h, "personal")));
        Assert.Equal(OwnerRule.StepUpRequired, Code(await SwitchAsync(h, row, grant)));
    }

    [Fact]
    public async Task Switch_MissingWriteGrant_NamesIt()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");
        var card = Path.Combine(h.Root("personal"), "kettle.md");
        File.SetAttributes(card, FileAttributes.ReadOnly);
        try
        {
            var check = (await h.QueryAsync(Check, new { id = Id(row), b = false }))!["data"]!["checkSwitch"]!;
            var refused = await SwitchAsync(h, row, await SwitchGrantAsync(h, row));

            Assert.False(check["ready"]!.GetValue<bool>());
            Assert.Contains(check["reasons"]!.AsArray(), r =>
                r!.GetValue<string>().Contains("kettle.md", StringComparison.OrdinalIgnoreCase)
                && r.GetValue<string>().Contains("spec 4.8", StringComparison.Ordinal));
            Assert.Equal("REFUSED", Code(refused));
            Assert.Contains("kettle.md", Message(refused), StringComparison.OrdinalIgnoreCase);
            Assert.Contains("spec 4.8", Message(refused), StringComparison.Ordinal);
        }
        finally
        {
            File.SetAttributes(card, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task Switch_Grant_Flips_StepsPublished()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");
        var grant = await SwitchGrantAsync(h, row);
        var progress = h.Services.GetRequiredService<SwitchProgress>();
        var reads = progress.Reads;
        using var socket = await SubscribeAsync(h, Id(row));
        // the subscribe message has no answer; the subscription reads the current step once its topic is open, so a step
        // published after that reaches it
        await Poll.UntilAsync(() => progress.Reads > reads, "the switch subscription's open topic", TestTimeouts.Hang, Ct);

        var body = await SwitchAsync(h, row, grant);
        var steps = await StepsAsync(socket);

        NoErrors(body);
        Assert.Equal("SWITCHED", body!["data"]!["switchDirectory"]!["state"]!.GetValue<string>());
        Assert.Equal([1, 2, 3, 4, 4], steps.Select(s => s["step"]!.GetValue<int>()));
        Assert.Equal(
            [
                "compare byte for byte", "keep the originals in the hub", "mark the directory hub-owned",
                "write the generated files"
            ],
            steps.Take(4).Select(s => s["name"]!.GetValue<string>()), StringComparer.Ordinal);
        Assert.True(steps[^1]["done"]!.GetValue<bool>());
        Assert.All(steps.Take(4), s => Assert.False(s["done"]!.GetValue<bool>()));
        var info = AghubRunner.Info(h.Hub.PipeName, h.Root("local-app-data"));
        foreach (var a in new[] { "memory", "flipped", "--dir", h.Root("personal") })
            info.ArgumentList.Add(a);
        var (exit, _, error) = await AghubRunner.RunHereAsync(info);
        Assert.True(exit == 3, $"aghub memory flipped exited {exit}: {error}");
    }

    [Fact]
    public async Task SwitchBack_Grant_Unflips()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");
        NoErrors(await SwitchAsync(h, row, await SwitchGrantAsync(h, row)));
        Assert.Equal(OwnerRule.StepUpRequired, Code(await h.QueryAsync(SwitchBack, new { id = Id(row), g = "x" })));

        var body = await h.QueryAsync(SwitchBack,
            new { id = Id(row), g = await h.StepUpAsync(OwnerActions.SwitchBackDirectory, Key(row)) });

        NoErrors(body);
        Assert.Equal("SHADOW", body!["data"]!["switchBackDirectory"]!["state"]!.GetValue<string>());
        Assert.Equal("SHADOW", State(await RowAsync(h, "personal")));
    }
}
