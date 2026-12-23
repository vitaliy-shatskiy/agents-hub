using AgentsHub.Core;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>"What changed in the source" when the read fails, the fact is fresh or the repository is out of scope.</summary>
public sealed class GraphqlFactSourceReadTests
{
    // sourceChanges is non-null: a read that throws must not null the whole fact list
    [Fact]
    public async Task SourceChanges_ReadThrows_ProblemSentence_ListKept()
    {
        var (h, fact, _, history) = await StaleCitingFactAsync("The settings live in {file}.", i => $"line {i}",
            i => i == 10 ? "changed" : $"line {i}");
        await using var _h = h;
        history.Fail = new ArgumentException("an illegal path");

        var body = await h.QueryAsync(
            "query { facts(filter: { scope: { project: \"DM\" } }) { edges { node { displayId sourceChanges { path problem } } } } }");

        NoErrors(body);
        var node = Assert.Single(Edges(body!["data"]!["facts"]!),
            e => e!["node"]!["displayId"]!.GetValue<string>() == fact.DisplayId)!["node"]!;
        var change = Assert.Single(node["sourceChanges"]!.AsArray())!;
        Assert.StartsWith("the hub could not read what changed in ", change["problem"]!.GetValue<string>(),
            StringComparison.Ordinal);
        Assert.DoesNotContain("illegal", body.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SourceChanges_FreshFact_Empty_NoGitRun()
    {
        var (h, fact, _, history) = await StaleCitingFactAsync("The settings live in {file}.", i => $"line {i}",
            i => i == 10 ? "changed" : $"line {i}");
        await using var _h = h;
        await MemoryOf(h).MarkVerifiedAsync(fact.Id, h.Hub.Time.GetUtcNow(), ChangeContext.Owner, Ct);
        var before = history.Calls;

        var body = await h.QueryAsync(SourceQuery, new { d = fact.DisplayId });

        NoErrors(body);
        Assert.Equal("FRESH", body!["data"]!["fact"]!["freshness"]!.GetValue<string>());
        Assert.Empty(body["data"]!["fact"]!["sourceChanges"]!.AsArray());
        Assert.Equal(before, history.Calls);
    }

    [Fact]
    public async Task SourceChanges_RepositoriesFromConfigOnly()
    {
        if (GitPath is null)
            Assert.Skip("git is not installed here");
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Args = [$"--Graph:GitPath={GitPath}"], Configure = b => GitTestContainer.Use(b.Services)
        });
        var outside = h.Root("elsewhere");
        Git(outside, null, "init", "-q");
        Commit(outside, h.Hub.Time.GetUtcNow().AddHours(-1), "first", "notes.md", "a note\n");
        var (org, pid) = await ProjectAsync(h, "DM");
        var fact = await h.Services.GetRequiredService<MemoryActions>().AddFactAsync(
            new NewFact(org, pid, FactType.Project, $"The notes are in {Path.Combine(outside, "notes.md")}."), null,
            ChangeContext.Owner, Ct);
        await MemoryOf(h).MarkStaleAsync([fact.Id], "a cited file changed", ChangeContext.Owner, Ct);

        var change = (await h.QueryAsync(SourceQuery, new { d = fact.DisplayId }))!["data"]!["fact"]!["sourceChanges"]!;

        var only = Assert.Single(change.AsArray())!;
        Assert.StartsWith("not in a repository the hub knows", only["problem"]!.GetValue<string>(),
            StringComparison.Ordinal);
        Assert.Empty(only["commits"]!.AsArray());
    }

    // a cited file is not read in the repository of a root the scope does not see: its commits belong to that project
    [Fact]
    public async Task SourceChanges_OnlyRepositoriesOfTheScopesRoots()
    {
        if (GitPath is null)
            Assert.Skip("git is not installed here");
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Args = [$"--Graph:GitPath={GitPath}"], Configure = b => GitTestContainer.Use(b.Services)
        });
        var personal = h.Root("personal-repo");
        Git(personal, null, "init", "-q");
        Commit(personal, h.Hub.Time.GetUtcNow().AddHours(-1), "a private subject", "plan.md", "a personal plan\n");
        var (org, pid) = await ProjectAsync(h, "WK");
        var fact = await h.Services.GetRequiredService<MemoryActions>().AddFactAsync(
            new NewFact(org, pid, FactType.Project, $"The plan is in {Path.Combine(personal, "plan.md")}."), null,
            ChangeContext.Owner, Ct);
        await MemoryOf(h).MarkStaleAsync([fact.Id], "a cited file changed", ChangeContext.Owner, Ct);

        var body = await h.QueryAsync(SourceQuery.Replace("\"DM\"", "\"WK\"", StringComparison.Ordinal),
            new { d = fact.DisplayId });

        NoErrors(body);
        var only = Assert.Single(body!["data"]!["fact"]!["sourceChanges"]!.AsArray())!;
        Assert.StartsWith("not in a repository the hub knows", only["problem"]!.GetValue<string>(),
            StringComparison.Ordinal);
        Assert.Empty(only["commits"]!.AsArray());
        Assert.DoesNotContain("private subject", body.ToJsonString(), StringComparison.Ordinal);
    }
}
