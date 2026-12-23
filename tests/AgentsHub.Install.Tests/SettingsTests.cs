using AgentsHub.Install.Plan;
using AgentsHub.Install.Settings;
using AgentsHub.Install.Tests.Fakes.Plan;

namespace AgentsHub.Install.Tests;

/// <summary>What every run writes, the merge, the config file, the managed keys and the registered defaults.</summary>
public sealed class SettingsTests
{
    private static readonly HubLineValues Values = new(@"C:\ProgramData\AgentsHub", @"C:\Users\owner\AppData\Local\AgentsHub\queue",
        @"C:\Users\owner\AppData\Local\AgentsHub\hook-journal", @"D:\AgentsHubBackup", "S-1-5-21-1-2-3-1001",
        @"C:\ProgramData\PowerMode\power-mode.json", @"C:\Users\owner\.claude\agent-usage\agent-usage.json",
        "AgentsHubUsageExport", @"C:\Program Files\Git\cmd\git.exe");

    [Fact]
    public void Settings_LinesMergeConfigAndDefaults()
    {
        // the lines of every run, in order, the owner the installing user
        string[] hub =
        [
            @"Hub__DataPath=C:\ProgramData\AgentsHub\data\hub.db",
            @"Hub__QueueDir=C:\Users\owner\AppData\Local\AgentsHub\queue",
            @"HookPerf__Journal=C:\Users\owner\AppData\Local\AgentsHub\hook-journal\hook-runs.jsonl",
            @"Hub__BackupDir=D:\AgentsHubBackup",
            "Hub__PipeName=agents-hub",
            "Hub__OwnerSid=S-1-5-21-1-2-3-1001",
            "Hub__SitePort=18960",
            "Site__PersistedOnly=true",
            @"Site__EcoFlagPath=C:\ProgramData\PowerMode\power-mode.json",
            @"Embedding__PowerFlagPath=C:\ProgramData\PowerMode\power-mode.json",
            @"AgentUsage__Snapshot=C:\Users\owner\.claude\agent-usage\agent-usage.json",
            "AgentUsage__Task=AgentsHubUsageExport",
            @"Graph__GitPath=C:\Program Files\Git\cmd\git.exe",
        ];
        Assert.Equal(hub, HubLines.Build(Values));
        // D1: an optional section not configured writes no line at all
        Assert.Equal(hub[..8], HubLines.Build(Values with { EcoFlagPath = "", AgentUsageSnapshot = "", GitPath = "" }));

        // a switch is on when it was on, or is enabled and not disabled; an upgrade alone turns none on;
        // the old lines stay minus every managed key in either spelling
        string[] existing =
        [
            "Hub__DataPath=C:\\old\\data\\hub.db", "Graph__Enabled=true", "Memory__Enabled=false", "Site:EcoFlagPath=C:\\x",
            "AgentUsage__Task=Old", "HookPerf:Journal=C:\\j", "Memory__Roots__0__Path=C:\\m", "Embedding__Enabled=true",
        ];
        Assert.Equal(
            [.. hub[..2], "Graph__Enabled=true", "Memory__Enabled=false", "Search__Enabled=false", "Scheduling__Enabled=false",
                "Memory__Roots__0__Path=C:\\m", "Embedding__Enabled=true"],
            SettingsMerge.Merge(existing, hub[..2], null, [], []));
        Assert.Equal(
            [.. hub[..2], "Graph__Enabled=false", "Memory__Enabled=true", "Search__Enabled=true", "Scheduling__Enabled=false",
                "Memory__Roots__0__Path=C:\\m", "Embedding__Enabled=true"],
            SettingsMerge.Merge(existing, hub[..2], null, ["Memory", "Search"], ["Graph"]));
        // a config file replaces every unmanaged line; a managed key in it never passes the merge either
        Assert.Equal([.. hub[..2], "Graph__Enabled=true", "Memory__Enabled=false", "Search__Enabled=false",
                "Scheduling__Enabled=false", "Memory__Roots__0__Path=C:\\n"],
            SettingsMerge.Merge(existing, hub[..2], ["Memory__Roots__0__Path=C:\\n", "Site:PersistedOnly=false"], [], []));
        Assert.Equal("Memory needs Graph", HubSwitches.Problem(["Memory"]));
        Assert.Equal("Search needs Memory", HubSwitches.Problem(["Graph", "Search"]));
        Assert.Equal("Scheduling needs Memory", HubSwitches.Problem(["Graph", "Scheduling"]));
        Assert.Null(HubSwitches.Problem(["Graph", "Memory", "Search", "Scheduling"]));

        // JSON as NAME__CHILD / NAME__<i> lines, bool lower case, numbers invariant
        var read = Assert.IsType<ConfigLinesRead>(ConfigFile.Convert("c.json",
            """{ "Memory": { "Roots": [ { "Path": "C:\\m", "Org": "Personal" } ], "SimilarThreshold": 0.77 }, "Embedding": { "Enabled": true, "Skip": null } }"""));
        Assert.Equal(["Memory__Roots__0__Path=C:\\m", "Memory__Roots__0__Org=Personal", "Memory__SimilarThreshold=0.77",
            "Embedding__Enabled=true"], read.Lines);
        // a ':' key, a Hub key, every managed key and a switch are refused
        string[] refused =
        [
            """{ "Site:EcoFlagPath": "x" }""", """{ "Hub": { "SitePort": 1 } }""", """{ "Graph": { "Enabled": true } }""",
            .. ManagedKeys.Table.Select(r => $$"""{ "{{r.Key.Split("__")[0]}}": { "{{r.Key.Split("__")[1]}}": "x" } }"""),
        ];
        Assert.All(refused, json => Assert.IsType<ConfigLinesRefused>(ConfigFile.Convert("c.json", json)));
        Assert.Equal(["Site__PersistedOnly", "Site__EcoFlagPath", "Embedding__PowerFlagPath", "AgentUsage__Snapshot",
            "AgentUsage__Task", "Graph__GitPath", "HookPerf__Journal"], ManagedKeys.Table.Select(r => r.Key), StringComparer.Ordinal);

        // memory roots in index order
        Assert.Equal([2, 10],
            SettingLines.MemoryRoots(["Memory__Roots__10__Path=C:\\b", "Memory__Roots__2__Org=Personal", "Memory__Roots__2__Path=C:\\a"])
                .Select(r => r.Index));

        // an upgrade keeps the registered values as defaults, each named; an option given wins
        var text = new PlanText();
        string[] registered =
        [
            @"Hub__DataPath=D:\Hub\data\hub.db", @"Hub__QueueDir=D:\q", @"HookPerf__Journal=D:\j\hook-runs.jsonl",
            @"Hub__BackupDir=D:\b", @"Site__EcoFlagPath=D:\eco\flag.json", @"AgentUsage__Snapshot=D:\u\agent-usage.json",
            "AgentUsage__Task=MyTask", @"Graph__GitPath=D:\git\git.exe",
        ];
        Assert.True(OptionResolver.TryResolve(GoldenMachine.Inputs(new InstallOptions { QueueDir = @"E:\queue" }), registered,
            text, out var o, out _));
        Assert.Equal((@"D:\Hub", @"E:\queue", @"D:\j", @"D:\b", @"D:\eco\flag.json", @"D:\u\agent-usage.json", "MyTask", @"D:\git\git.exe"),
            (o.DataDir, o.QueueDir, o.HookJournalDir, o.BackupDir, o.EcoFlagPath, o.AgentUsageSnapshot, o.AgentUsageTask, o.GitPath));
        Assert.Equal(
            [
                @"kept from the existing service: -DataDir D:\Hub", @"kept from the existing service: -HookJournalDir D:\j",
                @"kept from the existing service: -BackupDir D:\b", @"kept from the existing service: -EcoFlagPath D:\eco\flag.json",
                @"kept from the existing service: -AgentUsageSnapshot D:\u\agent-usage.json",
                "kept from the existing service: -AgentUsageTask MyTask", @"kept from the existing service: -GitPath D:\git\git.exe",
            ],
            text.Lines);
        Assert.Equal(GoldenMachine.OwnerSid, o.OwnerSid);
    }

