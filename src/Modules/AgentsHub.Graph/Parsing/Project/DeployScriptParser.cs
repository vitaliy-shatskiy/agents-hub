using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// deploy-script: the service, account, directories, pipe, registry key and binary the install script declares,
/// with declared attributes; the probe writes the observed half under its own origin.
/// </summary>
public sealed class DeployScriptParser(ProjectSetup setup) : IGraphParser
{
    public string Name => "deploy-script";

    public bool Accepts(string path)
    {
        return setup.Options.InstallScript is { } s && HarnessText.Norm(path)
            .EndsWith("/" + s.Replace('\\', '/').TrimStart('/'), HarnessText.PathComparison);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var repo = ProjectText.RepoOf(input);
        if (repo is null || setup.Options.InstallScript is not { } install)
            return ParseResult.Empty;
        var path = HarnessText.Norm(input.Path);
        var rel = install.Replace('\\', '/').TrimStart('/');
        if (!string.Equals(path, repo + "/" + rel, HarnessText.PathComparison))
            return ParseResult.Empty;
        var facts = setup.Catalog.For(repo);
        var decl = DeployScript.ParseInstall(HarnessText.TextOf(input), rel,
            r => facts.Scripts.GetValueOrDefault(HarnessText.Norm(repo + "/" + r)), null,
            setup.Options.PipeSetting);
        return Graph(decl, HarnessText.FileOf(input));
    }

    internal static ParseResult Graph(DeployDeclaration d, NodeRef file)
    {
        var groups = Groups(d, out var service);
        var nodes = new List<NodeDraft>();
        var edges = new List<EdgeDraft>();
        var attrs = new List<NodeAttrDraft>();

        int? LineOf(DeployFact f)
        {
            var i = f.Src.LastIndexOf(':', StringComparison.Ordinal);
            return i > 0 && f.Src[..i] == d.File &&
                   int.TryParse(f.Src[(i + 1)..], CultureInfo.InvariantCulture, out var n)
                ? n
                : null;
        }

        foreach (var grp in groups)
        {
            var (node, list, keys) = (grp.Node, grp.Facts, grp.Keys);
            nodes.Add(node);
            var first = list.Select(LineOf).FirstOrDefault(l => l is not null);
            var hub = node.Ref.Kind == NodeKinds.Directory ? Right(list, "service account") : null;
            var owner = node.Ref.Kind == NodeKinds.Directory ? Right(list, "installing user") : null;
            attrs.Add(new NodeAttrDraft(node.Ref,
                Attrs(list, keys,
                    node.Ref.Kind == NodeKinds.Directory && (hub ?? owner) is not null ? (hub, owner) : null), first));
            if (service is not null && node.Ref == service.Node.Ref)
                edges.Add(new EdgeDraft(file, EdgeKinds.Implements, node.Ref, Line: first));
            else if (service is not null)
                edges.Add(new EdgeDraft(service.Node.Ref, EdgeKinds.References, node.Ref, Line: first,
                    Attrs: hub is null
                        ? null
                        : AttrJson.Canonical(JsonSerializer.Serialize(new { quiet = true, access = hub }))));
            else
                edges.Add(new EdgeDraft(file, EdgeKinds.Implements, node.Ref, Line: first));
        }

        return new ParseResult(nodes, edges, attrs);
    }

    /// <summary>The nodes a declaration is drawn as; the probe observes under the same keys.</summary>
    public static IReadOnlyList<DeployNode> NodesOf(DeployDeclaration d)
    {
        return
        [
            .. Groups(d, out _).Select(g => new DeployNode(g.Node,
                g.Keys.ToDictionary(k => k.Key, k => g.Facts.Last(f => f.T == k.Value), StringComparer.Ordinal)))
        ];
    }

