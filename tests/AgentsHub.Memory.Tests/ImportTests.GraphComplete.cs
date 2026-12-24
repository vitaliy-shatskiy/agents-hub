using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    private static string Key(string path)
    {
        return CardFingerprinter.NodeKey(RealPaths.Resolve(path));
    }

    private static NodeRef CardRef(string path)
    {
        return new NodeRef(NodeKinds.Card, Key(path));
    }

    private static string CardText(string slug, string body, string type = "reference")
    {
        return $"---\nname: {slug}\nmetadata:\n  type: {type}\n---\n\n{body}\n";
    }

    private static bool TryLink(string link, string target, bool directory = false)
    {
        try
        {
            if (directory)
                Directory.CreateSymbolicLink(link, target);
            else
                File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private async Task<int> LogCountAsync()
    {
        return (await _db.LogAsync()).Count;
    }

    private Task<MemoryImportReport> ImportAsync(MemoryImportOptions roots)
    {
        return Importer().ImportAsync(roots, ChangeContext.Owner, None);
    }

    private async Task AssertGraphCompleteAsync()
    {
        foreach (var card in await ReadAsync(db => db.Cards.ToListAsync(TestContext.Current.CancellationToken)))
        {
            var node = await _graph.NodeAsync(new NodeRef(NodeKinds.Card, CardFingerprinter.NodeKey(card.RealPath)),
                None);
            Assert.NotNull(node);
            Assert.Equal(card.ContentHash, node.Fingerprint);
            var holds = await _graph.NeighborsAsync(node.Ref, 1, [EdgeKinds.Holds], 50, None, WalkDirection.Out);
            var facts = await ReadAsync(db =>
                db.CardFacts.Where(x => x.CardId == card.Id && !x.IsRemoved).Select(x => x.FactId).Distinct()
                    .CountAsync(TestContext.Current.CancellationToken));
            Assert.Equal(facts, holds.Count);
        }
    }
}
