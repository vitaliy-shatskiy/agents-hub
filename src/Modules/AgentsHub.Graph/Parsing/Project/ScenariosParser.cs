using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// scenarios: each dynamic diagram of the scenarios file is walked from its entry points through the code to the
/// tables and stores, as a scenario node with steps. What the code does not hold is a not-derived step, never an
/// invented one.
/// </summary>
public sealed partial class ScenariosParser(ProjectSetup setup) : IGraphParser
{
    public string Name => "scenarios";

    public bool Accepts(string path)
    {
        return setup.Options.ScenariosFile is { } f && HarnessText.IsOneOf(path, [f]);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(input.Text);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"{input.Path}: not valid JSON: {ex.Message}", ex);
        }

        if (root?["scenarios"] is not JsonArray list)
            throw new FormatException($"{input.Path}: no 'scenarios' array");
        var catalog = setup.Catalog;
        // one repository only: the scenarios are about their own
        var repo = PlannedParser.OwnRepo(setup, input.Path);
        var facts = repo is null ? RepoFacts.Empty : catalog.For(repo);
        var env = new Env(facts, setup.Options);
        var file = HarnessText.FileOf(input);
        var hits = new List<Hit>();
        var attrs = new List<NodeAttrDraft>();
        var derived = new Dictionary<string, (NodeDraft Node, Derivation Walk)>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not JsonObject sc)
                continue;
            var at = $"{input.Path}: scenarios[{i}]";
            var id = Text(sc["id"], at + ".id");
            if (string.IsNullOrEmpty(id))
                continue;
            var name = Text(sc["name"], at + ".name") ?? id;
            if (derived.TryGetValue(id, out var first))
            {
                // one node, one attribute row: a second scenario of an id is reported, never merged
                first.Walk.Skipped($"a second scenario with the id \"{id}\" (\"{name}\") is skipped");
                continue;
            }

            var node = new NodeDraft(new NodeRef(NodeKinds.Scenario, ProjectText.InRepo(repo, "scenario:" + id)), name);
            var d = new Derivation(env, repo);
            var entries = sc["entries"] switch { JsonArray a => a.ToList(), { } one => [one], _ => [] };
            d.Run(entries, at + ".entries");
            derived[id] = (node, d);
        }

        foreach (var (node, d) in derived.Values)
        {
            hits.Add(new Hit(file, node, EdgeKinds.Implements, null));
            foreach (var n in d.Named)
                hits.Add(new Hit(node.Ref, n, EdgeKinds.Names, null));
            attrs.Add(new NodeAttrDraft(node.Ref, d.Attr(node.Label)));
        }

        return Hits.Collect(hits) with { Attrs = attrs };
    }

    [GeneratedRegex(@"(?<!\.\s*)\b(?:File|Directory)\s*\.\s*(\w+)\(")]
    private static partial Regex FileCall();

    /// <summary>A string field, null when absent; other JSON is the file's error.</summary>
    private static string? Text(JsonNode? node, string field)
    {
        return node switch
        {
            null => null,
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            _ => throw new FormatException($"{field} is not a string")
        };
    }

    private sealed class Env
    {
        public Env(RepoFacts facts, ProjectOptions options)
        {
            Facts = facts;
            Ix = facts.CSharp;
            Rpcs = [.. facts.Rpcs.Keys];
            GrpcClasses =
            [
                .. Ix.Registrations.Where(r => r.Kind == "gRPC service").Select(r => r.Implementation)
                    .Distinct(StringComparer.Ordinal)
            ];
            Registered = [.. Ix.Registrations.Select(r => r.Implementation)];
            foreach (var a in options.Access ?? [])
                Access[a.Class] = a.Kind;
            foreach (var s in options.Stores ?? [])
            {
                foreach (var c in s.Classes)
                    Store[c] = s.Id;
                foreach (var c in s.FileUsers ?? [])
                    FileStore[c] = s.Id;
            }

            Stores = options.Stores ?? [];
            var cli = facts.Projects.FirstOrDefault(p =>
                p.IsExe && Ix.Registrations.All(r => facts.OwnerOf(r.File) != p));
            CliName = cli is null ? "cli" : cli.Assembly ?? cli.Name;
            CliProject = cli?.Name;
            foreach (var c in Ix.Classes.Values)
                foreach (var m in c.Methods)
                {
                    // a verb is its static Command member in kebab case; the first declared wins
                    if (m.IsStatic && m.Returns == "Command")
                        Verbs.TryAdd(ProjectText.Kebab(m.Name), (c, m));
                    if (options.HookRunType is { } run && m.Name.EndsWith("Async", StringComparison.Ordinal) &&
                        m.IsStatic && m.Params.Count > 0 && m.Params[0].Type == run)
                        HookVerbs.TryAdd(ProjectText.Kebab(m.Name[..^"Async".Length]), (c, m));
                }

            if (options.LogEntityAttribute is { } attr)
                foreach (var file in Ix.Classes.Values.SelectMany(c => c.Files).Distinct(StringComparer.Ordinal))
                    if (Ix.Text(file) is { } t)
                        foreach (Match m in LogEntitiesParser.AttributeRegex(attr).Matches(ProjectText.Blank(t)))
                            if (facts.EntityTables.TryGetValue(m.Groups["cls"].Value, out var tables))
                                Logged.UnionWith(tables);
            Walk = new C4Parser.Walk(facts);

            void Check(string what, string name)
            {
                if (!Ix.Classes.ContainsKey(name) && !Ix.Types.ContainsKey(name))
                    Unresolved.Add($"declared {what} {name} (planned/roles.json) is not in the code");
            }

            foreach (var s in Stores)
            {
                foreach (var c in s.Classes)
                    Check($"store class of \"{s.Id}\"", c);
                foreach (var c in s.FileUsers ?? [])
                    Check($"class working on the files of \"{s.Id}\"", c);
            }

            foreach (var a in options.Access ?? [])
                Check($"{a.Kind} access class", a.Class);
        }

        public RepoFacts Facts { get; }
        public CSharpIndex Ix { get; }
        public HashSet<string> Rpcs { get; }

        /// <summary>Classes mapped as gRPC services, in registration order.</summary>
        public IReadOnlyList<string> GrpcClasses { get; }

        public HashSet<string> Registered { get; }
        public Dictionary<string, string> Access { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Store { get; } = new(StringComparer.Ordinal);

        /// <summary>A class working on a store's files, to the store: its file operations are steps.</summary>
        public Dictionary<string, string> FileStore { get; } = new(StringComparer.Ordinal);

        public List<string> Unresolved { get; } = [];

        public IReadOnlyList<DeclaredStore> Stores { get; }
        public string CliName { get; }
        public string? CliProject { get; }
        public Dictionary<string, (CsClass Cls, CsMethod Method)> Verbs { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, (CsClass Cls, CsMethod Method)> HookVerbs { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Logged { get; } = new(StringComparer.Ordinal);
        public C4Parser.Walk Walk { get; }
    }

    /// <param name="Node">The one node the step names (D34); null when none or several.</param>
    private sealed record Step(
        int N,
        string From,
        string To,
        string Label,
        string Kind,
        string? File,
        int? Line,
        string? Section,
        string? Cond = null,
        string? Note = null,
        IReadOnlyList<string>? Tables = null,
        NodeRef? Node = null);

    private sealed class Derivation(Env env, string? repo)
    {
        private readonly Dictionary<string, int> _expandedAt = new(StringComparer.Ordinal);

        private readonly Dictionary<NodeRef, NodeDraft> _named = [];
        private readonly HashSet<string> _stack = new(StringComparer.Ordinal);
        private readonly List<Step> _steps = [];
        private readonly List<string> _used = [];
        private string? _section;
        private HashSet<string> _seenInEntry = new(StringComparer.Ordinal);
        private bool _stopped;

        public IEnumerable<NodeDraft> Named => _named.Values;

        private void Touch(string id)
        {
            if (!_used.Contains(id))
                _used.Add(id);
        }

        private NodeRef Name(NodeDraft n)
        {
            _named.TryAdd(n.Ref, n);
            return n.Ref;
        }

        private Step? Emit(string from, string to, string label, (string File, int Line)? src, string kind = "call",
            bool once = false, string? cond = null, string? note = null,
            IReadOnlyList<string>? tables = null, NodeRef? node = null)
        {
            var k = $"{from}>{to}>{label}";
            if (once && _seenInEntry.Contains(k))
                return null;
            _seenInEntry.Add(k);
            Touch(from);
            Touch(to);
            var s = new Step(_steps.Count + 1, from, to, label, kind, src?.File, src?.Line, _section,
                string.IsNullOrEmpty(cond) ? null : cond, note, tables, node);
            _steps.Add(s);
            return s;
        }

        private void Missing(string at, string why)
        {
            Touch(at);
            _steps.Add(new Step(_steps.Count + 1, at, at, "not derived: " + why, "missing", null, null, _section));
        }

        private (string File, int Line) SrcOf(CsMethod m, int offset)
        {
            return (Rel(m.File), CsText.LineOf(env.Ix.Text(m.File) ?? "", m.BodyStart + offset));
        }

        private (string File, int Line) At(CsMethod m)
        {
            return (Rel(m.File), m.Line);
        }

        private string Rel(string file)
        {
            return repo is not null && file.StartsWith(repo + "/", HarnessText.PathComparison)
                ? file[(repo.Length + 1)..]
                : file;
        }

        private string Lifeline(CsClass cls, string cur)
        {
            return env.Registered.Contains(cls.Name) || env.GrpcClasses.Contains(cls.Name) ? cls.Name : cur;
        }

        /// <summary>A call into a sibling namespace is a step on the caller's own lifeline.</summary>
        private static bool CrossesModule(CsClass from, CsClass to)
        {
            var (a, b) = (from.Namespace, to.Namespace);
            return a.Length > 0 && b.Length > 0 && from.Project == to.Project && a != b &&
                   !a.StartsWith(b + ".", StringComparison.Ordinal) && !b.StartsWith(a + ".", StringComparison.Ordinal);
        }

        private void StoreSteps(string access, CsClass cls, string raw, string body, (string File, int Line) src)
        {
            var write = env.Access[access] == "write";
            var tables = env.Walk.TablesIn(cls, raw, body, new HashSet<CsMethod>(ReferenceEqualityComparer.Instance))
                .Order(StringComparer.Ordinal).ToList();
            var named = tables.Select(t => Name(new NodeDraft(new NodeRef(NodeKinds.Table, ProjectText.InRepo(repo, t)),
                env.Facts.TableLabels.GetValueOrDefault(t, t)))).ToList();
            Emit(access, "db",
                tables.Count > 0
                    ? (write ? "one transaction: " : "reads: ") + string.Join(", ", tables)
                    : "not derived: the tables this call touches", src,
                tables.Count > 0 ? "store" : "missing", tables: tables.Count > 0 ? tables : null,
                node: named.Count == 1 ? named[0] : null);
            var logged = tables.Where(env.Logged.Contains).ToList();
            if (write && logged.Count > 0)
                Emit(access, "log", "change-log rows, same transaction", src, "store", tables: logged);
        }

        private void Walk(CsClass cls, CsMethod method, string cur, int depth,
            (CsClass Cls, string Raw, string Body, (string File, int Line) Src, string Cond)? span, string? until)
        {
            var key = $"{cls.Name}.{method.Name}/{method.Params.Count}";
            if (_stack.Contains(key) || depth > 12 || _stopped)
                return;
            _stack.Add(key);
            foreach (var s in env.Ix.Calls(cls, method, env.Rpcs))
            {
                if (_stopped)
                    break;
                var src = SrcOf(method, s.Offset);
                var cond = CsText.Enclosing(method.Body, s.Offset);
                if (s.Kind == "rpc")
                {
                    var rpcs = (env.Facts.Rpcs.GetValueOrDefault(s.Rpc!) ?? [])
                        .Select(r => Name(new NodeDraft(new NodeRef(NodeKinds.Rpc, r.Key), r.Label))).ToList();
                    Emit(cur, "pipe", "rpc " + s.Rpc, src, cond: cond, note: "gRPC over the named pipe",
                        node: rpcs.Count == 1 ? rpcs[0] : null);
                    if (until == "rpc")
                    {
                        _stopped = true;
                        break;
                    }

                    // an rpc two listeners serve is reported, never guessed
                    var serving = C4Parser.Serving(env.Facts, s.Rpc!).Select(x => x.Class).Distinct().ToList();
                    if (serving.Count != 1)
                    {
                        Missing("pipe", serving.Count == 0
                            ? $"no handler for rpc {s.Rpc} in {(env.GrpcClasses.Count > 0 ? string.Join(", ", env.GrpcClasses) : "a gRPC service class")}"
                            : $"rpc {s.Rpc} is served by {string.Join(" and ", serving.Select(x => x.Name))}: the call does not say which");
                        continue;
                    }

                    var g = serving[0];
                    var h = g.Methods.First(x => x.Name == s.Rpc && x.IsOverride);
                    Emit("pipe", g.Name, s.Rpc!, At(h));
                    Walk(g, h, g.Name, depth + 1, null, until);
                }
                else if (s.Kind == "fs")
                {
                    if (env.FileStore.TryGetValue(cls.Name, out var store))
                        Emit(cur, store, s.Label!, src, "store", true, cond);
                }
                else if (s.Kind == "dispatch")
                {
                    // one step for the whole table, to the class of the receiver's declared type
                    var table = s.Table!;
                    var ctor = cls.Methods.FirstOrDefault(x => x.IsCtor);
                    var recv = ctor is null ? null : env.Ix.LocalsOf(ctor).GetValueOrDefault(table.Receiver);
                    Emit(cur, recv is not null && env.Ix.Classes.ContainsKey(recv) ? recv : cur,
                        $"one of {table.Names.Count} handlers, chosen by rpc name: {string.Join(", ", table.Names)}",
                        src, cond: cond,
                        note:
                        $"handler table at {Rel(table.File)}:{table.Line}; each handler then runs as in its own scenario");
                }
                else
                {
                    var target = s.Target!;
                    var callee = s.Method!;
                    if (env.Store.TryGetValue(target.Name, out var storeId))
                    {
                        if (!callee.IsStatic)
                            Emit(cur, storeId, $"{target.Name}.{callee.Name}", src, "store", true, cond);
                        continue;
                    }

                    var onFiles = !env.Access.ContainsKey(target.Name) && !env.Registered.Contains(target.Name) &&
                                  !env.GrpcClasses.Contains(target.Name)
                                  && FileCall().IsMatch(callee.Body);
                    if (onFiles)
                        Emit(cur, target.Name, $"{target.Name}.{callee.Name}", src, "store", true, cond,
                            "files; the class is not a declared store");
                    var end = s.End > 0 ? s.End : method.Body.Length;
                    var own = (cls, method.Raw[s.Offset..end], method.Body[s.Offset..end], src, cond);
                    if (env.Access.ContainsKey(target.Name))
                    {
                        var viaHelper = span is not null && method.Name == callee.Name;
                        var direct = callee.Params.Any(x => x.Type is "Func" or "Action");
                        Emit(cur, target.Name, callee.Name, viaHelper ? span!.Value.Src : src,
                            cond: viaHelper ? span!.Value.Cond : cond);
                        // tables come from the caller's expression or the member's own text; the step stands at
                        // the access member
                        if (viaHelper)
                            StoreSteps(target.Name, span!.Value.Cls, span.Value.Raw, span.Value.Body, At(callee));
                        else if (direct)
                            StoreSteps(target.Name, own.cls, own.Item2, own.Item3, At(callee));
                        else
                            StoreSteps(target.Name, target, callee.Raw, callee.Body, At(callee));
                        continue;
                    }

                    var to = callee.IsStatic ? cur : Lifeline(target, cur);
                    if (to == cur)
                    {
                        if (!onFiles && CrossesModule(cls, target))
                            Emit(cur, cur, $"{target.Name}.{callee.Name}", src, once: true, cond: cond,
                                note: $"in the same process, into {target.Namespace} from {cls.Namespace}");
                        Walk(target, callee, cur, depth + 1, target == cls ? own : null, until);
                        continue;
                    }

                    var tkey = $"{target.Name}.{callee.Name}/{callee.Params.Count}";
                    var before = _expandedAt.TryGetValue(tkey, out var b) ? b : (int?)null;
                    var st = Emit(cur, to, callee.Name, src, cond: cond,
                        note: before is { } bn ? $"continues as from step {bn}" : null);
                    if (before is not null || st is null)
                        continue;
                    _expandedAt[tkey] = st.N;
                    Walk(target, callee, to, depth + 1, null, until);
                }
            }

            _stack.Remove(key);
        }

        private NodeDraft Component(CsClass c)
        {
            return new NodeDraft(
                new NodeRef(NodeKinds.Component,
                    ProjectText.InRepo(repo,
                        "component:" + (c.Namespace.Length > 0 ? c.Namespace + "." : "") + c.Name)), c.Name);
        }

        /// <summary>A note reported as a missing step in its own section.</summary>
        public void Skipped(string why)
        {
            _section = "Declared inputs that are not read";
            Missing("cli", why);
        }

        public void Run(List<JsonNode?> entries, string field)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                var (at, until) = entries[i] is JsonObject o
                    ? (Text(o["at"], $"{field}[{i}].at") ?? "", Text(o["until"], $"{field}[{i}].until"))
                    : (Text(entries[i], $"{field}[{i}]") ?? "", null);
                var colon = at.IndexOf(':', StringComparison.Ordinal);
                var (kind, name) = colon < 0 ? (at, "") : (at[..colon], at[(colon + 1)..]);
                _stopped = false;
                _seenInEntry = new HashSet<string>(StringComparer.Ordinal);
                if (until is not null && until != "rpc")
                {
                    _section = at;
                    Missing("cli",
                        $"unknown \"until\" value \"{until}\" on the entry {at} (known: rpc): the walk was not cut");
                }

                if (kind is "verb" or "hook")
                {
                    var found = (kind == "verb" ? env.Verbs : env.HookVerbs).TryGetValue(name, out var v) ? v : default;
                    var label = kind == "verb" ? $"{env.CliName} {name}" : $"{env.CliName} hook {name}";
                    _section = label;
                    if (found.Method is null)
                    {
                        Missing("cli", $"no {(kind == "verb" ? "CLI verb" : "hook verb")} \"{name}\" in the code");
                        continue;
                    }

                    var verb = Name(new NodeDraft(new NodeRef(kind == "verb" ? NodeKinds.CliVerb : NodeKinds.HookVerb,
                        ProjectText.InRepo(repo,
                            kind == "verb" ? $"{env.CliName} {found.Cls.Name}.{found.Method.Name}" : label)), label));
                    Emit("actor", "cli", label, At(found.Method), node: verb);
                    Walk(found.Cls, found.Method, "cli", 0, null, until);
                    Ended("cli", at, until);
                }
                else if (kind == "method")
                {
                    var dot = name.IndexOf('.', StringComparison.Ordinal);
                    var (cn, mn) = dot < 0 ? (name, "") : (name[..dot], name[(dot + 1)..]);
                    var cls = env.Ix.Classes.GetValueOrDefault(cn);
                    var m = cls?.Methods.FirstOrDefault(x => x.Name == mn);
                    if (cls is null || m is null)
                    {
                        _section = name;
                        Missing("cli", $"no member {name} in the code");
                        continue;
                    }

                    var cur = env.Registered.Contains(cls.Name) ? cls.Name :
                        cls.Project == env.CliProject ? "cli" : cls.Name;
                    var from = CallerOf(cls, m, cn, mn);
                    _section = from is { } f ? $"{name}, called from {f}" : name;
                    if (from is null)
                        Missing(cur, $"nothing in the code calls {name}");
                    Walk(cls, m, cur, 0, null, until);
                    Ended(cur, at, until);
                }
                else
                {
                    _section = at;
                    Missing("cli", $"unknown entry point {at}");
                }
            }

            if (_steps.Count == 0)
                Missing("cli", "no entry point");
            // said in every diagram: any may have lost a step to it
            if (env.Unresolved.Count > 0)
            {
                _section = "Declared inputs that no longer resolve";
                foreach (var u in env.Unresolved)
                    Missing("cli", u);
            }

            // a registered or gRPC class lifeline is a component of the C4 map
            foreach (var id in _used)
                if ((env.Registered.Contains(id) || env.GrpcClasses.Contains(id)) &&
                    env.Ix.Classes.GetValueOrDefault(id) is { } c)
                    Name(Component(c));
        }

        /// <summary>The first member calling Class.Member(, as Caller.Member.</summary>
        private string? CallerOf(CsClass cls, CsMethod m, string cn, string mn)
        {
            var call = new Regex(@"\b" + Regex.Escape(cn) + @"\." + Regex.Escape(mn) + @"\(", RegexOptions.None,
                Regex.InfiniteMatchTimeout);
            foreach (var c in env.Ix.Classes.Values)
                foreach (var x in c.Methods)
                    if (!(c == cls && x == m) && call.IsMatch(x.Body))
                        return $"{c.Name}.{x.Name}";
            return null;
        }

        private void Ended(string at, string entry, string? until)
        {
            if (until == "rpc" && !_stopped)
                Missing(at, $"the walk from {entry} was to end at its first rpc call, and reaches none");
        }

        public string Attr(string name)
        {
            var order = new List<string> { "actor", "cli" };
            order.AddRange(env.Stores.Select(s => s.Id));
            order.Add("pipe");
            order.AddRange(env.GrpcClasses);
            var tail = env.Access.Keys.Concat(["db", "log"]).ToList();
            order.AddRange(_used.Where(x => !order.Contains(x) && !tail.Contains(x)));
            order.AddRange(tail);
            var labels = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["actor"] = "caller", ["cli"] = env.CliName + " CLI", ["pipe"] = "named pipe", ["db"] = "database",
                ["log"] = "change log"
            };
            foreach (var s in env.Stores)
                labels[s.Id] = s.Label;
            var actors = new JsonArray([
                .. order.Distinct().Where(_used.Contains)
                    .Select(id => (JsonNode)new JsonObject
                        { ["id"] = id, ["label"] = labels.GetValueOrDefault(id, id), ["planned"] = false })
            ]);
            var steps = new JsonArray();
            foreach (var s in _steps)
            {
                var o = new JsonObject
                {
                    ["n"] = s.N, ["from"] = s.From, ["to"] = s.To, ["label"] = s.Label, ["kind"] = s.Kind,
                    ["file"] = s.File, ["line"] = s.Line, ["section"] = s.Section,
                    ["state"] = s.Kind == "missing" ? "not-derived" : "derived"
                };
                if (s.Cond is not null)
                    o["cond"] = s.Cond;
                if (s.Note is not null)
                    o["note"] = s.Note;
                if (s.Tables is not null)
                    o["tables"] = new JsonArray([.. s.Tables.Select(t => (JsonNode)t)]);
                if (s.Node is { } named)
                    o["node"] = $"{named.Kind}:{named.Key}";
                steps.Add(o);
            }

            return new JsonObject { ["name"] = name, ["actors"] = actors, ["steps"] = steps }.ToJsonString();
        }
    }
}