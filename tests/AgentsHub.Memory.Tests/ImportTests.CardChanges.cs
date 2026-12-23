using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    private Task<string> StateAsync()
    {
        return ReadAsync(async db => string.Join('\n', new[]
        {
            (await db.Facts.OrderBy(f => f.Id).ToListAsync()).Select(f =>
                $"fact {f.Id} {f.OrgId} {f.ValidTo is null} {f.RetireReason} {f.Revision}"),
            (await db.Cards.OrderBy(c => c.Id).ToListAsync()).Select(c =>
                $"card {c.Id} {c.OrgId} {c.ContentHash} {c.Revision}"),
            (await db.CardFacts.OrderBy(x => x.Id).ToListAsync()).Select(x =>
                $"position {x.Id} {x.FactId} {x.IsRemoved} {x.Revision}"),
            (await db.CardVisibilities.OrderBy(v => v.Id).ToListAsync()).Select(v =>
                $"shown {v.Id} {v.IsRemoved} {v.Revision}")
        }.SelectMany(x => x)));
    }

    private Task<List<Fact>> FactsInFileOrderAsync(string realPath)
    {
        return ReadAsync(async db =>
        {
            var card = await db.Cards.SingleAsync(c => c.RealPath == realPath);
            var live = await (from cf in db.CardFacts
                              where cf.CardId == card.Id && !cf.IsRemoved
                              join f in db.Facts on cf.FactId equals f.Id
                              select new { cf.Ordinal, f })
                .ToDictionaryAsync(x => x.Ordinal, x => x.f);
            return StoredCards.Deserialize(card.BodyPlan).Segments
                .Where(s => s.Kind == SegmentKind.FactText && s.Fact is not null)
                .Select(s => live[s.Fact!.Value]).ToList();
        });
    }

    private static bool CanList(string directory)
    {
        try
        {
            return Directory.GetFiles(directory).Length >= 0;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static Action DenyListing(string directory)
    {
        if (OperatingSystem.IsWindows())
            return DenyListingOnWindows(directory);
        var mode = File.GetUnixFileMode(directory);
        SetMode(directory, UnixFileMode.None);
        return () => SetMode(directory, mode);
    }

    private static void SetMode(string directory, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(directory, mode);
    }

    [SupportedOSPlatform("windows")]
    private static Action DenyListingOnWindows(string directory)
    {
        var info = new DirectoryInfo(directory);
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory,
            AccessControlType.Deny);
        var acl = info.GetAccessControl();
        acl.AddAccessRule(rule);
        info.SetAccessControl(acl);
        return () =>
        {
            var now = info.GetAccessControl();
            now.RemoveAccessRule(rule);
            info.SetAccessControl(now);
        };
    }

    private async Task AssertWholeCardIsWorkAsync(string path)
    {
        var real = RealPaths.Resolve(path);
        var card = await ReadAsync(db => db.Cards.SingleAsync(c => c.RealPath == real));
        Assert.Equal(_work, card.OrgId);
        Assert.All(await ReadAsync(db => db.CardFacts.Where(x => x.CardId == card.Id).ToListAsync()),
            x => Assert.Equal(_work, x.OrgId));
        Assert.All(await ReadAsync(db => db.CardVisibilities.Where(v => v.CardId == card.Id).ToListAsync()),
            v => Assert.Equal(_work, v.OrgId));
        Assert.All(
            await ReadAsync(db =>
                (from cf in db.CardFacts
                 where cf.CardId == card.Id
                 join f in db.Facts on cf.FactId equals f.Id
                 select f).ToListAsync()),
            f => Assert.Equal(_work, f.OrgId));
        Assert.All(await ReadAsync(db => db.Facts.Where(f => f.SourceRef == real).ToListAsync()),
            f => Assert.Equal(_work, f.OrgId));
        var name = Path.GetFileName(path);
        var lines =
            await ReadAsync(db => db.IndexLines.Where(l => !l.IsRemoved && l.Files.Contains(name)).ToListAsync());
        Assert.NotEmpty(lines);
        Assert.All(lines, l => Assert.Equal(_work, l.OrgId));
        Assert.Equal(_work, (await _graph.NodeAsync(CardRef(path), None))!.OrgId);
    }

    private sealed class SlowTerms(bool throws) : IWorkTermMatcher
    {
        public string? MatchedOrg(string text)
        {
            return throws ? throw new RegexMatchTimeoutException() : "Acme";
        }

        public WorkTermHit? Match(string text)
        {
            return throws
                ? throw new RegexMatchTimeoutException()
                : new WorkTermHit("Acme", true);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class CardChanges : ImportTests
    {
        [Fact]
        public async Task UnreachableRoot_ReportedUnreadable_ItsCardsStay_NothingWrittenWhenItIsBack()
        {
            await StartAsync();
            await ImportAsync();
            var before = await StateAsync();
            var rows = await LogCountAsync();
            var away = Work + "-away";
            Directory.Move(Work, away);
            try
            {
                var r = await ImportAsync();
                Assert.Contains(r.Unreadable, u => string.Equals(u.Path, Work, StringComparison.OrdinalIgnoreCase));
                Assert.Empty(r.GoneCards);
                Assert.Equal(before, await StateAsync());
                Assert.Empty((await Importer().VerifyAsync(Roots(), None)).GoneCards);
            }
            finally
            {
                Directory.Move(away, Work);
            }

            Assert.Empty((await ImportAsync()).Unreadable);
            Assert.Equal(before, await StateAsync());
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task UnreachableLinkedDirectory_ReportedUnreadable_ItsCardsStay()
        {
            await StartAsync();
            var drive = Directory.CreateDirectory(Path.Combine(_tree, "drive")).FullName;
            File.WriteAllText(Path.Combine(drive, "remote.md"),
                CardText("remote", "The remote drive holds the scans."));
            if (!TryLink(Path.Combine(Personal, "drive"), drive, true))
                Assert.Skip("symbolic links cannot be created here");
            Assert.Equal(9, (await ImportAsync()).Cards);
            var before = await StateAsync();
            var rows = await LogCountAsync();
            Directory.Move(drive, drive + "-away");
            try
            {
                var r = await ImportAsync();
                Assert.Empty(r.GoneCards);
                Assert.Contains(r.Unreadable, u => u.Path.EndsWith("drive", StringComparison.Ordinal));
                Assert.Equal(before, await StateAsync());
            }
            finally
            {
                Directory.Move(drive + "-away", drive);
            }

            Assert.Equal(9, (await ImportAsync()).Cards);
            Assert.Equal(before, await StateAsync());
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task AccessDeniedDirectory_ReportedUnreadable_ItsCardsStay()
        {
            await StartAsync();
            await ImportAsync();
            var before = await StateAsync();
            var notes = Path.Combine(Personal, "notes");
            var undo = DenyListing(notes);
            try
            {
                if (CanList(notes))
                    Assert.Skip("this account lists a directory it is denied (root, or backup rights)");
                var r = await ImportAsync();
                Assert.Empty(r.GoneCards);
                Assert.Contains(r.Unreadable, u => u.Path.EndsWith("notes", StringComparison.Ordinal));
                Assert.Equal(before, await StateAsync());
            }
            finally
            {
                undo();
            }

            File.Delete(Path.Combine(notes, "dup.md"));
            Assert.Single((await ImportAsync()).GoneCards);
        }

        [Fact]
        public async Task EditedCard_UnchangedFactsKeepIdStaleMarkAndVerification_OnlyTheEditedOneIsSuperseded()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "boiler.md");
            File.WriteAllText(path,
                CardText("boiler",
                    "The boiler runs at 60 degrees.\n\nThe valve is behind the panel.\n\nThe filter is changed in spring."));
            await ImportAsync();
            var real = RealPaths.Resolve(path);
            var before = await FactsInFileOrderAsync(real);
            await _memory.MarkStaleAsync([before[0].Id], "the cited file changed", ChangeContext.Hub, None);
            await _memory.MarkVerifiedAsync(before[2].Id, _db.Time.GetUtcNow(), ChangeContext.Owner, None);
            var marked = await FactsInFileOrderAsync(real);

            File.WriteAllText(path, CardText("boiler",
                "The filter is changed in spring.\n\nThe boiler runs at 60 degrees.\n\nThe valve sits behind the panel.\n\nBleed the radiators in autumn."));
            await ImportAsync();
            var after = await FactsInFileOrderAsync(real);
            Assert.Equal([before[2].Id, before[0].Id], [after[0].Id, after[1].Id]);
            Assert.Equal((true, "the cited file changed", marked[0].Revision),
                (after[1].IsStale, after[1].StaleReason, after[1].Revision));
            Assert.Equal((marked[2].VerifiedAt, marked[2].Revision), (after[0].VerifiedAt, after[0].Revision));
            Assert.Null(after[0].ValidTo);
            Assert.Null(after[1].ValidTo);

            Assert.Equal(("The valve sits behind the panel.", (long?)before[1].Id),
                (after[2].Text, after[2].SupersedesId));
            var old = await ReadAsync(db => db.Facts.SingleAsync(f => f.Id == before[1].Id));
            Assert.Equal((true, "superseded"), (old.ValidTo is not null, old.RetireReason));
            Assert.Equal(("Bleed the radiators in autumn.", (long?)null), (after[3].Text, after[3].SupersedesId));
            Assert.Equal(File.ReadAllText(path), await RenderFromDbAsync(real));

            var rows = await LogCountAsync();
            await ImportAsync();
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task EditedCard_FactRemoved_OnlyThatFactRetired()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "boiler.md");
            File.WriteAllText(path,
                CardText("boiler",
                    "The boiler runs at 60 degrees.\n\nThe valve is behind the panel.\n\nThe filter is changed in spring."));
            await ImportAsync();
            var real = RealPaths.Resolve(path);
            var before = await FactsInFileOrderAsync(real);
            File.WriteAllText(path,
                CardText("boiler", "The boiler runs at 60 degrees.\n\nThe filter is changed in spring."));
            await ImportAsync();
            Assert.Equal([before[0].Id, before[2].Id], (await FactsInFileOrderAsync(real)).Select(f => f.Id));
            var gone = await ReadAsync(db => db.Facts.SingleAsync(f => f.Id == before[1].Id));
            Assert.Equal((true, "re-imported"), (gone.ValidTo is not null, gone.RetireReason));
            Assert.Equal(File.ReadAllText(path), await RenderFromDbAsync(real));
        }

        [Fact]
        public async Task HolderOfTheWordingDropsTheFact_FactTakesARemainingHoldersWordingAndSource()
        {
            await StartAsync();
            await ImportAsync();
            var commitStyle = Path.Combine(Personal, "commit-style.md");
            var unlisted = Path.Combine(Personal, "unlisted.md");
            var fact = await ReadAsync(db => db.Facts.SingleAsync(f =>
                f.Text == "Never amend a pushed commit." && f.OrgId == _personal && f.ValidTo == null));
            Assert.Equal(RealPaths.Resolve(commitStyle), fact.SourceRef);
            File.WriteAllText(commitStyle,
                File.ReadAllText(commitStyle)
                    .Replace("Never amend a pushed commit.\n**Why:** others hold the old history.\n\n", "",
                        StringComparison.Ordinal));
            await ImportAsync();
            var now = await ReadAsync(db => db.Facts.SingleAsync(f => f.Id == fact.Id));
            Assert.Equal((null, "never amend a pushed commit", RealPaths.Resolve(unlisted)),
                (now.ValidTo, now.Text, now.SourceRef));
            Assert.Equal(File.ReadAllText(unlisted), await RenderFromDbAsync(RealPaths.Resolve(unlisted)));
            Assert.Equal(File.ReadAllText(commitStyle), await RenderFromDbAsync(RealPaths.Resolve(commitStyle)));
        }

        [Theory]
        [InlineData("tunnel.md", "description: Contoso VPN", "# The tunnel", "the tunnel")] // the description only
        [InlineData("tunnel.md", "description: The tunnel", "## Contoso VPN", "the tunnel")] // a heading only
        [InlineData("contoso-tunnel.md", "description: The tunnel", "# The tunnel", "the tunnel")] // the file name only
        [InlineData("tunnel.md", "description: The tunnel", "# The tunnel", "access to Contoso")] // its index line only
        public async Task WorkTermOutsideTheFacts_WholeCardAndEveryRowOfItAreWork(string file, string description,
            string heading, string hook)
        {
            await StartAsync(new Dictionary<string, string> { ["Contoso"] = "Acme" });
            var path = Path.Combine(Personal, file);
            File.WriteAllText(path,
                $"---\nname: tunnel\n{description}\nmetadata:\n  type: reference\n---\n\n{heading}\n\n- Use port 8443\n");
            File.AppendAllText(Path.Combine(Personal, "MEMORY.md"), $"- [Tunnel]({file}) — {hook}\n");
            var r = await ImportAsync();
            await AssertWholeCardIsWorkAsync(path);
            Assert.Equal(File.ReadAllText(path), await RenderFromDbAsync(RealPaths.Resolve(path)));
            Assert.Empty(r.RoundTripFailures);
            var rows = await LogCountAsync();
            await ImportAsync();
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task PersonalCardBecomesWork_EveryRowOfItMoves_FactIdsKept()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "tunnel.md");
            File.WriteAllText(path, CardText("tunnel", "# Contoso VPN\n\n- Use port 8443\n- Keys rotate on Mondays"));
            File.AppendAllText(Path.Combine(Personal, "MEMORY.md"), "- [Tunnel](tunnel.md) — the tunnel\n");
            await ImportAsync();
            File.WriteAllText(path, CardText("tunnel", "# Contoso VPN\n\n- Use port 8443\n- Keys rotate on Tuesdays"));
            await ImportAsync();
            var real = RealPaths.Resolve(path);
            var before = await FactsInFileOrderAsync(real);
            Assert.All(before, f => Assert.Equal(_personal, f.OrgId));

            Terms = new WorkTermMatcher(new Dictionary<string, string> { ["Contoso"] = "Acme" });
            await ImportAsync();
            await AssertWholeCardIsWorkAsync(path);
            Assert.Equal(before.Select(f => f.Id), (await FactsInFileOrderAsync(real)).Select(f => f.Id));
            Assert.Equal(3,
                await ReadAsync(db =>
                    db.Facts.CountAsync(f => f.SourceRef == real)));
            var rows = await LogCountAsync();
            await ImportAsync();
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task WorkCardSharingAFactWithAPersonalCard_TakesItsOwnWorkFact_ThePersonalOneStays()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "tunnel.md");
            File.WriteAllText(path,
                CardText("tunnel", "# Contoso VPN\n\nCommit subjects describe the diff.", "feedback"));
            await ImportAsync();
            var shared =
                await ReadAsync(db => db.Facts.SingleAsync(f => f.Text == "Commit subjects describe the diff."));
            Terms = new WorkTermMatcher(new Dictionary<string, string> { ["Contoso"] = "Acme" });
            await ImportAsync();
            var facts = await ReadAsync(db =>
                db.Facts.Where(f => f.Text == "Commit subjects describe the diff." && f.ValidTo == null)
                    .OrderBy(f => f.Id).ToListAsync());
            Assert.Equal([(shared.Id, _personal), (facts[^1].Id, _work)], facts.Select(f => (f.Id, f.OrgId)));
            Assert.Equal(_work, (await FactsInFileOrderAsync(RealPaths.Resolve(path))).Single().OrgId);
            Assert.Equal(_personal,
                (await FactsInFileOrderAsync(RealPaths.Resolve(Path.Combine(Personal, "commit-style.md"))))[1].OrgId);
        }

        [Fact]
        public async Task CodeDifferingInCaseOrIndentation_NeverMerged_ProseStillMerges()
        {
            await StartAsync();
            File.WriteAllText(Path.Combine(Personal, "del-a.md"), CardText("del-a",
                "```\ngit branch -d x\n```\n\nKeep the  Branch list short.\n\n```yaml\na:\n  b: 1\n```\n\n`git push -f`\n\nRun `git Fetch` first."));
            File.WriteAllText(Path.Combine(Personal, "del-b.md"), CardText("del-b",
                "```\ngit branch -D x\n```\n\nkeep the branch list short\n\n```yaml\na:\n    b: 1\n```\n\n`git push -F`\n\nrun `git fetch` first"));
            var r = await ImportAsync();
            var merged = Assert.Single(r.Merged,
                m => m.Cards.Any(c => c.EndsWith("del-a.md", StringComparison.Ordinal)));
            Assert.Equal(["del-a.md", "del-b.md"], merged.Cards.Select(Path.GetFileName));
            Assert.Equal(1, await ReadAsync(db => db.Facts.CountAsync(f => f.Text == "Keep the  Branch list short.")));
            Assert.Equal(0, await ReadAsync(db => db.Facts.CountAsync(f => f.Text == "keep the branch list short")));
            Assert.Equal(2, await ReadAsync(db => db.Facts.CountAsync(f => f.Text.Contains("git branch"))));
            Assert.Equal(2, await ReadAsync(db => db.Facts.CountAsync(f => f.Text.Contains("b: 1"))));
            Assert.Equal(2, await ReadAsync(db => db.Facts.CountAsync(f => f.Text.StartsWith("`git push"))));
            Assert.Equal(2, await ReadAsync(db => db.Facts.CountAsync(f => f.Text.Contains("etch` first"))));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ArchivedThroughOneRootLiveThroughAnother_IsLive_WhicheverRootComesFirst(bool workFirst)
        {
            await StartAsync();
            if (!TryLink(Path.Combine(Personal, "archive", "a-vpn.md"), Path.Combine(Work, "vpn.md")))
                Assert.Skip("symbolic links cannot be created here");
            MemoryRoot[] roots = [new(Personal, "Personal", "AA"), new(Work, "Acme", "WW")];
            var r = await ImportAsync(Only(workFirst ? [.. roots.Reverse()] : roots));
            var real = RealPaths.Resolve(Path.Combine(Work, "vpn.md"));
            Assert.False(await ReadAsync(db =>
                db.Cards.Where(c => c.RealPath == real).Select(c => c.IsArchived).SingleAsync()));
            Assert.All(await FactsInFileOrderAsync(real), f => Assert.Null(f.ValidTo));
            Assert.Equal(1, r.ArchivedCards);
            Assert.Equal([real], r.ArchiveConflicts);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task WorkTermSearchOutOfTime_CardIsWork_Reported_RunGoesOn(bool throws)
        {
            await StartAsync();
            var importer = new MemoryImporter(_db.Writer, _db.Reader, _ubt, _graph, new SlowTerms(throws), []);
            var r = await importer.ImportAsync(Roots(), ChangeContext.Owner, None);
            Assert.Equal(new Dictionary<string, int> { ["Acme"] = 8 }, r.CardsPerOrg);
            Assert.Contains(RealPaths.Resolve(Path.Combine(Personal, "kettle.md")), r.WorkTermTimeouts);
            Assert.Equal(0, await ReadAsync(db => db.Facts.CountAsync(f => f.OrgId == _personal)));
            Assert.Equal(0, await ReadAsync(db => db.IndexLines.CountAsync(l => l.OrgId == _personal)));
        }
    }
}