using System.Globalization;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Push;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class FactCascadeTests : IAsyncDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Hook = new("s-1", null, null, "hook", null);

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-cascade-").FullName;
    private TempHubDb _db = null!;
    private GraphService _graph = null!;
    private string _home = "";
    private MemoryService _memory = null!;
    private long _personal;
    private FactPushService _push = null!;
    private UbtService _ubt = null!;
    private long _work;

    public async ValueTask DisposeAsync()
    {
        if (_db is not null)
            await _db.DisposeAsync();
        TempDirs.DeleteTree(_root);
    }

    private async Task StartAsync(FactCascade? cascade = null)
    {
        _db = await TempHubDb.CreateAsync(MemoryTestHost.WithGraph, null, MemoryTestHost.Derived);
        _ubt = new UbtService(_db.Writer, _db.Reader, _db.Time);
        _graph = new GraphService(_db.Writer, _db.Reader, _ubt);
        _memory = new MemoryService(_db.Writer, _db.Reader, _ubt, WorkTermMatcher.None, time: _db.Time, graph: _graph,
            cascade: cascade);
        _personal = await _ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, None);
        _work = await _ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, None);
        _home = Directory.CreateDirectory(Path.Combine(_root, "home")).FullName;
        await _ubt.CreateProjectAsync(_personal, "HOME", "Home", ChangeContext.Owner, None);
        await _ubt.AddRepoAsync("HOME", _home, ChangeContext.Owner, None);
        _push = new FactPushService(_db.Writer, _db.Reader, _memory, _graph, _ubt, null, _db.Time);
    }

    private Task<FactView> FactAsync(string text, long? org = null)
    {
        return _memory.AddFactAsync(new NewFact(org ?? _personal, null, FactType.Feedback, text), ChangeContext.Owner,
            None);
    }

    private Task<FactView> GetAsync(FactView f)
    {
        return _memory.GetFactAsync(new FactRef(f.Id), None);
    }

    private async Task<FactView> RewordAsync(FactView f, string text)
    {
        return await _memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(text), (await GetAsync(f)).Revision,
            ChangeContext.Owner, None);
    }

    private async Task<List<long>> CheckAsync(params FactView[] facts)
    {
        return [.. (await _memory.AgedAsync([.. facts.Select(f => f.Id)], None)).Keys.Order()];
    }

    [Fact]
    public async Task Supersede_FactNamingIt_ShowsCheckNeitherStaleNorRetired()
    {
        await StartAsync();
        var source = await FactAsync("The boiler valve is the left one.");
        var dependent = await FactAsync($"Drain the boiler first (see {source.DisplayId}).");

        var next = await RewordAsync(source, "The boiler valve is the right one.");

        var after = await GetAsync(dependent);
        Assert.Equal($"{source.DisplayId} changed", after.SourceChanged);
        Assert.Equal((false, (DateTimeOffset?)null), (after.IsStale, after.ValidTo));
        Assert.Equal([dependent.Id], await CheckAsync(dependent, await GetAsync(next)));
    }

    [Fact]
    public async Task Retire_FactNamingIt_ShowsCheck()
    {
        await StartAsync();
        var source = await FactAsync("The spare key is under the mat.");
        var dependent = await FactAsync($"Lock up with the spare key ({source.DisplayId}).");

        await _memory.RetireFactAsync(new FactRef(source.Id), "moved", ChangeContext.Owner, None);

        Assert.Equal($"{source.DisplayId} changed", (await GetAsync(dependent)).SourceChanged);
        Assert.Equal([dependent.Id], await CheckAsync(dependent));
    }

    [Fact]
    public async Task Supersede_ItsOwnSuccessorNamingIt_IsNotMarked()
    {
        await StartAsync();
        var source = await FactAsync("The tap drips.");

        var next = await RewordAsync(source, $"The tap drips; replaces {source.DisplayId}.");

        Assert.Null((await GetAsync(next)).SourceChanged);
    }

    [Theory]
    [InlineData("PERF-{0} is a finding id.")]
    [InlineData("Report F-{0}0 is another one.")]
    [InlineData("Report F-0{0} has a leading zero.")]
    [InlineData("xF-{0} is glued to a word.")]
    public async Task Supersede_TextThatOnlyLooksLikeTheId_IsNotMarked(string format)
    {
        await StartAsync();
        var source = await FactAsync("The fuse box is in the hall.");
        var lookalike = await FactAsync(string.Format(CultureInfo.InvariantCulture, format, source.Id));

        await RewordAsync(source, "The fuse box is in the cellar.");

        Assert.Null((await GetAsync(lookalike)).SourceChanged);
    }

    [Fact]
    public async Task Supersede_FactOfAnotherOrganisationNamingIt_IsNotMarked()
    {
        await StartAsync();
        var source = await FactAsync("The printer is on the second floor.");
        var other = await FactAsync($"Report {source.DisplayId} lists the printers.", _work);

        await RewordAsync(source, "The printer is on the third floor.");

        Assert.Null((await GetAsync(other)).SourceChanged);
    }

    [Fact]
    public async Task Depth_DefaultOne_MarksTheDirectDependentOnly()
    {
        await StartAsync();
        var a = await FactAsync("The heating runs from six.");
        var b = await FactAsync($"Set the thermostat after {a.DisplayId}.");
        var c = await FactAsync($"The night setting follows {b.DisplayId}.");

        await RewordAsync(a, "The heating runs from seven.");

        Assert.Equal(($"{a.DisplayId} changed", null),
            ((await GetAsync(b)).SourceChanged, (await GetAsync(c)).SourceChanged));
    }

    [Fact]
    public async Task Depth_Two_MarksTheSecondLevelThroughTheFirst()
    {
        await StartAsync(new FactCascade(2));
        var a = await FactAsync("The heating runs from six.");
        var b = await FactAsync($"Set the thermostat after {a.DisplayId}.");
        var c = await FactAsync($"The night setting follows {b.DisplayId}.");

        await RewordAsync(a, "The heating runs from seven.");

        Assert.Equal($"{a.DisplayId} changed (via {b.DisplayId})", (await GetAsync(c)).SourceChanged);
    }

    [Fact]
    public async Task Depth_Zero_MarksNothing()
    {
        await StartAsync(new FactCascade(0));
        var a = await FactAsync("The heating runs from six.");
        var b = await FactAsync($"Set the thermostat after {a.DisplayId}.");

        await RewordAsync(a, "The heating runs from seven.");

        Assert.Null((await GetAsync(b)).SourceChanged);
    }

    [Fact]
    public async Task Cap_MarksAtMostTheCapPerWrite_TheRestStayUnmarked()
    {
        await StartAsync(new FactCascade(cap: 2));
        var source = await FactAsync("The bins go out on Monday.");
        var dependents = new List<FactView>();
        for (var i = 0; i < 3; i++)
            dependents.Add(await FactAsync($"Reminder {i} for {source.DisplayId}."));

        await RewordAsync(source, "The bins go out on Tuesday.");

        var marks = new List<string?>();
        foreach (var d in dependents)
            marks.Add((await GetAsync(d)).SourceChanged);
        Assert.Equal([$"{source.DisplayId} changed", $"{source.DisplayId} changed", null], marks);
    }

    [Fact]
    public async Task RewordedDependent_LosesTheMark()
    {
        await StartAsync();
        var source = await FactAsync("The router is in the study.");
        var dependent = await FactAsync($"Restart the router ({source.DisplayId}).");
        await RewordAsync(source, "The router is in the hall.");

        var reworded = await RewordAsync(dependent, $"Restart the router in the hall ({source.DisplayId}).");

        Assert.Null((await GetAsync(reworded)).SourceChanged);
        Assert.Empty(await CheckAsync(reworded));
    }

    [Fact]
    public async Task OwnerVerification_ClearsTheMark()
    {
        await StartAsync();
        var source = await FactAsync("The water meter is outside.");
        var dependent = await FactAsync($"Read the meter monthly ({source.DisplayId}).");
        await RewordAsync(source, "The water meter is in the cellar.");

        await _memory.MarkVerifiedAsync(dependent.Id, _db.Time.GetUtcNow(), ChangeContext.Owner, None);

        Assert.Null((await GetAsync(dependent)).SourceChanged);
        Assert.Empty(await CheckAsync(dependent));
    }

    [Fact]
    public async Task Push_ShowsTheMarkedFactWithCheck()
    {
        await StartAsync();
        var source = await FactAsync("The gas shut-off is by the door.");
        var dependent = await FactAsync($"Before any repair close the gas ({source.DisplayId}).");
        var task = await _ubt.CreateTaskAsync(new NewTask("HOME", "Repair"), ChangeContext.Owner, None);
        await _graph.ReplaceEdgesAsync(_personal, "parser:test", "/cascade-1.md",
            [
                new EdgeDraft(new NodeRef(NodeKinds.Task, task.DisplayId), EdgeKinds.LinksTo,
                    new NodeRef(NodeKinds.Fact, dependent.DisplayId))
            ], ChangeContext.Hub, None,
            [
                new NodeDraft(new NodeRef(NodeKinds.Task, task.DisplayId), task.DisplayId),
                new NodeDraft(new NodeRef(NodeKinds.Fact, dependent.DisplayId), dependent.DisplayId)
            ]);

        PushQuery Ask(string session)
        {
            return new PushQuery(session, _home, [], [task.DisplayId], []);
        }

        Assert.DoesNotContain("check: ", (await _push.PushAsync(Ask("s1"), Hook, None)).Text, StringComparison.Ordinal);

        await RewordAsync(source, "The gas shut-off is in the cellar.");

        Assert.Contains($"check: Before any repair close the gas ({source.DisplayId}).",
            (await _push.PushAsync(Ask("s2"), Hook, None)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CardEdit_ImportSupersedingACardFact_MarksAFactNamingIt()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var descale = await h.FactIdAsync("Descale the kettle every month with citric acid.");
        var fill = await h.FactIdAsync("Fill it to the line before boiling.");
        var onDescale = await h.Memory.AddFactAsync(
            new NewFact(h.Personal, null, FactType.Feedback, $"Buy citric acid for F-{descale}."), ChangeContext.Owner,
            None);
        var onFill = await h.Memory.AddFactAsync(
            new NewFact(h.Personal, null, FactType.Feedback, $"The line of F-{fill} is the upper one."),
            ChangeContext.Owner, None);
        var path = h.PathOf("kettle.md");
        File.WriteAllText(path, File.ReadAllText(path)
            .Replace("every month", "every second month", StringComparison.Ordinal)
            .Replace("- Fill it to the line before boiling.\n", "", StringComparison.Ordinal));

        await h.ChangedAsync("kettle.md");

        Assert.Equal($"F-{descale} changed",
            (await h.Memory.GetFactAsync(new FactRef(onDescale.Id), None)).SourceChanged);
        Assert.Equal($"F-{fill} changed", (await h.Memory.GetFactAsync(new FactRef(onFill.Id), None)).SourceChanged);
    }

    private static string Card(string name, string fact)
    {
        return
            $"---\nname: {name}\ndescription: The {name}\nmetadata:\n  type: feedback\n---\n\n# {name}\n\n- {fact}\n";
    }

    [Fact]
    public async Task ImportWrite_SeveralCards_OneCapForTheWholeWrite()
    {
        await using var h = await BackFlowHost.CreateAsync(new Dictionary<string, string>
        {
            ["oven.md"] = Card("oven", "Preheat the oven to 180."),
            ["fridge.md"] = Card("fridge", "Keep the fridge at 4.")
        });
        var importer = new MemoryImporter(h.Db.Writer, h.Db.Reader, h.Ubt,
            new GraphService(h.Db.Writer, h.Db.Reader, h.Ubt), WorkTermMatcher.None,
            [new TaskIdParser(), new PathParser(), new CommitParser(), new CardLinkParser()],
            cascade: new FactCascade(cap: 2));
        await importer.ImportAsync(h.Options, ChangeContext.Owner, None);
        var dependents = new List<long>();
        foreach (var text in new[] { "Preheat the oven to 180.", "Keep the fridge at 4." })
        {
            var id = await h.FactIdAsync(text);
            for (var i = 0; i < 2; i++)
                dependents.Add((await h.Memory.AddFactAsync(
                    new NewFact(h.Personal, null, FactType.Feedback, $"Note {i} on F-{id}."), ChangeContext.Owner,
                    None)).Id);
        }

        File.WriteAllText(h.PathOf("oven.md"), Card("oven", "Preheat the oven to 200."));
        File.WriteAllText(h.PathOf("fridge.md"), Card("fridge", "Keep the fridge at 5."));

        await importer.ImportAsync(h.Options, ChangeContext.Owner, None);

        var marked = 0;
        foreach (var id in dependents)
            marked += (await h.Memory.GetFactAsync(new FactRef(id), None)).SourceChanged is null ? 0 : 1;
        Assert.Equal(2, marked);
    }

    [Fact]
    public async Task CardEdit_NewWordingNamingItsPredecessor_IsNotMarked()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var descale = await h.FactIdAsync("Descale the kettle every month with citric acid.");
        var path = h.PathOf("kettle.md");
        File.WriteAllText(path, File.ReadAllText(path).Replace("every month with citric acid.",
            $"every second month with citric acid (was F-{descale}).",
            StringComparison.Ordinal));

        await h.ChangedAsync("kettle.md");

        var next = await h.FactIdAsync($"Descale the kettle every second month with citric acid (was F-{descale}).");
        Assert.Equal(descale, (await h.ReadAsync(db => db.Facts.SingleAsync(f => f.Id == next))).SupersedesId);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(next), None)).SourceChanged);
    }

    [Fact]
    public async Task CardArchived_ItsFactsMarkTheFactsNamingThem()
    {
        await using var h = await BackFlowHost.CreateAsync(new Dictionary<string, string>
        { ["old/oven.md"] = Card("oven", "Preheat the oven to 180.") });
        IReadOnlyList<MemoryRoot> live = [new(h.Root, "Personal", null, ["attic"])];
        await h.Importer.ImportAsync(new MemoryImportOptions(live, false) { Configured = live }, ChangeContext.Owner,
            None);
        var oven = await h.FactIdAsync("Preheat the oven to 180.");
        var dependent = await h.Memory.AddFactAsync(
            new NewFact(h.Personal, null, FactType.Feedback, $"Bake after F-{oven}."), ChangeContext.Owner, None);

        IReadOnlyList<MemoryRoot> archived = [new(h.Root, "Personal", null, ["old"])];
        await h.Importer.ImportAsync(new MemoryImportOptions(archived, false) { Configured = archived },
            ChangeContext.Owner, None);

        Assert.NotNull((await h.ReadAsync(db => db.Facts.SingleAsync(f => f.Id == oven))).ValidTo);
        Assert.Equal($"F-{oven} changed", (await h.Memory.GetFactAsync(new FactRef(dependent.Id), None)).SourceChanged);
    }

    [Fact]
    public async Task Merge_MarksTheFactsNamingTheDroppedFact_NeverTheKeptOne()
    {
        await StartAsync();
        var keep = await FactAsync("The bike lock code is in the drawer.");
        var drop = await FactAsync("The bike lock code sits in the drawer.");
        var dependent = await FactAsync($"Unlock the bike first ({drop.DisplayId}).");

        await _memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), ChangeContext.Owner, None);

        Assert.Equal($"{drop.DisplayId} changed", (await GetAsync(dependent)).SourceChanged);
        Assert.Null((await GetAsync(keep)).SourceChanged);
    }

    [Fact]
    public async Task Depth_Two_HoldsEveryLevelToTheChangedFactsProject()
    {
        await StartAsync(new FactCascade(2));
        var home = (await _ubt.ProjectsAsync(None)).Single(p => p.Key == "HOME").Id;
        var barn = (await _ubt.CreateProjectAsync(_personal, "BARN", "Barn", ChangeContext.Owner, None)).Id;
        var a = await _memory.AddFactAsync(new NewFact(_personal, home, FactType.Feedback, "The house fuse is 16 A."),
            ChangeContext.Owner, None);
        var b = await FactAsync($"Fuses: see {a.DisplayId}.");
        var c = await _memory.AddFactAsync(
            new NewFact(_personal, barn, FactType.Feedback, $"The barn follows {b.DisplayId}."), ChangeContext.Owner,
            None);

        await _memory.RetireFactAsync(new FactRef(a.Id), "rewired", ChangeContext.Owner, None);

        Assert.Equal(($"{a.DisplayId} changed", null),
            ((await GetAsync(b)).SourceChanged, (await GetAsync(c)).SourceChanged));
    }

    [Fact]
    public async Task CardEdit_RewordingAMarkedCardFact_ItsSuccessorIsUnmarked()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var source = await h.Memory.AddFactAsync(
            new NewFact(h.Personal, null, FactType.Feedback, "Use the blue descaler."), ChangeContext.Owner, None);
        var path = h.PathOf("kettle.md");
        File.WriteAllText(path,
            File.ReadAllText(path).TrimEnd('\n') + $"\n- Shake the descaler first ({source.DisplayId}).\n");
        await h.ChangedAsync("kettle.md");
        var dependent = await h.FactIdAsync($"Shake the descaler first ({source.DisplayId}).");
        await h.Memory.RetireFactAsync(new FactRef(source.Id), "used up", ChangeContext.Owner, None);
        Assert.Equal($"{source.DisplayId} changed",
            (await h.Memory.GetFactAsync(new FactRef(dependent), None)).SourceChanged);

        File.WriteAllText(path,
            File.ReadAllText(path).Replace("Shake the descaler first", "Shake the descaler well first",
                StringComparison.Ordinal));
        await h.ChangedAsync("kettle.md");

        var reworded = await h.FactIdAsync($"Shake the descaler well first ({source.DisplayId}).");
        Assert.Equal(dependent, (await h.ReadAsync(db => db.Facts.SingleAsync(f => f.Id == reworded))).SupersedesId);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(reworded), None)).SourceChanged);
    }
}