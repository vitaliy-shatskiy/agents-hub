using System.Globalization;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using AgentsHub.Atlas;
using AgentsHub.Atlas.Overlay;
using AgentsHub.Atlas.Probe;
using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Each test runs a hub of its own, apart from the in-process scheduler tests.</summary>
public sealed class AtlasRefreshHubTests : IDisposable
{
    /// <summary>An account that is not this machine's: no process here runs as it.</summary>
    private const string AnotherAccount = "S-1-5-21-1111111111-2222222222-3333333333-1001";

    private static readonly string? GitPath = (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(d => Path.Combine(d.Trim('"'), OperatingSystem.IsWindows() ? "git.exe" : "git"))
        .FirstOrDefault(p => Path.IsPathFullyQualified(p) && File.Exists(p));

    private readonly string _tmp = Directory.CreateTempSubdirectory("aghub-atlas-refresh-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_tmp);
    }

    [Fact]
    public async Task Refresh_FromANonElevatedOwnerProcess_Accepted()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the owner's pipe is a Windows named pipe");
        await using var hub = await TestHub.StartAsync(args: TestHub.AllFeatures);
        await hub.SeedAsync();
        var ct = TestContext.Current.CancellationToken;
        var stem = Path.Combine(_tmp, "restricted");
        var (script, output, error) = (stem + ".cmd", stem + ".out", stem + ".err");
        await File.WriteAllLinesAsync(script,
        [
            "@echo off", "chcp 65001 >nul", $"set \"AGHUB_PIPE={hub.PipeName}\"",
            $"set \"LOCALAPPDATA={Path.Combine(_tmp, "local")}\"",
            $"\"{AghubRunner.Exe}\" atlas refresh >\"{output}\" 2>\"{error}\"", "exit /b %ERRORLEVEL%"
        ], new UTF8Encoding(false), ct);

        var exit = OperatingSystem.IsWindows()
            ? await RestrictedProcess.RunAsync($"cmd.exe /d /c \"{script}\"", ct)
            : -1;

        Assert.Equal(("", 0), (await File.ReadAllTextAsync(error, ct), exit));
        Assert.Contains("queued", await File.ReadAllTextAsync(output, ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refresh_FromAnotherUser_Refused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the owner's pipe is a Windows named pipe");
        var ct = TestContext.Current.CancellationToken;
        // the configured owner is another account: the hub's own account still opens the pipe (PipeSecurityFactory), so this
        // call reaches the rpc from a user who is not the owner
        await using var hub = await TestHub.StartAsync(args: [.. TestHub.AllFeatures, $"--Hub:OwnerSid={AnotherAccount}"]);
        using var channel = TestHub.Channel(hub.PipeName);

        var ex = await Assert.ThrowsAsync<RpcException>(async () =>
            await new HubMemory.HubMemoryClient(channel).AtlasRefreshAsync(
                new AtlasRefreshRequest { Envelope = TestHub.Owner }, cancellationToken: ct));

        Assert.Equal(StatusCode.FailedPrecondition, ex.StatusCode);
        Assert.Contains("only a process of the owner's account asks for an Atlas refresh", ex.Status.Detail,
            StringComparison.Ordinal);
        // control: the same call with this account as owner is taken, so the refusal above is the caller's identity
        var me = OperatingSystem.IsWindows() ? WindowsIdentity.GetCurrent().User!.Value : "";
        await using var mine = await TestHub.StartAsync(args: [.. TestHub.AllFeatures, $"--Hub:OwnerSid={me}"]);
        using var own = TestHub.Channel(mine.PipeName);
        Assert.True(
            (await new HubMemory.HubMemoryClient(own).AtlasRefreshAsync(
                new AtlasRefreshRequest { Envelope = TestHub.Owner }, cancellationToken: ct)).Queued);
    }

    private static void Git(string dir, DateTimeOffset? at, params string[] args)
    {
        TestGit.Checked(GitPath!, dir, args, at);
    }

    private static void Commit(string repo, DateTimeOffset at, params (string Path, string Text)[] files)
    {
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(repo, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }

        Git(repo, null, ["add", "--", .. files.Select(f => f.Path)]);
        Git(repo, at, "-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false", "commit", "-q", "-m",
            "a commit");
    }

    /// <summary>The personal repository is a git repository with one commit: of <paramref name="files" />, or <c>src/Pot.cs</c>.</summary>
    private static async Task<(MemoryHub Hub, string Repo, long Org)> HubWithACommitAsync(
        params (string Path, string Text)[] files)
    {
        if (GitPath is null)
            Assert.Skip("git is not installed here");
        var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Args = [$"--Graph:GitPath={GitPath}", "--Scheduling:Enabled=true"],
            Configure = b => GitTestContainer.Use(b.Services)
        });
        try
        {
            var repo = h.Root("personal-repo");
            Git(repo, null, "init", "-q");
            GitTestContainer.Grant(repo);
            Commit(repo, h.Hub.Time.GetUtcNow(), files.Length > 0 ? files : [(Path.Combine("src", "Pot.cs"), "class Pot;\n")]);
            var org = (await h.Services.GetRequiredService<IUbtService>()
                .OrgsAsync(TestContext.Current.CancellationToken)).Single(o => string.Equals(o.Name, MemoryHub.PersonalOrg, StringComparison.Ordinal)).Id;
            return (h, repo, org);
        }
        catch
        {
            await h.DisposeAsync();
            throw;
        }
    }

