using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// c4: the containers and components of a repository, each written by the file that states it. A running project is
/// a process container; a DbContext, store class or listener a store or endpoint container. A component is a type
/// the host registers, with the public methods an rpc handler reaches and the tables they touch.
/// </summary>
public sealed partial class C4Parser(ProjectSetup setup) : IGraphParser
{
    public const int MaxMethods = 100;

    private static readonly ConditionalWeakTable<RepoFacts, Walk> Walks = new();

    public string Name => "c4";

    public bool Accepts(string path)
    {
        return path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var repo = ProjectText.RepoOf(input);
        var facts = setup.Catalog.For(repo);
        var path = HarnessText.Norm(input.Path);
        if (repo is null || facts.Key is null)
            return ParseResult.Empty;
        return path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            ? Project(input, path, repo, facts)
            : Code(input, path, repo, facts);
    }

    [GeneratedRegex(@"\.ListenNamedPipe\(")]
    private static partial Regex ListenPipe();

    [GeneratedRegex(@"\bnew\s+NamedPipeClientStream\(")]
    private static partial Regex PipeClient();

    [GeneratedRegex(@"\bListen(?:Localhost|AnyIP)\(\s*(\d+)")]
    private static partial Regex ListenPort();

    [GeneratedRegex(@"\.\s*(\w+)\b")]
    private static partial Regex MemberAccess();

    [GeneratedRegex(@"(?<![\w.])(\w+)\s*(?:<[^<>()]*>)?\(")]
    private static partial Regex PlainCall();

    private ParseResult Project(ParseInput input, string path, string repo, RepoFacts facts)
    {
        var p = facts.Projects.FirstOrDefault(x => string.Equals(x.Csproj, path, HarnessText.PathComparison));
        if (p is null || !IsProcess(p, facts))
            return ParseResult.Empty;
        var node = Container(repo, facts, "container:" + p.Name, p.Name, "process", p);
        var hits = new[]
            { new Hit(ProjectText.ProjectNode(input.Path, repo, setup.Options).Ref, node, EdgeKinds.Implements, 1) };
        return Hits.Collect(hits) with { Attrs = [new NodeAttrDraft(node.Ref, ContainerAttr("process", p, facts), 1)] };
    }

