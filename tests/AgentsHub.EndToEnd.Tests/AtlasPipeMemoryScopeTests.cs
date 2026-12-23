using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The memory scope over the pipe's Atlas questions: a caller in project WK sees its organisation's graph and WK's
///     card, never anything of project P2's card. The same questions asked from P2's repository are the positive control.
/// </summary>
public sealed class AtlasPipeMemoryScopeTests(SharedWorld world) : IClassFixture<SharedWorld>
{
    private const string P2 = "P2", Seed = "parser:seed", Plain = "C:/acme/seed.md";

    private MemoryHub _h = null!;
    private string _p2Repo = "", _p2 = "", _wk = "", _folder = "", _card = "", _fact = "";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Card(string slug, string body)
    {
        return $"---\nname: {slug}\ndescription: The {slug} card\nmetadata:\n  type: project\n---\n\n- {body}\n";
    }

    private static NodeRef N(string kind, string key)
    {
        return new NodeRef(kind, key);
    }

    private static NodeRef File(string key)
    {
        return new NodeRef(NodeKinds.File, key);
    }

    private static NodeRef Decision(string key)
    {
        return new NodeRef(NodeKinds.Decision, key);
    }

    private static EdgeDraft E(NodeRef from, string kind, NodeRef to)
    {
        return new EdgeDraft(from, kind, to);
    }

    private async Task SeedAsync()
    {
        var s = await world.GetAsync(BuildAsync, async w =>
        {
            await w.Hub.DisposeAsync();
            TempDirs.DeleteTree(w.P2Repo);
        });
        (_h, _p2Repo, _p2, _wk, _folder, _card, _fact) = (s.Hub, s.P2Repo, s.P2, s.Wk, s.Folder, s.Card, s.Fact);
    }

