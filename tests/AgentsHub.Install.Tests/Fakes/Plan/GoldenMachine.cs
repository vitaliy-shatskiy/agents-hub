using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Tests.Fakes.Plan;

/// <summary>
///     The machine the golden files froze (Golden/live/*). Their redacted placeholders stand for fixed fake values, and
///     <see cref="Redact" /> puts them back for a compare.
/// </summary>
internal sealed partial class GoldenMachine
{
    public const string Profile = @"C:\Users\owner";
    public const string Repo = @"C:\repo";
    public const string OwnerSid = FakeAccounts.MachineDomain + "-1001";
    public const string AccountSid = FakeAccounts.MachineDomain + "-1100";
    public const string DataDir = @"C:\ProgramData\AgentsHub";
    public const string LiveVersion = "1a2b3c4d";

    private static readonly (string Placeholder, string Value)[] Placeholders =
    [
        ("<profile>", Profile),
        ("<repo>", Repo),
        ("<owner-sid>", OwnerSid),
        ("<account-sid>", AccountSid),
    ];

    public GoldenMachine()
    {
        Environment = [.. Live("environment.txt").Select(Unredact)];
        SeedService();
        SeedFiles();
        Fake.Files.SetProductVersion(Path.Join(DataDir, "bin", LiveVersion, "AgentsHub.Core.dll"),
            "1.0.0+1a2b3c4d5e6f708192a3b4c5d6e7f8091a2b3c4d");
        Grants.Links.Add((1, "org", Unredact(@"<profile>\.claude\org-memory\<work-org>"),
            Unredact(@"<profile>\.claude\org-memory\<work-org>")));
        Retention.VersionDirs.AddRange([Path.Join(DataDir, "bin", "0f1e2d3c"), Path.Join(DataDir, "bin", LiveVersion)]);
    }

    public FakeMachine Fake { get; } = new();

    public FakeGrantPlanner Grants { get; } = new();

    public FakeRetentionPreview Retention { get; } = new();

    public FakePlanReads Reads { get; } = new();

    public IReadOnlyList<string> Environment { get; }

    public PlanSeams Seams => new(Grants, Retention, Reads);

    public static CommandNames PowerShellCommands { get; } = new($"pwsh -File \"{Repo}\\deploy\\install-service.ps1\"",
        "uninstall-service.ps1", "restart-service.ps1", "install-service.ps1 -FlipRevoke", "install-service.ps1 -RestoreAccess", OptionStyle.PowerShell);

    /// <summary>The inputs of the frozen dry run: no option given, a clean checkout, the toolchain on PATH.</summary>
    public static PlanInputs Inputs(InstallOptions? options = null)
    {
        return new PlanInputs(options ?? new InstallOptions(),
            new InstallDefaults(DataDir, $@"{Profile}\AppData\Local\AgentsHub\queue",
                $@"{Profile}\AppData\Local\AgentsHub\hook-journal"),
            new CheckoutFacts(Repo, "5e6f7a8b", 0, true, true), OwnerSid, PowerShellCommands);
    }

    public static IReadOnlyList<string> Golden(string relative)
    {
        return File.ReadAllLines(Path.Join(GoldenRoot(), relative));
    }

    /// <summary>Found from this source file.</summary>
    private static string GoldenRoot([CallerFilePath] string here = "")
    {
        return Path.GetFullPath(Path.Join(Path.GetDirectoryName(here), "..", "..", "Golden"));
    }

    /// <summary>Back to the placeholders, with sizes and free space masked.</summary>
    public static string Redact(string line)
    {
        foreach (var (placeholder, value) in Placeholders)
            line = line.Replace(value, placeholder, StringComparison.Ordinal);
        return Mask(line);
    }

    /// <summary>Numbers a machine supplies itself (Golden/README.md) become <c>&lt;n&gt;</c>.</summary>
    public static string Mask(string line)
    {
        return line.StartsWith("[1 preflight] ", StringComparison.Ordinal) ? Bytes().Replace(line, "<n>") : line;
    }

    private static string Unredact(string text)
    {
        foreach (var (placeholder, value) in Placeholders)
            text = text.Replace(placeholder, value, StringComparison.Ordinal);
        return text;
    }

    private static IReadOnlyList<string> Live(string name)
    {
        return Golden(Path.Join("live", name));
    }

    private void SeedService()
    {
        var image = Path.Join(DataDir, "bin", LiveVersion, "AgentsHub.Core.exe");
        Fake.Services.Set(new ServiceFacts(RegisteredService.Name, ServiceState.Running, ServiceStartMode.Automatic, true,
            image, @".\aghub", 3000));
        Fake.Registry.Set(RegisteredService.Key, "ImagePath", $"\"{image}\"");
        Fake.Registry.Set(RegisteredService.Key, "ObjectName", @".\aghub");
        Fake.Registry.Set(RegisteredService.Key, "Start", 2);
        Fake.Registry.Set(RegisteredService.Key, "DelayedAutostart", 1);
        Fake.Registry.Set(RegisteredService.Key, "Environment", Environment.ToArray());
        Fake.Accounts.Add(new LocalAccount("aghub", AccountSid, "Agents Hub service account", true, false));
    }

    private void SeedFiles()
    {
        var files = Fake.Files;
        foreach (var dir in new[] { "data", "failed-swap", "preflight", "preswap", "secrets" })
            files.AddDirectory(Path.Join(DataDir, dir));
        files.AddFile(Path.Join(DataDir, "install-log.json"), """{"version":1,"grants":[]}"""u8.ToArray());
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            files.AddFile(Path.Join(DataDir, "data", "hub.db" + suffix), new byte[64]);
        foreach (var version in new[] { LiveVersion, "0f1e2d3c" })
        {
            files.AddFile(Path.Join(DataDir, "bin", version, "AgentsHub.Core.exe"), new byte[32]);
            files.AddFile(Path.Join(DataDir, "bin", version, "AgentsHub.Core.dll"), new byte[32]);
            files.AddFile(Path.Join(DataDir, "bin", version, "cli", "aghub.exe"), new byte[32]);
        }

        files.AddReparsePoint(Path.Join(DataDir, "bin", "current"));
        Fake.Links.Set(new LinkFacts(Path.Join(DataDir, "bin", "current"), LinkKind.Junction,
            Path.Join(DataDir, "bin", LiveVersion)));
        files.AddDirectory(@"D:\AgentsHubBackup");
        foreach (var line in Environment)
            if (DirectoryValue().Match(line) is { Success: true } m)
                files.AddDirectory(m.Groups["dir"].Value);
        files.AddDirectory(Unredact(@"<profile>\.claude\agent-usage"));
        files.AddDirectory(@"C:\ProgramData\PowerMode");
    }

    [GeneratedRegex(@"[\d,]+(?= bytes| needed)", RegexOptions.None, 1000)]
    private static partial Regex Bytes();

    /// <summary>The directories the Environment names.</summary>
    [GeneratedRegex(@"^(Memory__Roots__\d+__(Path|RepoPath)|Hub__QueueDir)=(?<dir>.+)$", RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex DirectoryValue();
}
