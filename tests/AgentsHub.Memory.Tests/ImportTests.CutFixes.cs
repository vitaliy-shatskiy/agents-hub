using System.Diagnostics.CodeAnalysis;
using AgentsHub.Memory.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    private static readonly Dictionary<string, string> Fabrikam = new() { ["Fabrikam"] = "Acme" };

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class CutFixes : ImportTests
    {
        [Fact]
        public async Task IndexLine_WithAParenthesisedEntry_IndexesItsCard_AndItsTextReachesTheClassDecision()
        {
            await StartAsync(Fabrikam);
            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"),
                "# Memory\n\n- [Commit style](commit-style.md) ([unlisted](unlisted.md)) — Fabrikam notes\n- [Kettle](kettle.md) — kettle\n");
            var r = await ImportAsync();
            Assert.DoesNotContain(r.Unindexed,
                u => u.Directory.EndsWith(Path.Combine("personal", "memory"), StringComparison.Ordinal) &&
                     u.File is "unlisted.md" or "commit-style.md");
            // the work term sits only in the line's hook: both cards it indexes are work (fails safe: never lower)
            Assert.Equal((_work, _work),
                (await CardOrgAsync(Path.Combine(Personal, "unlisted.md")),
                    await CardOrgAsync(Path.Combine(Personal, "commit-style.md"))));
            Assert.Equal(_personal, await CardOrgAsync(Path.Combine(Personal, "shared.md")));
        }

        [Fact]
        public async Task IndexLine_ThatDoesNotParse_LeavesItsCardsUnindexed()
        {
            await StartAsync();
            File.WriteAllText(Path.Combine(Personal, "MEMORY.md"),
                "- [Commit style](commit-style.md) (see [unlisted](unlisted.md)) — notes\n");
            var r = await ImportAsync();
            Assert.Contains(r.Unindexed,
                u => u.Directory.EndsWith(Path.Combine("personal", "memory"), StringComparison.Ordinal) &&
                     u.File == "unlisted.md");
            Assert.Contains(r.Unindexed,
                u => u.Directory.EndsWith(Path.Combine("personal", "memory"), StringComparison.Ordinal) &&
                     u.File == "commit-style.md");
        }

        [Fact]
        public async Task TopLevelType_TypesTheCard_UnknownValue_StaysUntyped()
        {
            await StartAsync();
            File.WriteAllText(Path.Combine(Personal, "old-shape.md"),
                "---\nname: old-shape\ntype: project\n---\n\nThe release train leaves on Thursdays.\n");
            File.WriteAllText(Path.Combine(Personal, "both.md"),
                "---\nname: both\ntype: project\nmetadata:\n  type: user\n---\n\nThe owner reads logs first.\n");
            File.WriteAllText(Path.Combine(Personal, "odd.md"), "---\nname: odd\ntype: banana\n---\n\nAn odd type.\n");
            // a number is never an enum value; an empty metadata.type is no type and never lets the top-level one through
            File.WriteAllText(Path.Combine(Personal, "num.md"), "---\nname: num\ntype: 2\n---\n\nA numbered type.\n");
            File.WriteAllText(Path.Combine(Personal, "empty.md"),
                "---\nname: empty\ntype: project\nmetadata:\n  type: ''\n---\n\nAn empty type.\n");
            var r = await ImportAsync();
            Assert.Equal(["empty.md", "num.md", "odd.md", "shared.md"],
                r.UntypedCards.Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.Equal(FactType.Reference,
                await ReadAsync(db =>
                    db.Facts.Where(f => f.Text == "A numbered type.").Select(f => f.Type).SingleAsync()));
            Assert.Equal(FactType.Project,
                await ReadAsync(db =>
                    db.Facts.Where(f => f.Text.StartsWith("The release train")).Select(f => f.Type).SingleAsync()));
            Assert.Equal(FactType.User,
                await ReadAsync(db =>
                    db.Facts.Where(f => f.Text.StartsWith("The owner reads")).Select(f => f.Type).SingleAsync()));
            Assert.Equal(FactType.Reference,
                await ReadAsync(db => db.Facts.Where(f => f.Text == "An odd type.").Select(f => f.Type).SingleAsync()));
        }
    }
}