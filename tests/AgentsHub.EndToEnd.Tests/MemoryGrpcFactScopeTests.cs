using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Memory.Freshness;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlFactScopeKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The pipe's <c>fact show</c> and <c>fact list</c> redact what the caller's scope does not see; its own card and
///     repository stay named. One seeded hub.
/// </summary>
public sealed class MemoryGrpcFactScopeTests(SharedWorld world) : IClassFixture<SharedWorld>
{
    private const string Hidden = "(outside this scope)";

    private Task<World> WorldAsync()
    {
        return world.GetAsync(BuildAsync, w => w.Seeded.Hub.DisposeAsync());
    }

    private static async Task<World> BuildAsync()
    {
        var s = await SeedAsync();
        try
        {
            var h = s.Hub;
            var (a, b) = (CardFingerprinter.NodeKey(s.Cards["shared-a"].Path),
                CardFingerprinter.NodeKey(s.Cards["shared-b"].Path));
            var (personalRepo, workRepo) = (CardFingerprinter.NodeKey(h.Root("personal-repo")).TrimEnd('/'),
                CardFingerprinter.NodeKey(h.Root("work-repo")).TrimEnd('/'));
            // the check the importer persists for a commit the text cites: P2's repository
            var p2Repo = h.Root("second");
            await WriteAsync(h, async db =>
            {
                var l = await db.Facts.SingleAsync(f => f.Id == s[Shared].Id, Ct);
                (l.CheckId, l.CheckArgs) = ("git-ref-exists", JsonSerializer.Serialize(new { repo = p2Repo, @ref = "abc1234" }));
            });
            await MemoryOf(h).MarkStaleAsync([s[Shared].Id],
                $"{a} changed; {b} gone; {personalRepo}@abc1234 gone; {workRepo}@def5678 changed", ChangeContext.Hub,
                Ct);
            return new World(s, a, b, workRepo, p2Repo);
        }
        catch
        {
            await s.Hub.DisposeAsync();
            throw;
        }
    }

    private static MemoryGrpcService Grpc(World w)
    {
        return w.Seeded.Hub.Services.GetRequiredService<MemoryGrpcService>();
    }

    /// <summary>In no session: a session's show would count as a use.</summary>
    private static Envelope AtWk(World w)
    {
        return new Envelope { Agent = "codex", Cwd = w.Seeded.Hub.Root("work-repo") };
    }

    private static ReplayCallContext Call()
    {
        return new ReplayCallContext("test", Ct);
    }

    /// <summary>WK's own card and repository are named, P2's card and the personal commit are not.</summary>
    private static string WkReason(World w)
    {
        return $"{w.A} changed; {Hidden} gone; {Hidden} gone; {w.WorkRepo}@def5678 changed";
    }

    private static Task<FactInfo> ShowAsync(World w, string org = "")
    {
        var show = new FactShowRequest { Envelope = AtWk(w), Fact = w.Seeded[Shared].DisplayId, Org = org };
        return Grpc(w).FactShow(show, Call()).ContinueWith(t => t.Result.Fact, TaskScheduler.Default);
    }

    [Fact]
    public async Task FactShow_StaleReasonNamingPlacesOutsideTheScope_Redacted_OwnPlacesShown()
    {
        var w = await WorldAsync();

        var fact = await ShowAsync(w);

        Assert.Equal(WkReason(w), fact.StaleReason);
    }

    [Fact]
    public async Task FactList_StaleReasonNamingPlacesOutsideTheScope_Redacted_PerScope()
    {
        var w = await WorldAsync();

        var wk = await Grpc(w).FactList(new FactListRequest { Envelope = AtWk(w), StaleOnly = true }, Call());
        var p2 = await Grpc(w).FactList(
            new FactListRequest { Envelope = AtWk(w), ProjectKey = P2, StaleOnly = true }, Call());

        Assert.Equal(WkReason(w), L(wk).StaleReason);
        Assert.StartsWith($"{Hidden} changed; {w.B} gone; {Hidden} gone; ", L(p2).StaleReason,
            StringComparison.Ordinal);
    }

    private static FactInfo L(FactListReply list)
    {
        return list.Facts.Single(f => string.Equals(f.Text, Shared, StringComparison.Ordinal));
    }

    [Fact]
    public async Task FactShow_ACardOfAnotherProject_NoSourcePathAndNotListed_TheOrganisationSeesBoth()
    {
        var w = await WorldAsync();
        var (a, b) = (w.Seeded.Cards["shared-a"].Path, w.Seeded.Cards["shared-b"].Path);

        var wk = await ShowAsync(w);
        var acme = await ShowAsync(w, "Acme");

        Assert.Equal("", wk.SourceRef);
        Assert.Equal([a], wk.Cards);
        Assert.Equal(b, acme.SourceRef);
        Assert.Equal(new[] { a, b }.Order(StringComparer.Ordinal), acme.Cards.Order(StringComparer.Ordinal));
    }

    // the check arguments must be redacted too, though the text names no place; P2's list keeps its repository
    [Fact]
    public async Task FactShowAndList_CheckArgumentsNamingARepositoryOutsideTheScope_Redacted_OwnScopeKeepsIt()
    {
        var w = await WorldAsync();

        var shown = await ShowAsync(w);
        var listed = L(await Grpc(w).FactList(new FactListRequest { Envelope = AtWk(w), StaleOnly = true }, Call()));
        var p2 = L(await Grpc(w).FactList(
            new FactListRequest { Envelope = AtWk(w), ProjectKey = P2, StaleOnly = true }, Call()));

        foreach (var fact in new[] { shown, listed })
        {
            Assert.Equal(Hidden, RepoOf(fact));
            Assert.Equal("abc1234", JsonNode.Parse(fact.CheckArgs)?["ref"]?.GetValue<string>());
            var answer = fact.ToString();
            foreach (var spelling in new[]
                     {
                         w.P2Repo, JsonSerializer.Serialize(w.P2Repo).Trim('"'),
                         CardFingerprinter.NodeKey(w.P2Repo).TrimEnd('/')
                     })
                Assert.DoesNotContain(spelling, answer, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(w.P2Repo, RepoOf(p2));
    }

    private static string? RepoOf(FactInfo f)
    {
        return JsonNode.Parse(f.CheckArgs)?["repo"]?.GetValue<string>();
    }

    /// <summary>The seeded hub and the node keys the stale reason names.</summary>
    private sealed record World(Seeded Seeded, string A, string B, string WorkRepo, string P2Repo);
}
