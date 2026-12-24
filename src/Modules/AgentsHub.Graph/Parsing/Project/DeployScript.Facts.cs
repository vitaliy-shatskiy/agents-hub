using System.Text.RegularExpressions;

namespace AgentsHub.Graph.Parsing.Project;

public static partial class DeployScript
{
    private static readonly string[] UserFlags =
        ["PasswordNeverExpires", "UserMayNotChangePassword", "AccountNeverExpires"];

    private static DeployDeclaration Facts(string text, string file, Dictionary<string, Var> vars, List<Stmt> st,
        Dictionary<string, Function> functions,
        List<string> sourced, List<DeployFact> facts, Action<string> warn, string? pipeSetting)
    {
        Var? Get(string k)
        {
            return vars.GetValueOrDefault(k);
        }

        string At(Stmt? s)
        {
            return s is null ? $"{file}:1" : $"{s.File}:{s.Line}";
        }

        string R(string? e)
        {
            return Resolve(e, Get);
        }

        (string V, List<DeployVia> Via) RV(string? e)
        {
            var via = new Dictionary<string, DeployVia>(StringComparer.Ordinal);
            return (Resolve(e, Get, 0, via), [.. via.Values]);
        }

        static DeployFact Chosen(DeployFact f, List<DeployVia>? via)
        {
            if (via is { Count: > 0 })
                f.Via = via;
            return f;
        }

        // arguments with a default stay as tokens: an install may set them otherwise
        var varsT = new Dictionary<string, Var>(vars, StringComparer.Ordinal);
        var @params = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in vars)
            if (v.IsParam && v.Expr is not null && v.Name is not null)
            {
                varsT[k] = new Var { Value = $"{P0}{v.Name}{P1}" };
                @params[v.Name] = R("$" + v.Name);
            }

        string T(string? e)
        {
            return Resolve(e, k => varsT.GetValueOrDefault(k));
        }

        string? KindOf(string name, int depth = 0)
        {
            var v = Get(Lc(name));
            if (v is null || depth > 6)
                return null;
            if (v.Kind is not null)
                return v.Kind;
            var a = v.Expr is null ? Match.Empty : M(v.Expr.Trim(), @"^\$\{?(\w+)\}?$");
            return a.Success ? KindOf(a.Groups[1].Value, depth + 1) : null;
        }

        string Principal(string name)
        {
            var (k, val) = (KindOf(name), R("$" + name));
            return k == "accountSid" ? "service account" :
                k == "ownerSid" ? "installing user" : WellKnown.GetValueOrDefault(val, val);
        }

        DeployFact Fact(string sec, string t, string? declared, Stmt? s, DeployProbeAsk? probe = null)
        {
            var f = new DeployFact
            {
                Sec = sec, T = t, Declared = declared ?? "null", Src = At(s),
                From = s?.From is { } from ? $"{from} ({s.Fn})" : null, Probe = probe
            };
            facts.Add(f);
            return f;
        }

        Stmt? First(string re)
        {
            return st.Find(s => Is(s.Text, re));
        }

        static string? Opt(string t, string name)
        {
            var m = M(t, "-" + name + @"\s+('[^']*'|""(?:[^""`]|`.)*""|\([^)]*\)|\S+)",
                RegexOptions.IgnoreCase); // a double-quoted path ends at its first quote
            return m.Success ? m.Groups[1].Value : null;
        }

        static bool Ok(string? v)
        {
            return !string.IsNullOrEmpty(v) && UnresolvedIn(v).Count == 0;
        }

        string Next(Stmt s)
        {
            return st.IndexOf(s) + 1 < st.Count ? st[st.IndexOf(s) + 1].Text : "";
        }