    private ParseResult Code(ParseInput input, string path, string repo, RepoFacts facts)
    {
        var owner = facts.OwnerOf(path);
        if (owner is null)
            return ParseResult.Empty;
        var ix = facts.CSharp;
        var file = HarnessText.FileOf(input);
        var text = input.Text;
        // blanking is the parse's cost: only a file that can hold a context or an endpoint is blanked
        var mayHold =
            text.Contains("DbContext", StringComparison.Ordinal) || text.Contains("Listen", StringComparison.Ordinal)
                                                                 || text.Contains("NamedPipeClientStream",
                                                                     StringComparison.Ordinal);
        var blank = mayHold ? ProjectText.Blank(text) : "";
        var hits = new List<Hit>();
        var attrs = new List<NodeAttrDraft>();

        void AddContainer(string key, string label, string role, int line, RepoProject? usedBy)
        {
            var node = Container(repo, facts, key, label, role, owner);
            hits.Add(new Hit(file, node, EdgeKinds.Implements, line));
            if (!attrs.Exists(a => a.Node == node.Ref))
                attrs.Add(new NodeAttrDraft(node.Ref, ContainerAttr(role, owner, facts), line));
            if (usedBy is not null)
                hits.Add(new Hit(ContainerRef(repo, usedBy), node, EdgeKinds.References, line));
        }

        var host = Host(facts);
        var process = IsProcess(owner, facts) ? owner : host;
        foreach (var t in (mayHold ? CsText.Types(text, blank) : []).Where(t => t.Bases.Contains("DbContext")))
            AddContainer("store:db:" + t.Name, t.Name, "store", t.Line, process);
        foreach (var s in setup.Options.Stores ?? [])
            if (s.Classes.Count > 0 && ix.Types.TryGetValue(s.Classes[0], out var sc) && Same(sc.File, path))
                AddContainer("store:" + s.Id, s.Label, StoreRole(s.Sub), sc.Line, process);
        // a pipe is keyed by its project (two listeners are two pipes); a client connects to the listener
        // PipeTarget picks
        if (ListenPipe().Match(blank) is { Success: true } lp)
            AddContainer("endpoint:pipe:" + owner.Name, "named pipe", "endpoint", HarnessText.LineOf(text, lp.Index),
                process);
        if (PipeClient().Match(blank) is { Success: true } pc && PipeTarget(facts, owner, path) is { } listener)
            hits.Add(new Hit(ContainerRef(repo, owner),
                Container(repo, facts, "endpoint:pipe:" + listener.Name, "named pipe", "endpoint", listener),
                EdgeKinds.References,
                HarnessText.LineOf(text, pc.Index)));
        foreach (Match m in ListenPort().Matches(blank))
            AddContainer("endpoint:port:" + m.Groups[1].Value, "port " + m.Groups[1].Value, "endpoint",
                HarnessText.LineOf(text, m.Index), process);
        var components = Components(ix);
        foreach (var (name, regs) in components)
        {
            var t = ix.Types[name];
            if (!Same(t.File, path))
                continue;
            var node = Component(repo, t);
            hits.Add(new Hit(file, node, EdgeKinds.Implements, t.Line));
            foreach (var dep in t.Deps.Distinct(StringComparer.Ordinal)
                         .Where(d => d != name && components.ContainsKey(d)))
                hits.Add(new Hit(node.Ref, Component(repo, ix.Types[dep]), EdgeKinds.References, t.Line));
            foreach (var b in t.Bases.Distinct(StringComparer.Ordinal)
                         .Where(b => b != name && components.ContainsKey(b)))
                hits.Add(new Hit(node.Ref, Component(repo, ix.Types[b]), EdgeKinds.Implements, t.Line));
            attrs.Add(new NodeAttrDraft(node.Ref, ComponentAttr(t, regs, repo, facts), t.Line));
        }

        return Hits.Collect(hits) with { Attrs = attrs };
    }

    private static bool Same(string a, string b)
    {
        return string.Equals(HarnessText.Norm(a), b, HarnessText.PathComparison);
    }

    /// <summary>A store's role: an index, else files.</summary>
    private static string StoreRole(string? sub)
    {
        return sub?.Contains("index", StringComparison.OrdinalIgnoreCase) == true ? "index" : "files";
    }

    private static RepoProject? Host(RepoFacts facts)
    {
        return facts.CSharp.Registrations.Where(r => r.Kind == "gRPC service").Select(r => facts.OwnerOf(r.File))
            .FirstOrDefault(p => p is not null);
    }

    private static bool Implements(CsClass service, RpcRef rpc)
    {
        return service.Bases.Contains(rpc.Label[..rpc.Label.LastIndexOf('.', StringComparison.Ordinal)] + "Base");
    }

    /// <summary>The mapped gRPC classes serving rpc; where a base names the rpc's service, only those.</summary>
    internal static List<(CsRegistration Registration, CsClass Class)> Serving(RepoFacts facts, string rpc)
    {
        var ix = facts.CSharp;
        var over = ix.Registrations.Where(r => r.Kind == "gRPC service")
            .Select(r => (Registration: r, Class: ix.Classes.GetValueOrDefault(r.Implementation)))
            .Where(s => s.Class is not null && s.Class.Methods.Any(m => m.IsOverride && m.Name == rpc))
            .Select(s => (s.Registration, Class: s.Class!)).ToList();
        var refs = facts.Rpcs.GetValueOrDefault(rpc) ?? [];
        var named = over.Where(s => refs.Any(x => Implements(s.Class, x))).ToList();
        return named.Count > 0 ? named : over;
    }

