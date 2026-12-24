using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>A parameter: outer type name, type as written and name.</summary>
internal sealed record CsParam(string Type, string Full, string Name);

internal sealed record CsType(
    string Name,
    string Kind,
    IReadOnlyList<string> Mods,
    int Indent,
    string Namespace,
    IReadOnlyList<string> Bases,
    IReadOnlyList<CsParam> Params,
    int Index,
    int Line);

/// <summary>
///     A method or constructor. Body has comments and strings blanked; Raw is the same span of the source.
/// </summary>
internal sealed record CsMethod(
    int Index,
    IReadOnlyList<string> Mods,
    string Returns,
    string Name,
    IReadOnlyList<CsParam> Params,
    int BodyStart,
    int BodyEnd,
    int Line,
    string Body,
    string Raw,
    string Class)
{
    public string File { get; init; } = "";

    public bool IsStatic => Mods.Contains("static");

    public bool IsPublic => Mods.Contains("public");

    public bool IsCtor => Name == Class;

    public bool IsOverride => Mods.Contains("override");
}

/// <summary>A type's methods, constructors and typed fields, primary-constructor parameters included.</summary>
internal sealed record CsMembers(IReadOnlyList<CsMethod> Methods, IReadOnlyDictionary<string, string> Fields);

internal sealed record CsRegistration(string Kind, string Service, string Implementation, int Line, string File = "");

/// <summary>
///     Tolerant text readers of C# source: what does not match is skipped, offsets are kept so findings have lines.
/// </summary>
internal static partial class CsText
{
    private const string Mods =
        "(?:public|internal|private|protected|static|async|override|virtual|sealed|partial|unsafe|extern|new)";

    private static readonly ConcurrentDictionary<string, (Regex Member, Regex Next, Regex Field)> ByIndent =
        new(StringComparer.Ordinal);

    [GeneratedRegex(
        @"^([ \t]*)((?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|file)\s+)*)(class|record|interface|struct|enum)\s+(?:(?:class|struct)\s+)?(\w+)(?:<[^>\n]*>)?",
        RegexOptions.Multiline)]
    private static partial Regex TypeDecl();

    [GeneratedRegex(@"^\s*namespace\s+([\w.]+)", RegexOptions.Multiline)]
    private static partial Regex Namespace();

    [GeneratedRegex(@"^\s*:\s*([^{;]+)")]
    private static partial Regex BaseList();

    [GeneratedRegex(@"\bwhere\b[\s\S]*$")]
    private static partial Regex WhereClause();

    [GeneratedRegex(@"^(?:\[[^\]]*\]\s*)*(?:(?:this|params|in|ref|out|scoped)\s+)*([\s\S]+?)\s+(\w+)\s*(?:=[\s\S]*)?$")]
    private static partial Regex Param();

    [GeneratedRegex(@"^(if|for|foreach|while|switch|return|using|lock|catch|throw|await|var|new|nameof|typeof)$")]
    private static partial Regex NotAMember();

    [GeneratedRegex(@"^(return|var|await|throw|using|new|if|else)$")]
    private static partial Regex NotAFieldType();