        var svc = First(@"\bNew-Service\b");
        var serviceName = svc is not null && Opt(svc.Text, "Name") is { } sn ? R(sn) : null;
        // the -Name of New-LocalUser, else the service credential's user
        var user = First(@"\bNew-LocalUser\b");
        var cred = st.Find(s => Is(s.Text, @"\[pscredential\]::new\(", RegexOptions.IgnoreCase));
        var who = cred is null ? Match.Empty : M(cred.Text, @"new\(\s*(""[^""]*""|'[^']*')");
        var account = user is not null && Opt(user.Text, "Name") is { } un ? R(un) :
            who.Success ? Sub(R(who.Groups[1].Value), @"^\.\\", "") : null;
        var accountTpl = user is not null && Opt(user.Text, "Name") is { } ut ? T(ut) :
            who.Success ? Sub(T(who.Groups[1].Value), @"^\.\\", "") : null;
        if (svc is not null)
        {
            Fact("Service", "name", serviceName, svc, new DeployProbeAsk("svc.exists"));
            if (Opt(svc.Text, "DisplayName") is { } dn)
                Fact("Service", "display name", R(dn), svc, new DeployProbeAsk("svc.display"));
            var both = svc.Text + " " + Next(svc);
            if (Opt(both, "StartupType") is { } startup)
                Fact("Service", "start", Start.GetValueOrDefault(startup, startup), svc,
                    new DeployProbeAsk("svc.start"));
            if (who.Success)
                Fact("Service", "runs as", R(who.Groups[1].Value), cred,
                    new DeployProbeAsk("svc.account", T(who.Groups[1].Value)));

            static string Unquote(string v)
            {
                return Sub(Sub(v, @"^`?""|`?""$", ""), @"^""|""$", "");
            }

            var binary = RV(Opt(svc.Text, "BinaryPathName"));
            Chosen(
                Fact("Service", "binary", Unquote(binary.V), svc,
                    new DeployProbeAsk("svc.bin", Unquote(T(Opt(svc.Text, "BinaryPathName"))))), binary.Via);
        }
        else
        {
            warn($"deploy: {file}: no New-Service call found");
        }

        var fail = First(@"sc\.exe\s+failure\b");
        if (fail is not null)
        {
            var (a, r) = (M(fail.Text, @"actions=\s*(\S+)"), M(fail.Text, @"reset=\s*(\d+)"));
            var actions = a.Success
                ? Sub(Sub(a.Groups[1].Value.Replace('/', ' '), @"(\w+) (\d+)", "$1 after $2 ms,"), ",$", "")
                : "?";
            Fact("Service", "on failure",
                $"{actions}; failure count reset after {(r.Success ? r.Groups[1].Value : "?")} s", fail,
                new DeployProbeAsk("svc.failure"));
        }

        if (user is not null)
        {
            var both = user.Text + " " + Next(user);
            Fact("Account", "local user", account, user, new DeployProbeAsk("acct.exists", accountTpl));
            if (Opt(both, "Description") is { } desc)
                Fact("Account", "description", R(desc), user, new DeployProbeAsk("acct.description"));
            var flags = UserFlags.Where(x => Is(both, "-" + x + @"\b")).ToList();
            if (flags.Count > 0)
                Fact("Account", "password", "random, kept only by the service control manager; "
                                            + string.Join(", ",
                                                flags.Select(x => Lc(Sub(x, "([a-z])([A-Z])", "$1 $2")))), user);
        }

        foreach (var s in st)
        {
            var r = M(s.Text, @"\]::\w+\(\s*\$(\w+)\s*,\s*'?(Se\w+(?:Right|Privilege))'?\s*\)");
            if (!r.Success)
                continue;
            var to = Principal(r.Groups[1].Value);
            Fact("Account",
                r.Groups[2].Value.StartsWith("SeDeny", StringComparison.Ordinal) ? "right denied" : "right granted",
                to == "service account" ? r.Groups[2].Value : $"{r.Groups[2].Value} (to {to})", s);
        }

        var dirs = new List<Dir>();

        // an expression left unresolved is computed at run time: a "not derived" directory named by it
        bool Computed(string p, Stmt s, string expr)
        {
            if (Is(expr.Trim(), "^'[^']*'$") || !Is(p, @"^\$|\$__c\d+_|\$\(|[`""]"))
                return false;
            warn($"deploy: {At(s)}: a directory's path is computed when the script runs: not derived");
            return true;
        }

        Dir DirOf(string p, Stmt s, string? tpl, List<DeployVia>? via, string expr)
        {
            var late = Computed(p, s, expr);
            var key = late ? Sub(p, @"\$__c\d+_", "$$") : p;
            var d = dirs.Find(x => x.Path == key);
            if (d is null)
                dirs.Add(d = new Dir(key, late ? null : tpl, s, via) { Computed = late });
            return d;
        }

