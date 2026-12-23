namespace AgentsHub.Install.Publish;

/// <summary>One <c>dotnet publish</c> of the hub build.</summary>
public sealed record DotnetPublish(string Name, string Project, IReadOnlyList<string> Arguments, string Output,
    bool VsInstallerOnPath)
{
    /// <summary>A temporary output, from which only aghub-hook.exe moves beside aghub.exe.</summary>
    public const string HookPublish = "hook-publish";

    /// <summary>
    ///     The worker goes first, published with the core's settings, so the core published after it keeps its own shared
    ///     files and web.config. The hook exe is NativeAOT, whose link needs the MSVC toolchain found through vswhere.exe.
    /// </summary>
    public static readonly IReadOnlyList<DotnetPublish> Order =
    [
        new("dotnet publish (worker)", @"src\Workers\AgentsHub.Worker.Indexer\AgentsHub.Worker.Indexer.csproj", [], "", false),
        new("dotnet publish", @"src\AgentsHub.Core\AgentsHub.Core.csproj", [], "", false),
        new("dotnet publish (cli)", @"src\AgentsHub.Cli\AgentsHub.Cli.csproj", ["-r", "win-x64", "--self-contained", "false"],
            "cli", false),
        new("dotnet publish (hook exe)", @"src\AgentsHub.HookExe\AgentsHub.HookExe.csproj", ["-r", "win-x64"], HookPublish,
            true),
    ];

    /// <param name="version">Stamped into the build; null: the project's own.</param>
    public IReadOnlyList<string> CommandLine(string repo, string stage, string? version)
    {
        var output = Output.Length == 0 ? stage : Path.Combine(stage, Output);
        return
        [
            "publish", Path.Combine(repo, Project), "-c", "Release", .. Arguments, .. version is null ? [] : (string[])[$"-p:Version={version}"], "-o", output, "--nologo", "-v", "q",
        ];
    }
}
