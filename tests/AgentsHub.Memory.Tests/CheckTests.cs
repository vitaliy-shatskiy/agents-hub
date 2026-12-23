using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentsHub.Graph.Indexing;
using AgentsHub.Memory.Freshness;

namespace AgentsHub.Memory.Tests;

public sealed class CheckTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly FakeRefs _refs = new();
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-checks-").FullName;

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    private CheckRegistry Registry()
    {
        return new CheckRegistry([_root], _refs);
    }

    private string File(string name, string text)
    {
        var p = Path.Combine(_root, name);
        System.IO.File.WriteAllText(p, text);
        return p;
    }

    private static string Args(object o)
    {
        return JsonSerializer.Serialize(o);
    }

    private static string Sha(string text)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private async Task<CheckOutcome> RunAsync(string id, string args)
    {
        return await Registry().Find(id)!.RunAsync(args, None);
    }

    [Fact]
    public async Task FileExists_HoldsAndFails()
    {
        var p = File("a.txt", "x");
        Assert.True((await RunAsync("file-exists", Args(new { path = p }))).Holds);
        System.IO.File.Delete(p);
        Assert.False((await RunAsync("file-exists", Args(new { path = p }))).Holds);
    }

    [Fact]
    public async Task FileContains_HoldsAndFails_Literally()
    {
        var p = File("a.txt", "port = 5000 (a.b)");
        Assert.True((await RunAsync("file-contains", Args(new { path = p, text = "(a.b)" }))).Holds);
        Assert.False((await RunAsync("file-contains", Args(new { path = p, text = "PORT" }))).Holds);
        Assert.False((await RunAsync("file-contains", Args(new { path = Path.Combine(_root, "none.txt"), text = "x" })))
            .Holds);
    }

    [Fact]
    public async Task FileHash_HoldsAndFails()
    {
        var p = File("a.txt", "one");
        Assert.True((await RunAsync("file-hash", Args(new { path = p, sha256 = Sha("one") }))).Holds);
        File("a.txt", "two");
        Assert.False((await RunAsync("file-hash", Args(new { path = p, sha256 = Sha("one") }))).Holds);
    }

    [Fact]
    public async Task GitRefExists_HoldsAndFails()
    {
        _refs.Refs.Add("main");
        Assert.True((await RunAsync("git-ref-exists", Args(new { repo = _root, @ref = "main" }))).Holds);
        Assert.False((await RunAsync("git-ref-exists", Args(new { repo = _root, @ref = "gone" }))).Holds);
    }

    [Fact]
    public void Registry_KnowsTheFourKinds_AndNoOther()
    {
        Assert.Equal(["file-contains", "file-exists", "file-hash", "git-ref-exists"], Registry().Ids);
        Assert.Null(Registry().Find("rm -rf /"));
    }

    [Theory]
    [InlineData("file-exists", null)]
    [InlineData("file-exists", "not json")]
    [InlineData("file-exists", "[1]")]
    [InlineData("file-exists", "{}")]
    [InlineData("file-exists", "{\"path\": 3}")]
    [InlineData("file-exists", "{\"path\": \"/x\", \"cmd\": \"rm\"}")]
    [InlineData("file-contains", "{\"path\": \"/x\"}")]
    [InlineData("file-hash", "{\"path\": \"/x\", \"sha256\": \"ABC\"}")]
    [InlineData("git-ref-exists", "{\"repo\": \"/x\"}")]
    public void BadArgs_Refused(string id, string? args)
    {
        Assert.NotNull(Registry().Find(id)!.Validate(args));
    }

    private string? Validate(string path)
    {
        return Registry().Find("file-exists")!.Validate(Args(new { path }));
    }

    [Fact]
    public async Task PathOutsideRoots_Refused()
    {
        var outside = Path.Combine(Path.GetTempPath(), "aghub-outside-" + Guid.NewGuid().ToString("N"), "x.txt");
        Assert.Null(Validate(Path.Combine(_root, "a.txt")));
        Assert.Null(Validate(Path.Combine(_root, "sub", "deeper", "a.txt")));
        Assert.Null(Validate(_root));
        Assert.Contains("outside", Validate(outside), StringComparison.Ordinal);
        Assert.Contains("outside", Validate(Path.Combine(_root, "..", "x.txt")),
            StringComparison.Ordinal);
        Assert.Contains("outside", Validate(Path.Combine(_root, "sub", "..", "..", "x.txt")), StringComparison.Ordinal);
        Assert.Contains("outside", Validate(_root + "-evil" + Path.DirectorySeparatorChar + "x.txt"),
            StringComparison.Ordinal);
        Assert.Contains("outside", Validate(_root + "-evil"), StringComparison.Ordinal);
        Assert.Contains("full path", Validate("relative.txt"), StringComparison.Ordinal);
        Assert.Contains("full path", Validate(Path.Combine("sub", "x.txt")), StringComparison.Ordinal);
        Assert.Contains("outside",
            Registry().Find("git-ref-exists")!.Validate(
                Args(new { repo = Path.GetDirectoryName(_root)!, @ref = "main" })), StringComparison.Ordinal);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Registry().Find("file-exists")!.RunAsync(Args(new { path = outside }), None));
    }

    [Fact]
    public void RootsAndArguments_Edges()
    {
        Assert.Throws<ArgumentException>(() => new CheckRegistry(["relative-root"], _refs));
        var withSeparator = new CheckRegistry([_root + Path.DirectorySeparatorChar], _refs).Find("file-exists")!;
        Assert.Null(withSeparator.Validate(Args(new
        { path = _root })));
        Assert.Contains("twice",
            Registry().Find("file-exists")!.Validate(
                $"{{\"path\": \"{Path.Combine(_root, "a").Replace("\\", "\\\\", StringComparison.Ordinal)}\", \"path\": \"/x\"}}"),
            StringComparison.Ordinal);
        Assert.Contains("full path", Validate(_root + "\0x"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FileContains_HugeFile_FailsWithoutReading()
    {
        var p = Path.Combine(_root, "huge.bin");
        using (var f = System.IO.File.Create(p))
        {
            f.SetLength(17L * 1024 * 1024);
        }

        var outcome = await RunAsync("file-contains", Args(new { path = p, text = "x" }));
        Assert.False(outcome.Holds);
        Assert.Contains("larger than", outcome.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunChecksJob_BadArguments_AreAFailedOutcome()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        var job = new RunChecksJob(new CheckService(h.Memory, Registry(), h.Time));
        Assert.False((await job.RunAsync("not json", None)).Ok);
        Assert.False((await job.RunAsync("[1]", None)).Ok);
        Assert.False((await job.RunAsync("{\"olderThanMinutes\": -3}", None)).Ok);
        Assert.True((await job.RunAsync("{}", None)).Ok);
    }

    [Fact]
    public void PathOutsideRoots_WindowsForms_Refused()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("Windows path forms: rooted but not fully qualified, another drive, UNC, case");
        var drive = Path.GetPathRoot(_root)!;
        var noDrive = _root[drive.Length..];
        Assert.Contains("full path", Validate("\\" + noDrive.TrimStart('\\')),
            StringComparison.Ordinal); // \x: rooted, no drive
        Assert.Contains("full path", Validate("/" + noDrive.Replace('\\', '/')), StringComparison.Ordinal); // /x
        Assert.Contains("full path", Validate(drive[..2] + "x.txt"), StringComparison.Ordinal); // C:x: drive-relative
        var other = char.ToUpperInvariant(drive[0]) == 'Z' ? "Y:\\" : "Z:\\";
        Assert.Contains("outside", Validate(other + noDrive + "\\x.txt"), StringComparison.Ordinal);
        Assert.Contains("outside", Validate("\\\\server\\share\\x.txt"), StringComparison.Ordinal);
        Assert.Null(Validate(_root.ToUpperInvariant() + "\\a.txt"));
    }

    [Fact]
    public void SymbolicLinkInsideARoot_PointingOutside_IsOutside()
    {
        var outside = Directory.CreateTempSubdirectory("aghub-target-").FullName;
        try
        {
            var link = Path.Combine(_root, "escape");
            try
            {
                Directory.CreateSymbolicLink(link, outside);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Assert.Skip($"symbolic links cannot be created here: {ex.Message}");
            }

            Assert.Contains("outside", Validate(Path.Combine(link, "x.txt")), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(outside, true);
        }
    }

    [Fact]
    public async Task UnknownCheckId_Refused()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.AddFactAsync(h.Fact("x") with { CheckId = "shell" }, ChangeContext.Owner, None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.AddFactAsync(
            h.Fact("x") with { CheckId = "file-exists", CheckArgs = Args(new { path = "/etc/passwd" }) },
            ChangeContext.Owner, None));
    }

    [Fact]
    public async Task CheckFails_FactStale_Passes_Verified()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        var p = File("port.txt", "port = 5000");
        var f = await h.Memory.AddFactAsync(
            h.Fact("The hub listens on 5000.") with
            {
                CheckId = "file-contains",
                CheckArgs = Args(new { path = p, text = "5000" })
            },
            ChangeContext.Owner, None);
        var service = new CheckService(h.Memory, Registry(), h.Time);
        Assert.True((await service.RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub, None)).Holds);
        Assert.Equal(h.Time.GetUtcNow(), (await h.Memory.GetFactAsync(new FactRef(f.Id), None)).VerifiedAt);

        File("port.txt", "port = 6000");
        Assert.False((await service.RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub, None)).Holds);
        var stale = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.True(stale.IsStale);
        Assert.StartsWith("check file-contains: ", stale.StaleReason, StringComparison.Ordinal);

        File("port.txt", "port = 5000");
        await service.RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub, None);
        Assert.False((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).IsStale);

        var plain = await h.Memory.AddFactAsync(h.Fact("No check."), ChangeContext.Owner, None);
        await Assert.ThrowsAsync<RefusedException>(() =>
            service.RunCheckAsync(new FactRef(plain.Id), ChangeContext.Hub, None));
    }

    [Fact]
    public async Task PassingCheck_KeepsAStaleMarkAnotherSourceSet_ClearsItsOwn()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        var p = File("a.txt", "x");
        var f = await h.Memory.AddFactAsync(
            h.Fact("The file is there.") with { CheckId = "file-exists", CheckArgs = Args(new { path = p }) },
            ChangeContext.Owner, None);
        var service = new CheckService(h.Memory, Registry(), h.Time);
        await h.Memory.MarkStaleAsync([f.Id], "the cited file changed", ChangeContext.Hub, None);
        Assert.True((await service.RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub, None)).Holds);
        var drifted = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.Equal((true, "the cited file changed", (DateTimeOffset?)h.Time.GetUtcNow()),
            (drifted.IsStale, drifted.StaleReason, drifted.VerifiedAt));

        await h.Memory.MarkVerifiedAsync(f.Id, h.Time.GetUtcNow(), ChangeContext.Owner, None);
        Assert.False((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).IsStale);
        System.IO.File.Delete(p);
        await service.RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub, None);
        Assert.True((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).IsStale);
        File("a.txt", "x");
        await service.RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub, None);
        Assert.False((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).IsStale);
    }

    [Fact]
    public async Task FailingCheck_RunTwiceWithANewDetail_KeepsOneReasonWithTheLatestDetail()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        var p = File("a.txt", "one");
        var f = await h.Memory.AddFactAsync(
            h.Fact("The file is unchanged.") with
            {
                CheckId = "file-hash",
                CheckArgs = Args(new { path = p, sha256 = Sha("one") })
            },
            ChangeContext.Owner, None);
        var service = new CheckService(h.Memory, Registry(), h.Time);
        await h.Memory.MarkStaleAsync([f.Id], "notes/a.md changed", ChangeContext.Hub, None);
        File("a.txt", "two");
        await service.RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub, None);
        var first = await h.Memory.GetFactAsync(new FactRef(f.Id), None);

        File("a.txt", "three");
        h.Time.Advance(TimeSpan.FromHours(1));
        Assert.False((await service.RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub, None)).Holds);

        var second = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.Equal(["notes/a.md changed", $"check file-hash: {p} changed (sha256 {Sha("three")[..12]}...)"],
            second.StaleReason!.Split('\n'));
        Assert.Equal(2, first.StaleReason!.Split('\n').Length);
    }

    [Fact]
    public async Task StaleFromACheck_ACitedFileChangesToo_PassingCheckClearsOnlyItsOwnReason()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        var p = File("a.txt", "x");
        var f = await h.Memory.AddFactAsync(
            h.Fact("The file is there.") with { CheckId = "file-exists", CheckArgs = Args(new { path = p }) },
            ChangeContext.Owner, None);
        var service = new CheckService(h.Memory, Registry(), h.Time);
        System.IO.File.Delete(p);
        await service.RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub, None);
        var first = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.StartsWith("check file-exists: ", first.StaleReason, StringComparison.Ordinal);

        await h.Memory.MarkStaleAsync([f.Id], "notes/a.md changed", ChangeContext.Hub, None);
        var both = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.Equal(first.StaleReason + "\nnotes/a.md changed", both.StaleReason);
        await h.Memory.MarkStaleAsync([f.Id], "notes/a.md changed", ChangeContext.Hub,
            None);
        Assert.Equal(both.Revision, (await h.Memory.GetFactAsync(new FactRef(f.Id), None)).Revision);

        File("a.txt", "x");
        Assert.True((await service.RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub, None)).Holds);
        var after = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.Equal((true, "notes/a.md changed"), (after.IsStale, after.StaleReason));

        await h.Memory.MarkVerifiedAsync(f.Id, h.Time.GetUtcNow(), ChangeContext.Owner, None);
        Assert.Equal((false, (string?)null),
            ((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).IsStale,
                (await h.Memory.GetFactAsync(new FactRef(f.Id), None)).StaleReason));
    }

    [Fact]
    public async Task Merge_KeptFactTakesTheDroppedOnesStaleReasonsAndCheck()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        var p = File("b.txt", "x");
        var keep = await h.Memory.AddFactAsync(h.Fact("The hub listens on 5000."), ChangeContext.Owner, None);
        var drop = await h.Memory.AddFactAsync(
            h.Fact("the hub listens on 5000") with { CheckId = "file-exists", CheckArgs = Args(new { path = p }) },
            ChangeContext.Owner, None);
        await h.Memory.MarkStaleAsync([drop.Id], "notes/hub.md changed", ChangeContext.Hub, None);
        await h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), ChangeContext.Owner, None);
        var kept = await h.Memory.GetFactAsync(new FactRef(keep.Id), None);
        Assert.Equal((true, "notes/hub.md changed", "file-exists"), (kept.IsStale, kept.StaleReason, kept.CheckId));
    }

    [Fact]
    public async Task RunDue_RunsOnlyUnverifiedOrOld_AndTheJobCallsIt()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        var p = File("a.txt", "x");
        var args = Args(new { path = p });
        var a = await h.Memory.AddFactAsync(h.Fact("A.") with { CheckId = "file-exists", CheckArgs = args },
            ChangeContext.Owner, None);
        var b = await h.Memory.AddFactAsync(h.Fact("B.") with { CheckId = "file-exists", CheckArgs = args },
            ChangeContext.Owner, None);
        await h.Memory.AddFactAsync(h.Fact("C."), ChangeContext.Owner, None);
        var service = new CheckService(h.Memory, Registry(), h.Time);
        await service.RunCheckAsync(new FactRef(a.Id), ChangeContext.Hub, None);
        Assert.Equal(new CheckRunCounts(1, 0),
            await service.RunDueAsync(TimeSpan.FromHours(1), ChangeContext.Hub, None));
        h.Time.Advance(TimeSpan.FromHours(2));
        var job = new RunChecksJob(service);
        var outcome = await job.RunAsync(null, None);
        Assert.Equal((true, "2 checks ran"), (outcome.Ok, outcome.Detail));
        Assert.Equal("0 checks ran", (await job.RunAsync("{\"olderThanMinutes\": 600}", None)).Detail);
        Assert.Equal("run-checks", job.Kind);
        Assert.NotEqual(a.Id, b.Id);
    }

    [Fact]
    public async Task CheckThatCannotRun_NeitherStaleNorVerified()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        var f = await h.Memory.AddFactAsync(
            h.Fact("x") with { CheckId = "git-ref-exists", CheckArgs = Args(new { repo = _root, @ref = "main" }) },
            ChangeContext.Owner, None);
        var broken = new CheckService(h.Memory, new CheckRegistry([_root], new ThrowingRefs()), h.Time);
        var outcome = await broken.RunCheckAsync(new FactRef(f.Id), ChangeContext.Hub, None);
        Assert.Equal((false, false), (outcome.Ran, outcome.Holds));
        Assert.Contains("could not run", outcome.Detail, StringComparison.Ordinal);
        var after = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.Equal((false, (string?)null, (DateTimeOffset?)null, f.Revision),
            (after.IsStale, after.StaleReason, after.VerifiedAt, after.Revision));
        Assert.Equal((true, "0 checks ran, 1 could not run"),
            await new RunChecksJob(broken).RunAsync(null, None) is var j ? (j.Ok, j.Detail) : default);
    }

    [Fact]
    public async Task CheckNoLongerRegistered_DidNotRun_NotStale()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: Registry());
        var f = await h.Memory.AddFactAsync(
            h.Fact("x") with { CheckId = "file-exists", CheckArgs = Args(new { path = File("a.txt", "x") }) },
            ChangeContext.Owner, None);
        var outcome =
            await new CheckService(h.Memory, new EmptyRegistry(), h.Time).RunCheckAsync(new FactRef(f.Id),
                ChangeContext.Hub, None);
        Assert.False(outcome.Ran);
        Assert.False((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).IsStale);
    }

    [Fact]
    public async Task GitRefExists_RepositoryMissing_DidNotRun()
    {
        _refs.Refs.Add("main");
        var outcome = await RunAsync("git-ref-exists",
            Args(new { repo = Path.Combine(_root, "gone-repo"), @ref = "main" }));
        Assert.Equal((false, false), (outcome.Ran, outcome.Holds));
    }

    [Fact]
    public async Task FileExists_DirectoriesAboveGoneToo_StillAMissingFile_WhenTheRootIsRead()
    {
        var outcome = await RunAsync("file-exists", Args(new { path = Path.Combine(_root, "wt", "removed", "x.ps1") }));
        Assert.Equal((true, false), (outcome.Ran, outcome.Holds));
        Assert.Contains("is missing", outcome.Detail, StringComparison.Ordinal);
    }

    /// <summary>A file in a directory the account cannot list is "cannot see", never "missing": File.Exists alone says false there.</summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task FileChecks_DirectoryTheAccountCannotRead_DidNotRun()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("an access-denied directory by a Windows deny entry");
        var locked = Directory.CreateDirectory(Path.Combine(_root, "locked")).FullName;
        var present = File(Path.Combine("locked", "present.txt"), "x");
        using (DefaultChecksTests.DenyRead(locked))
        {
            Assert.False(
                System.IO.File.Exists(present));
            foreach (var (id, path) in new[]
                     {
                         ("file-exists", present), ("file-exists", Path.Combine(locked, "absent.txt")),
                         ("file-exists", Path.Combine(locked, "sub", "absent.txt"))
                     })
            {
                var outcome = await Registry().Find(id)!.RunAsync(Args(new { path }), None);
                Assert.Equal((false, false, path), (outcome.Ran, outcome.Holds, path));
            }

            Assert.False((await RunAsync("file-contains", Args(new { path = present, text = "x" }))).Ran);
            Assert.False((await RunAsync("file-hash", Args(new { path = present, sha256 = Sha("x") }))).Ran);
            Assert.False((await RunAsync("git-ref-exists", Args(new { repo = locked, @ref = "main" }))).Ran);
        }

        Assert.True((await RunAsync("file-exists", Args(new { path = present })))
            .Holds);
    }

    private sealed class FakeRefs : IGitRefs
    {
        public HashSet<string> Refs { get; } = [];

        public Task<bool> RefExistsAsync(string repoPath, string gitRef, CancellationToken ct)
        {
            return Task.FromResult(Refs.Contains(gitRef));
        }
    }

    private sealed class EmptyRegistry : ICheckRegistry
    {
        public ICheck? Find(string id)
        {
            return null;
        }

        public IReadOnlyList<string> Ids => [];
    }

    private sealed class ThrowingRefs : IGitRefs
    {
        public Task<bool> RefExistsAsync(string repoPath, string gitRef, CancellationToken ct)
        {
            throw new InvalidOperationException("no git");
        }
    }
}