    /// <summary>
    /// The listener a pipe client connects to. With several, the one whose classes serve the client's rpc calls; an
    /// ambiguous answer is null: no edge is better than an edge to the wrong pipe.
    /// </summary>
    private static RepoProject? PipeTarget(RepoFacts facts, RepoProject owner, string path)
    {
        var ix = facts.CSharp;
        var listeners = ix.Registrations.Where(r => r.Kind == "gRPC service").Select(r => facts.OwnerOf(r.File))
            .OfType<RepoProject>().Distinct().ToList();
        if (listeners.Count <= 1)
            return listeners.FirstOrDefault();

        List<RepoProject> Listening(string rpc)
        {
            return
            [
                .. Serving(facts, rpc).Select(s => facts.OwnerOf(s.Registration.File)).OfType<RepoProject>().Distinct()
            ];
        }

        var rpcs = facts.Rpcs.Keys.ToHashSet(StringComparer.Ordinal);
        // by the member's own file: a class name two projects declare is one class of the index
        var members = ix.Classes.Values.SelectMany(c => c.Methods.Select(m => (Class: c, Method: m)))
            .Where(x => facts.OwnerOf(HarnessText.Norm(x.Method.File)) == owner).ToList();
        foreach (var tier in (IEnumerable<(CsClass Class, CsMethod Method)>[])
                 [members.Where(x => Same(x.Method.File, path)), members])
        {
            var reached = tier.SelectMany(x => ix.Calls(x.Class, x.Method, rpcs)).Where(c => c.Kind == "rpc")
                .Select(c => c.Rpc!).Distinct(StringComparer.Ordinal)
                .SelectMany(Listening).Distinct().ToList();
            if (reached.Count > 0)
                return reached.Count == 1 ? reached[0] : null;
        }

        return null;
    }

    private static bool IsProcess(RepoProject p, RepoFacts facts)
    {
        return p.IsExe || p.Sdk?.Contains("Sdk.Web", StringComparison.Ordinal) == true || Host(facts) == p;
    }

    private static NodeRef ContainerRef(string repo, RepoProject p)
    {
        return new NodeRef(NodeKinds.Container, ProjectText.InRepo(repo, "container:" + p.Name));
    }

    private static NodeDraft Container(string repo, RepoFacts facts, string key, string label, string role,
        RepoProject p)
    {
        return new NodeDraft(new NodeRef(NodeKinds.Container, ProjectText.InRepo(repo, key)), label);
    }

    // folder is the project's repository-relative folder
    private static string ContainerAttr(string role, RepoProject p, RepoFacts facts)
    {
        return new JsonObject { ["role"] = role, ["folder"] = Relative(facts.Key!, p.Dir), ["project"] = p.Name }
            .ToJsonString();
    }

    private static string Relative(string repo, string dir)
    {
        return string.Equals(dir, repo, HarnessText.PathComparison) ? "" :
            dir.StartsWith(repo + "/", HarnessText.PathComparison) ? dir[(repo.Length + 1)..] : dir;
    }

    private static NodeDraft Component(string repo, CsClass t)
    {
        return new NodeDraft(
            new NodeRef(NodeKinds.Component,
                ProjectText.InRepo(repo, "component:" + (t.Namespace.Length > 0 ? t.Namespace + "." : "") + t.Name)),
            t.Name);
    }

    /// <summary>
    ///     Each registered implementation and, when the code declares it, the service type it is registered as.
    /// </summary>
    private static Dictionary<string, List<string>> Components(CSharpIndex ix)
    {
        var o = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        void Add(string type, string word)
        {
            if (!ix.Types.ContainsKey(type))
                return;
            if (!o.TryGetValue(type, out var list))
                o[type] = list = [];
            if (!list.Contains(word))
                list.Add(word);
        }

        foreach (var r in ix.Registrations)
        {
            Add(r.Implementation, r.Service == r.Implementation ? r.Kind : $"{r.Kind} as {r.Service}");
            if (r.Service != r.Implementation)
                Add(r.Service, $"{r.Kind}, implemented by {r.Implementation}");
        }

        return o;
    }

