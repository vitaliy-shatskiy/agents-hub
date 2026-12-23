using System.Text;
using AgentsHub.Install.Publish;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.Publish;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The publish into a new stage: toolchain check, web build, projects in order, stage checks; a failure removes the
///     stage and touches nothing else.
/// </summary>
public sealed class PublishTests
{
    private const string Stage = @"C:\ProgramData\AgentsHub\bin\v2";

    private static readonly Dictionary<string, Func<Task>> Rows = new(StringComparer.Ordinal)
    {
        ["no vswhere"] = Publish_NoVsWhere_RefusedByNameBeforeTheWebBuildAsync,
        ["web build lands as wwwroot"] = Publish_WebBuild_LandsAsWwwrootWithoutTheOldDistAsync,
        ["pnpm install fails"] = () => Publish_PnpmFails_RefusedBeforeAnyDotnetPublishAsync("install"),
        ["pnpm build fails"] = () => Publish_PnpmFails_RefusedBeforeAnyDotnetPublishAsync("build"),
        ["no persisted map"] = Publish_NoPersistedMap_RefusedAsync,
        ["no atlas bundle"] = Publish_NoAtlasBundle_RefusedAndTheOldOneNeverShipsAsync,
        ["CRLF id"] = Publish_CrlfId_RefusedNamingTheCheckoutAsync,
        ["bundle without ids"] = Problem_BundleWithoutIds_IsNoPassAsync,
        ["order and layout"] = Publish_FullBuild_WorkerThenCoreCliHookExeAsync,
        ["tools by full path"] = Find_EmptyPath_NamesTheMissingToolAsync,
        ["no worker"] = Publish_NoWorker_RefusedNamingTheWorkerAsync,
        ["no native"] = Publish_NoNative_RefusedNamingOnnxRuntimeAsync,
        ["worker of another build"] = Publish_WorkerOfAnotherBuild_RefusedAsync,
        ["hook exe missing"] = Publish_NoHookExe_RefusedNamingItAsync,
        ["core exe missing"] = Publish_NoCoreExe_RefusedNamingItAsync,
        ["SiteTokenSeed.dll"] = () => Publish_TestOnlyFile_RefusedAsync("SiteTokenSeed.dll"),
        ["MemorySeed.dll"] = () => Publish_TestOnlyFile_RefusedAsync("MemorySeed.dll"),
        ["MemorySeed.exe"] = () => Publish_TestOnlyFile_RefusedAsync("MemorySeed.exe"),
        ["QueueAppendProbe.exe"] = () => Publish_TestOnlyFile_RefusedAsync("QueueAppendProbe.exe"),
        ["AgentsHub.TestSupport.dll"] = () => Publish_TestOnlyFile_RefusedAsync("AgentsHub.TestSupport.dll"),
        ["AgentsHub.TestSupport.Hub.dll"] = () => Publish_TestOnlyFile_RefusedAsync("AgentsHub.TestSupport.Hub.dll"),
        ["AgentsHub.Site.Tests.dll"] = () => Publish_TestOnlyFile_RefusedAsync("AgentsHub.Site.Tests.dll"),
        ["dotnet publish fails"] = Publish_DotnetFails_StageRemovedNothingElseTouchedAsync,
        ["port failure"] = Publish_PortFails_StageRemovedAndThrowsAsync,
        ["stage exists"] = Publish_StageExists_RefusedAndLeftAloneAsync,
        ["service untouched"] = Publish_WhileTheServiceRuns_TouchesNoServiceAsync,
    };

    public static TheoryData<string> RowIds => [.. Rows.Keys];

    [Theory]
    [MemberData(nameof(RowIds))]
    public async Task EveryPublishCase_Holds(string row)
    {
        Assert.True(Rows.TryGetValue(row, out var check), row);
        await check();
    }

    private static async Task<(FakeMachine Fake, FakeBuild Build, PublishOutcome Outcome)> PublishAsync(
        Func<FakeMachine, FakeBuild> build)
    {
        var fake = new FakeMachine();
        var b = build(fake);
        var outcome = await b.Publisher.PublishAsync(FakeBuild.Request(Stage), TestContext.Current.CancellationToken);
        return (fake, b, outcome);
    }

    private static string RefusedAndRemoved(FakeMachine fake, PublishOutcome outcome)
    {
        var refused = Assert.IsType<PublishRefused>(outcome);
        Assert.Null(fake.Machine.Files.Stat(Stage));
        return refused.Reason;
    }

    private static string Text(FakeMachine fake, string path)
    {
        return Encoding.UTF8.GetString(fake.Machine.Files.Read(path));
    }

    private static async Task Publish_NoVsWhere_RefusedByNameBeforeTheWebBuildAsync()
    {
        var (fake, build, outcome) = await PublishAsync(f => new FakeBuild(f, false));

        var reason = RefusedAndRemoved(fake, outcome);
        Assert.StartsWith($@"vswhere.exe not found in {FakeBuild.VsInstaller}: the aghub-hook.exe NativeAOT publish", reason,
            StringComparison.Ordinal);
        Assert.Empty(build.Steps);
    }

