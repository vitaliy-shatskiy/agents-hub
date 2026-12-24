using System.Diagnostics.CodeAnalysis;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory.Import;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class Batching : ImportTests
    {
        [Fact]
        public async Task Import_MoreLinkingCardsThanABatch_LinksAndCitationsWrittenInOneTransactionPerBatchOfCards()
        {
            await StartAsync();
            const int Cards = MemoryImporter.BatchCards + 1;
            var root = Path.Combine(_tree, "batching", "memory");
            Directory.CreateDirectory(root);
            for (var i = 0; i < Cards; i++)
                File.WriteAllText(Path.Combine(root, $"card-{i:00}.md"),
                    CardText($"card-{i:00}", $"Note {i} follows [[card-{(i + 1) % Cards:00}]]."));

            await Importer().ImportAsync(Only([new MemoryRoot(root, "Personal", "AA")]), ChangeContext.Owner, None);

            // every card writes a links-to and a citing edge, so every batch writes rows; the holds edges before them go one card at a time
            var rows = (await _db.LogAsync()).Where(r =>
                r.Entity == "graph-edge" && !r.After.Contains("\"parser:holds\"", StringComparison.Ordinal)).ToList();
            Assert.Contains(rows, r => r.After.Contains($"\"{EdgeKinds.LinksTo}\"", StringComparison.Ordinal));
            Assert.Contains(rows, r => r.After.Contains($"\"{EdgeKinds.Cites}\"", StringComparison.Ordinal));
            Assert.All(rows, r => Assert.NotNull(r.WriteId));
            Assert.Equal((Cards + MemoryImporter.BatchCards - 1) / MemoryImporter.BatchCards,
                rows.Select(r => r.WriteId).Distinct().Count());
        }
    }
}