using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;

namespace AgentsHub.Memory.Tests;

public sealed class DefaultChecksTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly Refs _refs = new();
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-defaults-").FullName;

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    private CheckRegistry Registry()
    {
        return new CheckRegistry([_root], _refs);
    }

    private DefaultChecks Defaults(IReadOnlyList<MemoryRoot>? roots = null)
    {
        return new DefaultChecks(Registry(), roots);
    }

    private string Touch(string name)
    {
        var p = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "x");
        return p;
    }

    private static string Args(object o)
    {
        return JsonSerializer.Serialize(o);
    }

    private Task<CheckProposal> Propose(string text, string? why = null, string? repo = null)
    {
        return Defaults().ProposeAsync(text, why, null, repo, None);
    }

    [Fact]
    public async Task OneBacktickedFile_FileExists()
    {
        var p = Touch("a.ps1");
        Assert.Equal(new CheckProposal("file-exists", Args(new { path = p }), "file-exists"),
            await Propose($"The gate is `{p}`."));
    }

    [Fact]
    public async Task OneBacktickedFile_Absent_StillFileExists_TheCheckMarksIt()
    {
        var p = Path.Combine(_root, "gone", "old.ps1");
        Assert.Equal("file-exists", (await Propose($"Run `{p}` first.")).CheckId);
    }

    [Fact]
    public async Task BacktickedPathWithSpaces_IsOneCitation()
    {
        var p = Touch(Path.Combine("Program Files", "tool x", "run.exe"));
        Assert.Equal(Args(new { path = p }), (await Propose($"The tool is `{p}`.")).CheckArgs);
    }

    [Fact]
    public async Task SamePathTwice_Backticked_AndBare_IsOneCitation()
    {
        var p = Touch("a.md");
        Assert.Equal("file-exists", (await Propose($"See `{p}`; {p} holds it.")).CheckId);
    }

    [Fact]
    public async Task TwoPaths_OrAPathAndACommit_OrACitationInWhy_Several()
    {
        var (a, b) = (Touch("a.md"), Touch("b.md"));
        Assert.Equal(DefaultChecks.SeveralCitations, (await Propose($"`{a}` and `{b}`.")).Outcome);
        Assert.Equal(DefaultChecks.SeveralCitations,
            (await Propose($"`{a}` since commit abc1234.", repo: _root)).Outcome);
        Assert.Equal(DefaultChecks.SeveralCitations, (await Propose($"`{a}` holds it.", $"{b} was replaced")).Outcome);
    }

    [Fact]
    public async Task NoCitation_None_ACommandInBackticksIsNoPath()
    {
        Assert.Equal(new CheckProposal(null, null, DefaultChecks.NoCitation),
            await Propose("Run `/wrap` at the end; `npm test` before."));
        var p = Touch("a.md");
        Assert.Equal("file-exists", (await Propose($"Run `/wrap` after `{p}`.")).CheckId);
    }

    [Fact]
    public async Task BarePath_NotInBackticks()
    {
        var p = Touch("a.md");
        Assert.Equal(DefaultChecks.PathNotInBackticks, (await Propose($"The file {p} holds it.")).Outcome);
    }

    [Fact]
    public async Task SwitchFile_None()
    {
        Assert.Equal(DefaultChecks.SwitchFile,
            (await Propose($"Off while `{Path.Combine(_root, "gate.off")}` is there.")).Outcome);
    }

    [Theory]
    [InlineData("placeholder")]
    [InlineData("line")]
    [InlineData("no extension")]
    [InlineData("home")]
    public async Task PathThatCannotBeChecked_None(string form)
    {
        var path = form switch
        {
            "placeholder" => Path.Combine(_root, "...", "x.md"),
            "line" => Path.Combine(_root, "x.cs") + ":12",
            "no extension" => Path.Combine(_root, "gate-off"),
            _ => "~/.claude/x.md"
        };
        Assert.Equal(DefaultChecks.PathNotCheckable, (await Propose($"See `{path}`.")).Outcome);
    }

    [Fact]
    public async Task OutsideTheCheckRoots_None()
    {
        var outside = Path.Combine(Path.GetTempPath(), "aghub-outside-" + Guid.NewGuid().ToString("N"), "x.md");
        Assert.Equal(DefaultChecks.NotAllowed, (await Propose($"See `{outside}`.")).Outcome);
    }

    [Fact]
    public async Task OneCommit_WithItsRepository_GitRefExists()
    {
        Assert.Equal(
            new CheckProposal("git-ref-exists", Args(new { repo = _root, @ref = "abc1234" }), "git-ref-exists"),
            await Propose("Fixed in commit ABC1234.", repo: _root));
    }

    [Fact]
    public async Task OneCommit_NotInTheCardsRepository_None()
    {
        Assert.Equal(DefaultChecks.CommitNotInRepository,
            (await Propose("AgentsHub commit c9b7366b fixed it.", repo: _root)).Outcome);
        _refs.Known.Add("c9b7366b");
        Assert.Equal("git-ref-exists",
            (await Propose("AgentsHub commit c9b7366b fixed it.", repo: _root)).CheckId);
    }

    [Fact]
    public async Task DottedDirectory_None()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "src", "AgentsHub.Memory")).FullName;
        Assert.Equal(DefaultChecks.ADirectory, (await Propose($"The module is `{dir}`.")).Outcome);
    }

    [Fact]
    public async Task OneCommit_NoRepository_None()
    {
        Assert.Equal(DefaultChecks.CommitWithoutRepository, (await Propose("Fixed in commit abc1234.")).Outcome);
    }

    [Fact]
    public async Task CommitInAUrl_IsNoCitation()
    {
        Assert.Equal(DefaultChecks.NoCitation,
            (await Propose("Upstream: https://github.com/o/r/commit/abc1234def", repo: _root)).Outcome);
    }

    [Fact]
    public async Task RegistryThatCannotBeBuilt_ChecksUnavailable_NeverThrows()
    {
        var p = Touch("a.md");
        Assert.Equal(DefaultChecks.ChecksUnavailable,
            (await new DefaultChecks(new UnresolvableRegistry()).ProposeAsync($"`{p}`", null, null, null, None))
            .Outcome);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task NotReadableByTheAccount_None()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("an access-denied directory by a Windows deny entry");
        var locked = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
        var p = Touch(Path.Combine("repo", "a.md"));
        using (DenyRead(locked))
        {
            Assert.Equal(DefaultChecks.NotReadable, (await Propose($"See `{p}`.")).Outcome);
            Assert.Equal(DefaultChecks.NotReadable,
                (await Propose($"See `{Path.Combine(locked, "absent.md")}`.")).Outcome);
            Assert.Equal(DefaultChecks.NotReadable, (await Propose("Fixed in commit abc1234.", repo: locked)).Outcome);
        }

        Assert.Equal("file-exists", (await Propose($"See `{p}`.")).CheckId);
    }

    [SupportedOSPlatform("windows")]
    internal static IDisposable DenyRead(string dir)
    {
        var info = new DirectoryInfo(dir);
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,
            FileSystemRights.ReadData | FileSystemRights.ReadAttributes | FileSystemRights.ReadExtendedAttributes,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
            AccessControlType.Deny);
        var acl = info.GetAccessControl();
        acl.AddAccessRule(rule);
        info.SetAccessControl(acl);
        return new Undo(() =>
        {
            var back = info.GetAccessControl();
            back.RemoveAccessRule(rule);
            info.SetAccessControl(back);
        });
    }

    [Fact]
    public void RepoOf_TheDeepestDirectoryHoldingTheCard()
    {
        var d = Defaults([
            new MemoryRoot(Path.Combine(_root, "mem"), "Personal", null, RepoPath: "C:/outer"),
            new MemoryRoot(Path.Combine(_root, "mem", "inner"), "Personal", null, RepoPath: "C:/inner"),
            new MemoryRoot(Path.Combine(_root, "memo"), "Personal", null, RepoPath: "C:/prefix")
        ]);
        Assert.Equal("C:/inner", d.RepoOf(Path.Combine(_root, "mem", "inner", "a.md")));
        Assert.Equal("C:/outer", d.RepoOf(Path.Combine(_root, "mem", "a.md")));
        Assert.Null(d.RepoOf(Path.Combine(_root, "other", "a.md")));
        Assert.Null(d.RepoOf(null));
    }

    [Fact]
    public async Task FactAdd_NoCheckNamed_GetsTheDefault_ANamedCheckWins()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry(), defaults: Defaults());
        var p = Touch("a.md");
        var plain = await h.Memory.AddFactAsync(h.Fact($"The notes are in `{p}`."), ChangeContext.Owner, None);
        Assert.Equal(("file-exists", Args(new { path = p })), (plain.CheckId, plain.CheckArgs));

        var named = await h.Memory.AddFactAsync(
            h.Fact($"The notes in `{p}` say x.") with
            {
                CheckId = "file-contains",
                CheckArgs = Args(new { path = p, text = "x" })
            },
            ChangeContext.Owner, None);
        Assert.Equal("file-contains", named.CheckId);

        var two = await h.Memory.AddFactAsync(h.Fact($"`{p}` and `{Touch("b.md")}`."), ChangeContext.Owner, None);
        Assert.Null(two.CheckId);
    }

    [Fact]
    public async Task FactAdd_WithoutDefaults_NoCheck()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        Assert.Null((await h.Memory.AddFactAsync(h.Fact($"`{Touch("a.md")}`."), ChangeContext.Owner, None)).CheckId);
    }

    [Fact]
    public async Task FactAdd_ToACard_TheCommitIsLookedUpInTheCardsRepository()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry(),
            defaults: Defaults([new MemoryRoot("/mem/Flipped", "Personal", null, RepoPath: _root)]));
        await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var f = await h.Memory.AddFactAsync(h.Fact("The kettle fix is commit abc1234.", card: "kettle"),
            ChangeContext.Owner, None);
        Assert.Equal(("git-ref-exists", Args(new { repo = _root, @ref = "abc1234" })), (f.CheckId, f.CheckArgs));
        var loose = await h.Memory.AddFactAsync(h.Fact("Another fix is commit abc1234."), ChangeContext.Owner, None);
        Assert.Null(loose.CheckId);
    }

    [Fact]
    public async Task Backfill_DryRunCounts_WriteOwnerOnly_KeepsNamedChecks_SecondRunAssignsNothing()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry(), defaults: Defaults());
        var (a, b) = (Touch("a.md"), Touch("b.md"));
        var one = await h.Memory.AddFactAsync(h.Fact($"Notes in `{a}`."), ChangeContext.Owner, None);
        var other = await h.Memory.AddFactAsync(h.Fact($"Old notes in `{b}`."), ChangeContext.Owner, None);
        var named = await h.Memory.AddFactAsync(
            h.Fact($"Notes `{a}` say x.") with
            {
                CheckId = "file-contains",
                CheckArgs = Args(new { path = a, text = "x" })
            },
            ChangeContext.Owner, None);
        await h.Memory.AddFactAsync(h.Fact($"`{a}` and `{b}`."), ChangeContext.Owner, None);
        await h.Memory.AddFactAsync(h.Fact("Nothing cited."), ChangeContext.Owner, None);
        await h.Memory.AddFactAsync(h.Fact($"Bare {b}."), ChangeContext.Owner, None);
        var retired = await h.Memory.AddFactAsync(h.Fact($"Retired, in `{a}`."), ChangeContext.Owner, None);
        // the facts as stored before default checks: none but the named one
        await h.ExecAsync("UPDATE mem_Fact SET CheckId = NULL, CheckArgs = NULL WHERE CheckId = 'file-exists'");
        await h.Memory.RetireFactAsync(new FactRef(retired.Id), "gone", ChangeContext.Owner, None);

        var dry = await h.Memory.BackfillChecksAsync(false, ChangeContext.Hub, None);
        Assert.Equal((false, 5, 2, 0, 0), (dry.Written, dry.Facts, dry.FileExists, dry.GitRefExists, dry.Assigned));
        Assert.Equal(
            [(DefaultChecks.NoCitation, 1), (DefaultChecks.PathNotInBackticks, 1), (DefaultChecks.SeveralCitations, 1)],
            dry.Skipped);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(one.Id), None)).CheckId);

        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.BackfillChecksAsync(true, ChangeContext.Hub, None));

        var done = await h.Memory.BackfillChecksAsync(true, ChangeContext.Owner, None);
        Assert.Equal((true, 5, 2, 2), (done.Written, done.Facts, done.FileExists, done.Assigned));
        Assert.Equal(("file-exists", Args(new { path = a })),
            await h.Memory.GetFactAsync(new FactRef(one.Id), None) is var v ? (v.CheckId, v.CheckArgs) : default);
        Assert.Equal("file-exists", (await h.Memory.GetFactAsync(new FactRef(other.Id), None)).CheckId);
        Assert.Equal(("file-contains", Args(new { path = a, text = "x" })),
            await h.Memory.GetFactAsync(new FactRef(named.Id), None) is var n ? (n.CheckId, n.CheckArgs) : default);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(retired.Id), None)).CheckId);

        var again = await h.Memory.BackfillChecksAsync(true, ChangeContext.Owner, None);
        Assert.Equal((3, 0, 0), (again.Facts, again.FileExists, again.Assigned));
    }

    [Fact]
    public async Task Backfill_CardFact_UsesItsCardsRepository()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry(),
            defaults: Defaults([new MemoryRoot("/mem/Flipped", "Personal", null, RepoPath: _root)]));
        var (_, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var f = await h.Memory.AddFactAsync(h.Fact("Fixed in commit abc1234."), ChangeContext.Owner, None);
        await h.ShowInCardAsync(card, f.Id);
        var dry = await h.Memory.BackfillChecksAsync(false, ChangeContext.Hub, None);
        Assert.Equal((1, 1, 0), (dry.Facts, dry.GitRefExists, dry.FileExists));
    }

    /// <summary>One idempotency key on every batch would make the writer answer batches 2..N with batch 1's stored result.</summary>
    [Fact]
    public async Task Backfill_MoreThanOneBatch_WithAKeyedContext_WritesEveryFact()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry(), defaults: Defaults());
        var a = Touch("a.md");
        await h.Memory.AddFactAsync(h.Fact($"The note is in `{a}`."), ChangeContext.Owner,
            TestContext.Current.CancellationToken);
        // 1,000 more rows of that fact: one over two batches of 500
        var columns = await h.TextAsync(
            "SELECT group_concat('\"' || name || '\"') FROM pragma_table_info('mem_Fact') WHERE name <> 'Id'");
        await h.ExecAsync($"INSERT INTO mem_Fact ({columns}) WITH RECURSIVE n(i) AS "
                          + $"(SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 1000) SELECT {columns} FROM mem_Fact, n");
        await h.ExecAsync("UPDATE mem_Fact SET CheckId = NULL, CheckArgs = NULL");

        var done = await h.Memory.BackfillChecksAsync(true,
            ChangeContext.Owner with { IdempotencyKey = "cli-write-1098" }, TestContext.Current.CancellationToken);

        Assert.Equal((1001, 1001), (done.FileExists, done.Assigned));
        Assert.Equal("0", await h.TextAsync("SELECT CAST(count(*) AS TEXT) FROM mem_Fact WHERE CheckId IS NULL"));
    }

    [Fact]
    public async Task FileExists_ADirectoryAtThePath_DidNotRun_NotStale()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        var dir = Directory.CreateDirectory(Path.Combine(_root, "AgentsHub.Memory")).FullName;
        var f = await h.Memory.AddFactAsync(
            h.Fact("The module folder.") with { CheckId = "file-exists", CheckArgs = Args(new { path = dir }) },
            ChangeContext.Owner, None);
        var outcome =
            await new CheckService(h.Memory, Registry(), h.Time).RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub,
                None);
        Assert.Equal((false, false), (outcome.Ran, outcome.Holds));
        Assert.False((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).IsStale);
    }

    private sealed class Refs : IGitRefs
    {
        public HashSet<string> Known { get; } = ["abc1234"];

        public Task<bool> RefExistsAsync(string repoPath, string gitRef, CancellationToken ct)
        {
            return Task.FromResult(Known.Contains(gitRef));
        }
    }

    private sealed class UnresolvableRegistry : ICheckRegistry
    {
        public IReadOnlyList<string> Ids => throw new RefusedException("checks cannot run on this hub");

        public ICheck? Find(string id)
        {
            throw new RefusedException("checks cannot run on this hub");
        }
    }

    private sealed class Undo(Action undo) : IDisposable
    {
        public void Dispose()
        {
            undo();
        }
    }

    private sealed class TimesOut : IGraphParser
    {
        public string Name => "times-out";

        public bool Accepts(string path)
        {
            return true;
        }

        public ParseResult Parse(ParseInput input)
        {
            throw new RegexMatchTimeoutException();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProposeAsync_CitationParseOutOfTime_SkippedAndSaysSo(bool paths)
    {
        var defaults = paths
            ? new DefaultChecks(Registry(), paths: new TimesOut())
            : new DefaultChecks(Registry(), commits: new TimesOut());
        var proposal = await defaults.ProposeAsync($"`{Touch("a.cs")}` since commit abc1234.", null, null, _root, None);
        Assert.Equal(DefaultChecks.CitationsOutOfTime, proposal.Outcome);
    }
}