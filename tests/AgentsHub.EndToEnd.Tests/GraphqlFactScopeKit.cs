using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Shared by the GraphqlFactScope test classes: the seeded hub and the four-scope table.</summary>
internal static class GraphqlFactScopeKit
{
    internal const string P2 = "P2";
    internal const string Shared = "The deploy runs on Fridays.";
    internal const string WorkTerm = "--Memory:WorkTerms:Contoso=Acme";

    internal const string U = "The owner likes short answers.",
        Old = "The old plan shipped in spring.",
        G = "The P2 secret plan is green.",
        M = "The mixed card line.",
        O = "The org-wide rule holds.",
        X = "The P2 agent fact.";

    internal const string ScopeQuery =
        "query($s: FactScopeInput!, $l: String!) { memoryCards(scope: $s) { totalCount items { id slug realPath } } "
        + "facts(filter: { scope: $s, includeRetired: true }, first: 100) { totalCount edges { node { text } } } "
        + "factCounts(filter: { scope: $s }) { fileOwned conflicts } memoryConflicts(scope: $s) { card { slug } notice } "
        + "importReview(scope: $s) { directories sourceLines unresolvedCount unresolved { kind card } } "
        + "fact(displayId: $l, scope: $s) { cards { slug realPath } cardCount owner fileOwnedPath source { kind ref } conflict { card { slug } } } }";

    internal static readonly Row[] Table =
    [
        new("personal", new { }, ["empty-note", "old-plan", "owner-prefs"], [U, Old], 1, 0, ["old-plan"], 1, null, null,
            false, ["personal"]),
        new("WK", new { project = "WK" }, ["org-wide", "owner-prefs", "shared-a"], [Shared, M, O, U], 2, 0, [], 2,
            ["shared-a"], "HUB", false, ["work", "acme-org"]),
        new("P2", new { project = P2 }, ["org-wide", "owner-prefs", "shared-b"], [Shared, G, O, U, X], 4, 1,
            ["shared-b"], 2, ["shared-b"], "FILE", true, ["second", "acme-org"]),
        new("Acme", new { org = "Acme" }, ["mixed", "org-wide", "shared-a", "shared-b"], [Shared, G, M, O, X], 3, 1,
            ["shared-b"], 3,
            ["shared-a", "shared-b"], "FILE", true, ["work", "acme-org", "second"])
    ];

    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static string Card(string slug, string type, string body)
    {
        return $"---\nname: {slug}\ndescription: The {slug} card\nmetadata:\n  type: {type}\n---\n\n{body}";
    }

    internal static IMemoryService MemoryOf(MemoryHub h)
    {
        return h.Services.GetRequiredService<IMemoryService>();
    }

    internal static void NoErrors(JsonNode? body)
    {
        Assert.True(body?["errors"] is null, body?["errors"]?.ToJsonString());
    }

    internal static string? Code(JsonNode? body)
    {
        return body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>();
    }

    internal static async Task<long> OrgAsync(MemoryHub h, string name)
    {
        return (await h.Services.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => o.Name == name).Id;
    }

    internal static async Task<long> ProjectAsync(MemoryHub h, string key)
    {
        return (await h.Services.GetRequiredService<IUbtService>().ProjectsAsync(Ct)).Single(p => p.Key == key).Id;
    }

    internal static Task<T> ReadAsync<T>(MemoryHub h, Func<MemoryDbContext, CancellationToken, Task<T>> read)
    {
        return h.Services.GetRequiredService<HubReader>().ReadAsync<MemoryDbContext, T>(read, Ct);
    }

