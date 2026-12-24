using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    private MemoryImporter DefaultingImporter()
    {
        return new MemoryImporter(_db.Writer, _db.Reader, _ubt, _graph, Terms,
            [new TaskIdParser(), new PathParser(), new CommitParser(), new CardLinkParser()],
            defaults: new DefaultChecks(new CheckRegistry([_tree], new NoRefs())));
    }

    private sealed class NoRefs : IGitRefs
    {
        public Task<bool> RefExistsAsync(string repoPath, string gitRef, CancellationToken ct)
        {
            return Task.FromResult(false);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class Defaults : ImportTests
    {
        [Fact]
        public async Task Import_NewFactCitingOneFile_GetsFileExists_SeveralOrNone_NoCheck()
        {
            await StartAsync();
            var cited = Path.Combine(_tree, "cited.ps1");
            File.WriteAllText(cited, "x");
            File.WriteAllText(Path.Combine(Personal, "gates.md"),
                $"---\nname: gates\ndescription: gates\nmetadata:\n  type: feedback\n---\n\nThe gate is `{cited}`.\n\nNo citation here.\n\n`{cited}` and `{Path.Combine(_tree, "other.ps1")}`.\n");

            await DefaultingImporter().ImportAsync(Roots(), ChangeContext.Owner, None);

            var facts = await ReadAsync(db => db.Facts
                .Where(f => f.SourceRef != null && f.SourceRef.EndsWith("gates.md")).OrderBy(f => f.Id)
                .Select(f => new { f.Text, f.CheckId, f.CheckArgs }).ToListAsync());
            Assert.Equal(3, facts.Count);
            Assert.Equal(("file-exists", JsonSerializer.Serialize(new { path = cited })),
                (facts[0].CheckId, facts[0].CheckArgs));
            Assert.Null(facts[1].CheckId);
            Assert.Null(facts[2].CheckId);
        }

        [Fact]
        public async Task Import_WithoutDefaults_NoCheck()
        {
            await StartAsync();
            var cited = Path.Combine(_tree, "cited.ps1");
            File.WriteAllText(cited, "x");
            File.WriteAllText(Path.Combine(Personal, "gates.md"),
                $"---\nname: gates\ndescription: gates\nmetadata:\n  type: feedback\n---\n\nThe gate is `{cited}`.\n");
            await ImportAsync();
            Assert.Equal(0, await ReadAsync(db => db.Facts.CountAsync(f => f.CheckId != null)));
        }
    }
}