    internal static async Task<Seeded> BuildAsync()
    {
        var p2Repo = Directory.CreateTempSubdirectory("aghub-p2repo-").FullName;
        var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Projects = [new NewProject(MemoryHub.WorkOrg, DataClass.Work, P2, "Second project", p2Repo)],
            ExtraRoots = [new ExtraRoot("second", MemoryHub.WorkOrg, P2)],
            Cards = new Dictionary<string, IReadOnlyList<(string, string)>>
            {
                ["second"] = [("p2-notes.md", Card("p2-plan", "The P2 secret plan is green."))],
                ["work"] = [("wk-notes.md", Card("wk-plan", "The WK rollout goes by region."))]
            }
        });
        try
        {
            var s = h.Services;
            var acme = (await s.GetRequiredService<IUbtService>().OrgsAsync(Ct))
                .Single(o => o.Name == MemoryHub.WorkOrg).Id;
            var reader = s.GetRequiredService<HubReader>();
            var paths = (await reader.ReadAsync<MemoryDbContext, List<(string Slug, string RealPath)>>(async (db, c) =>
                    (await db.Cards.Select(k => new { k.Slug, k.RealPath }).ToListAsync(c))
                    .Select(k => (k.Slug, k.RealPath)).ToList(), Ct))
                .ToDictionary(k => k.Slug, k => k.RealPath);
            var (p2, wk) = (CardFingerprinter.NodeKey(paths["p2-plan"]), CardFingerprinter.NodeKey(paths["wk-plan"]));
            var folder = p2[..p2.LastIndexOf('/')];
            var card = MemoryImporter.CardNode(paths["p2-plan"]);
            var memory = s.GetRequiredService<IMemoryService>();
            FactView? secret = null;
            foreach (var id in await reader.ReadAsync<MemoryDbContext, List<long>>(
                         (db, c) => db.Facts.Select(f => f.Id).ToListAsync(c), Ct))
                if (await memory.GetFactAsync(new FactRef(id), Ct) is { } f &&
                    f.Text.Contains("P2 secret", StringComparison.Ordinal))
                    secret = f;
            var fact = N(NodeKinds.Fact, secret!.DisplayId);
            var graph = s.GetRequiredService<IGraphService>();
            Assert.NotNull(await graph.NodeAsync(card, Ct));
            Assert.NotNull(await graph.NodeAsync(fact, Ct));
            var (brew, d1, hook, a) = (N(NodeKinds.Skill, "brew"), Decision("acme@D1"), N(NodeKinds.Hook, "Stop:acme"),
                N(NodeKinds.Script, "C:/acme/a.js"));
            // parsed from P2's card: edges between nodes that are no memory
            await graph.ReplaceEdgesAsync(acme, Seed, p2,
                [
                    E(brew, EdgeKinds.Names, N(NodeKinds.Agent, "secret-agent")),
                    E(File("C:/acme/src/x.cs"), EdgeKinds.Cites, d1),
                    E(a, EdgeKinds.Runs, N(NodeKinds.Script, "C:/acme/deep.js")),
                    E(File(folder + "/plain.md"), EdgeKinds.Cites, Decision("acme@D7"))
                ],
                ChangeContext.Owner, Ct);
            // parsed from a plain file: the card's file, its card node and its fact as ends, beside what the caller may see
            await graph.ReplaceEdgesAsync(acme, Seed, Plain,
                [
                    E(brew, EdgeKinds.Names, N(NodeKinds.Agent, "barista")), E(brew, EdgeKinds.References, File(p2)),
                    E(brew, EdgeKinds.References, card),
                    E(brew, EdgeKinds.References, fact), E(File(p2), EdgeKinds.Cites, d1),
                    E(card, EdgeKinds.LinksTo, d1), E(fact, EdgeKinds.Cites, d1),
                    E(hook, EdgeKinds.Runs, a), E(hook, EdgeKinds.Runs, File(p2)),
                    E(File(p2), EdgeKinds.Runs, N(NodeKinds.Script, "C:/acme/beyond.js")),
                    E(File(p2), EdgeKinds.Implements, brew), E(File(p2), EdgeKinds.Cites, Decision("p2@D9")),
                    E(File(folder + "/open.md"), EdgeKinds.References, N(NodeKinds.Repo, folder)),
                    E(File(folder + "/open.md"), EdgeKinds.Cites, d1)
                ],
                ChangeContext.Owner, Ct);
            await graph.ReplaceEdgesAsync(acme, Seed, wk,
                [E(File(wk), EdgeKinds.Cites, d1), E(File(wk), EdgeKinds.Implements, brew)], ChangeContext.Owner, Ct);
            return new Seeded(h, p2Repo, p2, wk, folder, card.ToString(), fact.ToString());
        }
        catch
        {
            await h.DisposeAsync();
            TempDirs.DeleteTree(p2Repo);
            throw;
        }
    }

    private Task<AtlasReply> Ask(string question, string subject, bool fromP2 = false)
    {
        return _h.Services.GetRequiredService<MemoryGrpcService>().Atlas(new AtlasRequest
        {
            Envelope = new Envelope
            { Agent = "codex", Session = "s-atlas", Cwd = fromP2 ? _p2Repo : _h.Root("work-repo") },
            Question = question, Subject = subject
        }, new ReplayCallContext("test", Ct));
    }

    /// <summary>The answer's table rows as written.</summary>
    private static List<string> Rows(AtlasReply reply)
    {
        return
        [
            .. reply.Text.Split('\n').SkipWhile(l => !l.Contains("]{", StringComparison.Ordinal)).Skip(1)
                .TakeWhile(l => l.StartsWith("  ", StringComparison.Ordinal))
        ];
    }

    private void Clean(AtlasReply reply, string read)
    {
        foreach (var word in new[]
                     { "p2-notes", "secret", "deep.js", "beyond.js", "x.cs", "D7", "D9", _fact["fact:".Length..] })
            Assert.False(reply.Text.Contains(word, StringComparison.OrdinalIgnoreCase),
                $"{read} shows '{word}': {reply.Text}");
    }

    [Fact]
    public async Task DependsOn_HiddenCard_NoRowNoCount()
    {
        await SeedAsync();

        var reply = await Ask("depends-on", "skill:brew");
        var whole = await Ask("depends-on", "skill:brew", true);

        Clean(reply, "depends-on");
        Assert.Contains("barista", Assert.Single(Rows(reply)), StringComparison.Ordinal);
        Assert.Equal((1, false), (reply.Rows, reply.Truncated));
        Assert.Equal(5,
            whole.Rows); // positive control: P2 sees its card - the two agents, the file, the card, the fact
        Assert.Contains("secret-agent", whole.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DependedOnBy_HiddenCard_NoRowNoCount()
    {
        await SeedAsync();

        var reply = await Ask("depended-on-by", "decision:acme@D1");
        var whole = await Ask("depended-on-by", "decision:acme@D1", true);

        Clean(reply, "depended-on-by");
        Assert.Equal((2, false), (reply.Rows, reply.Truncated));
        Assert.Contains(Rows(reply), r => r.Contains("wk-notes.md", StringComparison.Ordinal));
        Assert.Contains(Rows(reply), r => r.Contains("open.md", StringComparison.Ordinal));
        // positive control: P2 sees its card and not WK's - open.md, x.cs, the card's file, the card, the fact
        Assert.Equal(5, whole.Rows);
        Assert.Contains("p2-notes.md", whole.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Runs_HiddenCard_NotWalkedNotCounted()
    {
        await SeedAsync();

        var reply = await Ask("runs", "hook:Stop:acme");
        var whole = await Ask("runs", "hook:Stop:acme", true);

        Clean(reply, "runs");
        Assert.Contains("a.js", Assert.Single(Rows(reply)), StringComparison.Ordinal);
        Assert.Equal((1, false), (reply.Rows, reply.Truncated));
        Assert.Equal(4, whole.Rows); // positive control: a.js and the card's file, then deep.js and beyond.js
    }

    [Fact]
    public async Task Decisions_HiddenCard_NoFileNoCitation()
    {
        await SeedAsync();

        var repo = await Ask("decisions", "repo:" + _folder);
        var skill = await Ask("decisions", "skill:brew");
        var whole = await Ask("decisions", "repo:" + _folder, true);

        Clean(repo, "decisions of the repository");
        Clean(skill, "decisions of the skill");
        Assert.Contains("files: 2\n", repo.Text,
            StringComparison.Ordinal); // open.md and plain.md; never the card's file
        Assert.Contains("D1", Assert.Single(Rows(repo)), StringComparison.Ordinal);
        Assert.Contains("files: 1\n", skill.Text,
            StringComparison.Ordinal); // WK's card file implements it; P2's is no file here
        Assert.Contains("D1", Assert.Single(Rows(skill)), StringComparison.Ordinal);
        Assert.Contains("files: 3\n", whole.Text, StringComparison.Ordinal); // positive control
        Assert.Equal(3, whole.Rows); // D1, D7, D9
    }

    private Task<GraphShowReply> Show(string node, int hops = 1, bool fromP2 = false)
    {
        return _h.Services.GetRequiredService<MemoryGrpcService>().GraphShow(new GraphShowRequest
        {
            Envelope = new Envelope
            { Agent = "codex", Session = "s-atlas", Cwd = fromP2 ? _p2Repo : _h.Root("work-repo") },
            Node = node, Hops = hops
        }, new ReplayCallContext("test", Ct));
    }

    private static List<string> Shown(GraphShowReply reply)
    {
        return [.. reply.Neighbors.Select(n => n.Node).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public async Task GraphShow_HiddenCard_NoNeighbourNoWalkNoStart()
    {
        await SeedAsync();

        var near = await Show("skill:brew");
        var walked = await Show("hook:Stop:acme", 2);
        var whole = await Show("skill:brew", fromP2: true);

        Assert.Equal(new[] { "agent:barista", "file:" + _wk }.Order(StringComparer.Ordinal), Shown(near));
        Assert.Equal(["script:C:/acme/a.js"], Shown(walked));
        Assert.All(near.Neighbors.Concat(walked.Neighbors),
            n => Assert.DoesNotContain("p2-notes", n.SourcePath, StringComparison.OrdinalIgnoreCase));
        Assert.False(near.Truncated);
        foreach (var hidden in new[] { "file:" + _p2, _card, _fact })
        {
            var exact = await Assert.ThrowsAsync<NotFoundException>(() => Show(hidden));
            var kind = hidden[..hidden.IndexOf(':', StringComparison.Ordinal)];
            var none = await Assert.ThrowsAsync<NotFoundException>(() => Show(kind + ":no-such-node"));
            Assert.Equal(none.Message.Replace(kind + ":no-such-node", hidden, StringComparison.Ordinal), exact.Message);
        }

        // positive control: P2 sees its card - the two agents, the card, its file and its fact; never WK's card file
        Assert.Equal(
            new[] { "agent:barista", "agent:secret-agent", _card, "file:" + _p2, _fact }.Order(StringComparer.Ordinal),
            Shown(whole));
        Assert.NotEmpty((await Show("file:" + _p2, fromP2: true)).Neighbors);
    }

    [Fact]
    public async Task Service_WithoutTheHubsServices_IsNotBuilt()
    {
        await SeedAsync();
        var s = _h.Services;

        Assert.Throws<ArgumentNullException>(() => new MemoryGrpcService(s.GetRequiredService<IUbtService>(),
            s.GetRequiredService<OwnerRule>(),
            s.GetRequiredService<MemoryConfig>(), null!));
        Assert.DoesNotContain(typeof(MemoryGrpcService).GetConstructors().Single().GetParameters(),
            p => p.ParameterType == typeof(IServiceProvider) && p.IsOptional);
    }

    [Fact]
    public async Task Subject_HiddenCard_AsANodeThatDoesNotExist()
    {
        await SeedAsync();

        foreach (var question in new[] { "depends-on", "depended-on-by", "runs", "decisions" })
        {
            foreach (var hidden in new[] { "file:" + _p2, _card, _fact })
            {
                var exact = await Assert.ThrowsAsync<NotFoundException>(() => Ask(question, hidden));
                var kind = hidden[..hidden.IndexOf(':', StringComparison.Ordinal)];
                var none = await Assert.ThrowsAsync<NotFoundException>(() => Ask(question, kind + ":no-such-node"));
                Assert.Equal(none.Message.Replace(kind + ":no-such-node", hidden, StringComparison.Ordinal),
                    exact.Message);
            }

            Assert.StartsWith("no node matches",
                (await Assert.ThrowsAsync<NotFoundException>(() => Ask(question, "p2-notes.md"))).Message,
                StringComparison.Ordinal);
        }

        Assert.NotNull(await Ask("depended-on-by", "file:" + _p2, true)); // positive control
        Assert.StartsWith(Toon.Line("subject", _card), (await Ask("runs", "p2-notes.md", true)).Text,
            StringComparison.Ordinal); // the card, not its file
    }

    /// <summary>The seeded hub, P2's repository and the keys of the card files. One per class: the tests only read.</summary>
    internal sealed record Seeded(
        MemoryHub Hub,
        string P2Repo,
        string P2,
        string Wk,
        string Folder,
        string Card,
        string Fact);
}