    private static async Task Publish_WebBuild_LandsAsWwwrootWithoutTheOldDistAsync()
    {
        var (fake, build, outcome) = await PublishAsync(f =>
        {
            f.Files.AddFile($@"{FakeBuild.Repo}\web\apps\web\dist\stale.js", [1]);
            return new FakeBuild(f);
        });

        Assert.IsType<Published>(outcome);
        foreach (var file in new[] { "index.html", "persisted-operations.json", @"assets\app.js" })
            Assert.NotNull(fake.Machine.Files.Stat($@"{Stage}\wwwroot\{file}"));
        Assert.Null(fake.Machine.Files.Stat($@"{Stage}\wwwroot\stale.js"));
        var web = $@"{FakeBuild.Repo}\web";
        Assert.Equal([$"--dir {web} install --frozen-lockfile", $"--dir {web} build"],
            fake.Processes.Requests.Take(2).Select(r => string.Join(' ', r.Arguments)), StringComparer.Ordinal);
        Assert.Equal(["pnpm install", "pnpm build"], build.Steps.Take(2), StringComparer.Ordinal);
    }

    private static async Task Publish_PnpmFails_RefusedBeforeAnyDotnetPublishAsync(string verb)
    {
        var (fake, build, outcome) = await PublishAsync(f => new FakeBuild(f) { PnpmFail = verb });

        Assert.Contains($"pnpm {verb}", RefusedAndRemoved(fake, outcome), StringComparison.Ordinal);
        Assert.DoesNotContain(build.Steps, s => s.StartsWith("AgentsHub.", StringComparison.Ordinal));
    }

    private static async Task Publish_NoPersistedMap_RefusedAsync()
    {
        var (fake, build, outcome) = await PublishAsync(f => new FakeBuild(f) { NoPersisted = true });

        Assert.Contains("persisted-operations.json", RefusedAndRemoved(fake, outcome), StringComparison.Ordinal);
        Assert.DoesNotContain(build.Steps, s => s.StartsWith("AgentsHub.", StringComparison.Ordinal));
    }

    private static async Task Publish_NoAtlasBundle_RefusedAndTheOldOneNeverShipsAsync()
    {
        var (fake, _, outcome) = await PublishAsync(f =>
        {
            // the bundle of an earlier build stays in web\packages\atlas-cli\dist: the build removes it first
            f.Files.AddFile(WebBuild.AtlasViewBundle(FakeBuild.Repo), Encoding.UTF8.GetBytes("// atlas view old"));
            return new FakeBuild(f) { NoAtlasView = true };
        });

        Assert.Contains("atlas-view.mjs", RefusedAndRemoved(fake, outcome), StringComparison.Ordinal);
    }

    private static async Task Publish_CrlfId_RefusedNamingTheCheckoutAsync()
    {
        var (fake, _, outcome) = await PublishAsync(f => new FakeBuild(f) { CrId = true });

        var reason = RefusedAndRemoved(fake, outcome);
        Assert.Contains("does not hold", reason, StringComparison.Ordinal);
        Assert.Contains("CRLF", reason, StringComparison.Ordinal);
    }

    private static Task Problem_BundleWithoutIds_IsNoPassAsync()
    {
        var fake = new FakeMachine();
        fake.Files.AddFile(@"C:\dist\persisted-operations.json", Encoding.UTF8.GetBytes("{}"));
        fake.Files.AddFile(@"C:\dist\a.js", Encoding.UTF8.GetBytes("x"));

        Assert.Contains("cannot run", PersistedIds.Problem(fake.Machine.Files, @"C:\dist"), StringComparison.Ordinal);
        return Task.CompletedTask;
    }

    private static async Task Publish_FullBuild_WorkerThenCoreCliHookExeAsync()
    {
        var (fake, build, outcome) = await PublishAsync(f => new FakeBuild(f));

        Assert.Equal(new Published(Stage), outcome);
        Assert.Equal(
            ["pnpm install", "pnpm build", "AgentsHub.Worker.Indexer", "AgentsHub.Core", "AgentsHub.Cli", "AgentsHub.HookExe"],
            build.Steps);
        var requests = fake.Processes.Requests;
        Assert.All(requests.Skip(2), r => Assert.Equal(FakeBuild.Dotnet, r.FileName));
        Assert.Contains($@"-c Release -r win-x64 --self-contained false -o {Stage}\cli", string.Join(' ', requests[4].Arguments),
            StringComparison.Ordinal);
        Assert.Equal($"{FakeBuild.VsInstaller};{FakeBuild.SearchPath}", requests[5].Environment["PATH"]);
        Assert.All(requests.Take(5), r => Assert.False(r.Environment.ContainsKey("PATH")));
        foreach (var file in StageChecks.Required.Concat(StageChecks.Worker))
            Assert.NotNull(fake.Machine.Files.Stat(Path.Combine(Stage, file)));
        Assert.Null(fake.Machine.Files.Stat($@"{Stage}\{DotnetPublish.HookPublish}"));
        Assert.Null(fake.Machine.Files.Stat($@"{Stage}\cli\aghub-hook.pdb"));
        Assert.Equal($"// atlas view {build.AtlasMark}", Text(fake, $@"{Stage}\cli\atlas-view.mjs"));
    }