    [Fact]
    public void Resolve_FreshInstall_NoOptionalSection_DefaultsOnly()
    {
        var text = new PlanText();

        Assert.True(OptionResolver.TryResolve(GoldenMachine.Inputs(), [], text, out var o, out _));

        Assert.Empty(text.Lines);
        Assert.Equal(("", "", "", @"C:\ProgramData\AgentsHub\backup"), (o.EcoFlagPath, o.AgentUsageSnapshot, o.GitPath, o.BackupDir));
    }

    [Theory]
    [InlineData("current", "version 'current' is the name of the link to the installed version: choose another -Version")]
    [InlineData("v1.20261221120000", "version 'v1.20261221120000' ends like a directory this installer makes and deletes: choose another -Version")]
    [InlineData("a b", "version 'a b' is not a directory name")]
    public void Resolve_RefusedVersion_FailsStep(string version, string message)
    {
        var text = new PlanText();

        Assert.False(OptionResolver.TryResolve(GoldenMachine.Inputs(new InstallOptions { Version = version }), [], text,
            out _, out var stop));

        Assert.Equal(1, stop.Exit);
        Assert.Equal($"FAILED step 'version': {message}", Assert.Single(stop.Lines));
    }

    [Theory]
    [InlineData(@"C:\ProgramData", @"backup directory C:\ProgramData is the data directory or contains it")]
    [InlineData(@"C:\ProgramData\AgentsHub\data\b", @"backup directory C:\ProgramData\AgentsHub\data\b lies in C:\ProgramData\AgentsHub\data")]
    public void Resolve_BackupInOrAboveData_Refused(string backup, string message)
    {
        var text = new PlanText();

        Assert.False(OptionResolver.TryResolve(GoldenMachine.Inputs(new InstallOptions { BackupDir = backup }), [], text,
            out _, out var stop));

        Assert.Equal($"FAILED step 'version': {message}", Assert.Single(stop.Lines));
    }
}
