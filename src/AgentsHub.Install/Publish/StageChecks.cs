using System.Text.RegularExpressions;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Publish;

/// <summary>The checks of a published stage.</summary>
public static partial class StageChecks
{
    /// <summary>Relative to the stage.</summary>
    public static readonly IReadOnlyList<string> Required =
    [
        "AgentsHub.Core.exe", @"cli\aghub.exe", @"cli\aghub-hook.exe", @"cli\atlas-view.mjs", @"wwwroot\index.html",
        @"wwwroot\persisted-operations.json",
    ];

    /// <summary>What the core starts the worker from beside itself, the ONNX runtime's native library included.</summary>
    public static readonly IReadOnlyList<string> Worker =
        ["AgentsHub.Worker.Indexer.exe", "AgentsHub.Worker.Indexer.dll", @"runtimes\win-x64\native\onnxruntime.dll"];

    private const string CoreDll = "AgentsHub.Core.dll";
    private const string WorkerDll = "AgentsHub.Worker.Indexer.dll";

    private const string ServiceController = "System.ServiceProcess.ServiceController.dll";

    /// <summary>The checks every stage passes, built or copied; null when all hold.</summary>
    public static string? Problem(IFiles files, string stage)
    {
        return MissingFile(files, stage) ?? WorkerProblem(files, stage) ?? ShippedTests(files, stage);
    }

    /// <summary>
    ///     A package's own check: the managed implementation the service runs on lies in <c>runtimes\win\lib</c>, and the one
    ///     beside the programs only throws. Null when it is there.
    /// </summary>
    public static string? NoServiceController(IFiles files, string stage)
    {
        ArgumentNullException.ThrowIfNull(files);
        var lib = Path.Combine(stage, "runtimes", "win", "lib");
        return files.Stat(lib) is { IsDirectory: true } && FileTree.Files(files, lib)
            .Any(f => string.Equals(Path.GetFileName(f), ServiceController, StringComparison.OrdinalIgnoreCase))
            ? null
            : $"{ServiceController} is missing below {lib} (the service could not start)";
    }

    public static string? MissingFile(IFiles files, string stage)
    {
        ArgumentNullException.ThrowIfNull(files);
        var missing = Required.FirstOrDefault(f => files.Stat(Path.Combine(stage, f)) is not { IsDirectory: false });
        return missing is null ? null : $"{missing} was not published";
    }

    public static string? WorkerProblem(IFiles files, string dir)
    {
        ArgumentNullException.ThrowIfNull(files);
        var missing = Worker.FirstOrDefault(f => files.Stat(Path.Combine(dir, f)) is not { IsDirectory: false });
        if (missing is not null)
            return $"{missing} is missing from {dir} (embedding would be unavailable)";
        var core = files.ProductVersion(Path.Combine(dir, CoreDll));
        var worker = files.ProductVersion(Path.Combine(dir, WorkerDll));
        return string.IsNullOrEmpty(core) || !string.Equals(worker, core, StringComparison.Ordinal)
            ? $"the worker's build is '{worker}', not the core's '{core}' ({dir})"
            : null;
    }

    /// <summary>A test project never ships; null when the stage holds none of its files.</summary>
    public static string? ShippedTests(IFiles files, string stage)
    {
        var hits = FileTree.Files(files, stage).Select(Path.GetFileName).OfType<string>()
            .Where(n => TestOnly().IsMatch(n)).Order(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
        return hits.Count == 0 ? null : $"test-only files in the build: {string.Join(", ", hits)}";
    }

    [GeneratedRegex(@"^(SiteTokenSeed|MemorySeed|QueueAppendProbe|AgentsHub\.TestSupport)\.|\.Tests\.(dll|exe|pdb)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex TestOnly();
}