    private string ComponentAttr(CsClass t, List<string> regs, string repo, RepoFacts facts)
    {
        var declared = (setup.Options.Stores ?? []).Any(s => s.Classes.Contains(t.Name));
        var methods = new JsonArray();
        var total = 0;
        if (t.Kind != "interface" && facts.CSharp.Classes.TryGetValue(t.Name, out var cls))
        {
            var walk = Walks.GetValue(facts, f => new Walk(f));
            var publicOnes = cls.Methods.Where(m => m.IsPublic && !m.IsCtor).ToList();
            total = publicOnes.Count;
            foreach (var m in publicOnes)
            {
                if (methods.Count >= MaxMethods)
                    break;
                if (!walk.Rpcs.TryGetValue(m, out var rpcs))
                    continue;
                methods.Add(new JsonObject
                {
                    ["name"] = m.Name,
                    ["line"] = m.Line,
                    ["rpcs"] = new JsonArray([.. rpcs.Order(StringComparer.Ordinal).Select(x => (JsonNode)x)]),
                    ["tables"] = new JsonArray([
                        .. walk.TablesBelow(cls, m).Order(StringComparer.Ordinal)
                            .Select(x => (JsonNode)ProjectText.InRepo(repo, x))
                    ])
                });
            }
        }

        return new JsonObject
        {
            ["kind"] = declared ? "store" : t.Kind,
            ["namespace"] = t.Namespace,
            ["project"] = t.Project,
            ["registered"] = new JsonArray([.. regs.Select(x => (JsonNode)x)]),
            ["methods"] = methods,
            ["methodsTotal"] = total
        }.ToJsonString();
    }

    /// <summary>
    ///     The call walk from every rpc handler: which members each rpc reaches and the tables they touch.
    /// </summary>
    internal sealed class Walk
    {
        private readonly Dictionary<CsMethod, List<(CsClass Cls, CsMethod Method)>> _calls =
            new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<CsClass, (Regex? Names, Dictionary<string, List<string>> Tables)> _consts =
            new(ReferenceEqualityComparer.Instance);

        private readonly RepoFacts _facts;

        private readonly Lock
            _gate = new(); // files are parsed side by side over one walk

        private readonly Dictionary<CsMethod, HashSet<string>> _own = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<string> _rpcNames;
        private readonly Dictionary<CsMethod, HashSet<string>> _tables = new(ReferenceEqualityComparer.Instance);
        private Regex? _tableNames;

        public Walk(RepoFacts facts)
        {
            _facts = facts;
            _rpcNames = [.. facts.Rpcs.Keys];
            var ix = facts.CSharp;
            foreach (var r in ix.Registrations.Where(r => r.Kind == "gRPC service"))
            {
                if (!ix.Classes.TryGetValue(r.Implementation, out var svc))
                    continue;
                foreach (var h in svc.Methods.Where(m => m.IsOverride && _rpcNames.Contains(m.Name)))
                {
                    // the service the class implements, when its base names one of the rpc's services
                    var refs = facts.Rpcs[h.Name];
                    var own = refs.Where(x => Implements(svc, x)).ToList();
                    var keys = (own.Count > 0 ? own : refs).Select(x => x.Key).ToList();
                    Visit(svc, h, keys);
                }
            }
        }

