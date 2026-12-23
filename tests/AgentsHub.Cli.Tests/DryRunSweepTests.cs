using System.CommandLine;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.TestSupport;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

/// <summary>Every verb of the command tree is classified: read only, a dry run without <c>--write</c>, or written at once by design. A new verb fails until it is added here.</summary>
public sealed partial class DryRunSweepTests : IDisposable
{
    public enum Kind
    {
        Read,
        DryRun,
        WritesAtOnce,
        Hook,

        Installer,
    }

    private static readonly Dictionary<string, Kind> Verbs = new(StringComparer.Ordinal)
    {
        ["ready"] = Kind.Read, ["list"] = Kind.Read, ["show"] = Kind.Read, ["find"] = Kind.Read, ["pack"] = Kind.Read,
        ["history"] = Kind.Read, ["capsule"] = Kind.Read, ["projects"] = Kind.Read,
        ["add"] = Kind.WritesAtOnce, ["update"] = Kind.WritesAtOnce, ["note"] = Kind.WritesAtOnce,
        ["claim"] = Kind.WritesAtOnce,
        ["release"] = Kind.WritesAtOnce, ["close"] = Kind.WritesAtOnce, ["link"] = Kind.WritesAtOnce,
        ["repair-blocked"] = Kind.WritesAtOnce,
        ["label"] = Kind.WritesAtOnce, ["reopen"] = Kind.WritesAtOnce,
        ["project add"] = Kind.WritesAtOnce, ["repo add"] = Kind.WritesAtOnce, ["import backlog"] = Kind.WritesAtOnce,
        ["import verify"] = Kind.Read,
        ["backup"] = Kind.WritesAtOnce,
        ["fact add"] = Kind.WritesAtOnce, ["fact update"] = Kind.WritesAtOnce, ["fact retire"] = Kind.WritesAtOnce,
        ["fact show"] = Kind.Read,
        ["fact list"] = Kind.Read, ["fact backfill-checks"] = Kind.DryRun,
        ["memory import"] = Kind.WritesAtOnce, ["memory verify"] = Kind.Read, ["memory report"] = Kind.Read,
        ["memory merge"] = Kind.DryRun,
        ["memory roundtrip"] = Kind.Read, ["memory flip"] = Kind.DryRun, ["memory unflip"] = Kind.DryRun,
        ["memory flipped"] = Kind.Read,
        ["memory conflicts"] = Kind.Read, ["memory git"] = Kind.Read,
        ["graph link"] = Kind.WritesAtOnce, ["graph show"] = Kind.Read,
        ["atlas"] = Kind.Read, ["atlas views"] = Kind.Read, ["atlas view"] = Kind.Read, ["atlas push"] = Kind.DryRun,
        ["site enroll"] = Kind.WritesAtOnce, ["site signin-link"] = Kind.WritesAtOnce,
        ["perf"] = Kind.Read,
        ["install"] = Kind.Installer, ["install uninstall"] = Kind.Installer, ["install restart"] = Kind.WritesAtOnce,
        ["install flip-grant"] = Kind.Installer, ["install flip-revoke"] = Kind.Installer, ["install restore-access"] = Kind.Installer,
        ["install flip-accept"] = Kind.Installer, ["install package"] = Kind.WritesAtOnce,
        // a write with no --write: git hooks call it unattended, so a dry run would refresh nothing; never queued offline
        ["atlas refresh"] = Kind.WritesAtOnce,
        ["hook session-start"] = Kind.Hook, ["hook prompt"] = Kind.Hook, ["hook pre-tool"] = Kind.Hook,
        ["hook post-tool"] = Kind.Hook, ["hook end"] = Kind.Hook, ["hook subagent-start"] = Kind.Hook
    };

    /// <summary>Dry-run verbs whose tests need fixtures of their own, <c>install restart</c>, which writes the machine at once, and <c>install package</c>, which builds.</summary>
    private static readonly HashSet<string> RunElsewhere =
        ["atlas push", "fact backfill-checks", "install restart", "install package"];

    public static readonly TheoryData<string> DryRunLines =
    [
        "add --item x", "note DM-1 --text t --stage",
        "memory merge F-1 F-2", "memory flip --dir x", "memory unflip --dir x"
    ];

