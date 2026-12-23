using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Whose facts the <c>HubMemory</c> read rpcs show, and a partial import.</summary>
public sealed class MemoryCoreScopeTests : MemoryCoreTestBase
{
    private const string Etiquette = "Run builds with nice on the shared machine.";
    private const string Rollout = "The rollout goes region by region.";

    private Envelope Elsewhere => AgentAt(Path.Combine(Root, "elsewhere"));

    private static async Task<List<string>> ListAsync(MemoryGrpcService m, Envelope from, string org = "",
        string project = "")
    {
        return
        [
            .. (await m.FactList(new FactListRequest { Envelope = from, Org = org, ProjectKey = project }, Call()))
            .Facts.Select(f => f.Text)
        ];
    }

    private static async Task<string> IdAsync(MemoryGrpcService m, string org, string text)
    {
        return (await m.FactList(new FactListRequest { Envelope = AgentAt(""), Org = org }, Call())).Facts
            .Single(f => f.Text == text).DisplayId;
    }

    [Fact]
    public async Task FactList_OutOfAProject_PersonalOnly_AWorkFactInItsProjectOrWithItsOrganisation()
    {
        var s = await StartWithAWorkCardAsync();
        var m = Memory(s);
        const string garden = "The garden hose is in the shed.";
        await m.FactAdd(new FactAddRequest { Envelope = AgentAt(Repo), Type = "project", Text = garden }, Call());

        Assert.Equal([Etiquette, garden], await ListAsync(m, Elsewhere));
        Assert.Equal([Etiquette, garden], await ListAsync(m, AgentAt(Repo)));
        // the work project: its card, and the owner's personal feedback card; never the personal project's own fact
        Assert.Equal([Etiquette, Rollout], await ListAsync(m, AgentAt(WorkRepo)));
        Assert.Equal([Etiquette, Rollout], await ListAsync(m, Elsewhere, project: "WK"));
        Assert.Equal([Rollout], await ListAsync(m, Elsewhere, "Acme"));
        Assert.Equal([Etiquette, garden], await ListAsync(m, AgentAt(WorkRepo), "Personal"));
        await Assert.ThrowsAsync<RefusedException>(() => ListAsync(m, Elsewhere, "Acme", "WK"));
        await Assert.ThrowsAsync<NotFoundException>(() => ListAsync(m, Elsewhere, "Nobody"));
        // every row says whose it is
        Assert.Equal(["Personal", "Acme"],
            (await m.FactList(new FactListRequest { Envelope = AgentAt(WorkRepo) }, Call())).Facts.Select(f => f.Org));
    }