        const string PathArg = @"(""(?:[^""`]|`.)*""|'(?:[^']|'')*'|\([^)]*\)|\S+)";
        foreach (var s in st)
        {
            var m = M(s.Text, @"New-Item\s+-ItemType\s+Directory\s+(?:-Force\s+)?-Path\s+" + PathArg,
                RegexOptions.IgnoreCase);
            if (m.Success)
            {
                var dv = RV(m.Groups[1].Value);
                DirOf(dv.V, s, T(m.Groups[1].Value), dv.Via, m.Groups[1].Value);
                continue;
            }

            // a command position only, never the words of a message string
            m = M(s.Text, @"(?:^\s*(?:[\w-]+\s+)?|[;{(&|=]\s*)icacls\.exe\s+" + PathArg + @"\s+(.*)$");
            if (!m.Success || InString(s.Text, m.Index + m.Value.IndexOf("icacls.exe", StringComparison.Ordinal)))
                continue;
            var target = R(m.Groups[1].Value);
            var d = DirOf(Sub(target, @"\\\*$", ""), s, Sub(T(m.Groups[1].Value), @"\\\*$", ""), null,
                m.Groups[1].Value);
            var rest = m.Groups[2].Value;

            void Note(string t, string v, string? k)
            {
                if (!d.Notes.Any(x => x.T == t && x.V == v))
                    d.Notes.Add((t, v, s, k));
            }

            if (target.EndsWith("\\*", StringComparison.Ordinal))
            {
                if (Is(rest, @"/reset\b"))
                    Note("children", "access reset to inherited", null);
                continue;
            }

            if (Is(rest, @"/inheritance:r\b"))
                Note("inheritance from the parent", "removed", "inherit");
            var own = M(rest, @"/setowner\s+""\*\$\{?(\w+)\}?""");
            if (own.Success)
                Note("owner (whole tree)", Principal(own.Groups[1].Value), "owner");
            foreach (Match g in Regex.Matches(rest, @"""\*\$\{?(\w+)\}?:((?:\(\w+\))*)(\w+)""", RegexOptions.None,
                         Regex.InfiniteMatchTimeout))
            {
                var w = Principal(g.Groups[1].Value);
                var rec = (Who: w, Right: g.Groups[3].Value,
                    Inherit: g.Groups[2].Value.Contains("(OI)(CI)", StringComparison.Ordinal), S: s);
                var at = d.Grants.FindIndex(x => x.Who == w);
                if (at >= 0)
                    d.Grants[at] = rec;
                else
                    d.Grants.Add(rec);
            }
        }

        foreach (var d in dirs)
        {
            DeployFact Df(string t, string v, Stmt s, DeployProbeAsk? probe)
            {
                var f = Fact("Directories", t, v, s, d.Computed ? null : probe);
                if (d.Computed)
                    f.NotDerived = "the path is computed when the script runs";
                return f;
            }

            Chosen(Df(d.Path, "created", d.S, new DeployProbeAsk("dir.exists", d.Tpl, d.Path)), d.Via);
            foreach (var n in d.Notes)
                Df($"{d.Path}: {n.T}", n.V, n.S, n.K is null ? null : new DeployProbeAsk("dir." + n.K, d.Tpl, d.Path));
            foreach (var g in d.Grants)
                Df($"{d.Path}: {g.Who}",
                    Rights.GetValueOrDefault(g.Right, g.Right) +
                    (g.Inherit ? ", inherited by files and subfolders" : ""), g.S,
                    new DeployProbeAsk("dir.grant", d.Tpl, d.Path, g.Who, g.Right));
        }

        // the -Value array of the service key's Environment value
        var reg = First(@"(?i)New-ItemProperty\b.*-Name\s+Environment");
        var settings = new List<Setting>();

