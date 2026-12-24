using System.Reflection;
using AgentsHub.Core;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlDirectoryKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Each test runs a hub of its own.</summary>
public sealed class GraphqlDirectoryImportTests
{
    [Fact]
    public async Task Merge_RefusedPair_GrantUnspent()
    {
        await using var h = await StartAsync();
        var (org, pid) = await ProjectAsync(h, "DM");
        var memory = h.Services.GetRequiredService<IMemoryService>();
        var a = await memory.AddFactAsync(new NewFact(org, pid, FactType.Project, "The kettle is red."),
            ChangeContext.Owner, Ct);
        var b = await memory.AddFactAsync(new NewFact(org, pid, FactType.Project, "The kettle is crimson."),
            ChangeContext.Owner, Ct);
        var (ida, idb) = (await FactIdAsync(h, a.DisplayId), await FactIdAsync(h, b.DisplayId));
        await memory.RetireFactAsync(new FactRef(b.Id), "gone", ChangeContext.Owner, Ct);
        var session = await SessionAsync(h);
        const string Merge =
            "mutation($a: ID!, $b: ID!, $g: String!) { mergeFacts(a: $a, b: $b, grant: $g) { displayId } }";
        var grants = h.Services.GetRequiredService<IStepUpGrants>();

        foreach (var (x, y, fx, fy) in new[] { (ida, ida, a, a), (ida, idb, a, b) })
        {
            var subject = MemoryActions.MergeSubject(new FactRef(fx.Id), new FactRef(fy.Id));
            var grant = await h.StepUpAsync(OwnerActions.MergeFacts, subject);
            Assert.Equal("REFUSED", Code(await h.QueryAsync(Merge, new { a = x, b = y, g = grant })));
            Assert.True(grants.Consume(grant, OwnerActions.MergeFacts, subject, session),
                $"the grant for {subject} was spent");
        }

        Assert.Null((await memory.GetFactAsync(new FactRef(a.Id), Ct)).ValidTo);
    }

    [Fact]
    public async Task Import_Grant_Imports_NotImportedRoot()
    {
        await using var h = await StartAsync(extra: new ExtraRoot("notimp", MemoryHub.PersonalOrg, Import: false));
        var row = await RowAsync(h, "notimp");

        var body = await h.QueryAsync(Import,
            new { id = Id(row), g = await h.StepUpAsync(OwnerActions.ImportDirectory, Key(row)) });

        NoErrors(body);
        var result = body!["data"]!["importDirectory"]!;
        Assert.Equal("SHADOW", result["directory"]!["state"]!.GetValue<string>());
        Assert.Equal(1, result["cards"]!.GetValue<int>());
        Assert.True(result["sourceLines"]!.GetValue<int>() > 0);
        Assert.Equal(result["sourceLines"]!.GetValue<int>(), result["linesLanded"]!.GetValue<int>());
    }

    [Fact]
    public async Task Import_WithoutGrant_Refused()
    {
        await using var h = await StartAsync(extra: new ExtraRoot("notimp", MemoryHub.PersonalOrg, Import: false));
        var row = await RowAsync(h, "notimp");
        var switchGrant = await SwitchGrantAsync(h, row);

        Assert.Equal(OwnerRule.StepUpRequired, Code(await h.QueryAsync(Import, new { id = Id(row), g = "x" })));
        Assert.Equal(OwnerRule.StepUpRequired, Code(await h.QueryAsync(Import, new { id = Id(row), g = switchGrant })));
        Assert.Equal("NOT_IMPORTED", State(await RowAsync(h, "notimp")));
    }

    [Fact]
    public async Task Merge_WithoutGrant_Refused_WithGrant_Merged()
    {
        await using var h = await StartAsync();
        var (org, pid) = await ProjectAsync(h, "DM");
        var memory = h.Services.GetRequiredService<IMemoryService>();
        var a = await memory.AddFactAsync(new NewFact(org, pid, FactType.Project, "The kettle is red."),
            ChangeContext.Owner, Ct);
        var b = await memory.AddFactAsync(new NewFact(org, pid, FactType.Project, "The kettle is crimson."),
            ChangeContext.Owner, Ct);
        const string Merge =
            "mutation($a: ID!, $b: ID!, $g: String!) { mergeFacts(a: $a, b: $b, grant: $g) { displayId } }";
        var (ida, idb) = (await FactIdAsync(h, a.DisplayId), await FactIdAsync(h, b.DisplayId));

        Assert.Equal(OwnerRule.StepUpRequired, Code(await h.QueryAsync(Merge, new { a = ida, b = idb, g = "x" })));
        Assert.Null((await memory.GetFactAsync(new FactRef(b.Id), Ct)).ValidTo);
        var body = await h.QueryAsync(Merge,
            new
            {
                a = ida, b = idb,
                g = await h.StepUpAsync(OwnerActions.MergeFacts,
                    MemoryActions.MergeSubject(new FactRef(a.Id), new FactRef(b.Id)))
            });

        NoErrors(body);
        Assert.Equal(a.DisplayId, body!["data"]!["mergeFacts"]!["displayId"]!.GetValue<string>());
        Assert.Equal(a.Id, (await memory.GetFactAsync(new FactRef(b.Id), Ct)).MergedIntoId);
    }

    [Fact]
    public async Task Comparison_Cached_UntilNextChange()
    {
        CountingProxy<IMemoryImporter>? calls = null;
        await using var h = await StartAsync(b => calls = CountingProxy.Replace<IMemoryImporter>(b.Services));
        var row = await RowAsync(h, "personal");
        const string Compare =
            "query($id: ID!) { directoryComparison(id: $id) { directory identical files differing unreadable lines } }";
        calls!.Reset();

        var first = await h.QueryAsync(Compare, new { id = Id(row) });
        var second = await h.QueryAsync(Compare, new { id = Id(row) });

        NoErrors(first);
        Assert.True(first!["data"]!["directoryComparison"]!["identical"]!.GetValue<bool>());
        Assert.Equal(Id(row), first["data"]!["directoryComparison"]!["directory"]!.GetValue<string>());
        Assert.Equal(first.ToJsonString(), second!.ToJsonString());
        Assert.Equal(1, calls["VerifyAsync"]);
        var (org, pid) = await ProjectAsync(h, "DM");
        await h.Services.GetRequiredService<IMemoryService>()
            .AddFactAsync(new NewFact(org, pid, FactType.Project, "A new fact."), ChangeContext.Owner, Ct);
        NoErrors(await h.QueryAsync(Compare, new { id = Id(row) }));
        Assert.Equal(2, calls["VerifyAsync"]);
    }

    [Fact]
    public void OwnerActions_AreStepUpActions()
    {
        var actions = typeof(OwnerActions).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(["import-directory", "merge-facts", "switch-back-directory", "switch-directory"], actions);
        Assert.All(actions, a => Assert.True(StepUpGrants.Actions.Contains(a), a));
    }
}