    [Fact]
    public async Task FactShow_AWorkFact_OnlyInsideItsProjectOrWithItsOrganisation_AsOfToo()
    {
        var s = await StartWithAWorkCardAsync();
        var m = Memory(s);
        var work = await IdAsync(m, "Acme", Rollout);
        var feedback = await IdAsync(m, "Personal", Etiquette);
        var garden =
            (await m.FactAdd(
                new FactAddRequest
                { Envelope = AgentAt(Repo), Type = "project", Text = "The garden hose is in the shed." }, Call()))
            .Fact.DisplayId;
        var now = DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds();

        foreach (var from in new[] { Elsewhere, AgentAt(Repo) })
        {
            var hidden = await Assert.ThrowsAsync<NotFoundException>(() =>
                m.FactShow(new FactShowRequest { Envelope = from, Fact = work }, Call()));
            Assert.DoesNotContain("rollout", hidden.Message, StringComparison.OrdinalIgnoreCase);
            await Assert.ThrowsAsync<NotFoundException>(() =>
                m.FactShow(new FactShowRequest { Envelope = from, Fact = work, AsOf = now }, Call()));
            Assert.Equal(Etiquette,
                (await m.FactShow(new FactShowRequest { Envelope = from, Fact = feedback }, Call())).Fact.Text);
        }

        Assert.Equal(Rollout,
            (await m.FactShow(new FactShowRequest { Envelope = AgentAt(WorkRepo), Fact = work }, Call())).Fact.Text);
        Assert.Equal(Rollout,
            (await m.FactShow(new FactShowRequest { Envelope = AgentAt(WorkRepo), Fact = work, AsOf = now }, Call()))
            .Fact.Text);
        Assert.Equal(Rollout,
            (await m.FactShow(new FactShowRequest { Envelope = Elsewhere, Fact = work, Org = "Acme" }, Call())).Fact
            .Text);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            m.FactShow(new FactShowRequest { Envelope = Elsewhere, Fact = work, Org = "Personal" }, Call()));
        // the owner's feedback card is shown, the personal project's fact is not
        Assert.Equal(Etiquette,
            (await m.FactShow(new FactShowRequest { Envelope = AgentAt(WorkRepo), Fact = feedback }, Call())).Fact
            .Text);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            m.FactShow(new FactShowRequest { Envelope = AgentAt(WorkRepo), Fact = garden }, Call()));
        // a fact that does not exist says so, wherever it is asked
        var none = await Assert.ThrowsAsync<NotFoundException>(() =>
            m.FactShow(new FactShowRequest { Envelope = Elsewhere, Fact = "F-999" }, Call()));
        Assert.Equal("F-999 does not exist", none.Message);
    }

    [Fact]
    public async Task FromAWorkProject_APersonalFact_IsReadOnly()
    {
        var s = await StartWithAWorkCardAsync();
        var m = Memory(s);
        var feedback =
            (await m.FactShow(
                new FactShowRequest { Envelope = AgentAt(WorkRepo), Fact = await IdAsync(m, "Personal", Etiquette) },
                Call())).Fact;

        var update = await Assert.ThrowsAsync<RefusedException>(() => m.FactUpdate(
            new FactUpdateRequest
            {
                Envelope = AgentAt(WorkRepo), Fact = feedback.DisplayId, ExpectedRevision = feedback.Revision,
                Kind = "rule"
            }, Call()));
        Assert.Contains("read-only here", update.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<RefusedException>(() =>
            m.FactRetire(new FactRetireRequest { Envelope = AgentAt(WorkRepo), Fact = feedback.DisplayId }, Call()));
        Assert.Equal(feedback,
            (await m.FactShow(new FactShowRequest { Envelope = AgentAt(Repo), Fact = feedback.DisplayId }, Call()))
            .Fact);

        // from its own side it is written as ever
        var kind = await m.FactUpdate(
            new FactUpdateRequest
            {
                Envelope = AgentAt(Repo), Fact = feedback.DisplayId, ExpectedRevision = feedback.Revision, Kind = "rule"
            }, Call());
        Assert.Equal("rule", kind.Fact.Kind);
        await m.FactRetire(new FactRetireRequest { Envelope = Elsewhere, Fact = feedback.DisplayId }, Call());
    }

    [Fact]
    public async Task FactUpdateAndRetire_AFactNotVisibleFromHere_NotFound_NoTextNoPathNoRevisionHint()
    {
        var s = await StartWithAWorkCardAsync();
        var m = Memory(s);
        // a fact of a work card and a work fact of no card
        var inCard =
            (await m.FactShow(
                new FactShowRequest { Envelope = AgentAt(WorkRepo), Fact = await IdAsync(m, "Acme", Rollout) }, Call()))
            .Fact;
        var loose = (await m.FactAdd(
            new FactAddRequest { Envelope = AgentAt(WorkRepo), Type = "project", Text = "Region five is on hold." },
            Call())).Fact;
        var rows = await ScalarAsync("SELECT count(*) FROM log_Change");

        foreach (var fact in new[] { inCard, loose })
            foreach (var from in new[] { Elsewhere, AgentAt(Repo) })
            {
                // the right revision with a patch that changes nothing, a wrong revision, a real change: one answer for all three
                var answers = new List<string>();
                foreach (var update in new[]
                         {
                         new FactUpdateRequest
                         {
                             Envelope = from, Fact = fact.DisplayId, ExpectedRevision = fact.Revision, Kind = fact.Kind
                         },
                         new FactUpdateRequest
                         {
                             Envelope = from, Fact = fact.DisplayId, ExpectedRevision = fact.Revision + 7, Kind = "rule"
                         },
                         new FactUpdateRequest
                         {
                             Envelope = from, Fact = fact.DisplayId, ExpectedRevision = fact.Revision,
                             Text = "Region five is cancelled."
                         }
                     })
                    answers.Add((await Assert.ThrowsAsync<NotFoundException>(() => m.FactUpdate(update, Call()))).Message);
                answers.Add((await Assert.ThrowsAsync<NotFoundException>(() =>
                    m.FactRetire(new FactRetireRequest { Envelope = from, Fact = fact.DisplayId }, Call()))).Message);
                Assert.Single(answers.Distinct());
                Assert.DoesNotContain("region", answers[0], StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("rollout", answers[0], StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Acme", answers[0], StringComparison.Ordinal);
            }

        // nothing was written, and both facts are as they were
        Assert.Equal(rows, await ScalarAsync("SELECT count(*) FROM log_Change"));
        Assert.Equal(inCard,
            (await m.FactShow(new FactShowRequest { Envelope = AgentAt(WorkRepo), Fact = inCard.DisplayId }, Call()))
            .Fact);
        Assert.Equal(loose,
            (await m.FactShow(new FactShowRequest { Envelope = AgentAt(WorkRepo), Fact = loose.DisplayId }, Call()))
            .Fact);

        // from its own project the card-less fact is written as ever
        Assert.Equal("rule",
            (await m.FactUpdate(
                new FactUpdateRequest
                {
                    Envelope = AgentAt(WorkRepo), Fact = loose.DisplayId, ExpectedRevision = loose.Revision,
                    Kind = "rule"
                }, Call())).Fact.Kind);
        await m.FactRetire(new FactRetireRequest { Envelope = AgentAt(WorkRepo), Fact = loose.DisplayId }, Call());
    }

    [Fact]
    public async Task GraphShow_AWorkFactsNodeAndLabel_OnlyInsideItsProjectOrWithItsOrganisation()
    {
        var s = await StartWithAWorkCardAsync();
        var m = Memory(s);
        var work = "fact:" + await IdAsync(m, "Acme", Rollout);
        var feedback = "fact:" + await IdAsync(m, "Personal", Etiquette);
        var garden = "fact:" +
                     (await m.FactAdd(
                         new FactAddRequest
                         { Envelope = AgentAt(Repo), Type = "project", Text = "The garden hose is in the shed." },
                         Call())).Fact.DisplayId;
        // edges no single scope may write over the pipe: written by the module
        var graph = s.GetRequiredService<IGraphService>();
        static NodeRef Fact(string node)
        {
            return new NodeRef(NodeKinds.Fact, node["fact:".Length..]);
        }

        await graph.LinkAsync(Fact(feedback), EdgeKinds.Relates, Fact(work), ChangeContext.Owner, Ct);
        await graph.LinkAsync(Fact(work), EdgeKinds.Relates, Fact(garden), ChangeContext.Owner, Ct);

        async Task<List<string>> SeenAsync(Envelope from, string node, string org = "")
        {
            return
            [
                .. (await m.GraphShow(new GraphShowRequest { Envelope = from, Node = node, Hops = 3, Org = org },
                    Call())).Neighbors.Select(n => n.Node + "=" + n.Label)
            ];
        }

        foreach (var from in new[] { Elsewhere, AgentAt(Repo) })
        {
            Assert.DoesNotContain(await SeenAsync(from, feedback),
                n => n.Contains(work, StringComparison.Ordinal) ||
                     n.Contains("rollout", StringComparison.OrdinalIgnoreCase));
            // the personal fact behind the work fact is not reached through it
            Assert.DoesNotContain(await SeenAsync(from, feedback),
                n => n.StartsWith(garden + "=", StringComparison.Ordinal));
            var hidden = await Assert.ThrowsAsync<NotFoundException>(() => SeenAsync(from, work));
            Assert.Equal($"node {work} does not exist", hidden.Message);
        }

        // inside the work project: the work fact, and of the personal facts only the owner's feedback card's
        Assert.Contains(work + "=" + Rollout, await SeenAsync(AgentAt(WorkRepo), feedback));
        Assert.Contains(feedback + "=" + Etiquette, await SeenAsync(AgentAt(WorkRepo), work));
        Assert.DoesNotContain(await SeenAsync(AgentAt(WorkRepo), work),
            n => n.StartsWith(garden + "=", StringComparison.Ordinal));
        await Assert.ThrowsAsync<NotFoundException>(() => SeenAsync(AgentAt(WorkRepo), garden));
        // the organisation named: its own nodes only
        Assert.DoesNotContain(await SeenAsync(Elsewhere, work, "Acme"),
            n => n.StartsWith(feedback + "=", StringComparison.Ordinal));
        await Assert.ThrowsAsync<NotFoundException>(() => SeenAsync(Elsewhere, work, "Personal"));
    }

    [Fact]
    public async Task FindAll_AnOrganisationNamedInsideAProject_KeepsTheProjectsTasks()
    {
        var s = await StartWithAWorkCardAsync();
        var m = Memory(s);
        var ubt = s.GetRequiredService<IUbtService>();
        var mine =
            (await ubt.CreateTaskAsync(new NewTask("DM", "Write the rollout checklist"), ChangeContext.Owner, Ct))
            .DisplayId;
        var theirs = (await ubt.CreateTaskAsync(new NewTask("WK", "Plan the rollout"), ChangeContext.Owner, Ct))
            .DisplayId;

        async Task<List<string>> FoundAsync(FindAllRequest r)
        {
            return [.. (await m.FindAll(r, Call())).Hits.Select(h => h.Id).Order(StringComparer.Ordinal)];
        }

        var workFact = await IdAsync(m, "Acme", Rollout);

        // the organisation scopes the facts; the tasks stay the cwd's project's
        Assert.Equal(new[] { mine, workFact }.Order(StringComparer.Ordinal),
            await FoundAsync(new FindAllRequest { Envelope = AgentAt(Repo), Query = "rollout", Org = "Acme" }));
        // every project's tasks only when asked for
        Assert.Equal(new[] { mine, theirs, workFact }.Order(StringComparer.Ordinal),
            await FoundAsync(new FindAllRequest
            { Envelope = AgentAt(Repo), Query = "rollout", Org = "Acme", AllProjects = true }));
        await Assert.ThrowsAsync<RefusedException>(() => FoundAsync(new FindAllRequest
        { Envelope = AgentAt(Repo), Query = "rollout", Org = "Acme", ProjectKey = "DM" }));
    }

    [Fact]
    public async Task MemoryImport_OneRootOfTwo_TheOtherIsUnreadAndShowsIt_ANewCardIsWorkUntilACompleteRun()
    {
        var s = await StartWithAWorkCardAsync();
        var m = Memory(s);
        await File.WriteAllTextAsync(Path.Combine(MemoryDir, "garden.md"),
            "---\nname: garden\ndescription: The garden\nmetadata:\n  type: project\n---\n\nThe garden hose is in the shed.\n",
            Ct);
        // the unread work root shows the card through a link, so it may name it by a work term
        var link = Path.Combine(WorkMemoryDir, "home");
        try
        {
            Directory.CreateSymbolicLink(link, MemoryDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"symbolic links cannot be created here ({ex.Message})");
        }

        var partial = await m.MemoryImport(new MemoryImportRequest { Envelope = Owner, Roots = { MemoryDir } }, Call());

        Assert.Equal("Acme", await CardOrgAsync("garden"));
        Assert.Single(partial.OrgsHeld);
        Assert.DoesNotContain("The garden hose is in the shed.", await ListAsync(m, Elsewhere));
        // the card the hub already held is not lowered or raised by it
        Assert.Equal("Personal", await CardOrgAsync("build-etiquette"));

        Directory.Delete(link);
        await m.MemoryImport(new MemoryImportRequest { Envelope = Owner }, Call());
        Assert.Equal("Personal", await CardOrgAsync("garden"));
    }
}
