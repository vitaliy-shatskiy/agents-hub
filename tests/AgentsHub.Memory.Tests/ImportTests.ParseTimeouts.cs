using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
    private sealed class TimesOutOn(IGraphParser inner, string path) : IGraphParser
    {
        public string Name => inner.Name;

        public bool Accepts(string p)
        {
            return inner.Accepts(p);
        }

        public ParseResult Parse(ParseInput input)
        {
            return RealPaths.Resolve(input.Path).Equals(path, StringComparison.OrdinalIgnoreCase)
                ? throw new RegexMatchTimeoutException()
                : inner.Parse(input);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    public sealed class ParseTimeouts : ImportTests
    {
        [Theory]
        [InlineData("card-links")]
        [InlineData("task-ids")]
        public async Task ParseOutOfTime_CardReported_RunFinishesTheOtherCards(string timingOut)
        {
            await StartAsync();
            var kettle = RealPaths.Resolve(Path.Combine(Personal, "kettle.md"));
            IGraphParser[] parsers = [new TaskIdParser(), new PathParser(), new CommitParser(), new CardLinkParser()];
            var importer = new MemoryImporter(_db.Writer, _db.Reader, _ubt, _graph, Terms,
                [.. parsers.Select(p => p.Name == timingOut ? new TimesOutOn(p, kettle) : p)]);

            var r = await importer.ImportAsync(Roots(), ChangeContext.Owner, None);

            Assert.Equal([kettle], r.ParseTimeouts);
            var clean = await Importer().ImportAsync(Roots(), ChangeContext.Owner, None);
            Assert.Equal(clean.CardsPerOrg, r.CardsPerOrg);
            Assert.Empty(clean.ParseTimeouts);
        }
    }
}