    private async Task<(int Exit, string Out, string Error)> AghubAsync(MemoryHub h, string commandLine)
    {
        var info = AghubRunner.Info(h.Hub.PipeName, Path.Combine(_tmp, "local"));
        info.Arguments = commandLine;
        return await AghubRunner.RunHereAsync(info);
    }

    private static async Task<List<string>> AttrRowsAsync(MemoryHub h, string origin, long org)
    {
        return
        [
            .. (await h.Services.GetRequiredService<IGraphService>().ParsedSetAsync([origin], null, [org],
                AtlasViews.NodeCap, 1, TestContext.Current.CancellationToken)).Nodes
            .SelectMany(n => n.Attrs.Select(a => $"{n.Node.Ref.Kind} {n.Node.Ref.Key} {a.SourcePath} {a.Json}"))
            .Order(StringComparer.Ordinal)
        ];
    }

    [Fact]
    public async Task Refresh_WritesTheCommitOverlayAndAGeneration()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the owner's pipe is a Windows named pipe");
        var ct = TestContext.Current.CancellationToken;
        var (h, repo, org) = await HubWithACommitAsync();
        await using var hub = h;
        var today = h.Hub.Time.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var first = await AghubAsync(h, "atlas refresh --wait");
        h.Hub.Time.Advance(AtlasRefreshRequests.MinInterval); // the next requested run starts no sooner
        var again = await AghubAsync(h, "atlas refresh --wait");

