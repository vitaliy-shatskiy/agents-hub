using System.Text.Json.Nodes;
using System.Xml.Linq;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// csproj: a listed project references its projects, packages and protos; Directory.Packages.props gives package
/// versions. A path holding an MSBuild property or a glob is an unresolved node keyed as stated. A project's test
/// mark and VersionOverrides are attributes. A file that is no MSBuild XML throws FormatException.
/// </summary>
public sealed class CsprojParser(ProjectSetup setup) : IGraphParser
{
    public string Name => "csproj";

    public bool Accepts(string path)
    {
        return path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
               || string.Equals(HarnessText.FileNameOf(path), "Directory.Packages.props",
                   StringComparison.OrdinalIgnoreCase);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        var repo = ProjectText.RepoOf(input);
        var facts = setup.Catalog.For(repo);
        var isProject = input.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);
        if (isProject && !facts.IsListedProject(input.Path))
            return ParseResult.Empty;
        var doc = ProjectText.Xml(text, input.Path, "Project");
        if (!isProject)
        {
            var props = HarnessText.FileOf(input);
            // the last stated version wins
            var versions = new Dictionary<string, (string Version, int? Line)>(StringComparer.Ordinal);
            foreach (var e in Elements(doc, "PackageVersion"))
                if (Attr(e, "Include") is { Length: > 0 } id && Attr(e, "Version") is { Length: > 0 } version)
                    versions[id] = (version, ProjectText.LineOf(e));
            return Hits.Collect(ProjectText.Items(doc, "PackageVersion", "Include")
                    .Select(p => new Hit(props, Package(p.Value), EdgeKinds.References, p.Line)))
                with
            {
                Attrs =
                    [
                        .. versions.Select(v => new NodeAttrDraft(new NodeRef(NodeKinds.Package, v.Key),
                            new JsonObject { ["version"] = v.Value.Version }.ToJsonString(),
                            v.Value.Line))
                    ]
            };
        }

        var dir = HarnessText.DirectoryOf(input.Path);
        var self = ProjectText.ProjectNode(input.Path, repo, setup.Options);
        var hits = ProjectText.Items(doc, "ProjectReference", "Include")
            .Select(r => new Hit(self.Ref, ProjectText.StatedProject(dir, r.Value, repo, setup.Options, facts),
                EdgeKinds.References, r.Line))
            .Concat(ProjectText.Items(doc, "PackageReference", "Include")
                .Select(p => new Hit(self.Ref, Package(p.Value), EdgeKinds.References, p.Line)))
            .Concat(ProjectText.Items(doc, "Protobuf", "Include").Select(p =>
            {
                var unexpanded = ProjectText.Unexpanded(p.Value); // kept as stated, unresolved
                var proto = unexpanded
                    ? ProjectText.PathFrom(dir, p.Value)
                    : facts.Spell(ProjectText.PathFrom(dir, p.Value), repo);
                return new Hit(self.Ref,
                    new NodeDraft(new NodeRef(NodeKinds.File, proto), HarnessText.FileNameOf(proto),
                        unexpanded ? true : null),
                    EdgeKinds.References, p.Line);
            }));
        // the project's test mark and each package it pins with a VersionOverride
        var overrides = new Dictionary<string, (JsonArray List, int? Line)>(StringComparer.Ordinal);
        foreach (var e in Elements(doc, "PackageReference"))
            if (Attr(e, "Include") is { Length: > 0 } id && Attr(e, "VersionOverride") is { Length: > 0 } version)
            {
                if (!overrides.TryGetValue(id, out var o))
                    overrides[id] = o = ([], ProjectText.LineOf(e));
                o.List.Add(new JsonObject { ["project"] = self.Label, ["version"] = version });
            }

        return Hits.Collect(hits, self) with
        {
            Attrs =
            [
                new NodeAttrDraft(self.Ref,
                    new JsonObject { ["test"] = self.Ref.Kind == NodeKinds.TestProject }.ToJsonString(),
                    ProjectText.LineOf(doc.Root!)),
                .. overrides.Select(o => new NodeAttrDraft(new NodeRef(NodeKinds.Package, o.Key),
                    new JsonObject { ["overrides"] = o.Value.List }.ToJsonString(),
                    o.Value.Line))
            ]
        };
    }

    private static IEnumerable<XElement> Elements(XDocument doc, string name)
    {
        return doc.Descendants().Where(e => e.Name.LocalName == name);
    }

    private static string? Attr(XElement e, string name)
    {
        return e.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;
    }

    private static NodeDraft Package(string id)
    {
        return new NodeDraft(new NodeRef(NodeKinds.Package, id), id);
    }
}