    [GeneratedRegex(@"const\s+string\s+(\w+)\s*=\s*(?:""""""([\s\S]*?)""""""|@?""((?:[^""\\\n]|\\.)*)"")")]
    private static partial Regex ConstString();

    [GeneratedRegex(@"\bvar\s+(\w+)\s*=\s*new\s+([\w.]+)\s*[({]")]
    private static partial Regex LocalNew();

    [GeneratedRegex(
        @"\b(AddSingleton|AddScoped|AddTransient|AddHostedService|MapGrpcService|Interceptors\.Add)\s*(?:<([^>()]+)>)?\s*\(")]
    private static partial Regex Registration();

    [GeneratedRegex(@"\bnew\s+([\w.]+)\s*\(")]
    private static partial Regex Made();

    [GeneratedRegex(@"^(else\s+)?(if|catch|foreach|for|while|switch)\b|^else$|^finally$")]
    private static partial Regex BlockHead();

    [GeneratedRegex(@"^(else\s+)?if\b.*\)$|^else$|^foreach\b.*\)$")]
    private static partial Regex LineHead();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blanks();

    public static int LineOf(string text, int index)
    {
        return HarnessText.LineOf(text, Math.Clamp(index, 0, text.Length));
    }

    public static List<string> SplitTop(string list)
    {
        var o = new List<string>();
        var depth = 0;
        var cur = new StringBuilder();
        foreach (var ch in list)
        {
            if ("(<[{".Contains(ch, StringComparison.Ordinal))
                depth++;
            else if (")>]}".Contains(ch, StringComparison.Ordinal))
                depth--;
            if (ch == ',' && depth == 0)
            {
                o.Add(cur.ToString());
                cur.Clear();
            }
            else
            {
                cur.Append(ch);
            }
        }

        if (cur.ToString().Trim().Length > 0)
            o.Add(cur.ToString());
        return o;
    }

    /// <summary>The outer type name: nullability, generic arguments, array and namespace dropped.</summary>
    public static string BareType(string? t)
    {
        var s = (t ?? "").Replace("?", "", StringComparison.Ordinal);
        var lt = s.IndexOf('<', StringComparison.Ordinal);
        if (lt >= 0)
            s = s[..lt];
        if (s.EndsWith("[]", StringComparison.Ordinal))
            s = s[..^2];
        s = s.Trim();
        return s[(s.LastIndexOf('.', StringComparison.Ordinal) + 1)..];
    }

    public static IReadOnlyList<CsParam> Params(string list)
    {
        return
        [
            .. SplitTop(list).Select(p => Param().Match(Blanks().Replace(p.Trim(), " ")))
                .Where(m => m.Success).Select(m =>
                    new CsParam(BareType(m.Groups[1].Value), m.Groups[1].Value, m.Groups[2].Value))
        ];
    }

    public static IReadOnlyList<CsType> Types(string text, string? blanked = null)
    {
        var b = blanked ?? ProjectText.Blank(text);
        var ns = Namespace().Match(b);
        var o = new List<CsType>();
        foreach (Match m in TypeDecl().Matches(b))
        {
            var i = m.Index + m.Length;
            var ps = (IReadOnlyList<CsParam>)[];
            while (i < b.Length && b[i] == ' ')
                i++;
            if (i < b.Length && b[i] == '(')
            {
                var e = ProjectText.Closing(b, i);
                if (e > 0)
                {
                    ps = Params(text[(i + 1)..e]);
                    i = e + 1;
                }
            }

            var rest = BaseList().Match(b[i..Math.Min(b.Length, i + 400)]);
            var bases = rest.Success
                ? SplitTop(WhereClause().Replace(rest.Groups[1].Value, "")).Select(x => BareType(x.Split('(')[0]))
                    .Where(x => x.Length > 0).ToList()
                : [];
            o.Add(new CsType(m.Groups[4].Value, m.Groups[3].Value,
                m.Groups[2].Value.Split((char[])[' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries),
                m.Groups[1].Length, ns.Success ? ns.Groups[1].Value : "", bases, ps, m.Index,
                LineOf(text, m.Index + m.Groups[1].Length)));
        }

        return o;
    }

    [GeneratedRegex(@"(?:^|\s)(?:record|class|struct|interface|enum)\s*$")]
    private static partial Regex TypeKeyword();

    /// <summary>
    ///     Members are declarations at the first member's indentation, so a call line in a body is never one.
    /// </summary>
    public static CsMembers Members(string text, CsType type, string? blanked = null)
    {
        var b = blanked ?? ProjectText.Blank(text);
        var semi = b.IndexOf(';', type.Index, StringComparison.Ordinal);
        var open = b.IndexOf('{', type.Index, StringComparison.Ordinal);
        if (semi >= 0 && (open < 0 || semi < open))
            open = -1;
        if (open < 0)
            return new CsMembers([],
                type.Params.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last().Type, StringComparer.Ordinal));
        var end = ProjectText.Closing(b, open);
        var stop = end < 0 ? b.Length : end;
        var first = Regex.Match(b[open..stop], @"\n([ \t]+)\S");
        var ind = first.Success ? first.Groups[1].Value : new string(' ', type.Indent + 4);
        var (member, next, field) = ByIndent.GetOrAdd(ind, x => (
            new Regex("^" + x + @"(?=[A-Za-z_(])((?:" + Mods + @"\s+)*)(?:([\w<>\[\]?,.() ]+?)\s+)?(\w+)(<[\w, ]+>)?\(",
                RegexOptions.Multiline, Regex.InfiniteMatchTimeout),
            new Regex("^" + x + @"(?=[A-Za-z\[/])", RegexOptions.Multiline, Regex.InfiniteMatchTimeout),
            new Regex(
                "^" + x + @"(?=[A-Za-z_(])(?:(?:" + Mods +
                @"|readonly|const|required)\s+)*([\w<>\[\]?,. ]+?)\s+(_?\w+)\s*(?:=|;|\{)", RegexOptions.Multiline,
                Regex.InfiniteMatchTimeout)));
        var methods = new List<CsMethod>();
        for (var m = member.Match(b, open); m.Success && m.Index < stop; m = m.NextMatch())
        {
            var name = m.Groups[3].Value;
            // a nested positional record: its "return type" is a type keyword
            if (NotAMember().IsMatch(name) || (!m.Groups[2].Success && name != type.Name) ||
                TypeKeyword().IsMatch(m.Groups[2].Value))
                continue;
            var po = m.Index + m.Length - 1;
            var pe = ProjectText.Closing(b, po);
            if (pe < 0)
                continue;
            var bodyStart = pe + 1;
            var n = next.Match(b, bodyStart);
            var bodyEnd = n.Success && n.Index < stop ? n.Index : stop;
            methods.Add(new CsMethod(m.Index,
                m.Groups[1].Value.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries),
                m.Groups[2].Value.Trim(), name,
                Params(text[(po + 1)..pe]), bodyStart, bodyEnd, LineOf(text, m.Index + ind.Length),
                b[bodyStart..bodyEnd], text[bodyStart..bodyEnd], type.Name));
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var m = field.Match(b, open); m.Success && m.Index < stop; m = m.NextMatch())
            if (!NotAFieldType().IsMatch(m.Groups[1].Value.Trim()))
                fields[m.Groups[2].Value] = BareType(m.Groups[1].Value);
        foreach (var p in type.Params)
            fields[p.Name] = p.Type;
        return new CsMembers(methods, fields);
    }

    /// <summary>String constants by name, raw strings included.</summary>
    public static IReadOnlyDictionary<string, string> ConstStrings(string text)
    {
        var o = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in ConstString().Matches(text))
            o[m.Groups[1].Value] = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
        return o;
    }

    /// <summary>The header of the innermost enclosing block or brace-less condition; "" at top level.</summary>
    public static string Enclosing(string body, int offset)
    {
        var depth = 0;
        for (var i = offset - 1; i >= 0; i--)
        {
            var ch = body[i];
            if (ch == '}')
            {
                depth++;
            }
            else if (ch == '{')
            {
                if (depth > 0)
                {
                    depth--;
                    continue;
                }

                var j = i - 1;
                while (j >= 0 && char.IsWhiteSpace(body[j]))
                    j--;
                var k = j;
                var par = 0;
                for (; k >= 0; k--)
                {
                    var c = body[k];
                    if (c == ')')
                        par++;
                    else if (c == '(')
                        par--;
                    else if (par == 0 && c is ';' or '{' or '}')
                        break;
                }

                var head = Blanks().Replace(body[(k + 1)..(j + 1)].Trim(), " ");
                if (BlockHead().IsMatch(head))
                    return head;
            }
        }

        var lines = body[..offset].Split('\n').ToList();
        lines.RemoveAt(lines.Count - 1);
        var p = lines.Count > 0 ? lines[^1].Trim() : "";
        return LineHead().IsMatch(p) ? Blanks().Replace(p, " ") : "";
    }

    /// <summary>A host's registrations; AddSingleton(variable) resolves through its var declaration.</summary>
    public static IReadOnlyList<CsRegistration> Registrations(string text, string file = "")
    {
        var b = ProjectText.Blank(text);
        var locals = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in LocalNew().Matches(b))
            locals[m.Groups[1].Value] = BareType(m.Groups[2].Value);
        var o = new List<CsRegistration>();
        foreach (Match m in Registration().Matches(b))
        {
            var open = m.Index + m.Length - 1;
            var end = ProjectText.Closing(b, open);
            var arg = end > 0 ? b[(open + 1)..end] : "";
            var generic = m.Groups[2].Success ? SplitTop(m.Groups[2].Value).Select(BareType).ToList() : [];
            var made = Made().Match(arg);
            var named = Regex.Match(arg, @"^\s*(\w+)\s*$");
            var stat = Regex.Match(arg, @"^\s*([\w.]+)\s*$");
            var impl = generic.Count > 1
                ? generic[1]
                : made.Success
                    ? BareType(made.Groups[1].Value)
                    : named.Success && locals.TryGetValue(named.Groups[1].Value, out var l)
                        ? l
                        : generic.Count > 0
                            ? generic[0]
                            : stat.Success && stat.Groups[1].Value.Contains('.', StringComparison.Ordinal)
                                ? BareType(stat.Groups[1].Value[..stat.Groups[1].Value.LastIndexOf('.', StringComparison.Ordinal)])
                                : null;
            if (impl is null)
                continue;
            var kind = m.Groups[1].Value switch
            {
                "AddHostedService" => "hosted service",
                "MapGrpcService" => "gRPC service",
                "Interceptors.Add" => "gRPC interceptor",
                "AddSingleton" => "singleton",
                "AddScoped" => "scoped",
                _ => "transient"
            };
            o.Add(new CsRegistration(kind, generic.Count > 0 ? generic[0] : impl, impl, LineOf(text, m.Index), file));
        }

        return o;
    }
}

internal sealed record CsDecl(string File, string Text, CsType Type, string Project);

internal sealed record CsSource(string Path, string Text, string Project);

/// <summary>A class of the index with its partial parts joined; File and Line are its first declaration.</summary>
internal sealed class CsClass(string name, string kind, string project, string ns, string file, int line)
{
    public string Name { get; } = name;

    public string Kind { get; } = kind;

    public string Project { get; } = project;

    public string Namespace { get; } = ns;

    public string File { get; } = file;

    public int Line { get; } = line;

    public List<string> Files { get; } = [];

    public List<string> Mods { get; } = [];

    public List<CsMethod> Methods { get; } = [];

    public Dictionary<string, string> Fields { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> Consts { get; } = new(StringComparer.Ordinal);

    public List<string> Bases { get; } = [];

    public List<string> Deps { get; } = [];

    public Dictionary<string, CsDispatch> Dispatch { get; } = new(StringComparer.Ordinal);
}

/// <summary>A table of handlers: its names, the receiver its first entry calls and where it stands.</summary>
internal sealed record CsDispatch(IReadOnlyList<string> Names, string Receiver, string File, int Line);

/// <summary>
///     A call a member makes: rpc, file operation, dispatch through a handler table, or a member of an indexed class.
/// </summary>
internal sealed record CsCall(
    int Offset,
    int End,
    string Kind,
    string? Rpc = null,
    CsClass? Target = null,
    CsMethod? Method = null,
    string? Label = null,
    CsDispatch? Table = null);

/// <summary>The C# of one repository, read once per catalog snapshot. Migrations are left out.</summary>
internal sealed partial class CSharpIndex
{
    private readonly Dictionary<string, CsClass> _classes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _contextTypes = new(StringComparer.Ordinal) { "DbContext" };
    private readonly Dictionary<string, List<CsDecl>> _decls = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _impl = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _props = new(StringComparer.Ordinal);
    private readonly List<CsRegistration> _registrations = [];
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CsClass> _types = new(StringComparer.Ordinal);
    private Regex? _contextArgument;

    public static CSharpIndex Empty { get; } = new();

    /// <summary>Classes, structs and records by name, nested ones too.</summary>
    public IReadOnlyDictionary<string, CsClass> Classes => _classes;

    /// <summary>Top-level types by name (no enum): the component candidates.</summary>
    public IReadOnlyDictionary<string, CsClass> Types => _types;

    /// <summary>An interface to the first class that lists it as a base.</summary>
    public IReadOnlyDictionary<string, string> ImplementerOf => _impl;

    public IReadOnlyList<CsRegistration> Registrations => _registrations;

    [GeneratedRegex(@"^I[A-Z]")]
    private static partial Regex InterfaceName();

    [GeneratedRegex(
        @"^(if|for|foreach|while|switch|catch|nameof|typeof|sizeof|default|lock|using|when|return|await|throw|new|is|not|and|or|var|out|ref|base|this|checked|unchecked|stackalloc)$")]
    private static partial Regex Keyword();

    [GeneratedRegex(@"(?:\b(\w+)\s*\??\s*\.\s*)?\b(\w+)\s*(?:<[^<>()]*>)?\(")]
    private static partial Regex CallSite();

    [GeneratedRegex(@"\bvar\s+(\w+)\s*=\s*(?:await\s+)?new\s+([\w.]+)\s*[({]")]
    private static partial Regex VarNew();

    [GeneratedRegex(@"\bvar\s+(\w+)\s*=\s*(\w+)\.(\w+)\(")]
    private static partial Regex VarFactory();

    [GeneratedRegex(@"\b([A-Z][\w.]*)\??\s+(\w+)\s*=[^=>]")]
    private static partial Regex TypedLocal();

    [GeneratedRegex(@"(_\w+)\s*=\s*new[^{;]*\{([\s\S]*?)\n\s*\};")]
    private static partial Regex HandlerTable();

    [GeneratedRegex(@"\[""(\w+)""\]\s*=[^\n]*?\b(\w+)\.(\w+)\(")]
    private static partial Regex HandlerEntry();

    [GeneratedRegex(@"(_\w+)\.TryGetValue\([^,]+,\s*out\s+var\s+(\w+)\)")]
    private static partial Regex HandlerLookup();

    /// <summary>Every declaration of a type name, enums and nested types included.</summary>
    public IReadOnlyList<CsDecl> DeclsOf(string name)
    {
        return _decls.TryGetValue(name, out var l) ? l : [];
    }

    public string? Text(string file)
    {
        return _texts.GetValueOrDefault(file);
    }

    /// <summary>Indexes the sources in order, leaving out Migrations.</summary>
    public static CSharpIndex Build(IEnumerable<CsSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var ix = new CSharpIndex();
        foreach (var (file, text, project) in sources)
        {
            if (file.Contains("/Migrations/", StringComparison.Ordinal))
                continue;
            ix._texts[file] = text;
            var b = ProjectText.Blank(text);
            var consts = CsText.ConstStrings(text);
            ix._registrations.AddRange(CsText.Registrations(text, file));
            foreach (var t in CsText.Types(text, b))
            {
                if (!ix._decls.TryGetValue(t.Name, out var decls))
                    ix._decls[t.Name] = decls = [];
                decls.Add(new CsDecl(file, text, t, project));
                if (t.Kind == "enum")
                    continue;
                var mem = CsText.Members(text, t, b);
                var deps = t.Params.Select(p => p.Type).ToList();
                if (t.Kind != "interface")
                    deps.AddRange(mem.Methods.Where(m => m.IsCtor).SelectMany(m => m.Params.Select(p => p.Type)));
                if (t.Indent == 0)
                    Add(ix._types, t, project, file, mem, consts, deps);
                if (t.Kind == "interface")
                    continue;
                var c = Add(ix._classes, t, project, file, mem, consts, deps);
                foreach (var x in t.Bases.Where(x => InterfaceName().IsMatch(x)))
                    ix._impl.TryAdd(x, t.Name);
                // a file's handler tables are read into each class it declares
                foreach (Match d in HandlerTable().Matches(text))
                    if (HandlerEntry().Matches(d.Groups[2].Value) is { Count: > 0 } entries)
                        c.Dispatch[d.Groups[1].Value] = new CsDispatch([.. entries.Select(e => e.Groups[1].Value)],
                            entries[0].Groups[2].Value, file, CsText.LineOf(text, d.Index));
            }
        }

        // a name that means one type everywhere resolves x.Name.Call( chains
        foreach (var g in ix._classes.Values.SelectMany(c => c.Fields).Where(f => char.IsUpper(f.Key[0]))
                     .GroupBy(f => f.Key, StringComparer.Ordinal))
            if (g.Select(f => f.Value).Distinct(StringComparer.Ordinal).Count() == 1)
                ix._props[g.Key] = g.First().Value;
        ix.ReadContextNames();
        return ix;
    }

    [GeneratedRegex(@"\bDbContextOptions(?:<[^<>]*>)?\s+(\w+)\s*[,)=;]")]
    private static partial Regex ContextOptions();

    /// <summary>
    ///     The DbContext types and the names their instances go by; a DbContextOptions parameter is no context.
    /// </summary>
    private void ReadContextNames()
    {
        _contextTypes.UnionWith(_classes.Values.Where(c => c.Bases.Contains("DbContext")).Select(c => c.Name));
        var types = string.Join('|', _contextTypes.Select(Regex.Escape));
        var typed = new Regex(@"\b(?:" + types + @")\s+(\w+)\s*[,)=;]", RegexOptions.None, Regex.InfiniteMatchTimeout);
        var generic = new Regex("<(?:" + types + @")\s*[,>][^(;]{0,60}\(\s*(?:async\s*)?\(?\s*(\w+)\s*[,)=]",
            RegexOptions.None, Regex.InfiniteMatchTimeout);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in _texts.Values)
        {
            names.UnionWith(typed.Matches(t).Select(m => m.Groups[1].Value));
            names.UnionWith(generic.Matches(t).Select(m => m.Groups[1].Value));
        }

        foreach (var t in _texts.Values)
            names.ExceptWith(ContextOptions().Matches(t).Select(m => m.Groups[1].Value));
        _contextArgument = names.Count == 0
            ? null
            : new Regex("^(?:" + string.Join('|', names.Select(Regex.Escape)) + @")\b", RegexOptions.None,
                Regex.InfiniteMatchTimeout);
    }

    /// <summary>
    ///     Of the members of that name, the one whose first parameter is a context exactly when the first argument is
    ///     one, else the first.
    /// </summary>
    private CsMethod? Pick(CsClass cls, string name, string firstArgument, CsMethod? self)
    {
        var list = cls.Methods.Where(m => m.Name == name && !ReferenceEquals(m, self)).ToList();
        if (list.Count == 0)
            return null;
        var want = _contextArgument?.IsMatch(firstArgument) == true;
        return list.FirstOrDefault(m => (m.Params.Count > 0 && _contextTypes.Contains(m.Params[0].Type)) == want) ??
               list[0];
    }

    private static CsClass Add(Dictionary<string, CsClass> into, CsType t, string project, string file, CsMembers mem,
        IReadOnlyDictionary<string, string> consts,
        List<string> deps)
    {
        if (!into.TryGetValue(t.Name, out var c))
        {
            into[t.Name] = c = new CsClass(t.Name, t.Kind, project, t.Namespace, file, t.Line);
            c.Mods.AddRange(t.Mods);
        }

        if (!c.Files.Contains(file))
            c.Files.Add(file);
        c.Methods.AddRange(mem.Methods.Select(m => m with { File = file }));
        foreach (var (k, v) in mem.Fields)
            c.Fields[k] = v;
        foreach (var (k, v) in consts)
            c.Consts[k] = v;
        foreach (var x in t.Bases.Where(x => !c.Bases.Contains(x)))
            c.Bases.Add(x);
        c.Deps.AddRange(deps);
        return c;
    }

    /// <summary>A member's locals and their types: parameters and recognised declarations.</summary>
    public IReadOnlyDictionary<string, string> LocalsOf(CsMethod method)
    {
        ArgumentNullException.ThrowIfNull(method);
        var o = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in method.Params)
            o[p.Name] = p.Type;
        foreach (Match m in VarNew().Matches(method.Body))
            o[m.Groups[1].Value] = CsText.BareType(m.Groups[2].Value);
        foreach (Match m in VarFactory().Matches(method.Body))
            if (_classes.TryGetValue(m.Groups[2].Value, out var c)
                && c.Methods.Any(x =>
                    x.Name == m.Groups[3].Value && x.IsStatic && CsText.BareType(x.Returns) == c.Name))
                o[m.Groups[1].Value] = c.Name;
        foreach (Match m in TypedLocal().Matches(method.Body))
            if (!o.ContainsKey(m.Groups[2].Value) && !Keyword().IsMatch(m.Groups[1].Value))
                o[m.Groups[2].Value] = CsText.BareType(m.Groups[1].Value);
        return o;
    }

    /// <summary>A member's calls in source order; an interface resolves to its implementation.</summary>
    public IReadOnlyList<CsCall> Calls(CsClass cls, CsMethod method, IReadOnlySet<string> rpcs)
    {
        ArgumentNullException.ThrowIfNull(cls);
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(rpcs);
        var body = method.Body;
        var locals = LocalsOf(method);

        string? TypeOf(string name)
        {
            var t = locals.GetValueOrDefault(name) ?? cls.Fields.GetValueOrDefault(name) ??
                (_classes.ContainsKey(name) ? name : null) ?? _props.GetValueOrDefault(name);
            return t is null ? null : _impl.GetValueOrDefault(t) ?? t;
        }

        var handlers = new Dictionary<string, CsDispatch>(StringComparer.Ordinal);
        foreach (Match m in HandlerLookup().Matches(body))
            if (cls.Dispatch.TryGetValue(m.Groups[1].Value, out var table))
                handlers[m.Groups[2].Value] = table;
        var o = new List<CsCall>();
        foreach (Match m in CallSite().Matches(body))
        {
            var recv = m.Groups[1].Success ? m.Groups[1].Value : null;
            var name = m.Groups[2].Value;
            var offset = m.Index + (recv is null ? 0 : m.Value.IndexOf(name, StringComparison.Ordinal));
            if (Keyword().IsMatch(name) || body[Math.Max(0, m.Index - 8)..m.Index].TrimEnd()
                    .EndsWith("new", StringComparison.Ordinal))
                continue;
            if (recv is not null && name.EndsWith("Async", StringComparison.Ordinal) &&
                rpcs.Contains(name[..^"Async".Length]))
                if (TypeOf(recv) is not { } rt || !_classes.TryGetValue(rt, out var rc) ||
                    rc.Methods.All(x => x.Name != name))
                {
                    o.Add(new CsCall(offset, -1, "rpc", name[..^"Async".Length]));
                    continue;
                }

            if (recv is "File" or "Directory" && !body[Math.Max(0, m.Index - 40)..m.Index].TrimEnd().EndsWith('.', StringComparison.Ordinal))
            {
                o.Add(new CsCall(offset, -1, "fs", Label: $"{recv}.{name}"));
                continue;
            }

            if (recv is null && handlers.TryGetValue(name, out var picked))
            {
                o.Add(new CsCall(offset, -1, "dispatch", Table: picked));
                continue;
            }

            var tname = recv is null ? cls.Name : TypeOf(recv);
            if (tname is null || !_classes.TryGetValue(tname, out var tcls))
                continue;
            var after = m.Index + m.Length;
            var target = Pick(tcls, name, body[after..Math.Min(body.Length, after + 24)].Trim(),
                tcls == cls ? method : null);
            if (target is not null && !target.IsCtor)
                o.Add(new CsCall(offset, ProjectText.Closing(body, m.Index + m.Length - 1), "call", Target: tcls,
                    Method: target));
        }

        return o;
    }
}