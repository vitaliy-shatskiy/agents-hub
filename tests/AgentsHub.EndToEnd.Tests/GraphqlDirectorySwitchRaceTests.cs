using AgentsHub.Core;
using AgentsHub.Core.Graphql;
using AgentsHub.Memory;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlDirectoryKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Each test runs a hub of its own.</summary>
public sealed class GraphqlDirectorySwitchRaceTests
{
    [Fact]
    public async Task Switch_WhileAnotherRuns_Refused_OneAtATime()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SetAfterGate(h, async _ =>
        {
            reached.TrySetResult();
            // the hold outlives the request's abort on purpose: the switch goes on without its caller
            await release.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
        });
        // the pipe's flip of personal2 (the call it makes), held after its gate
        var flip = h.Services.GetRequiredService<IMemoryDirectories>()
            .FlipAsync(h.Root("personal2"), ChangeContext.Owner, Ct);
        await reached.Task.WaitAsync(TestTimeouts.Hang, Ct);
        try
        {
            var list = (await h.QueryAsync(Dirs))!["data"]!["memoryDirectories"]!;
            Assert.Equal(MemoryActions.DirectoryKey(h.Root("personal2")),
                list["inProgress"]!["key"]!.GetValue<string>());
            Assert.Equal("SWITCHING", State(await RowAsync(h, "personal2")));
            var row = await RowAsync(h, "personal");
            var check = (await h.QueryAsync(Check, new { id = Id(row), b = false }))!["data"]!["checkSwitch"]!;
            Assert.False(check["ready"]!.GetValue<bool>());
            Assert.Contains(check["reasons"]!.AsArray(),
                r => r!.GetValue<string>().Contains("in progress", StringComparison.Ordinal));

            var refused = await SwitchAsync(h, row, await SwitchGrantAsync(h, row));

            Assert.Equal("REFUSED", Code(refused));
            Assert.Contains("one directory at a time", Message(refused), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            release.TrySetResult();
            await flip;
            SetAfterGate(h, null);
        }

        Assert.Equal("SHADOW", State(await RowAsync(h, "personal")));
    }

    [Fact]
    public async Task Switch_NotImportedRoot_RefusedImportFirst_GrantUnspent()
    {
        await using var h = await StartAsync(extra: new ExtraRoot("notimp", MemoryHub.PersonalOrg, Import: false));
        var row = await RowAsync(h, "notimp");
        Assert.Null(row["switchStepUp"]);
        Assert.Null(row["switchBackStepUp"]);
        var grant = await SwitchGrantAsync(h, row);
        var back = await h.StepUpAsync(OwnerActions.SwitchBackDirectory, Key(row));

        var refused = await SwitchAsync(h, row, grant);
        var refusedBack = await h.QueryAsync(SwitchBack, new { id = Id(row), g = back });

        Assert.Equal("REFUSED", Code(refused));
        Assert.Contains("import it first", Message(refused), StringComparison.Ordinal);
        Assert.Equal("REFUSED", Code(refusedBack));
        Assert.Contains("import it first", Message(refusedBack), StringComparison.Ordinal);
        // the grant was never spent: once the root is imported, the same grant switches it
        await RescanAsync(h);
        var body = await SwitchAsync(h, row, grant);
        NoErrors(body);
        Assert.Equal("SWITCHED", body!["data"]!["switchDirectory"]!["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task Switch_RefusedSecondCall_KeepsTheRunningStep()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SetAfterGate(h, async _ =>
        {
            reached.TrySetResult();
            // the hold outlives the request's abort on purpose: the switch goes on without its caller
            await release.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
        });
        var running = SwitchAsync(h, row, await SwitchGrantAsync(h, row));
        await reached.Task.WaitAsync(TestTimeouts.Hang, Ct);
        try
        {
            var second = await SwitchAsync(h, row, await SwitchGrantAsync(h, row));
            Assert.Equal("REFUSED", Code(second));

            using var socket = await SubscribeAsync(h, Id(row));
            var first = (await NextAsync(socket))["payload"]!["data"]!["directorySwitch"]!;
            Assert.Equal(2, first["step"]!.GetValue<int>());
        }
        finally
        {
            release.TrySetResult();
            SetAfterGate(h, null);
        }

        NoErrors(await running);
    }

    [Fact]
    public async Task Switch_FaultAfterStep2_FinalErrorStep_StepCleared()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");
        var grant = await SwitchGrantAsync(h, row);
        SetAfterGate(h, _ => throw new InvalidOperationException("a fault after the hold"));
        var progress = h.Services.GetRequiredService<SwitchProgress>();
        var reads = progress.Reads;
        using var socket = await SubscribeAsync(h, Id(row));
        // the subscription reads the current step once its topic is open: a step published after that reaches it
        await Poll.UntilAsync(() => progress.Reads > reads, "the switch subscription's open topic", TestTimeouts.Hang, Ct);

        var body = await SwitchAsync(h, row, grant);
        var steps = await StepsAsync(socket);
        SetAfterGate(h, null);

        Assert.NotNull(body?["errors"]);
        Assert.Equal([1, 2, 2], steps.Select(st => st["step"]!.GetValue<int>()));
        Assert.False(steps[^1]["done"]!.GetValue<bool>());
        Assert.False(string.IsNullOrEmpty(steps[^1]["error"]?.GetValue<string>()));
        Assert.DoesNotContain("a fault after the hold", steps[^1].ToJsonString(), StringComparison.Ordinal);
        Assert.Null(h.Services.GetRequiredService<SwitchProgress>().Current(Key(row)));
        Assert.Equal("SHADOW", State(await RowAsync(h, "personal")));
    }
}