        /// <summary>Member to the rpc keys whose handler reaches it.</summary>
        public Dictionary<CsMethod, HashSet<string>> Rpcs { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>Each member expanded once, without depth limit or recursion.</summary>
        private void Visit(CsClass cls, CsMethod handler, List<string> keys)
        {
            var seen = new HashSet<CsMethod>(ReferenceEqualityComparer.Instance) { handler };
            var todo = new Stack<(CsClass Cls, CsMethod Method)>();
            todo.Push((cls, handler));
            while (todo.TryPop(out var at))
                foreach (var (target, m) in CallsOf(at.Cls, at.Method))
                {
                    if (!Rpcs.TryGetValue(m, out var set))
                        Rpcs[m] = set = new HashSet<string>(StringComparer.Ordinal);
                    set.UnionWith(keys);
                    if (seen.Add(m))
                        todo.Push((target, m));
                }
        }

        private List<(CsClass Cls, CsMethod Method)> CallsOf(CsClass cls, CsMethod m)
        {
            if (!_calls.TryGetValue(m, out var o))
                _calls[m] = o =
                [
                    .. _facts.CSharp.Calls(cls, m, _rpcNames).Where(c => c.Kind == "call")
                        .Select(c => (c.Target!, c.Method!))
                ];
            return o;
        }

        private HashSet<string> Own(CsClass cls, CsMethod m)
        {
            if (!_own.TryGetValue(m, out var o))
                _own[m] = o = TablesIn(cls, m.Raw, m.Body, new HashSet<CsMethod>(ReferenceEqualityComparer.Instance));
            return o;
        }

        private IEnumerable<string> TablesNamed(string text)
        {
            _tableNames ??= _facts.TableLabels.Count == 0
                ? null
                : new Regex(
                    @"\b(?:" + string.Join('|',
                        _facts.TableLabels.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) + @")\b",
                    RegexOptions.None, Regex.InfiniteMatchTimeout);
            return _tableNames is null ? [] : _tableNames.Matches(text).Select(x => x.Value);
        }

        private (Regex? Names, Dictionary<string, List<string>> Tables) ConstsOf(CsClass cls)
        {
            if (_consts.TryGetValue(cls, out var o))
                return o;
            var tables = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var (k, v) in cls.Consts)
                if (TablesNamed(v).Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } named)
                    tables[k] = named;
            var names = tables.Count == 0
                ? null
                : new Regex(
                    @"\b(?:" + string.Join('|', tables.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) +
                    @")\b", RegexOptions.None, Regex.InfiniteMatchTimeout);
            return _consts[cls] = (names, tables);
        }

        public HashSet<string> TablesBelow(CsClass cls, CsMethod m)
        {
            using var _ = _gate.EnterScope();
            if (_tables.TryGetValue(m, out var done))
                return done;
            // cached only when whole: a member of a call cycle never reads a half-filled set
            var o = new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<CsMethod>(ReferenceEqualityComparer.Instance) { m };
            var todo = new Stack<(CsClass Cls, CsMethod Method)>();
            todo.Push((cls, m));
            while (todo.TryPop(out var at))
            {
                o.UnionWith(Own(at.Cls, at.Method));
                foreach (var c in CallsOf(at.Cls, at.Method))
                    if (seen.Add(c.Method))
                        todo.Push(c);
            }

            return _tables[m] = o;
        }

        /// <summary>
        ///     DbSet properties, table names in the text, constants naming a table and same-class helpers taking the
        ///     context.
        /// </summary>
        public HashSet<string> TablesIn(CsClass cls, string raw, string body, HashSet<CsMethod> seen)
        {
            using var _ = _gate.EnterScope();
            var o = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in MemberAccess().Matches(body))
                if (_facts.DbSets.TryGetValue(m.Groups[1].Value, out var t))
                    o.Add(t);
            o.UnionWith(TablesNamed(raw));
            var (names, constTables) = ConstsOf(cls);
            if (names is not null)
                foreach (Match m in names.Matches(body))
                    o.UnionWith(constTables[m.Value]);
            foreach (Match m in PlainCall().Matches(body))
                foreach (var h in cls.Methods.Where(x =>
                             x.Name == m.Groups[1].Value && x.Params.Any(p => IsContext(p.Type))))
                    if (seen.Add(h))
                        o.UnionWith(TablesIn(cls, h.Raw, h.Body, seen));
            return o;
        }

        private bool IsContext(string type)
        {
            return type.EndsWith("DbContext", StringComparison.Ordinal) ||
                   (_facts.CSharp.Classes.TryGetValue(type, out var c) && c.Bases.Contains("DbContext"));
        }
    }
}