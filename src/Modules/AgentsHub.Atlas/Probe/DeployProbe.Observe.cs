using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Atlas.Probe;

// observations: match, mismatch, info (nothing to compare with) or none; one function per family of probe kinds
public static partial class DeployProbe
{
    private static Seen Observe(DeployFact f, DeployDeclaration decl, Observation? o, Dictionary<string, string> inst,
        IDeployMachine? m)
    {
        var p = f.Probe;
        if (o is null || p is null || f.NotDerived is not null)
            return None;
        var c = new Fact(f, p, decl, o, inst, m, DeployScript.ParamsIn(p.Tpl).Count > 0);
        if (p.K.StartsWith("svc.", StringComparison.Ordinal))
            return ObserveService(c);
        if (p.K.StartsWith("acct.", StringComparison.Ordinal))
            return ObserveAccount(c);
        if (p.K.StartsWith("dir.", StringComparison.Ordinal))
            return ObserveDirectory(c);
        return p.K switch
        {
            "reg.name" => ObserveSetting(c),
            "pipe.exists" => ObservePipe(c),
            "bin.version" => ObserveVersions(c),
            _ => None
        };
    }

    private static Seen Cmp(string obs, bool ok)
    {
        return new Seen(obs, ok ? Match : Mismatch);
    }

    private static Seen ObserveService(Fact c)
    {
        var s = c.O.Service;
        if (!c.Asked("service"))
            return None;
        if (string.Equals(c.P.K, "svc.exists", StringComparison.Ordinal))
        {
            if (s is null)
                return new Seen("not installed", Absent);
            return Cmp(s.State is { } st ? "installed, " + Lower(st) : "installed", true);
        }

        if (s is null)
            return None;
        return c.P.K switch
        {
            "svc.display" => Cmp(s.DisplayName ?? "",
                string.Equals(s.DisplayName, c.F.Declared, StringComparison.Ordinal)),
            "svc.start" => StartMode(c, s),
            "svc.account" => ServiceAccount(c, s),
            "svc.bin" => ServiceBinary(c, s),
            "svc.failure" => Recovery(c.O.Failure),
            _ => None
        };
    }

    private static Seen StartMode(Fact c, ProbedService s)
    {
        string v;
        if (s.Delayed)
            v = "delayed automatic";
        else if (string.Equals(s.StartMode, "auto", StringComparison.OrdinalIgnoreCase))
            v = "automatic";
        else
            v = Lower(s.StartMode ?? "");
        return Cmp(v, string.Equals(v, c.F.Declared, StringComparison.Ordinal));
    }

    private static Seen ServiceAccount(Fact c, ProbedService s)
    {
        if (!c.Dep)
            return Cmp(s.StartName ?? "",
                string.Equals(s.StartName, c.F.Declared, StringComparison.OrdinalIgnoreCase));
        var over = !string.Equals(c.N(s.StartName ?? ""), c.N(c.F.Declared), StringComparison.Ordinal);
        return new Seen(s.StartName ?? "", over ? "info" : Match, s.StartName, over);
    }

    private static Seen ServiceBinary(Fact c, ProbedService s)
    {
        var (path, whole) = Executable(s.PathName);
        var want = c.Dep ? DeployScript.Fill(c.P.Tpl!, c.Inst) : c.F.Declared;
        if (!whole) // an unreadable executable word is said and compared with nothing
        {
            var said = new Seen(
                path.Length == 0 ? "not an executable (not read)" : path + " (arguments not read)", "info");
            return want is null ? said : c.As(said, want, c.F.Declared);
        }

        if (want is null)
            return new Seen(path, "info");
        var ok = string.Equals(path, c.M?.Expand(want) ?? want, StringComparison.OrdinalIgnoreCase);
        return c.As(Cmp(path, ok), want, c.F.Declared);
    }

    private static Seen Recovery(string? failure)
    {
        if (failure is null)
            return None;
        return failure.Contains("RESTART", StringComparison.OrdinalIgnoreCase)
            ? new Seen("restart actions set", Match)
            : new Seen("no restart action", Mismatch);
    }

    private static Seen ObserveAccount(Fact c)
    {
        if (!c.Asked("account"))
            return None;
        return c.P.K switch
        {
            "acct.exists" => AccountExists(c),
            "acct.description" => AccountDescription(c),
            _ => None
        };
    }