    public static readonly TheoryData<string, string> WritesAtOnceLines = new()
    {
        { "add --title t", "add" }, { "update DM-1 --rev 2 --title t", "update" }, { "note DM-1 --text t", "note" },
        { "claim DM-1", "claim" },
        { "release DM-1 --force", "release" }, { "close DM-1 --outcome o", "close" },
        { "close DM-1 --outcome o --drop", "close" },
        { "label DM-1 needs-owner --remove", "label" }, { "reopen DM-1 --reason r", "reopen" },
        { "link DM-1 blocks DM-2", "link" },
        { "link --remove 17", "link" }, { "repair-blocked", "repair-blocked" },
        { @"project add --key AG --name Hub --path C:\work\hub", "project add" },
        { @"repo add --project AG --path C:\work\hub2", "repo add" },
        { "fact add --type user --text x", "fact add" }, { "fact update F-7 --rev 1 --text y", "fact update" },
        { "fact retire F-7 --reason r", "fact retire" },
        { "graph link fact:F-1 relates task:DM-2", "graph link" }, { "memory import", "memory import" },
        { "backup --now", "backup" },
        { "import backlog --file {file} --project DM", "import backlog" }, { "site enroll", "site enroll" },
        { "site signin-link", "site signin-link" },
        { "atlas refresh", "atlas refresh" }
    };

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-dryrun-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private static IEnumerable<(string Path, Command Command)> Runnable(Command command, string prefix)
    {
        foreach (var sub in command.Subcommands)
        {
            var path = prefix.Length == 0 ? sub.Name : $"{prefix} {sub.Name}";
            if (sub.Action is not null)
                yield return (path, sub);
            foreach (var inner in Runnable(sub, path))
                yield return inner;
        }
    }

    private static string HelpText(Command c)
    {
        return c.Description + "\n" + string.Join("\n", c.Options.Select(o => o.Description));
    }

    [Fact]
    public void Tree_EveryVerb_IsClassified_AndItsHelpSaysHowItWrites()
    {
        var hub = new FakeHub();
        var tree = Aghub.Tree(new CliHost(TextWriter.Null, TextWriter.Null, _ => null, FakeHub.Repo, () => hub));
        var found = Runnable(tree, "").ToList();

        Assert.Equal(Verbs.Keys.Order(StringComparer.Ordinal), found.Select(f => f.Path).Order(StringComparer.Ordinal));
        foreach (var (path, command) in found)
        {
            var help = HelpText(command);
            switch (Verbs[path])
            {
                case Kind.DryRun:
                    Assert.True(help.Contains("without --write", StringComparison.Ordinal),
                        $"{path}: its help does not say it is a dry run without --write");
                    break;
                case Kind.Installer:
                    Assert.True(help.Contains("elevated", StringComparison.Ordinal), $"{path}: its help does not say it runs elevated");
                    break;
                case Kind.WritesAtOnce:
                    Assert.True(help.Contains("writes at once", StringComparison.Ordinal),
                        $"{path}: its help does not say it writes at once");
                    break;
                default:
                    Assert.False(help.Contains("writes at once", StringComparison.Ordinal),
                        $"{path}: classified {Verbs[path]} but its help says it writes");
                    break;
            }
        }
    }

    // a decision number names a design note a user of the command has never seen
    [Fact]
    public void Tree_NoHelpText_NamesADecision()
    {
        var hub = new FakeHub();
        var tree = Aghub.Tree(new CliHost(TextWriter.Null, TextWriter.Null, _ => null, FakeHub.Repo, () => hub));

        var texts = Texts(tree, tree.Name).ToList();

        Assert.True(texts.Count > Verbs.Count, "the walk read fewer texts than there are verbs");
        Assert.DoesNotContain(texts, t => DecisionNumber().IsMatch(t));
    }

    /// <summary>Every description below <paramref name="command" />, each after the path it stands at.</summary>
    private static IEnumerable<string> Texts(Command command, string path)
    {
        return command.Options.Cast<Symbol>().Concat(command.Arguments)
            .Select(s => $"{path} {s.Name}: {s.Description}")
            .Prepend($"{path}: {command.Description}")
            .Concat(command.Subcommands.SelectMany(c => Texts(c, $"{path} {c.Name}")));
    }

    [GeneratedRegex(@"\bD\d{2,3}\b", RegexOptions.NonBacktracking)]
    private static partial Regex DecisionNumber();

    [Fact]
    public void EveryWritingVerb_HasARunBelow()
    {
        var dry = DryRunLines.Select(row => Verb(row.Data)).ToHashSet(StringComparer.Ordinal);
        var atOnce = WritesAtOnceLines.Select(row => row.Data.Item2).ToHashSet(StringComparer.Ordinal);
        foreach (var (path, kind) in Verbs)
        {
            if (kind == Kind.DryRun && !RunElsewhere.Contains(path))
                Assert.True(dry.Contains(path), $"{path}: no run in {nameof(DryRunLines)}");
            if (kind == Kind.WritesAtOnce && !RunElsewhere.Contains(path))
                Assert.True(atOnce.Contains(path), $"{path}: no run in {nameof(WritesAtOnceLines)}");
        }
    }

    private static string Verb(string commandLine)
    {
        var words = commandLine.Split(' ');
        var path = words[0];
        for (var i = 1; i < words.Length && Verbs.ContainsKey($"{path} {words[i]}"); i++)
            path = $"{path} {words[i]}";
        return path;
    }