        Assert.Equal(("", 0), (first.Error, first.Exit));
        var printed = Regex.Match(first.Out, @"\Aqueued\ngeneration (?<generation>\d+)\n\z", RegexOptions.None, TimeSpan.FromSeconds(5));
        Assert.True(printed.Success, first.Out);
        var file = Assert.Single(await AttrRowsAsync(h, CommitCounts.Origin, org),
            r => r.StartsWith($"file {PathKeys.Canonical(Path.Combine(repo, "src", "Pot.cs"))} ",
                StringComparison.Ordinal));
        Assert.Contains($"\"commitDays\":[\"{today}\"]", file, StringComparison.Ordinal);
        var generation =
            (await h.Services.GetRequiredService<AtlasGenerations>().PageAsync([org], null, 10, ct)).Items[0];
        Assert.Equal((long.Parse(printed.Groups["generation"].Value, CultureInfo.InvariantCulture), "refresh"),
            (generation.Id, generation.By));
        // a second run with no new commit writes nothing, and --wait says so
        Assert.Equal((0, "queued\nno new generation: the run changed nothing\n", ""), again);
    }

    /// <summary>A composition root with two components, in a mixed-case tree.</summary>
    private static readonly (string Path, string Text)[] TeaFiles =
    [
        ("src/Tea.Core/Tea.Core.csproj", """<Project Sdk="Microsoft.NET.Sdk" />"""),
        ("src/Tea.Core/Program.cs",
            "namespace Tea.Core;\n\nstatic class Program\n{\n    static void Main(string[] args)\n    {\n"
            + "        var builder = WebApplication.CreateBuilder(args);\n        builder.Services.AddSingleton<Kettle>();\n"
            + "        builder.Services.AddSingleton<Infuser>();\n        builder.Build().Run();\n    }\n}\n"),
        ("src/Tea.Core/Kettle.cs", "namespace Tea.Core;\n\npublic sealed class Kettle\n{\n}\n"),
        ("src/Tea.Core/Brewing/Infuser.cs", "namespace Tea.Core.Brewing;\n\npublic sealed class Infuser\n{\n}\n")
    ];

    /// <summary>
    ///     The file keys of the commit overlay, written from real git over a mixed-case tree, are exactly the C4 parser's
    ///     keys of the files (the parser keeps the disk's case, git the index's), so a component's heat merges.
    /// </summary>
    [Fact]
    public async Task Refresh_CommitOverlayFileKeys_AreTheC4ParsersFileKeys()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the owner's pipe is a Windows named pipe");
        var (h, repo, org) = await HubWithACommitAsync(TeaFiles);
        await using var hub = h;
        var root = TextRefScan.NormalizePath(repo)!;
        var setup = new ProjectSetup(new ProjectOptions([root], ["tests"]));
        _ = setup.Refresh();
        var c4 = new C4Parser(setup);
        var declared = TeaFiles.Select(f => TextRefScan.NormalizePath(Path.Combine(repo, f.Path))!).Where(c4.Accepts)
            .SelectMany(f => c4.Parse(new ParseInput(f, File.ReadAllText(f), 1, RepoPath: root)).Edges)
            .Where(e => string.Equals(e.Kind, EdgeKinds.Implements, StringComparison.Ordinal) &&
                        string.Equals(e.From.Kind, NodeKinds.File, StringComparison.Ordinal) &&
                        string.Equals(e.To.Kind, NodeKinds.Component, StringComparison.Ordinal))
            .Select(e => e.From.Key).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(2, declared.Count); // control: the parser found both components' files

        var run = await AghubAsync(h, "atlas refresh --wait");

        Assert.Equal(("", 0), (run.Error, run.Exit));
        var overlay = (await h.Services.GetRequiredService<IGraphService>().ParsedSetAsync([CommitCounts.Origin], null,
                [org], AtlasViews.NodeCap, 1, TestContext.Current.CancellationToken)).Nodes
            .Where(n => string.Equals(n.Node.Ref.Kind, NodeKinds.File, StringComparison.Ordinal))
            .Select(n => n.Node.Ref.Key).ToHashSet(StringComparer.Ordinal);
        Assert.Subset(overlay, declared);
    }

    [Fact]
    public async Task Refresh_DoesNotProbe()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the owner's pipe is a Windows named pipe");
        var ct = TestContext.Current.CancellationToken;
        var (h, _, org) = await HubWithACommitAsync();
        await using var hub = h;
        // the probe's slot as the owner's push left it
        var service = new NodeRef("service", "AgentsHub");
        await h.Services.GetRequiredService<IGraphService>().ReplaceEdgesAsync(org, DeployProbe.Origin,
            "probe:test-machine", [],
            [new NodeDraft(service, "AgentsHub")],
            [new NodeAttrDraft(service, """{"observed":{"svc.exists":"true"}}""")], ChangeContext.Owner, ct);
        var before = await AttrRowsAsync(h, DeployProbe.Origin, org);

        var run = await AghubAsync(h, "atlas refresh --wait");

        Assert.True(run.Exit == 0 && run.Out.Contains("generation ", StringComparison.Ordinal),
            run.Out + run.Error); // control: the run wrote
        Assert.NotEmpty(await AttrRowsAsync(h, CommitCounts.Origin, org));
        Assert.Single(before);
        Assert.Equal(before,
            await AttrRowsAsync(h, DeployProbe.Origin,
                org)); // the probe's rows: none added, none changed, none dropped
        Assert.Equal(1, await ProbeRowsEverAsync(h));
    }

    /// <summary>Every attribute row of the probe's origin the database ever held, the removed ones too.</summary>
    private static async Task<long> ProbeRowsEverAsync(MemoryHub h)
    {
        await using var conn = HubDb.Open(new HubDbOptions { Path = h.Hub.DataPath }, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM graph_NodeAttr WHERE Origin = $origin";
        cmd.Parameters.AddWithValue("$origin", DeployProbe.Origin);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(TestContext.Current.CancellationToken),
            CultureInfo.InvariantCulture);
    }
}
