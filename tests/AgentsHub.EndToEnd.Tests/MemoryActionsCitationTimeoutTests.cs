using System.Text.RegularExpressions;
using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static AgentsHub.EndToEnd.Tests.GraphqlFactMutationKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A citation parse that runs out of its match timeout.</summary>
public sealed class MemoryActionsCitationTimeoutTests
{
    [Fact]
    public async Task AddFact_CitationParseTimesOut_LogsIt_OtherCitationsWritten()
    {
        using var logs = new LogCapture();
        await using var h = await MemoryHub.StartAsync(new MemoryHubOptions
        {
            Configure = b =>
            {
                b.Logging.AddProvider(logs);
                b.Services.AddKeyedSingleton<IReadOnlyList<IGraphParser>>(MemoryActions.CitationsKey,
                    new IGraphParser[] { new TimingOutParser(), new TaskIdParser() });
            }
        });
        var (org, pid) = await ProjectAsync(h, "DM");

        var fact = await Actions(h).AddFactAsync(new NewFact(org, pid, FactType.Project, "Builds follow DM-1."),
            null, ChangeContext.Owner, Ct);

        Assert.Contains(logs.Entries, e => e.Level == LogLevel.Warning &&
                                           e.Message.Contains($"fact {fact.Id}:", StringComparison.Ordinal) &&
                                           e.Message.Contains(TimingOutParser.ParserName, StringComparison.Ordinal));
        var cites = await h.Services.GetRequiredService<IGraphService>().NeighborsAsync(
            new NodeRef(NodeKinds.Fact, new FactRef(fact.Id).ToString()), 1, [EdgeKinds.Cites], 10, Ct);
        var task = Assert.Single(cites);
        Assert.Equal("task:DM-1", task.Node.Ref.ToString());
        Assert.Equal("parser:fact-" + new TaskIdParser().Name, task.Origin);
    }

    private sealed class TimingOutParser : IGraphParser
    {
        public const string ParserName = "timing-out";

        public string Name => ParserName;

        public bool Accepts(string path)
        {
            return true;
        }

        public ParseResult Parse(ParseInput input)
        {
            throw new RegexMatchTimeoutException(input.Text, "x", TimeSpan.FromMilliseconds(1));
        }
    }
}