    [Fact]
    public async Task MemoryMerge_WithoutWrite_PrintsThePlan_SendsNothing_WithWrite_Merges()
    {
        var hub = new FakeHub
        { Replies = { ["FactMerge"] = _ => new FactMergeReply { Kept = FactVerbTests.Info("F-3991") } } };

        var dry = await hub.RunAsync("memory", "merge", "F-3991", "F-4037");

        Assert.Equal((0, ""), (dry.Exit, dry.Error));
        Assert.Empty(hub.Calls);
        Assert.StartsWith("DRY RUN, nothing written: FactMerge ", dry.Out);
        Assert.Contains("\"F-3991\"", dry.Out, StringComparison.Ordinal);
        Assert.Contains("\"F-4037\"", dry.Out, StringComparison.Ordinal);
        Assert.EndsWith(" - add --write\n", dry.Out);

        var merged = await hub.RunAsync("memory", "merge", "F-3991", "F-4037", "--write");

        Assert.Equal((0, "merged: F-4037 into F-3991\n", ""), merged);
        var sent = hub.One<FactMergeRequest>("FactMerge");
        Assert.Equal(("F-3991", "F-4037"), (sent.Keep, sent.Drop));
        Assert.NotEqual("", sent.Envelope.IdempotencyKey, StringComparer.Ordinal);
    }

    [Fact]
    public async Task DryRun_WithJson_PrintsAJsonObject()
    {
        var hub = new FakeHub();

        var (exit, output, error) = await hub.RunAsync("memory", "merge", "F-1", "F-2", "--json");

        Assert.Equal((0, ""), (exit, error));
        Assert.Empty(hub.Calls);
        using var doc = JsonDocument.Parse(output);
        Assert.True(doc.RootElement.GetProperty("dryRun").GetBoolean());
        Assert.Equal("FactMerge", doc.RootElement.GetProperty("call").GetString());
        Assert.Equal(("F-1", "F-2"),
            (doc.RootElement.GetProperty("request").GetProperty("keep").GetString(),
                doc.RootElement.GetProperty("request").GetProperty("drop").GetString()));
    }

    [Theory]
    [MemberData(nameof(DryRunLines))]
    public async Task DryRunVerb_WithoutWrite_SendsNothing(string commandLine)
    {
        var hub = new FakeHub();

        var (exit, output, error) = await hub.RunAsync(FactVerbTests.Split(commandLine));

        Assert.True(exit == 0, error);
        Assert.Empty(hub.Calls);
        Assert.StartsWith("DRY RUN, nothing written: ", output);
        Assert.EndsWith(" - add --write\n", output);
    }

    [Theory]
    [MemberData(nameof(WritesAtOnceLines))]
    public async Task WritesAtOnceVerb_SendsItsCall(string commandLine, string verb)
    {
        var file = Path.Combine(_root, "backlog.jsonl");
        await File.WriteAllTextAsync(file, "", TestContext.Current.CancellationToken);
        var hub = new FakeHub
        {
            Replies =
            {
                ["FactAdd"] = _ => new FactReply { Fact = FactVerbTests.Info() },
                ["FactUpdate"] = _ => new FactReply { Fact = FactVerbTests.Info(revision: 2) }
            }
        };

        await hub.RunAsync(FactVerbTests.Split(commandLine.Replace("{file}", file, StringComparison.Ordinal)));

        Assert.True(hub.Calls.Count > 0, $"{verb}: nothing was sent");
    }

    [Fact]
    public async Task MemoryFlipped_ReadOnly_Exit3WhenFlipped_0WhenNot_2WhenTheHubIsDown()
    {
        var hub = new FakeHub
        {
            CurrentDirectory = _root,
            Replies =
            {
                ["FlipState"] = _ => new FlipStateReply
                    { Directories = { new FlipReply { Directory = "/mem", State = "flipped", Cards = 2 } } }
            }
        };
        var flipped = await hub.RunAsync("memory", "flipped", "--dir", "mem");
        hub.Replies["FlipState"] = _ => new FlipStateReply
        { Directories = { new FlipReply { Directory = "/mem", State = "shadow", Cards = 2 } } };
        var shadow = await hub.RunAsync("memory", "flipped", "--dir", "mem");
        hub.Answer("FlipState", _ => new FlipStateReply());
        var unknown = await hub.RunAsync("memory", "flipped");
        hub.Answer("FlipState", _ => throw new RpcException(new Status(StatusCode.Unavailable, "no pipe")));
        var down = await hub.RunAsync("memory", "flipped", "--dir", "mem");

        Assert.Equal((3, "directories[1]{directory,state,cards}:\n  /mem,flipped,2\n"), (flipped.Exit, flipped.Out));
        Assert.Equal((0, "directories[1]{directory,state,cards}:\n  /mem,shadow,2\n"), (shadow.Exit, shadow.Out));
        Assert.Equal((0, "directories[0]{directory,state,cards}:\n"), (unknown.Exit, unknown.Out));
        Assert.Equal(2, down.Exit);
        var sent = hub.Calls.Select(c => (FlipRequest)c.Request).ToList();
        Assert.Equal([Path.Combine(_root, "mem"), Path.Combine(_root, "mem"), "", Path.Combine(_root, "mem")],
            sent.Select(r => r.Directory), StringComparer.Ordinal);
        Assert.All(sent, r => Assert.Equal("", r.Envelope.IdempotencyKey));
    }
}