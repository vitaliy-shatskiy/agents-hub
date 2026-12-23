using System.Text.RegularExpressions;
using AgentsHub.Core;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The committed schema the web client compiles against (Relay) is the one this build serves.</summary>
public sealed class SchemaExportTests : IDisposable
{
    // ActivityItem's, GraphEdge's, AtlasEdge's and AtlasGeneration's ids are no Node ids but carry their type name ("ActivityItem:<seq>:<kind>",
    // "GraphEdge:<id>", "AtlasEdge:<id>", "AtlasGeneration:<id>", base64; SiteActivityItem.Id, GraphRead.EdgeId, SiteAtlasGeneration.TypedId),
    // so they cannot collide with another type's id; a Node would add a node(id) read the scope rules would have to cover
    private static readonly string[] TypePrefixedIds = ["ActivityItem", "GraphEdge", "AtlasEdge", "AtlasGeneration", "FactActivityItem", "GraphActivityItem", "AtlasSourceCheck"];

    private readonly string _tmp = Directory
        .CreateDirectory(Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        Directory.Delete(_tmp, true);
    }

    // catches: a schema change without the export (the web build would compile against the old schema)
    [Fact]
    public async Task Schema_Export_IsCurrent()
    {
        var output = Path.Combine(_tmp, "agentshub.graphql");
        Assert.Equal(0, await Program.Main(["schema", "export", "--output", output]));
        var committed = Path.Combine(RepoRoot.Find(), "schema", "agentshub.graphql");
        Assert.True(File.Exists(committed),
            "export the schema: dotnet run --project src/AgentsHub.Core -- schema export --output ../../schema/agentshub.graphql");
        Assert.Equal(await File.ReadAllBytesAsync(committed, TestContext.Current.CancellationToken),
            await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken));
    }

    // catches: a decision number in a doc comment, which the schema publishes as a description
    [Fact]
    public async Task Schema_NoDescription_NamesADecision()
    {
        var output = Path.Combine(_tmp, "agentshub.graphql");
        Assert.Equal(0, await Program.Main(["schema", "export", "--output", output]));
        var lines = await File.ReadAllLinesAsync(output, TestContext.Current.CancellationToken);

        Assert.NotEmpty(lines);
        Assert.DoesNotContain(lines, l => Regex.IsMatch(l, @"\bD\d{2,3}\b", RegexOptions.None, TimeSpan.FromSeconds(10)));
    }

    // catches: a type Relay cannot normalise - an `id` field outside a Node type (Relay takes any `id` as the global data id, so a numeric
    // id of one type collides with another's), or a PageInfo without the fields Relay's @connection requires
    [Fact]
    public async Task Schema_RelayReady()
    {
        var output = Path.Combine(_tmp, "agentshub.graphql");
        Assert.Equal(0, await Program.Main(["schema", "export", "--output", output]));
        var sdl = await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken);
        var types = Regex.Matches(sdl, @"^type (?<name>\w+)(?<impl>[^{]*)\{(?<body>.*?)^\}", RegexOptions.ExplicitCapture | RegexOptions.Multiline
                                                                        | RegexOptions.Singleline, TimeSpan.FromSeconds(10));
        Assert.NotEmpty(types);
        var withId = types.Where(t => Regex.IsMatch(t.Groups["body"].Value, @"^  id\s*[:(]", RegexOptions.Multiline, TimeSpan.FromSeconds(10)))
            .Where(t => !t.Groups["impl"].Value.Contains("Node", StringComparison.Ordinal))
            .Select(t => t.Groups["name"].Value)
            .Where(name => !TypePrefixedIds.Contains(name));
        Assert.Empty(withId);
        var pageInfo = types.Single(t => string.Equals(t.Groups["name"].Value, "PageInfo", StringComparison.Ordinal)).Groups["body"].Value;
        foreach (var field in new[]
                 {
                     "hasNextPage: Boolean!", "hasPreviousPage: Boolean!", "startCursor: String", "endCursor: String"
                 })
            Assert.Contains(field, pageInfo, StringComparison.Ordinal);
    }
}