using AgentsHub.Graph;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     <c>aghub atlas push</c> from the real executable; a process without administrator rights is refused.
///     Skipped where there is no Windows named pipe.
/// </summary>
public sealed class AtlasPushTests : AtlasPushTestBase
{
    [Fact]
    public async Task Push_FromTheCli_TheAtlasAnswers_ARemovedHookRunsNothing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        Assert.SkipUnless(Elevated(),
            "the owner is an elevated session of the hub's user (D65): run the tests elevated");
        await using var hub = await TestHub.StartAsync(args: TestHub.AllFeatures);
        await hub.SeedAsync();
        Fixture();
        var push = $"atlas push --config \"{Config}\" --home \"{Home}\" --write";

        var first = await AghubAsync(hub, push);
        var runs = await AghubAsync(hub, "atlas runs hook:Stop:stopper");

        Assert.True(first.Exit == 0, first.Out + first.Error);
        Assert.Contains("atlas push: written\n", first.Out, StringComparison.Ordinal);
        Assert.True(runs.Exit == 0, first.Out + runs.Out + runs.Error);
        Assert.Contains("/tools/shared/stopper.js", runs.Out, StringComparison.Ordinal);
        Assert.Contains("/tools/shared/lib/util.js", runs.Out, StringComparison.Ordinal);

        Settings(false);
        // the fixture's only attribute row goes with the hook: more than half of a class, so the plain push is refused and writes nothing
        var refused = await AghubAsync(hub, push);
        var kept = await AghubAsync(hub, "atlas runs hook:Stop:stopper");
        var again = await AghubAsync(hub, push + " --allow-large-drop");
        var after = await AghubAsync(hub, "atlas runs hook:Stop:stopper");

        Assert.True(refused.Exit != 0, refused.Out + refused.Error);
        Assert.Contains("more than half", refused.Out + refused.Error, StringComparison.Ordinal);
        Assert.Contains("nothing was written", refused.Out + refused.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("atlas push: written\n", refused.Out, StringComparison.Ordinal);
        Assert.True(kept.Exit == 0, refused.Out + kept.Out + kept.Error);
        Assert.Contains("/tools/shared/stopper.js", kept.Out, StringComparison.Ordinal);
        Assert.Contains("/tools/shared/lib/util.js", kept.Out, StringComparison.Ordinal);
        Assert.True(again.Exit == 0, again.Out + again.Error);
        Assert.Matches(@"written: \d+ slots, \+0/-[1-9]\d* edges", again.Out);
        Assert.True(after.Exit == 0, again.Out + after.Out + after.Error);
        Assert.Contains("runs[0]", after.Out,
            StringComparison.Ordinal); // the node stays (the graph deletes no node); it runs nothing
    }

    [Fact]
    public async Task Push_SessionTexts_FindAnswersAQuestionWithTheSummaryAndItsPath()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NeedsThePipe);
        Assert.SkipUnless(Elevated(),
            "the owner is an elevated session of the hub's user (D65): run the tests elevated");
        await using var hub = await TestHub.StartAsync(args: TestHub.AllFeatures);
        await hub.SeedAsync();
        Write("repo/docs/reports/2026-10-15-autonomous-run-e2e.md",
            "# Run e2e\n## Decisions taken\n- D1. Vaillant over Baxi: the quieter pump won.\n");
        Write("repo/docs/reports/2026-10-15-notes.md", "# Notes\n- Vaillant over Baxi again, but no session text\n");
        Write("landscape/landscape.config.local.json", """
                                                       {
                                                         "sources": { "hooks": { "settings": false }, "rules": { "registry": false }, "mcp": { "claudeJson": false } },
                                                         "project": { "root": "../repo", "roles": false, "sessions": [ "../repo/docs/reports/*-autonomous-run-*.md" ] }
                                                       }
                                                       """);

        var push = await AghubAsync(hub, $"atlas push --config \"{Config}\" --home \"{Home}\" --write");
        var find = await AghubAsync(hub, "find \"why Vaillant over Baxi\" --all-projects");
        var tasks = await AghubAsync(hub, "find \"why Vaillant over Baxi\" --all-projects --tasks-only");

        Assert.True(push.Exit == 0, push.Out + push.Error);
        Assert.True(find.Exit == 0, find.Out + find.Error);
        var path = PathKeys.Canonical(Path.Combine(Tmp, "repo", "docs", "reports", "2026-10-15-autonomous-run-e2e.md"));
        Assert.Contains($"session,\"{path}#1\"", find.Out, StringComparison.Ordinal);
        Assert.Contains("Run e2e - Decisions taken", find.Out, StringComparison.Ordinal);
        Assert.Contains("the quieter pump won", find.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("notes.md", find.Out,
            StringComparison.Ordinal); // only the configured texts are summaries
        Assert.DoesNotContain("session", tasks.Out, StringComparison.Ordinal);
    }
}
