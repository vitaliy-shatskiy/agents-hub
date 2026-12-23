using System.Globalization;
using System.Text.RegularExpressions;

namespace AgentsHub.Graph.Parsing.Project;

public static partial class DeployScript
{
    /// <summary>
    /// What the install script declares. read gives a dot-sourced script's text (null = not read); warn hears every
    /// gap.
    /// The pipe's access rules are not read from the code.
    /// </summary>
    public static DeployDeclaration ParseInstall(string text, string file, Func<string, string?>? read,
        Action<string>? warn, string? pipeSetting)
    {
        ArgumentNullException.ThrowIfNull(text);
        warn ??= _ => { };
        var vars = new Dictionary<string, Var>(StringComparer.Ordinal);

        Var? Get(string k)
        {
            return vars.GetValueOrDefault(k);
        }

        var facts = new List<DeployFact>();
        var functions = new Dictionary<string, Function>(StringComparer.Ordinal);

        static string DirOfFile(string f)
        {
            var parts = f.Replace('\\', '/').Split('/');
            var d = string.Join('\\', parts[..^1]);
            return d.Length > 0 ? d : ".";
        }

        vars["psscriptroot"] = new Var { Value = DirOfFile(file) };
        var param = M(text, @"param\s*\(([\s\S]*?)\n\)");
        if (param.Success)
        {
            foreach (Match m in Regex.Matches(param.Groups[1].Value, @"\$(\w+)\s*=\s*([^\n]+?)\s*,?\s*$",
                         RegexOptions.Multiline, Regex.InfiniteMatchTimeout))
                vars[Lc(m.Groups[1].Value)] = new Var
                { Expr = m.Groups[2].Value.TrimEnd('\r'), IsParam = true, Name = m.Groups[1].Value };
            foreach (Match m in Regex.Matches(param.Groups[1].Value, @"\[\w+\]\$(\w+)\s*,?\s*$", RegexOptions.Multiline,
                         Regex.InfiniteMatchTimeout))
                vars.TryAdd(Lc(m.Groups[1].Value),
                    new Var { Value = "{" + m.Groups[1].Value + "}", IsParam = true, Bare = true });
        }

        var st = new List<Stmt>();
        var sourced = new List<string> { file };
        var unsourced = new List<(string At, string What)>();
        const string ReadRe =
            @"\b(?:New-Item|icacls(?:\.exe)?|New-Service|sc\.exe|dotnet\s+publish|New-ItemProperty|New-LocalUser|CreateEventSource|rev-parse)\b";
        var works = new Dictionary<string, bool>(StringComparer.Ordinal);

        bool DoesWork(Function fn, HashSet<string>? seen = null)
        {
            if (works.TryGetValue(fn.Name, out var known))
                return known;
            var been = seen ?? new HashSet<string>(StringComparer.Ordinal) { fn.Name };
            var yes = Is(fn.Body, ReadRe, RegexOptions.IgnoreCase);
            if (!yes)
            {
                var body = Sub(fn.Body, @"^\s*function[^\n]*", "");
                foreach (var g in functions.Values)
                    if (!been.Contains(g.Name) && Is(body, @"(?:^|[\s;{(=])" + Regex.Escape(g.Name) + @"\b",
                            RegexOptions.IgnoreCase | RegexOptions.Multiline))
                    {
                        been.Add(g.Name);
                        if (DoesWork(g, been))
                        {
                            yes = true;
                            break;
                        }
                    }
            }

            if (seen is null)
                works[fn.Name] = yes;
            return yes;
        }

        (string Name, string Args)? CallOf(string t)
        {
            var m = M(t, @"^\s*([A-Za-z][\w-]*)(?:\s+(.*?))?\s*$");
            return m.Success && functions.ContainsKey(Lc(m.Groups[1].Value))
                ? (m.Groups[1].Value, m.Groups[2].Value)
                : null;
        }

        Dictionary<string, string> Bind(Function fn, string args, string from)
        {
            var a = SplitArgs(args);
            var o = new Dictionary<string, string>(StringComparer.Ordinal);
            var pos = 0;
            for (var k = 0; k < a.Count; k++)
            {
                var named = M(a[k], @"^-(\w+)$");
                var prm = named.Success ? fn.Params.FirstOrDefault(x => Lc(x) == Lc(named.Groups[1].Value)) : null;
                if (prm is not null && k + 1 < a.Count)
                {
                    o[Lc(prm)] = a[++k];
                    continue;
                }

                while (pos < fn.Params.Count && o.ContainsKey(Lc(fn.Params[pos])))
                    pos++;
                if (pos < fn.Params.Count)
                    o[Lc(fn.Params[pos++])] = a[k];
                else
                    warn(
                        $"deploy: {from}: {fn.Name} is called with more arguments than it declares: {a[k]} is not bound");
            }

            return o;
        }

        static string BodyOf(Function fn)
        {
            var ls = fn.Body.Split('\n');
            var head = ls[0];
            var at = Regex.Match(head, @"\)|\s\{|\{", RegexOptions.None, Regex.InfiniteMatchTimeout);
            var open = head.IndexOf('{', at.Success ? at.Index : 0, StringComparison.Ordinal);
            ls[0] = open >= 0 ? head[(open + 1)..] : "";
            ls[^1] = Regex.Replace(ls[^1], @"\}\s*$", "", RegexOptions.None, Regex.InfiniteMatchTimeout);
            return string.Join('\n', ls);
        }

        var calls = 0;

        (int Id, Dictionary<string, string> Names, Lookup View) ScopeFor(Function fn, string args, Stmt? at)
        {
            var id = ++calls;
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            var bound = Bind(fn, args, $"{at?.File ?? file}:{at?.Line}");
            foreach (var p in fn.Params)
            {
                var k = Lc(p);
                var own = $"__c{id}_{k}";
                vars[own] = bound.TryGetValue(k, out var arg) ? new Var { Expr = arg }
                    : fn.Defaults.TryGetValue(k, out var def) ? new Var { Expr = WriteIn(def, names) }
                    : new Var { Value = $"{U0}{p}{U1}" };
                names[k] = own;
            }

            return (id, names, k => vars.GetValueOrDefault(names.TryGetValue(k, out var n) ? n : k));
        }

        bool Local(Stmt x, (int Id, Dictionary<string, string> Names, Lookup View) sc)
        {
            var m = M(x.Text, @"^\s*\$(\w+)\s*=\s*(.+?)\s*$");
            if (!m.Success || x.Loop is not null)
                return false;
            var k = Lc(m.Groups[1].Value);
            if (Is(k, @"^__c\d+_"))
                return true; // a parameter assigned again keeps its first value
            var own = $"__c{sc.Id}_{k}";
            vars[own] = Classify(m.Groups[2].Value, Get) ?? ValueOfCall(m.Groups[2].Value, x) ??
                new Var { Value = $"{U0}{m.Groups[1].Value}{U1}" };
            sc.Names[k] = own;
            return true;
        }

        void RunCall(Function fn, string args, Stmt at, int level)
        {
            if (level > 3)
            {
                warn(
                    $"deploy: {at.File}:{at.Line}: {fn.Name} is called more than 3 calls deep: what it does is not derived");
                st.Add(at);
                return;
            }

            var sc = ScopeFor(fn, args, at);
            Statements(BodyOf(fn), sc.View, fn.File, null, x =>
            {
                var inner = new Stmt
                {
                    Text = WriteIn(x.Text, sc.Names), Line = fn.Line + x.Line - 1, File = fn.File, Fn = fn.Name,
                    From = at.From ?? $"{at.File}:{at.Line}",
                    Failure = x.Failure || at.Failure, Loop = x.Loop
                };
                if (Local(inner, sc))
                {
                    st.Add(inner);
                    return;
                }

                var c = inner.Loop is null && !inner.Failure ? CallOf(inner.Text) : null;
                if (c is { } call && functions.TryGetValue(Lc(call.Name), out var g) && DoesWork(g))
                {
                    RunCall(g, call.Args, inner, level + 1);
                    return;
                }

                st.Add(inner);
            });
        }

        Var? ValueOfCall(string rhs, Stmt? at)
        {
            if (CallOf(rhs) is not { } call || !functions.TryGetValue(Lc(call.Name), out var fn))
                return null;
            var where = $"{at?.File ?? file}:{(at is null ? "?" : at.Line.ToString(CultureInfo.InvariantCulture))}";
            if (DoesWork(fn))
                warn($"deploy: {where}: {fn.Name} is called for its value: what else it does there is not derived");
            var sc = ScopeFor(fn, call.Args, at);
            string? found = null;
            Statements(BodyOf(fn), sc.View, fn.File, null, x =>
            {
                if (found is not null)
                    return;
                var t = WriteIn(x.Text, sc.Names);
                var r = M(t, @"\breturn\b\s*([^;}]*)");
                if (r.Success)
                {
                    found = r.Groups[1].Value.Trim();
                    return;
                }

                Local(new Stmt { Text = t, Line = x.Line, File = x.File, Loop = x.Loop }, sc);
            });
            if (string.IsNullOrEmpty(found))
            {
                warn($"deploy: {where}: {fn.Name} has no return with a value: what it gives is not derived");
                return new Var { Value = $"{U0}{fn.Name}{U1}" };
            }

            return new Var { Expr = found, Via = new DeployVia(fn.Name, $"{fn.File}:{fn.Line}", fn.Said) };
        }

        void Assign(Stmt s)
        {
            var m = M(s.Text, @"^\s*\$(\w+)\s*=\s*(.+?)\s*$");
            if (!m.Success || s.Loop is not null)
                return;
            var (name, rhs) = (Lc(m.Groups[1].Value), m.Groups[2].Value);
            var had = Get(name);
            if (rhs.Contains("rev-parse --short HEAD", StringComparison.Ordinal))
            {
                vars[name] = new Var
                { Value = $"{{{m.Groups[1].Value}: the argument, else the short commit of HEAD}}" };
                return;
            }

            var own = M(rhs,
                @"\bif\s*\(\s*\$" + m.Groups[1].Value + @"\s*\)\s*\{\s*\$" + m.Groups[1].Value +
                @"\s*\}\s*else\s*\{\s*([^{}]+?)\s*\}", RegexOptions.IgnoreCase);
            if (own.Success && had is { Bare: true })
            {
                vars[name] = new Var { Expr = own.Groups[1].Value, IsParam = true, Name = m.Groups[1].Value };
                return;
            }

            if (had is not null || Is(rhs, @"\$" + m.Groups[1].Value + @"\b", RegexOptions.IgnoreCase))
                return; // the first assignment that is not a rewrite of itself
            if ((Classify(rhs, Get) ?? ValueOfCall(rhs, s)) is { } c)
                vars[name] = c;
        }

        void Load(string t, string f, int depth)
        {
            Statements(t, Get, f, functions, s =>
            {
                var dot = M(s.Text, @"^\s*\.\s+(\S[\s\S]*?)\s*$");
                if (dot.Success && s.Loop is null)
                {
                    var here = Get("psscriptroot");
                    vars["psscriptroot"] = new Var { Value = DirOfFile(f) };
                    var p = Sub(Resolve(dot.Groups[1].Value, Get).Replace('\\', '/'), @"^\./", "");
                    vars["psscriptroot"] = here!;
                    var body = UnresolvedIn(p).Count == 0 && read is not null && depth < 4 && !sourced.Contains(p)
                        ? read(p)
                        : null;
                    if (body is null)
                    {
                        if (!sourced.Contains(p))
                            unsourced.Add(($"{f}:{s.Line}", Show(p)));
                        return;
                    }

                    sourced.Add(p);
                    Load(body, p, depth + 1);
                    return;
                }

                var c = s.Loop is null && !s.Failure ? CallOf(s.Text) : null;
                if (c is { } call && functions.TryGetValue(Lc(call.Name), out var fn) && DoesWork(fn))
                {
                    RunCall(fn, call.Args, s, 1);
                    return;
                }

                st.Add(s);
                Assign(s);
            });
        }

        Load(text, file, 0);
        foreach (var s in st)
        {
            if (s.Failure || Is(s.Text, @"^\s*function\s"))
                continue;
            foreach (var fn in functions.Values)
                if (DoesWork(fn) && Is(s.Text, @"(?:^|[\s;{(&|=])" + Regex.Escape(fn.Name) + @"\b",
                                     RegexOptions.IgnoreCase)
                                 && !Is(s.Text, @"^\s*\$\w+\s*=\s*" + Regex.Escape(fn.Name) + @"\b",
                                     RegexOptions.IgnoreCase))
                    warn(
                        $"deploy: {s.File}:{s.Line}: {fn.Name} is called where its statements are not followed: what it does there is not derived");
        }

        foreach (var (at0, what) in unsourced)
            warn($"deploy: {at0}: the dot-sourced script {what} was not read: what it assigns is not derived");

        return Facts(text, file, vars, st, functions, sourced, facts, warn, pipeSetting);
    }

    /// <summary>What a variable is, told by where its value comes from, never by its name.</summary>
    private static Var? Classify(string rhs, Lookup vars)
    {
        Match m;
        if (Is(rhs, @"^\(?Get-LocalUser\b.*\.SID\.Value$"))
            return new Var { Value = "SID of the service account", Kind = "accountSid" };
        if (Is(rhs, @"^\[(?:System\.)?Security\.Principal\.WindowsIdentity\]::GetCurrent\(\)$"))
            return new Var { Value = "the installing user", Kind = "identity" };
        if ((m = M(rhs, @"^\$(\w+)\.User\.Value$")).Success && vars(Lc(m.Groups[1].Value))?.Kind == "identity")
            return new Var { Value = "SID of the installing user", Kind = "ownerSid" };
        if (rhs.StartsWith("@(", StringComparison.Ordinal))
            return new Var { List = ListItems(rhs, vars) };
        if (Is(rhs, @"^(['""(]|Join-Path\b|Split-Path\b|\[(?:System\.)?IO\.Path\]|\$\{?\w+\}?$)"))
            return new Var { Expr = rhs };
        return null;
    }
}