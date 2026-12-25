using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlDirectoryKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Each test runs a hub of its own.</summary>
public sealed class GraphqlDirectorySwitchCheckTests
{
    [Fact]
    public async Task Switch_JunctionRealPathId_NotFound_NoGrantSpent()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("junctions are a Windows thing");
        var junction = new ExtraRoot("jtarget", MemoryHub.PersonalOrg,
            Configured: folder => Path.Combine(Path.GetDirectoryName(folder)!, "jlink"));
        await using var h = await StartAsync(before: hub => TestLinks.Junction(hub.ConfiguredPath(junction), hub.Root("jtarget")),
            extra: junction);
        await RescanAsync(h);
        var row = (await RowsAsync(h)).Single(r => string.Equals(Key(r!), MemoryActions.DirectoryKey(h.ConfiguredPath(junction)), StringComparison.Ordinal))!;
        var grant = await SwitchGrantAsync(h, row);
        var real = IdOver(Id(row), MemoryActions.DirectoryKey(h.Root("jtarget")));

        var refused = await h.QueryAsync(Switch, new { id = real, g = grant });

        Assert.Equal("NOT_FOUND", Code(refused));
        var body = await SwitchAsync(h, row, grant);
        NoErrors(body);
        Assert.Equal("SWITCHED", body!["data"]!["switchDirectory"]!["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task StepUpTarget_IsWhatTheMutationConsumes()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");
        // a target is offered only where its action can act
        Assert.Null(row["switchBackStepUp"]);
        var target = row["switchStepUp"]!;
        NoErrors(await SwitchAsync(h, row,
            await h.StepUpAsync(target["action"]!.GetValue<string>(), target["subject"]!.GetValue<string>())));
        var switched = await RowAsync(h, "personal");
        Assert.Null(switched["switchStepUp"]);
        var back = switched["switchBackStepUp"]!;
        var backGrant = await h.StepUpAsync(back["action"]!.GetValue<string>(), back["subject"]!.GetValue<string>());
        Assert.Equal(OwnerRule.StepUpRequired, Code(await SwitchAsync(h, switched, backGrant)));
        NoErrors(await h.QueryAsync(SwitchBack, new { id = Id(switched), g = backGrant }));

        var (org, pid) = await ProjectAsync(h, "DM");
        var a = await h.Services.GetRequiredService<IMemoryService>()
            .AddFactAsync(new NewFact(org, pid, FactType.Project, "The kettle is red."), ChangeContext.Owner, Ct);
        var b = await h.Services.GetRequiredService<IMemoryService>()
            .AddFactAsync(new NewFact(org, pid, FactType.Project, "The kettle is crimson."), ChangeContext.Owner, Ct);
        var grant = await h.StepUpAsync(OwnerActions.MergeFacts,
            MemoryActions.MergeSubject(new FactRef(a.Id), new FactRef(b.Id)));
        var merged = await h.QueryAsync(
            "mutation($a: ID!, $b: ID!, $g: String!) { mergeFacts(a: $a, b: $b, grant: $g) { displayId } }",
            new { a = await FactIdAsync(h, b.DisplayId), b = await FactIdAsync(h, a.DisplayId), g = grant });
        NoErrors(merged);
        Assert.Equal(a.DisplayId, merged!["data"]!["mergeFacts"]!["displayId"]!.GetValue<string>());
    }

    [Fact]
    public async Task CheckSwitch_Back_NoProbe_PrimaryReady()
    {
        await using var h = await StartAsync();
        await RescanAsync(h);
        var row = await RowAsync(h, "personal");
        NoErrors(await SwitchAsync(h, row, await SwitchGrantAsync(h, row)));
        JsonNode? back = null;

        var created = await CreatedDuringAsync(h.Root("personal"),
            async () => back = await h.QueryAsync(Check, new { id = Id(row), b = true }));

        NoErrors(back);
        Assert.True(back!["data"]!["checkSwitch"]!["ready"]!.GetValue<bool>());
        Assert.Equal(0, created);
        var forward = (await h.QueryAsync(Check, new { id = Id(row), b = false }))!["data"]!["checkSwitch"]!;
        Assert.False(forward["ready"]!.GetValue<bool>());
        Assert.Contains(forward["reasons"]!.AsArray(),
            r => r!.GetValue<string>().Contains("already flipped", StringComparison.Ordinal));
        // positive control: the switch check of a shadow directory does probe it
        var other = await RowAsync(h, "personal2");
        Assert.True(await CreatedDuringAsync(h.Root("personal2"),
            () => h.QueryAsync(Check, new { id = Id(other), b = false })) > 0);
    }

    [Fact]
    public async Task CheckSwitch_IsAMutation_NotAQuery()
    {
        await using var h = await StartAsync();

        var body = await h.QueryAsync(
            "query { __schema { queryType { fields { name } } mutationType { fields { name } } } }");

        NoErrors(body);
        var queries = body!["data"]!["__schema"]!["queryType"]!["fields"]!.AsArray()
            .Select(f => f!["name"]!.GetValue<string>()).ToList();
        var mutations = body["data"]!["__schema"]!["mutationType"]!["fields"]!.AsArray()
            .Select(f => f!["name"]!.GetValue<string>()).ToList();
        Assert.Contains("checkSwitch", mutations, StringComparer.Ordinal);
        Assert.DoesNotContain(queries,
            q => q.Contains("check", StringComparison.OrdinalIgnoreCase) ||
                 q.Contains("readiness", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("directoryComparison", queries, StringComparer.Ordinal);
    }

    [Fact]
    [SuppressMessage("Reliability", "CA2025",
        Justification = "the request task is awaited (cancelled) before the request is disposed")]
    public async Task Switch_RequestAborted_SwitchCompletes()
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
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var request = h.Hub.Post("/graphql",
            JsonSerializer.Serialize(new { query = Switch, variables = new { id = Id(row), g = grant } }));
        var sent = h.Site.Http.SendAsync(request, abort.Token);

        await reached.Task.WaitAsync(TestTimeouts.Hang, Ct);
        await abort.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sent.WaitAsync(TestTimeouts.Hang, Ct));
        release.SetResult();

        var state = await EventuallyAsync(async () => State(await RowAsync(h, "personal")), s => string.Equals(s, "SWITCHED", StringComparison.Ordinal));
        Assert.Equal("SWITCHED", state);
        SetAfterGate(h, null);
    }
}