        List<Setting> LiteralArray(string name)
        {
            var i = st.FindIndex(s =>
                Is(s.Text, @"^\s*\$" + Regex.Escape(name) + @"\s*=\s*@\(\s*$", RegexOptions.IgnoreCase));
            var lines = new List<Setting>();
            for (var j = i + 1; i >= 0 && j < st.Count && !Is(st[j].Text, @"^\s*\)"); j++)
            {
                var m = M(st[j].Text, @"^\s*""(\w+)=(.*)""\s*$");
                if (m.Success)
                    lines.Add(new Setting(m.Groups[1].Value, R("\"" + m.Groups[2].Value + "\""),
                        T("\"" + m.Groups[2].Value + "\""), m.Groups[2].Value, st[j]));
            }

            return lines;
        }

        if (reg is not null)
        {
            var holder = M(Opt(reg.Text, "Value") ?? "", @"^@?\(?\$(\w+)\)?$");
            if (holder.Success)
                settings.AddRange(LiteralArray(holder.Groups[1].Value));
            if (holder.Success && settings.Count == 0)
            {
                var built = st.Find(s =>
                    Is(s.Text, @"^\s*\$" + holder.Groups[1].Value + @"\s*=", RegexOptions.IgnoreCase));
                var from = built is null
                    ? []
                    : Regex.Matches(Sub(built.Text, "^[^=]*=", ""), @"\$(\w+)", RegexOptions.None,
                        Regex.InfiniteMatchTimeout).Select(m => m.Groups[1].Value).Distinct().ToList();
                foreach (var v in from)
                    settings.AddRange(LiteralArray(v));
            }
        }

        foreach (var x in settings)
        {
            var fromSecret = Regex.Matches(x.Raw, @"\$\{?(\w+)", RegexOptions.None, Regex.InfiniteMatchTimeout)
                .Any(m => KindOf(m.Groups[1].Value) is "ownerSid" or "accountSid" or "identity");
            x.Read = !SecretName.IsMatch(x.Name) && !fromSecret &&
                     ((ParamsIn(x.Tpl).Count > 0 && PathValue.IsMatch(x.Value)) || x.Name == pipeSetting);
        }

        // the pipe's name is the value of the declared pipe setting
        var pipeEntry = pipeSetting is null ? null : settings.Find(x => x.Name == pipeSetting);
        string? pipe = null;
        if (pipeSetting is not null)
        {
            pipe = pipeEntry?.Value;
            var f = Fact("Pipe", "name", pipeEntry is null ? "" : pipe, pipeEntry?.S ?? reg,
                new DeployProbeAsk("pipe.exists"));
            if (pipeEntry is null)
                f.NotDerived = $"the service's settings hold no entry {pipeSetting} (the declared pipe setting)";
        }

        if (PipeOwnerCheck(st, functions, n => KindOf(n)) is { } check)
            Fact("Pipe", "owner",
                $"service account (checked after the start{(check.Fn is null ? "" : " by " + check.Fn)})", check.S);

        if (reg is not null)
        {
            Fact("Registry", "value", $"{R(Opt(reg.Text, "Path"))}\\Environment (multi-string)", reg);
            foreach (var x in settings)
                Fact("Registry", x.Name, x.Value, x.S,
                    new DeployProbeAsk("reg.name", x.Tpl, Name: x.Name, Read: x.Read));
            if (settings.Count == 0)
                warn($"deploy: {file}: the service's Environment entries were not found");
        }

        var pub = First(@"dotnet\s+publish\b");
        string? binRoot = null, binRootTpl = null;
        if (pub is not null)
        {
            var (proj, o, c) = (M(pub.Text, @"publish\s+(\([^)]*\)|\S+)"), M(pub.Text, @"-o\s+(\S+)"),
                M(pub.Text, @"-c\s+(\w+)"));
            var to = o.Success ? RV(o.Groups[1].Value) : default;
            var target = o.Success ? to.V : null;
            if (proj.Success)
                Fact("Binary", "published from", R(proj.Groups[1].Value), pub);
            if (target is not null && UnresolvedIn(target).Count == 0 &&
                target.Contains('\\', StringComparison.Ordinal))
            {
                binRoot = Sub(target, @"\\[^\\]*$", "");
                binRootTpl = Sub(T(o.Groups[1].Value), @"\\[^\\]*$", "");
            }

            Chosen(Fact("Binary", "published to", target ?? "?", pub, new DeployProbeAsk("bin.version", binRootTpl)),
                o.Success ? to.Via : null);
            if (c.Success)
                Fact("Binary", "configuration", c.Groups[1].Value, pub);
        }

