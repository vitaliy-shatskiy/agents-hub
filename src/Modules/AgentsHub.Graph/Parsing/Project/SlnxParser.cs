using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// slnx: a root solution references each project it lists; others (fixtures, samples) are not read.
/// A file that is no solution XML throws FormatException.
/// </summary>
public sealed class SlnxParser(ProjectSetup setup) : IGraphParser
{
    public string Name => "slnx";

    public bool Accepts(string path)
    {
        return path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        var repo = ProjectText.RepoOf(input);
        var facts = setup.Catalog.For(repo);
        if (repo is null || facts.Key is null || !HarnessText.IsDirectChildOf(input.Path, repo))
            return ParseResult.Empty;
        var doc = ProjectText.Xml(text, input.Path, "Solution");
        var dir = HarnessText.DirectoryOf(input.Path);
        var file = HarnessText.FileOf(input);
        return Hits.Collect(ProjectText.Items(doc, "Project", "Path").Select(p =>
            new Hit(file, ProjectText.StatedProject(dir, p.Value, repo, setup.Options, facts), EdgeKinds.References,
                p.Line)));
    }
}