using System.Text;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Publish;

namespace AgentsHub.Install.Tests.Fakes.Publish;

/// <summary>
///     A checkout and its build tools on a <see cref="FakeMachine" />: pnpm writes the web outputs, dotnet publish writes each
///     project's files. The switches each break one part of the build.
/// </summary>
internal sealed class FakeBuild
{
    public const string Repo = @"C:\src\hub";
    public const string VsInstaller = @"C:\VS\Installer";
    public const string Dotnet = @"C:\sdk\dotnet.exe";
    public const string Pnpm = @"C:\node\pnpm.cmd";
    public const string SearchPath = @"C:\Windows\System32";
    public const string Build = "1.4.0+c0ffee";
    public const string Id = "2589b4e5d2c7f630ebfe521d0f625d53651acfe67a50a8887d83e212b01cd676";

    private readonly FakeMachine _fake;

    public FakeBuild(FakeMachine fake, bool vsWhere = true)
    {
        _fake = fake;
        fake.Files.AddDirectory(Repo);
        fake.Files.AddDirectory(VsInstaller);
        if (vsWhere)
            fake.Files.AddFile(Path.Combine(VsInstaller, "vswhere.exe"), [1]);
        fake.Processes.Respond = Respond;
    }

    /// <summary>Written into the Atlas view bundle of this build.</summary>
    public string AtlasMark { get; } = Guid.NewGuid().ToString("N");

    public string? PnpmFail { get; init; }

    public string? DotnetFail { get; init; }

    public bool NoPersisted { get; init; }

    /// <summary>As a CRLF checkout of the map leaves the bundle's id: a trailing <c>\r</c>.</summary>
    public bool CrId { get; init; }

    public bool NoAtlasView { get; init; }

    public bool NoWorker { get; init; }

    public bool NoNative { get; init; }

    public bool NoHookExe { get; init; }

    public bool NoCoreExe { get; init; }

    public string WorkerBuild { get; init; } = Build;

    /// <summary>Written by the core's publish too.</summary>
    public string? ExtraFile { get; init; }

    public HubPublisher Publisher => new(_fake.Machine);

    /// <summary><c>pnpm &lt;verb&gt;</c> or the published project's name.</summary>
    public IReadOnlyList<string> Steps => [.. _fake.Processes.Requests.Select(Step)];

    public static PublishRequest Request(string stage)
    {
        return new PublishRequest(Repo, stage, new PublishTools(Dotnet, Pnpm), VsInstaller, SearchPath);
    }

    private static string Step(ProcessRequest request)
    {
        return string.Equals(request.FileName, Pnpm, StringComparison.Ordinal)
            ? $"pnpm {request.Arguments[2]}"
            : Path.GetFileNameWithoutExtension(request.Arguments[1]);
    }

    private ProcessResult Respond(ProcessRequest request)
    {
        var ok = new ProcessResult(0, "", "", false);
        var failed = new ProcessResult(1, "", "failed", false);
        var args = request.Arguments;
        if (string.Equals(request.FileName, Pnpm, StringComparison.Ordinal))
        {
            var verb = args[2];
            if (string.Equals(verb, PnpmFail, StringComparison.Ordinal))
                return failed;
            if (string.Equals(verb, "build", StringComparison.Ordinal))
                WriteWebBuild(args[1]);
            return ok;
        }

        var project = Path.GetFileNameWithoutExtension(args[1]);
        if (string.Equals(project, DotnetFail, StringComparison.Ordinal))
            return failed;
        WriteProject(project, args[args.ToList().IndexOf("-o") + 1]);
        return ok;
    }

    private void WriteWebBuild(string web)
    {
        var dist = Path.Combine(web, @"apps\web\dist");
        Add(Path.Combine(dist, "index.html"), "<!doctype html>");
        Add(Path.Combine(dist, @"assets\app.js"),
            $"params:{{cacheID:`x`,id:`{Id}{(CrId ? @"\r" : "")}`,metadata:{{}}}}");
        if (!NoPersisted)
            Add(Path.Combine(dist, PersistedIds.MapFile), $"{{ \"{Id}\": \"query Q {{ x }}\" }}");
        if (!NoAtlasView)
            Add(Path.Combine(web, @"packages\atlas-cli\dist\atlas-view.mjs"), $"// atlas view {AtlasMark}");
    }

    private void WriteProject(string project, string output)
    {
        switch (project)
        {
            case "AgentsHub.Worker.Indexer" when !NoWorker:
                Add(Path.Combine(output, "AgentsHub.Worker.Indexer.exe"), project);
                Add(Path.Combine(output, "AgentsHub.Worker.Indexer.dll"), project);
                _fake.Files.SetProductVersion(Path.Combine(output, "AgentsHub.Worker.Indexer.dll"), WorkerBuild);
                if (!NoNative)
                    Add(Path.Combine(output, @"runtimes\win-x64\native\onnxruntime.dll"), "native");
                break;
            case "AgentsHub.Core":
                if (!NoCoreExe)
                    Add(Path.Combine(output, "AgentsHub.Core.exe"), project);
                Add(Path.Combine(output, "AgentsHub.Core.dll"), project);
                _fake.Files.SetProductVersion(Path.Combine(output, "AgentsHub.Core.dll"), Build);
                if (ExtraFile is not null)
                    Add(Path.Combine(output, ExtraFile), "test only");
                break;
            case "AgentsHub.Cli":
                Add(Path.Combine(output, "aghub.exe"), project);
                break;
            case "AgentsHub.HookExe" when !NoHookExe:
                Add(Path.Combine(output, "aghub-hook.exe"), project);
                Add(Path.Combine(output, "aghub-hook.pdb"), project);
                break;
            default:
                _fake.Files.AddDirectory(output);
                break;
        }
    }

    private void Add(string path, string content)
    {
        _fake.Files.AddFile(path, Encoding.UTF8.GetBytes(content));
    }
}