    internal static Task WriteAsync(MemoryHub h, Func<MemoryDbContext, Task> write)
    {
        return h.Services.GetRequiredService<HubWriter>().WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var db = s.Db<MemoryDbContext>();
            await write(db);
            return await db.SaveChangesAsync(c);
        }, Ct);
    }

    /// <summary>
    ///     L (<see cref="Shared" />) is cut first from P2's card shared-b, then WK's shared-a takes the same line: one fact of
    ///     two cards whose source is P2's. WK's mixed card holds M and X, a fact of P2. Only WK's directory is switched.
    /// </summary>
    internal static async Task<Seeded> SeedAsync(params string[] args)
    {
        var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Args = args,
            Projects = [new NewProject(MemoryHub.WorkOrg, DataClass.Work, P2, "Second project")],
            ExtraRoots = [new ExtraRoot("acme-org", MemoryHub.WorkOrg), new ExtraRoot("second", MemoryHub.WorkOrg, P2)],
            Cards = new Dictionary<string, IReadOnlyList<(string, string)>>
            {
                ["personal"] =
                [
                    ("owner.md", Card("owner-prefs", "user", "The owner likes short answers.\n")),
                    ("empty-note.md", Card("empty-note", "reference", "# Notes\n"))
                ],
                [Path.Combine("personal", "archive")] =
                    [("old-plan.md", Card("old-plan", "project", "The old plan shipped in spring.\n"))],
                ["work"] = [("mixed.md", Card("mixed", "project", "The mixed card line.\n"))],
                ["acme-org"] = [("org-wide.md", Card("org-wide", "reference", "The org-wide rule holds.\n"))],
                ["second"] =
                    [("shared-b.md", Card("shared-b", "project", $"- {Shared}\n- The P2 secret plan is green.\n"))]
            }
        });
        try
        {
            // every root read at once (a partial run classes a new card the strictest); L was cut from shared-b first
            var roots = h.Services.GetRequiredService<MemoryConfig>().Roots;
            await File.WriteAllTextAsync(Path.Combine(h.Root("work"), "shared-a.md"),
                Card("shared-a", "project", $"- {Shared}\n"), Ct);
            await h.Services.GetRequiredService<IMemoryImporter>().ImportAsync(
                new MemoryImportOptions(roots, false) { Configured = roots },
                ChangeContext.Owner, Ct);

            var (acme, p2, wk) = (await OrgAsync(h, MemoryHub.WorkOrg), await ProjectAsync(h, P2),
                await ProjectAsync(h, MemoryHub.WorkProject));
            var x = await MemoryOf(h).AddFactAsync(new NewFact(acme, p2, FactType.Project, "The P2 agent fact."),
                ChangeContext.Owner, Ct);
            var cards = (await ReadAsync(h,
                    (db, c) => db.Cards.Select(k => new { k.Id, k.Slug, k.RealPath }).ToListAsync(c)))
                .ToDictionary(k => k.Slug, k => (k.Id, Path: k.RealPath));
            var ids = await ReadAsync(h, (db, c) => db.Facts.Select(f => new { f.Id, f.Text }).ToListAsync(c));
            await WriteAsync(h, async db =>
            {
                db.CardFacts.Add(new CardFact
                { CardId = cards["mixed"].Id, FactId = x.Id, OrgId = acme, Ordinal = 50 });
                foreach (var d in await db.Directories.Where(d => d.ProjectId == wk).ToListAsync(Ct))
                    d.State = DirectoryState.Flipped;
                var shared = ids.Single(f => f.Text == Shared).Id;
                db.Conflicts.Add(new FileConflict
                {
                    OrgId = acme, CardId = cards["shared-b"].Id, HubFactId = shared, HubText = "the hub's deploy words",
                    FileText = "",
                    Notice = FileConflict.FileEditApplied, DetectedAt = DateTimeOffset.UtcNow
                });
                db.Conflicts.Add(new FileConflict
                {
                    OrgId = await OrgAsync(h, MemoryHub.PersonalOrg), CardId = cards["old-plan"].Id, HubText = "",
                    FileText = "",
                    Notice = $"{FileConflict.ContentKept} {cards["old-plan"].Path}.kept: the hub's version",
                    DetectedAt = DateTimeOffset.UtcNow
                });
            });
            var facts = new Dictionary<string, FactView>(StringComparer.Ordinal);
            foreach (var f in ids)
                facts[f.Text] = await MemoryOf(h).GetFactAsync(new FactRef(f.Id), Ct);
            facts[x.Text] = x;
            return new Seeded(h, facts, cards);
        }
        catch
        {
            await h.DisposeAsync();
            throw;
        }
    }

    internal static string FactId(string displayId)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes("Fact:" + displayId));
    }

    internal static void Junction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var a in new[] { "/c", "mklink", "/J", link, target })
            start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"mklink /J failed: {p.StandardError.ReadToEnd()}");
    }

    /// <summary>The seeded hub: facts by their text, cards by slug, and the real path of each card.</summary>
    internal sealed record Seeded(
        MemoryHub Hub,
        IReadOnlyDictionary<string, FactView> Facts,
        IReadOnlyDictionary<string, (long Id, string Path)> Cards)
    {
        public FactView this[string fact] => Facts[fact];
    }

    /// <summary>One scope's exact visible set.</summary>
    /// <param name="Facts">The texts of the facts it sees, retired ones included.</param>
    /// <param name="Shared">L's cards as the scope sees them; null when it does not see L.</param>
    /// <param name="SourceIsP2">L's <c>source.ref</c> is shared-b's path; else null.</param>
    internal sealed record Row(
        string Name,
        object Scope,
        string[] Cards,
        string[] Facts,
        int FileOwned,
        int Conflicts,
        string[] ConflictCards,
        int Directories,
        string[]? Shared,
        string? SharedOwner,
        bool SourceIsP2,
        string[] Roots);
}
