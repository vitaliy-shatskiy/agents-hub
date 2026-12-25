using System.Diagnostics.CodeAnalysis;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    private const string Boiler = "The boiler runs at 60 degrees.";
    private const string Filter = "The filter is changed in spring.";
    private static readonly Dictionary<string, string> Contoso = new() { ["Contoso"] = "Acme" };

    private Task CheckAsync(long factId, string kind)
    {
        return _db.Writer.WriteAsync(ChangeContext.Owner, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            var f = await db.Facts.SingleAsync(x => x.Id == factId, ct);
            (f.Kind, f.CheckId, f.CheckArgs, f.VerifiedAt) =
                (kind, "file-exists", $"{{\"path\":\"/checks/{kind}\"}}", s.Now);
            await db.SaveChangesAsync(ct);
            return 0;
        }, None);
    }

    private Task<Fact> FactAsync(long id)
    {
        return ReadAsync(db => db.Facts.SingleAsync(f => f.Id == id));
    }

    private Task<long> CardOrgAsync(string path)
    {
        var real = RealPaths.Resolve(path);
        return ReadAsync(db => db.Cards.Where(c => c.RealPath == real).Select(c => c.OrgId).SingleAsync());
    }

    private async Task<List<Fact>> CardAsync(string path, params string[] facts)
    {
        File.WriteAllText(path, CardText(Path.GetFileNameWithoutExtension(path), string.Join("\n\n", facts)));
        await ImportAsync();
        return await FactsInFileOrderAsync(RealPaths.Resolve(path));
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class UnreadInputs : ImportTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task IndexUnreadable_WorkCardKeepsItsOrganisation_Reported(bool locked)
        {
            await StartAsync(Contoso);
            var path = Path.Combine(Personal, "tunnel.md");
            File.WriteAllText(path, CardText("tunnel", "Use port 8443."));
            var index = Path.Combine(Personal, "MEMORY.md");
            File.AppendAllText(index, "- [Tunnel](tunnel.md) — access to Contoso\n");
            await ImportAsync();
            await AssertWholeCardIsWorkAsync(path);

            MemoryImportReport r;
            if (locked)
            {
                using (new FileStream(index, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    r = await ImportAsync();
                }
            }
            else
            {
                File.AppendAllBytes(index, [0x2D, 0x20, 0xFF, 0xFE, 0x0A]);
                r = await ImportAsync();
            }

            await AssertWholeCardIsWorkAsync(path);
            Assert.Contains(r.Unreadable, u => string.Equals(u.Path, index, StringComparison.OrdinalIgnoreCase));
            Assert.Contains(RealPaths.Resolve(path), r.OrgsHeld);
        }

        [Fact]
        public async Task IndexUnreadable_NewCard_IsWork_LoweredOnlyOnceEveryInputIsRead()
        {
            await StartAsync(Contoso);
            var path = Path.Combine(Personal, "tunnel.md");
            File.WriteAllText(path, CardText("tunnel", "Use port 8443."));
            var index = Path.Combine(Personal, "MEMORY.md");
            File.AppendAllText(index, "- [Tunnel](tunnel.md) — the tunnel\n");
            MemoryImportReport r;
            using (new FileStream(index, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                r = await ImportAsync();
            }

            Assert.Equal(_work, await CardOrgAsync(path));
            Assert.Contains(RealPaths.Resolve(path), r.OrgsHeld);

            r = await ImportAsync();
            Assert.Empty(r.OrgsHeld);
            Assert.Equal(_personal, await CardOrgAsync(path));
            Assert.All(await FactsInFileOrderAsync(RealPaths.Resolve(path)), f => Assert.Equal(_personal, f.OrgId));
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task DirectoryUnlistable_CardSeenUnderAnotherName_KeepsItsOrganisation()
        {
            await StartAsync(Contoso);
            var drive = Directory.CreateDirectory(Path.Combine(_tree, "drive")).FullName;
            var path = Path.Combine(drive, "tunnel.md");
            File.WriteAllText(path, CardText("tunnel", "Use port 8443."));
            var hop = Directory.CreateDirectory(Path.Combine(_tree, "hop")).FullName;
            TestLinks.Junction(Path.Combine(hop, "inner"), drive);
            TestLinks.Junction(Path.Combine(Personal, "contoso"), hop);
            TestLinks.Junction(Path.Combine(Personal, "plain"), drive);
            await ImportAsync();
            var real = RealPaths.Resolve(path);
            Assert.Equal(["contoso/inner/tunnel.md"], await ShownAsAsync(real));
            Assert.Equal(_work, await CardOrgAsync(path));

            var undo = DenyListing(hop);
            try
            {
                if (CanList(hop))
                    Assert.Skip("this account lists a directory it is denied (root, or backup rights)");
                var r = await ImportAsync();
                Assert.Contains(r.Unreadable, u => u.Path.EndsWith("contoso", StringComparison.OrdinalIgnoreCase));
                Assert.Equal(_work, await CardOrgAsync(path));
                Assert.All(await FactsInFileOrderAsync(real), f => Assert.Equal(_work, f.OrgId));
                Assert.All(
                    await ReadAsync(db =>
                        (from v in db.CardVisibilities
                         join c in db.Cards on v.CardId equals c.Id
                         where c.RealPath == real
                         select v).ToListAsync()), v => Assert.Equal(_work, v.OrgId));
                Assert.Contains(real, r.OrgsHeld);
            }
            finally
            {
                undo();
            }
        }

        [Trait("Category", "Integration")]
        [Fact]
        public async Task RootAbsent_CardItSharesWithAPersonalRoot_StaysWork()
        {
            await StartAsync();
            TestLinks.Junction(Path.Combine(Work, "shared-notes"), Path.Combine(Personal, "notes"));
            await ImportAsync();
            var path = Path.Combine(Personal, "notes", "dup.md");
            Assert.Equal(_work, await CardOrgAsync(path));
            var away = Work + "-away";
            Directory.Move(Work, away);
            try
            {
                var r = await ImportAsync();
                Assert.Equal(_work, await CardOrgAsync(path));
                Assert.All(await FactsInFileOrderAsync(RealPaths.Resolve(path)), f => Assert.Equal(_work, f.OrgId));
                Assert.Contains(RealPaths.Resolve(path), r.OrgsHeld);
            }
            finally
            {
                Directory.Move(away, Work);
            }
        }

        [Fact]
        public async Task SharedFact_OneHolderTurnsWork_ItsNewWorkFactCarriesStaleMarkAndCheck()
        {
            await StartAsync();
            var p1 = Path.Combine(Personal, "tea-a.md");
            var p2 = Path.Combine(Personal, "tea-b.md");
            File.WriteAllText(p1, CardText("tea-a", "The tea is green."));
            File.WriteAllText(p2, CardText("tea-b", "The tea is green."));
            await ImportAsync();
            var shared = Assert.Single(await FactsInFileOrderAsync(RealPaths.Resolve(p1)));
            Assert.Equal(shared.Id, Assert.Single(await FactsInFileOrderAsync(RealPaths.Resolve(p2))).Id);
            await CheckAsync(shared.Id, "tea");
            await _memory.MarkStaleAsync([shared.Id], "check file-exists: /checks/tea is gone", ChangeContext.Hub,
                None);
            var marked = await FactAsync(shared.Id);

            File.WriteAllText(p2, CardText("tea-b", "# Contoso kitchen\n\nThe tea is green."));
            Terms = new WorkTermMatcher(Contoso);
            await ImportAsync();
            var work = Assert.Single(await FactsInFileOrderAsync(RealPaths.Resolve(p2)));
            Assert.NotEqual(shared.Id, work.Id);
            Assert.Equal(_work, work.OrgId);
            Assert.Equal(
                (marked.IsStale, marked.StaleReason, marked.StaleAt, marked.Kind, marked.CheckId, marked.CheckArgs,
                    marked.VerifiedAt),
                (work.IsStale, work.StaleReason, work.StaleAt, work.Kind, work.CheckId, work.CheckArgs,
                    work.VerifiedAt));
            var personal = await FactAsync(shared.Id);
            Assert.Equal((_personal, true, (DateTimeOffset?)null),
                (personal.OrgId, personal.IsStale, personal.ValidTo));
        }

        [Fact]
        public async Task DeleteAndEditInOneGap_TheEditPairsWithItsOwnFact_TheDeletedOneKeepsItsCheck()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "boiler.md");
            var before = await CardAsync(path, Boiler, "The spare key is under the mat.",
                "The valve is behind the panel.", Filter);
            await CheckAsync(before[1].Id, "key");

            var after = await CardAsync(path, Boiler, "The valve sits behind the panel.", Filter);
            Assert.Equal([before[0].Id, before[3].Id], [after[0].Id, after[2].Id]);
            var edited = after[1];
            Assert.Equal((before[2].Id, null, null), (edited.SupersedesId, edited.CheckId, edited.Kind));
            var deleted = await FactAsync(before[1].Id);
            Assert.Equal(("re-imported", "file-exists"), (deleted.RetireReason, deleted.CheckId));
            Assert.Equal(0, await ReadAsync(db => db.Facts.CountAsync(f => f.SupersedesId == before[1].Id)));
            Assert.Equal(File.ReadAllText(path), await RenderFromDbAsync(RealPaths.Resolve(path)));
        }

        [Fact]
        public async Task TwoSimilarFactsSwappedAndEdited_EachPairsWithItsOwn()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "ports.md");
            var before = await CardAsync(path, Boiler, "Port 8443 serves the tunnel.",
                "Port 8080 serves the admin page.", Filter);
            await CheckAsync(before[1].Id, "tunnel");
            await CheckAsync(before[2].Id, "admin");

            var after = await CardAsync(path, Boiler, "Port 8080 serves the admin console.",
                "Port 8443 serves the VPN tunnel.", Filter);
            Assert.Equal((before[2].Id, "admin"), (after[1].SupersedesId, after[1].Kind));
            Assert.Equal((before[1].Id, "tunnel"), (after[2].SupersedesId, after[2].Kind));
        }

        [Fact]
        public async Task MovedAndEditedFact_PairsWithItsOwn_TakesItsCheck()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "moved.md");
            var before = await CardAsync(path, Boiler, "The spare key is under the blue mat.",
                "The valve is behind the panel.", Filter);
            await CheckAsync(before[1].Id, "key");

            var after = await CardAsync(path, Boiler, "The valve is behind the panel.", Filter,
                "The spare key is under the red mat.");
            Assert.Equal([before[0].Id, before[2].Id, before[3].Id], after.Take(3).Select(f => f.Id));
            Assert.Equal((before[1].Id, "key", "file-exists"),
                (after[3].SupersedesId, after[3].Kind, after[3].CheckId));
        }

        [Fact]
        public async Task RewrittenFactNextToAnEditedOne_NoEvidence_NothingInherited()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "rewrite.md");
            var before = await CardAsync(path, Boiler, "The spare key is under the mat.",
                "The valve is behind the panel.", Filter);
            await CheckAsync(before[1].Id, "key");

            var after = await CardAsync(path, Boiler, "Bleed the radiators in autumn.",
                "The valve sits behind the panel.", Filter);
            Assert.Equal(((long?)null, (string?)null), (after[1].SupersedesId, after[1].CheckId));
            Assert.Equal(before[2].Id, after[2].SupersedesId);
            Assert.Equal("re-imported", (await FactAsync(before[1].Id)).RetireReason);
        }

        [Fact]
        public async Task DuplicateTextsInOneCard_OneEdited_TheSharedFactLivesWithItsCheck()
        {
            await StartAsync();
            var path = Path.Combine(Personal, "twice.md");
            var before = await CardAsync(path, Boiler, "Descale the kettle monthly.", "Descale the kettle monthly.",
                Filter);
            Assert.Equal(before[1].Id, before[2].Id);
            await CheckAsync(before[1].Id, "kettle");

            var after = await CardAsync(path, Boiler, "Descale the kettle monthly.", "Descale the kettle weekly.",
                Filter);
            Assert.Equal(before[1].Id, after[1].Id);
            var kept = await FactAsync(before[1].Id);
            Assert.Equal(((DateTimeOffset?)null, "file-exists"), (kept.ValidTo, kept.CheckId));
            Assert.Equal(((long?)null, (string?)null), (after[2].SupersedesId, after[2].CheckId));
            Assert.Equal(File.ReadAllText(path), await RenderFromDbAsync(RealPaths.Resolve(path)));
        }
    }
}