    private static Seen AccountExists(Fact c)
    {
        var name = c.Dep ? DeployScript.Fill(c.P.Tpl!, c.Inst) : c.F.Declared;
        if (name is null)
            return None;
        var a = c.O.Account;
        if (a is { Read: false })
            return c.As(new Seen("lookup failed", NoVerdict), name,
                c.F.Declared); // said in the row with no verdict: never "absent"
        if (a is not null && !string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))
            a = null; // another account than the one the service runs as
        var seen = a is null ? new Seen(Absent, Absent) : Cmp(Present + EnabledWord(a.Enabled), true);
        return c.As(seen, name, c.F.Declared);
    }

    private static string EnabledWord(bool? enabled)
    {
        return enabled switch
        {
            true => ", enabled",
            false => ", disabled",
            null => ""
        };
    }

    private static Seen AccountDescription(Fact c)
    {
        if (c.O.Account is not { Read: true } a)
            return None;
        if (a.Description is not { } text)
            return Unread; // found, its description not read
        return Cmp(text, string.Equals(text, c.F.Declared, StringComparison.Ordinal));
    }

    private static Seen ObserveDirectory(Fact c)
    {
        var real = c.Dep ? DeployScript.Fill(c.P.Tpl!, c.Inst) : c.P.Path;
        if (real is null)
            return None;
        if (c.M is null || !c.O.Paths.TryGetValue(Norm(c.M, real), out var x) || x?.Exists is not { } exists)
            return c.As(None, real, c.P.Path); // not read or access denied is "not observed", never "missing"
        return c.As(DirectoryFact(c, x, exists), real, c.P.Path);
    }

    private static Seen DirectoryFact(Fact c, ProbedPath x, bool exists)
    {
        if (string.Equals(c.P.K, "dir.exists", StringComparison.Ordinal))
            return exists ? Cmp(Present, true) : new Seen("missing", Absent);
        if (!exists || x.Access is not { } access)
            return None;
        return c.P.K switch
        {
            "dir.owner" => Cmp(x.Owner ?? "",
                (x.Owner ?? "").EndsWith(c.F.Declared, StringComparison.OrdinalIgnoreCase)),
            "dir.inherit" => Cmp(x.Protected ? "removed" : "still inherited", x.Protected),
            _ => DirectoryAccess(c, x.Unnamed, access)
        };
    }

    // the installing user is no name the machine can be asked for: not observed
    private static Seen DirectoryAccess(Fact c, UnnamedEntries unnamed, IReadOnlyList<string> access)
    {
        var account = c.Decl.AccountTpl is { } at && DeployScript.ParamsIn(at).Count > 0
            ? DeployScript.Fill(at, c.Inst)
            : c.Decl.Account;
        var service = string.Equals(c.P.Who, "service account", StringComparison.Ordinal);
        if ((service && account is null) || string.Equals(c.P.Who, "installing user", StringComparison.Ordinal))
            return None;
        var who = service ? "\\" + account : c.P.Who!;
        var mine = access.Select(e => e.Split('|')).Where(e =>
            e.Length == 3 && string.Equals(e[2], "Allow", StringComparison.Ordinal)
                          && (e[0].EndsWith(who, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(e[0], who.TrimStart('\\'), StringComparison.OrdinalIgnoreCase))).ToList();
        if (mine.Count == 0)
        {
            var declared = service ? account : null;
            return MayBeUnnamed(unnamed, declared, c.M?.Name ?? ".")
                ? None // an entry left a SID may be the account's
                : Cmp("no access entry", false);
        }

        var best = mine.Select(e => RightOf(e[1])).OrderByDescending(r => Array.IndexOf(RightOrder, r)).First();
        return Cmp(DeployScript.Rights.GetValueOrDefault(best, best),
            string.Equals(best, c.P.Right, StringComparison.Ordinal));
    }

    // whether an entry left a SID may be this account's; a null account is a name the machine resolves itself
    private static bool MayBeUnnamed(UnnamedEntries unnamed, string? account, string machine)
    {
        return unnamed switch
        {
            UnnamedEntries.AnyAccount => true,
            UnnamedEntries.OtherDomain => account is not null && AccountScope.IsForeign(account, machine),
            _ => false
        };
    }

    private static Seen ObserveSetting(Fact c)
    {
        var (o, p) = (c.O, c.P);
        if (o.EnvNames is null)
            return None;
        var has = o.EnvNames.Contains(p.Name!);
        if (!p.Read)
            return has
                ? Cmp("present (value not read)", true)
                : new Seen(Absent, Absent); // judged by its name alone
        if (!has)
            return new Seen(Absent, Absent);
        if (!o.Env.TryGetValue(p.Name!, out var val))
            return new Seen("present (value not read)", Match);
        var same = string.Equals(c.N(val), c.N(c.F.Declared), StringComparison.Ordinal);
        if (c.Dep)
            return new Seen(Present, Match, val, !same);
        return same ? new Seen(Present, Match) : new Seen($"present, value {val}", Mismatch);
    }

    private static Seen ObservePipe(Fact c)
    {
        if (c.O.Pipe is not { } served || !c.Asked("pipe"))
            return None;
        var said = served ? "served" : "not served";
        return c.O.Service?.State is { } state && state.Contains("running", StringComparison.OrdinalIgnoreCase)
            ? Cmp(said, served)
            : new Seen(said, "info");
    }

    private static Seen ObserveVersions(Fact c)
    {
        var root = c.Dep ? DeployScript.Fill(c.P.Tpl!, c.Inst) : c.Decl.BinRoot;
        if (root is null)
            return None;
        if (c.O.Versions is not { } vs || !c.Asked("versions"))
            return c.As(None, root, c.Decl.BinRoot);
        var seen = vs.Count > 0
            ? new Seen("versions on disk: " + string.Join(", ", vs), "info")
            : new Seen("no version published", Mismatch);
        return c.As(seen, root, c.Decl.BinRoot);
    }

    // Dep: leans on a script argument, so it is compared with the value this installation was registered with
    private sealed record Fact(
        DeployFact F,
        DeployProbeAsk P,
        DeployDeclaration Decl,
        Observation O,
        Dictionary<string, string> Inst,
        IDeployMachine? M,
        bool Dep)
    {
        public bool Asked(string kind)
        {
            return O.Asked.Contains(kind);
        }

        public string N(string v)
        {
            return M is null ? v.ToUpperInvariant() : Norm(M, v);
        }

        // the installed value beside the observation, and whether it differs from the script's default
        public Seen As(Seen s, string v, string? dflt)
        {
            return Dep
                ? s with { Installed = v, Over = !string.Equals(N(v), N(dflt ?? ""), StringComparison.Ordinal) }
                : s;
        }
    }
}