    private static List<Grp> Groups(DeployDeclaration d, out Grp? service)
    {
        var groups = new List<Grp>();

        Grp Group(string kind, string key, string label, bool unresolved)
        {
            var at = groups.FindIndex(g => g.Node.Ref == new NodeRef(kind, key));
            if (at >= 0)
                return groups[at];
            var g = new Grp(new NodeDraft(new NodeRef(kind, key), label, unresolved ? true : null));
            groups.Add(g);
            return g;
        }

        static void Add(Grp g, DeployFact f, string key)
        {
            g.Facts.Add(f);
            g.Keys[key] = f.T;
        }

        var nameFact = d.Facts.FirstOrDefault(f => f.Sec == "Service" && f.T == "name");
        service = nameFact is null
            ? null
            : Group(NodeKinds.Service, d.Service ?? Key(nameFact), d.Service ?? Key(nameFact), d.Service is null);
        var accountFact = d.Facts.FirstOrDefault(f => f.Sec == "Account" && f.T == "local user");
        var account = d.Account is { } a ? Group(NodeKinds.Account, a, a, false)
            : accountFact is not null ? Group(NodeKinds.Account, Key(accountFact), Key(accountFact), true) : null;
        var binaryFact = d.Facts.FirstOrDefault(f => f.Sec == "Service" && f.T == "binary");
        foreach (var f in d.Facts)
            switch (f.Sec)
            {
                case "Service" or "Event log":
                    if (service is { } s)
                        Add(s, f, f.Sec == "Event log" ? "event log " + f.T : f.T);
                    break;
                case "Account":
                    if (account is { } ac)
                        Add(ac, f, f.T);
                    break;
                case "Directories":
                    var dir = f.Probe?.Path ?? d.Facts.Where(x => x.Sec == "Directories" && x.Declared == "created")
                        .Select(x => x.T)
                        .Where(p => f.T == p || f.T.StartsWith(p + ": ", StringComparison.Ordinal))
                        .OrderByDescending(p => p.Length).FirstOrDefault() ?? f.T;
                    var g = Group(NodeKinds.Directory, dir, dir,
                        DeployScript.UnresolvedIn(dir).Count > 0 || (f.NotDerived is not null && f.T == dir));
                    Add(g, f, f.T == dir ? "created" : f.T[(dir.Length + 2)..]);
                    break;
                case "Pipe":
                    var pipe = d.Pipe is { } p
                        ? Group(NodeKinds.Endpoint, @"\\.\pipe\" + p, @"\\.\pipe\" + p, false)
                        : service;
                    if (pipe is { } pg)
                        Add(pg, f, ReferenceEquals(pipe, service) ? "pipe " + f.T : f.T);
                    break;
                case "Registry":
                    var keyFact = d.Facts.FirstOrDefault(x => x.Sec == "Registry" && x.T == "value");
                    var key = keyFact is null
                        ? null
                        : Regex.Match(keyFact.Declared, @"^(.*)\\Environment \(multi-string\)$", RegexOptions.None,
                            Regex.InfiniteMatchTimeout);
                    if (key is { Success: true })
                        Add(
                            Group(NodeKinds.RegistryKey, key.Groups[1].Value, key.Groups[1].Value,
                                keyFact!.NotDerived is not null), f, f.T == "value" ? "value" : "setting " + f.T);
                    else if (service is { } s2)
                        Add(s2, f, "registry " + f.T);
                    break;
                case "Binary":
                    if (binaryFact is { NotDerived: null } bf)
                        Add(Group(NodeKinds.File, bf.Declared, Path.GetFileName(bf.Declared.Replace('\\', '/')), false),
                            f, f.T);
                    else if (service is { } s3)
                        Add(s3, f, f.T);
                    break;
            }

        return groups;
    }

    /// <summary>An unresolved fact keys by its value as shown.</summary>
    private static string Key(DeployFact f)
    {
        return f.Declared.Length > 0 ? f.Declared : f.T;
    }

    private static string? Right(List<DeployFact> facts, string who)
    {
        return facts.FirstOrDefault(f => f.Probe is { K: "dir.grant" } p && p.Who == who)?.Probe!.Right;
    }

    private static string Attrs(List<DeployFact> facts, Dictionary<string, string> keys,
        (string? Hub, string? Owner)? access)
    {
        var declared = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var templates = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var notDerived = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var chosenBy = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, t) in keys)
        {
            var f = facts.Last(x => x.T == t);
            declared[key] = f.Declared;
            if (f.NotDerived is { } why)
                notDerived[key] = why;
            if (f.Probe?.Tpl is { } tpl && DeployScript.ParamsIn(tpl).Count > 0)
                templates[key] = Regex.Replace(tpl, "\u0003(\\w+)\u0004", "{$1}", RegexOptions.None,
                    Regex.InfiniteMatchTimeout);
            if (f.Via is { Count: > 0 } via)
                chosenBy[key] = string.Join("; ",
                    via.Select(v => $"{v.Fn} ({v.Src}){(v.Said.Length > 0 ? ": " + v.Said : "")}"));
        }

        var o = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["declared"] = declared,
            ["installed"] = null,
            ["observed"] = null,
            ["state"] = notDerived.Count == declared.Count ? "not derived" : "declared"
        };
        if (access is { } a)
            o["access"] = new SortedDictionary<string, string?>(StringComparer.Ordinal)
            { ["hub"] = a.Hub, ["owner"] = a.Owner };
        if (templates.Count > 0)
            o["templates"] = templates;
        if (notDerived.Count > 0)
            o["notDerived"] = notDerived;
        if (chosenBy.Count > 0)
            o["chosenBy"] = chosenBy;
        return AttrJson.Canonical(JsonSerializer.Serialize(o));
    }

    private sealed class Grp(NodeDraft node)
    {
        public NodeDraft Node { get; } = node;
        public List<DeployFact> Facts { get; } = [];
        public Dictionary<string, string> Keys { get; } = new(StringComparer.Ordinal);
    }
}