    private static Task Find_EmptyPath_NamesTheMissingToolAsync()
    {
        var lookup = PublishTools.Find("", ".EXE;.CMD");

        Assert.Null(lookup.Tools);
        Assert.StartsWith("dotnet not found on PATH", lookup.Missing, StringComparison.Ordinal);
        return Task.CompletedTask;
    }

    private static async Task Publish_NoWorker_RefusedNamingTheWorkerAsync()
    {
        var (fake, _, outcome) = await PublishAsync(f => new FakeBuild(f) { NoWorker = true });

        Assert.StartsWith("AgentsHub.Worker.Indexer.exe is missing", RefusedAndRemoved(fake, outcome),
            StringComparison.Ordinal);
    }

    private static async Task Publish_NoNative_RefusedNamingOnnxRuntimeAsync()
    {
        var (fake, _, outcome) = await PublishAsync(f => new FakeBuild(f) { NoNative = true });

        Assert.Contains("onnxruntime.dll", RefusedAndRemoved(fake, outcome), StringComparison.Ordinal);
    }

    private static async Task Publish_WorkerOfAnotherBuild_RefusedAsync()
    {
        var (fake, _, outcome) = await PublishAsync(f => new FakeBuild(f) { WorkerBuild = "1.3.0+0ld" });

        Assert.Contains("not the core's", RefusedAndRemoved(fake, outcome), StringComparison.Ordinal);
    }

    private static async Task Publish_NoHookExe_RefusedNamingItAsync()
    {
        var (fake, _, outcome) = await PublishAsync(f => new FakeBuild(f) { NoHookExe = true });

        Assert.Equal(@"cli\aghub-hook.exe was not published", RefusedAndRemoved(fake, outcome));
    }

    private static async Task Publish_NoCoreExe_RefusedNamingItAsync()
    {
        var (fake, _, outcome) = await PublishAsync(f => new FakeBuild(f) { NoCoreExe = true });

        Assert.Equal("AgentsHub.Core.exe was not published", RefusedAndRemoved(fake, outcome));
    }

    private static async Task Publish_TestOnlyFile_RefusedAsync(string file)
    {
        var (fake, _, outcome) = await PublishAsync(f => new FakeBuild(f) { ExtraFile = file });

        var reason = RefusedAndRemoved(fake, outcome);
        Assert.StartsWith("test-only files in the build: ", reason, StringComparison.Ordinal);
        Assert.Contains(file, reason, StringComparison.Ordinal);
    }

    private static async Task Publish_DotnetFails_StageRemovedNothingElseTouchedAsync()
    {
        var (fake, build, outcome) = await PublishAsync(f => new FakeBuild(f) { DotnetFail = "AgentsHub.Core" });

        Assert.Equal("dotnet publish exited 1\n  failed", RefusedAndRemoved(fake, outcome));
        Assert.DoesNotContain(build.Steps, s => string.Equals(s, "AgentsHub.Cli", StringComparison.Ordinal));
        // the step's own writes: the stage, and the old web build it clears in the checkout; the runs of the build tools
        Assert.All(fake.Log.Writes.Where(w => w.StartsWith("file ", StringComparison.Ordinal)),
            w => Assert.True(w.Contains(Stage, StringComparison.Ordinal) || w.Contains(FakeBuild.Repo + @"\web\", StringComparison.Ordinal), w));
    }

    private static async Task Publish_PortFails_StageRemovedAndThrowsAsync()
    {
        var fake = new FakeMachine();
        var build = new FakeBuild(fake);
        fake.Log.Fail($@"file delete-tree {Stage}\{DotnetPublish.HookPublish}", c => new IOException(c));

        await Assert.ThrowsAsync<IOException>(() =>
            build.Publisher.PublishAsync(FakeBuild.Request(Stage), TestContext.Current.CancellationToken));

        Assert.Null(fake.Machine.Files.Stat(Stage));
    }

    private static async Task Publish_StageExists_RefusedAndLeftAloneAsync()
    {
        var (fake, build, outcome) = await PublishAsync(f =>
        {
            f.Files.AddFile($@"{Stage}\cli\aghub.exe", [1]);
            return new FakeBuild(f);
        });

        Assert.Contains("exists", Assert.IsType<PublishRefused>(outcome).Reason, StringComparison.Ordinal);
        Assert.NotNull(fake.Machine.Files.Stat($@"{Stage}\cli\aghub.exe"));
        Assert.Empty(fake.Log.Writes);
        Assert.Empty(build.Steps);
    }

    private static async Task Publish_WhileTheServiceRuns_TouchesNoServiceAsync()
    {
        var (fake, _, outcome) = await PublishAsync(f => new FakeBuild(f));

        Assert.IsType<Published>(outcome);
        Assert.DoesNotContain(fake.Log.Calls, c => c.StartsWith("service ", StringComparison.Ordinal));
    }
}