        if (st.Find(s => s.Text.Contains("rev-parse --short HEAD", StringComparison.Ordinal)) is { } ver)
            Fact("Binary", "version", "the -Version argument, else the short commit of HEAD", ver);
        var ev = st.Find(s => Is(s.Text, @"\[(?:System\.)?Diagnostics\.EventLog\]::CreateEventSource\(",
            RegexOptions.IgnoreCase));
        var evArgs = ev is null
            ? Match.Empty
            : M(ev.Text, @"CreateEventSource\(\s*([^,]+),\s*([^)]+)\)", RegexOptions.IgnoreCase);
        if (evArgs.Success)
            Fact("Event log", "source", $"{R(evArgs.Groups[1].Value)} in the {R(evArgs.Groups[2].Value)} log", ev);

        // no fact carries an unresolved variable: it is "not derived", named once
        var gone = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in facts)
        {
            var names = UnresolvedIn(f.Declared).Concat(UnresolvedIn(f.T)).Distinct(StringComparer.Ordinal).ToList();
            if (f.Declared is "null" or "undefined")
            {
                f.Declared = "";
                f.NotDerived ??= "not stated by the script";
            }

            if (names.Count == 0)
                continue;
            foreach (var n in names)
                gone[n] = gone.GetValueOrDefault(n) + 1;
            f.NotDerived =
                $"{string.Join(", ", names.Select(n => "$" + n))} is assigned neither in {file} nor in a script it dot-sources";
            f.T = Show(f.T);
            f.Declared = Show(f.Declared);
            f.Probe = null;
        }

        foreach (var (n, k) in gone)
            warn(
                $"deploy: {file}: ${n} is not resolved (assigned neither there nor in a script it dot-sources): {k} fact{(k == 1 ? "" : "s")} not derived");
        var gaps = new Dictionary<string, string>(StringComparer.Ordinal);
        if (svc is null)
            gaps["service"] = "the script creates no service (no New-Service call)";
        else if (!Ok(serviceName))
            gaps["service"] = "the service name (the -Name of New-Service) did not resolve";
        if (user is not null && !Ok(account))
            gaps["account"] = "the account name (the -Name of New-LocalUser) did not resolve";
        if (pipeSetting is not null && !Ok(pipe))
            gaps["pipe"] = $"the pipe name (the value of {pipeSetting}) did not resolve";
        if (pub is not null && binRoot is null)
            gaps["versions"] = "the directory the versions are published into did not resolve";
        var lostDirs = dirs.Count(d => d.Computed || UnresolvedIn(d.Path).Count > 0);
        if (lostDirs > 0)
            gaps["paths"] = $"{lostDirs} director{(lostDirs == 1 ? "y" : "ies")} did not resolve";
        foreach (var (k, why) in gaps)
            if (k != "paths" && !(k == "service" && svc is null))
                warn($"deploy: {file}: the probe will not ask for {k}: {why}");
        var sources = settings.Where(x => x.Read && ParamsIn(x.Tpl).Count == 1)
            .Select(x => new DeploySource("env", x.Name, x.Tpl)).ToList();
        if (who.Success && ParamsIn(T(who.Groups[1].Value)).Count == 1)
            sources.Add(new DeploySource("startName", null, T(who.Groups[1].Value)));
        var known = dirs.Where(d => !d.Computed && UnresolvedIn(d.Path).Count == 0).ToList();
        return new DeployDeclaration
        {
            File = file, Facts = facts, Sourced = sourced, Service = Ok(serviceName) ? serviceName : null,
            Account = Ok(account) ? account : null,
            AccountTpl = Ok(account) ? accountTpl : null, Pipe = Ok(pipe) ? pipe : null,
            Dirs = [.. known.Select(d => d.Path)],
            DirTpl = known.GroupBy(d => d.Path).ToDictionary(g => g.Key, g => g.First().Tpl),
            BinRoot = Ok(binRoot) ? binRoot : null,
            BinRootTpl = Ok(binRoot) ? binRootTpl : null, Params = @params, Sources = sources,
            Readable = [.. settings.Where(x => x.Read).Select(x => x.Name)], Gaps = gaps
        };
    }

    /// <summary>Whether the character lies inside a quoted string of the line.</summary>
    private static bool InString(string text, int at)
    {
        var q = '\0';
        for (var i = 0; i < at; i++)
        {
            var ch = text[i];
            if (q == '"' && ch == '`')
                i++;
            else if (q != '\0' ? ch == q : ch is '"' or '\'')
                q = q != '\0' ? '\0' : ch;
        }

        return q != '\0';
    }

    /// <summary>
    ///     Where the script compares the pipe's owner with the account's SID, directly or in a called function.
    /// </summary>
    private static (Stmt S, string? Fn)? PipeOwnerCheck(List<Stmt> st, Dictionary<string, Function> functions,
        Func<string, string?> kindOf)
    {
        bool ReadsOwner(string body, string v)
        {
            var a = M(body, @"\$" + Regex.Escape(v) + @"\s*=\s*(.+)", RegexOptions.IgnoreCase);
            if (!a.Success)
                return false;
            if (a.Groups[1].Value.Contains("GetOwner(", StringComparison.Ordinal))
                return true;
            var call = M(a.Groups[1].Value, @"^\s*([\w]+-[\w-]+)\b");
            return call.Success && functions.TryGetValue(Lc(call.Groups[1].Value), out var fn) &&
                   fn.Body.Contains("GetOwner(", StringComparison.Ordinal);
        }

        (string Owner, string Other)? Cmp(string body)
        {
            foreach (Match m in Regex.Matches(body, @"\$(\w+)\s+-ne\s+\$(\w+)", RegexOptions.IgnoreCase,
                         Regex.InfiniteMatchTimeout))
            {
                if (ReadsOwner(body, m.Groups[1].Value))
                    return (m.Groups[1].Value, m.Groups[2].Value);
                if (ReadsOwner(body, m.Groups[2].Value))
                    return (m.Groups[2].Value, m.Groups[1].Value);
            }

            return null;
        }

        var here = Cmp(string.Join('\n', st.Select(s => s.Text)));
        if (here is { } h && kindOf(h.Other) == "accountSid")
        {
            var s = st.Find(x => Is(x.Text,
                @"\$" + Regex.Escape(h.Owner) + @"\s+-ne\s+|-ne\s+\$" + Regex.Escape(h.Owner) + @"\b",
                RegexOptions.IgnoreCase));
            return s is null ? null : (s, s.Fn);
        }

        foreach (var fn in functions.Values)
        {
            var c = Cmp(fn.Body);
            var i = c is { } cc ? fn.Params.ToList().FindIndex(p => Lc(p) == Lc(cc.Other)) : -1;
            if (i < 0)
                continue;
            foreach (var s in st)
            {
                var call = M(s.Text, "^\\s*" + Regex.Escape(fn.Name) + @"\s+(.+)$", RegexOptions.IgnoreCase);
                if (!call.Success)
                    continue;
                var args = SplitArgs(call.Groups[1].Value);
                var arg = i < args.Count ? M(args[i], @"^\$(\w+)$") : Match.Empty;
                if (arg.Success && kindOf(arg.Groups[1].Value) == "accountSid")
                    return (s, fn.Name);
            }
        }

        return null;
    }

    private sealed class Dir(string path, string? tpl, Stmt s, List<DeployVia>? via)
    {
        public string Path { get; } = path;
        public string? Tpl { get; } = tpl;
        public Stmt S { get; } = s;
        public List<DeployVia>? Via { get; } = via;
        public bool Computed { get; init; }
        public List<(string Who, string Right, bool Inherit, Stmt S)> Grants { get; } = [];
        public List<(string T, string V, Stmt S, string? K)> Notes { get; } = [];
    }

    private sealed class Setting(string name, string value, string tpl, string raw, Stmt s)
    {
        public string Name { get; } = name;
        public string Value { get; } = value;
        public string Tpl { get; } = tpl;
        public string Raw { get; } = raw;
        public Stmt S { get; } = s;
        public bool Read { get; set; }
    }
}