using AgentsHub.Install.Grants;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes.Grants;
using static AgentsHub.Install.Tests.Fakes.Grants.GrantWorld;

namespace AgentsHub.Install.Tests;

/// <summary>The grant plan's lines name options in the running verb's words; the golden files keep the PowerShell spelling.</summary>
public sealed class GrantLinesTests
{
    private static readonly CommandNames Cli = new("aghub install", "aghub install uninstall", "aghub install restart", "aghub install flip-revoke",
        "aghub install restore-access", OptionStyle.Cli);

    [Fact]
    public void Plan_CliWords_LinesNameTheVerbsOptions()
    {
        var w = new GrantWorld();

        var plan = GrantPlanner.Plan(Options() with { Names = Cli }, w.Guard);

        var text = string.Join('\n', plan.Lines.Concat(plan.RootLines).Select(l => l.Text));
        Assert.Contains("git: none (--git-path)", text, StringComparison.Ordinal);
        Assert.Contains("git: no git path configured (--git-path)", text, StringComparison.Ordinal);
        Assert.Contains("pass --agent-usage-snapshot <the owner's snapshot>", text, StringComparison.Ordinal);
        Assert.Contains("agent usage: no snapshot configured (--agent-usage-snapshot): no grant; the site does not show the Agents page", text, StringComparison.Ordinal);
        Assert.Contains("eco flag: not configured (--eco-flag-path)", text, StringComparison.Ordinal);
        Assert.Contains("is aghub install flip-grant's, a run of its own", text, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(^|[ (])-[A-Z][a-zA-Z]+", text);
    }

    [Fact]
    public void Plan_UsageReportDirectoryMissing_BlockedNamingTheTaskToRun()
    {
        var w = new GrantWorld();

        var blocked = GrantPlanner.Plan(Options(snapshot: Snapshot) with { Names = Cli, AgentUsageTask = "MyExport" }, w.Guard).Blocked;

        Assert.EndsWith(" - run the scheduled task of --agent-usage-task once first (Start-ScheduledTask MyExport)",
            Assert.Single(blocked), StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_CliWordsAndARefusedOption_TheRefusalNamesTheVerbsOptions()
    {
        var w = new GrantWorld();

        var refused = GrantPlanner.Plan(Options(snapshot: @"C:\u.json") with { Names = Cli, AgentUsageTask = "T" }, w.Guard).Blocked;

        Assert.Equal(@"--agent-usage-snapshot C:\u.json: its directory is a drive root", Assert.Single(refused));
        Assert.Equal("--agent-usage-task needs --agent-usage-snapshot: the hub waits for the snapshot the task writes",
            AgentUsageGrant.Refusal(w.Guard, null, "T", [], Cli));
    }
}
