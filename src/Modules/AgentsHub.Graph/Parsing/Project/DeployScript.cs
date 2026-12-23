using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
///     One fact the install script declares, with where it stands, why it is not derived and what a probe may ask.
/// </summary>
public sealed class DeployFact
{
    public required string Sec { get; init; }
    public required string T { get; set; }
    public required string Declared { get; set; }
    public required string Src { get; init; }
    public string? From { get; init; }
    public IReadOnlyList<DeployVia>? Via { get; set; }
    public string? NotDerived { get; set; }
    public DeployProbeAsk? Probe { get; set; }
}

/// <summary>A function whose returned value a fact leans on.</summary>
public sealed record DeployVia(string Fn, string Src, string Said);

/// <summary>What a probe may ask about a fact, and whether a setting's value may be read.</summary>
public sealed record DeployProbeAsk(
    string K,
    string? Tpl = null,
    string? Path = null,
    string? Who = null,
    string? Right = null,
    string? Name = null,
    bool Read = false);

/// <summary>Where an argument's installed value is read from: a setting or the service's account.</summary>
public sealed record DeploySource(string From, string? Name, string Tpl);

public sealed record DeployNode(NodeDraft Node, IReadOnlyDictionary<string, DeployFact> Facts);

public sealed class DeployDeclaration
{
    public required string File { get; init; }
    public required IReadOnlyList<DeployFact> Facts { get; init; }
    public required IReadOnlyList<string> Sourced { get; init; }
    public string? Service { get; init; }
    public string? Account { get; init; }
    public string? AccountTpl { get; init; }
    public string? Pipe { get; init; }
    public required IReadOnlyList<string> Dirs { get; init; }
    public required IReadOnlyDictionary<string, string?> DirTpl { get; init; }
    public string? BinRoot { get; init; }
    public string? BinRootTpl { get; init; }
    public required IReadOnlyDictionary<string, string> Params { get; init; }
    public required IReadOnlyList<DeploySource> Sources { get; init; }
    public required IReadOnlyList<string> Readable { get; init; }
    public required IReadOnlyDictionary<string, string> Gaps { get; init; }
}

/// <summary>
/// Reads what the install script declares, following dot-sourced scripts and called functions. Text-based and
/// tolerant: what does not resolve is "not derived", never a placeholder. An argument with a default is a template.
/// </summary>
public static partial class DeployScript
{
    public const char U0 = '\u0001', U1 = '\u0002';

    public const char P0 = '\u0003', P1 = '\u0004';

    private static readonly Dictionary<string, string> WellKnown = new(StringComparer.Ordinal)
    { ["S-1-5-18"] = "SYSTEM", ["S-1-5-32-544"] = "Administrators" };

    private static readonly Dictionary<string, string> Start = new(StringComparer.Ordinal)
    {
        ["AutomaticDelayedStart"] = "delayed automatic", ["Automatic"] = "automatic", ["Manual"] = "manual",
        ["Disabled"] = "disabled",
        ["delayed-auto"] = "delayed automatic", ["auto"] = "automatic", ["demand"] = "manual"
    };

    /// <summary>A setting whose name reads like a credential is never read.</summary>
    public static readonly Regex SecretName = new("sid|secret|passw|pwd|token|key|credential|auth",
        RegexOptions.IgnoreCase, Regex.InfiniteMatchTimeout);

    private static readonly Regex PathValue = new(@"^(?:%\w+%|[A-Za-z]:)\\", RegexOptions.None,
        Regex.InfiniteMatchTimeout);

    private static readonly Regex Unresolved = new("\u0001(\\w+)\u0002", RegexOptions.None, Regex.InfiniteMatchTimeout);
    private static readonly Regex Param = new("\u0003(\\w+)\u0004", RegexOptions.None, Regex.InfiniteMatchTimeout);

    public static IReadOnlyDictionary<string, string> Rights { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["F"] = "full control", ["M"] = "modify", ["RX"] = "read and execute", ["R"] = "read", ["W"] = "write"
        };

    [SuppressMessage("Globalization", "CA1308",
        Justification =
            "PowerShell names are compared without case, and the texts shown are lowercase")]
    private static string Lc(string s)
    {
        return s.ToLowerInvariant();
    }

    private static Match M(string input, string pattern, RegexOptions o = RegexOptions.None)
    {
        return Regex.Match(input, pattern, o, Regex.InfiniteMatchTimeout);
    }

    private static bool Is(string input, string pattern, RegexOptions o = RegexOptions.None)
    {
        return Regex.IsMatch(input, pattern, o, Regex.InfiniteMatchTimeout);
    }

    private static string Sub(string input, string pattern, string with, RegexOptions o = RegexOptions.None)
    {
        return Regex.Replace(input, pattern, with, o, Regex.InfiniteMatchTimeout);
    }

    private static string Sub(string input, string pattern, MatchEvaluator with, RegexOptions o = RegexOptions.None)
    {
        return Regex.Replace(input, pattern, with, o, Regex.InfiniteMatchTimeout);
    }

    public static IReadOnlyList<string> UnresolvedIn(string? s)
    {
        return [.. Unresolved.Matches(s ?? "").Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>A value as shown: an unresolved variable as $name.</summary>
    public static string Show(string s)
    {
        return Unresolved.Replace(s, "$$$1");
    }

    public static IReadOnlyList<string> ParamsIn(string? s)
    {
        return [.. Param.Matches(s ?? "").Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>Fills a template with installed values; null when an argument is unknown.</summary>
    public static string? Fill(string tpl, IReadOnlyDictionary<string, string>? inst)
    {
        var ok = true;
        var o = Param.Replace(tpl, m =>
        {
            if (inst is not null && inst.TryGetValue(m.Groups[1].Value, out var v))
                return v;
            ok = false;
            return "";
        });
        return ok ? o : null;
    }

    public static string Literal(string tpl)
    {
        return Param.Replace(tpl, "");
    }

    /// <summary>Arguments split at top-level whitespace.</summary>
    internal static List<string> SplitArgs(string s)
    {
        var o = new List<string>();
        var cur = new StringBuilder();
        var (depth, q) = (0, '\0');
        foreach (var ch in s)
        {
            if (q != '\0')
            {
                cur.Append(ch);
                if (ch == q)
                    q = '\0';
                continue;
            }

            if (ch is '\'' or '"')
            {
                q = ch;
                cur.Append(ch);
                continue;
            }

            if (ch == '(')
                depth++;
            else if (ch == ')')
                depth--;
            if (char.IsWhiteSpace(ch) && depth == 0)
            {
                if (cur.Length > 0)
                    o.Add(cur.ToString());
                cur.Clear();
            }
            else
            {
                cur.Append(ch);
            }
        }

        if (cur.Length > 0)
            o.Add(cur.ToString());
        return o;
    }

    private static List<string> SplitTop(string list)
    {
        var (o, depth, cur) = (new List<string>(), 0, new StringBuilder());
        foreach (var ch in list)
        {
            if (ch is '(' or '<' or '[' or '{')
                depth++;
            else if (ch is ')' or '>' or ']' or '}')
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

    private static List<string> SplitList(string s)
    {
        return [.. SplitTop(s).Select(x => x.Trim()).Where(x => x.Length > 0)];
    }

    private static List<string> SplitPlus(string s)
    {
        var o = new List<string>();
        var cur = new StringBuilder();
        var (depth, q) = (0, '\0');
        foreach (var ch in s)
        {
            if (q != '\0')
            {
                cur.Append(ch);
                if (ch == q)
                    q = '\0';
                continue;
            }

            if (ch is '\'' or '"')
            {
                q = ch;
                cur.Append(ch);
                continue;
            }

            if (ch is '(' or '{')
                depth++;
            else if (ch is ')' or '}')
                depth--;
            if (ch == '+' && depth == 0)
            {
                o.Add(cur.ToString().Trim());
                cur.Clear();
            }
            else
            {
                cur.Append(ch);
            }
        }

        if (cur.ToString().Trim().Length > 0)
            o.Add(cur.ToString().Trim());
        return o;
    }

    /// <summary>The index of the closing bracket; -1 when unbalanced.</summary>
    private static int Closing(string text, int open)
    {
        var o = text[open];
        var c = o switch { '(' => ')', '{' => '}', '[' => ']', _ => '>' };
        var depth = 0;
        for (var i = open; i < text.Length; i++)
            if (text[i] == o)
                depth++;
            else if (text[i] == c && --depth == 0)
                return i;
        return -1;
    }

    /// <summary>A PowerShell expression as text; via collects the functions whose result it uses.</summary>
    internal static string Resolve(string? expr, Lookup vars, int depth = 0, Dictionary<string, DeployVia>? via = null)
    {
        var e = (expr ?? "").Trim();
        if (depth > 16)
            return e;

        string Next(string x)
        {
            return Resolve(x, vars, depth + 1, via);
        }

        while (e.Length > 1 && e[0] == '(' && e[^1] == ')' && Closing(e, 0) == e.Length - 1)
            e = e[1..^1].Trim();
        Match m;
        if ((m = M(e, @"^'((?:[^']|'')*)'$")).Success)
            return m.Groups[1].Value.Replace("''", "'", StringComparison.Ordinal);
        if ((m = M(e, @"^""((?:[^""`]|`.)*)""$")).Success)
        {
            var t = Sub(m.Groups[1].Value, "`(.)", "$1");
            t = Sub(t, @"\$\(((?:[^()]|\([^()]*\))*)\)", x => Next(x.Groups[1].Value));
            return Sub(t, @"\$\{(\w+)\}|\$env:(\w+)|\$(\w+)", x => x.Groups[2].Success
                ? $"%{x.Groups[2].Value}%"
                : Next("$" + (x.Groups[1].Success ? x.Groups[1].Value : x.Groups[3].Value)));
        }

        if ((m = M(e, @"^Join-Path\s+([\s\S]+)$")).Success)
        {
            var a = SplitArgs(m.Groups[1].Value).Where(x => !Is(x, "^-(Path|ChildPath)$", RegexOptions.IgnoreCase))
                .ToList();
            if (a.Count < 2)
                return e;
            var head = Sub(Next(a[0]), @"\\$", "");
            return head == "." ? Next(a[1]) : head + "\\" + Next(a[1]);
        }

        if ((m = M(e, @"^Split-Path\s+([\s\S]+?)\s+-Parent$", RegexOptions.IgnoreCase)).Success
            || (m = M(e, @"^Split-Path\s+-Parent\s+([\s\S]+)$", RegexOptions.IgnoreCase)).Success)
        {
            var p = Sub(Next(m.Groups[1].Value), @"\\$", "");
            return p.Contains('\\', StringComparison.Ordinal) ? Sub(p, @"\\[^\\]*$", "") : ".";
        }

        if ((m = M(e, @"^\[(?:System\.)?IO\.Path\]::GetFullPath\(([\s\S]+?)\)(?:\.TrimEnd\([^)]*\))?$")).Success)
            return Next(m.Groups[1].Value);
        if ((m = M(e, @"^\$env:(\w+)$")).Success)
            return $"%{m.Groups[1].Value}%";
        // a bare $Root\logs argument is an expandable string to PowerShell
        if (Is(e, @"^\$(?:\{\w+\}|env:\w+|\w+)\\[^\s'""`()$]*$"))
            return Next($"\"{e}\"");
        if ((m = M(e, @"^\$\{?(\w+)\}?$")).Success)
        {
            var v = vars(Lc(m.Groups[1].Value));
            if (v?.Via is { } chosen && via is not null)
                via[chosen.Fn] = chosen;
            return v is null
                ? $"{U0}{m.Groups[1].Value}{U1}"
                : v.Value ?? (v.List is { } l ? string.Join(", ", l.Select(Next)) : Next(v.Expr ?? ""));
        }

        return e;
    }

    internal static List<string> ListItems(string expr, Lookup? vars, int depth = 0)
    {
        var o = new List<string>();
        if (depth > 6)
            return o;
        foreach (var term in SplitPlus(expr))
        {
            Match m;
            if ((m = M(term, @"^@\(([\s\S]*)\)$")).Success)
            {
                var cond = M(m.Groups[1].Value, @"^\s*if\s*\([\s\S]*?\)\s*\{\s*([\s\S]*?)\s*\}\s*$");
                o.AddRange(cond.Success
                    ? ListItems(cond.Groups[1].Value, vars, depth + 1)
                    : SplitList(m.Groups[1].Value).SelectMany(x => ListItems(x, vars, depth + 1)));
            }
            else if ((m = M(term, @"^\$(\w+)$")).Success && vars?.Invoke(Lc(m.Groups[1].Value))?.List is { } l)
            {
                o.AddRange(l);
            }
            else if (SplitList(term).Count > 1)
            {
                o.AddRange(SplitList(term));
            }
            else if (term.Length > 0)
            {
                o.Add(term);
            }
        }

        return o;
    }

    private static string ParamListOf(string body)
    {
        var head = M(body, @"^\s*function\s+[\w-]+\s*\(");
        int open;
        if (head.Success)
        {
            open = head.Index + head.Length - 1;
        }
        else
        {
            var p = M(body, @"\bparam\s*\(", RegexOptions.IgnoreCase);
            open = p.Success ? body.IndexOf('(', p.Index, StringComparison.Ordinal) : -1;
        }

        if (open < 0)
            return "";
        var close = Closing(body, open);
        return close > open ? body[(open + 1)..close] : "";
    }

    private static List<(string Name, string? Def)> ParseParamList(string list)
    {
        var o = new List<(string, string?)>();
        foreach (var seg in SplitTop(list))
        {
            var t = seg.Trim();
            while (t.StartsWith('[', StringComparison.Ordinal))
            {
                var c = Closing(t, 0);
                if (c < 0)
                    break;
                t = t[(c + 1)..].Trim();
            }

            var m = M(t, @"^\$(\w+)\s*(?:=\s*([\s\S]+?))?\s*$");
            if (m.Success)
                o.Add((m.Groups[1].Value, m.Groups[2].Success ? m.Groups[2].Value : null));
        }

        return o;
    }

    /// <summary>Renames a call scope's variables, outside single-quoted strings.</summary>
    private static string WriteIn(string text, IReadOnlyDictionary<string, string> names)
    {
        var o = new StringBuilder();
        var q = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (q == '\'')
            {
                o.Append(ch);
                if (ch == '\'')
                    q = '\0';
                continue;
            }

            if (ch == '`' && q == '"')
            {
                o.Append(ch);
                if (i + 1 < text.Length)
                    o.Append(text[i + 1]);
                i++;
                continue;
            }

            if (ch == '\'' && q == '\0')
            {
                q = '\'';
                o.Append(ch);
                continue;
            }

            if (ch == '"')
            {
                q = q == '"' ? '\0' : '"';
                o.Append(ch);
                continue;
            }

            if (ch == '$')
            {
                var m = Regex.Match(text[i..], @"^\$(?:\{(\w+)\}|(\w+))", RegexOptions.None,
                    Regex.InfiniteMatchTimeout);
                var n = m.Success ? m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value : null;
                if (n is not null && names.TryGetValue(Lc(n), out var own) &&
                    (i + m.Length >= text.Length || text[i + m.Length] != ':'))
                {
                    o.Append(m.Groups[1].Success ? "${" + own + "}" : "$" + own);
                    i += m.Length - 1;
                    continue;
                }
            }

            o.Append(ch);
        }

        return o.ToString();
    }

    private static int Braces(string t)
    {
        var x = Sub(t, @"'[^']*'|""(?:[^""`]|`.)*""", "");
        return x.Count(c => c == '{') - x.Count(c => c == '}');
    }

    /// <summary>
    /// Lines as statements, a foreach body repeated per item; function bodies and here-strings are none.
    /// </summary>
    internal static void Statements(string text, Lookup vars, string file, Dictionary<string, Function>? functions,
        Action<Stmt> emit)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var nest = 0;
        var failing = new List<int>();

        void Push(Stmt s)
        {
            if (failing.Count > 0)
                s.Failure = true;
            emit(s);
        }

        for (var i = 0; i < lines.Length; i++)
        {
            if (Is(lines[i], @"^\s*(?:\}\s*)?(?:trap|catch|finally)\b[^{]*\{"))
                failing.Add(nest + (Is(lines[i], @"^\s*\}") ? -1 : 0));
            var before = nest;
            nest += Is(lines[i], @"^\s*function\s") || Is(lines[i], @"^\s*foreach\s*\(") ? 0 : Braces(lines[i]);
            while (failing.Count > 0 && nest <= failing[^1] && before > failing[^1])
                failing.RemoveAt(failing.Count - 1);
            if (Is(lines[i], @"^\s*<#"))
            {
                while (i < lines.Length && !lines[i].Contains("#>", StringComparison.Ordinal))
                    i++;
                continue;
            }

            if (Is(lines[i], @"^\s*#"))
                continue;
            if (Is(lines[i], @"@['""]\s*$"))
            {
                Push(new Stmt { Line = i + 1, Text = lines[i], File = file });
                while (++i < lines.Length && !Is(lines[i], @"^['""]@"))
                {
                }

                continue;
            }

            var fn = M(lines[i], @"^\s*function\s+([\w-]+)");
            if (fn.Success)
            {
                var depth = 0;
                var j = i;
                var body = new List<string>();
                for (; j < lines.Length; j++)
                {
                    depth += lines[j].Count(c => c == '{') - lines[j].Count(c => c == '}');
                    body.Add(lines[j]);
                    if (depth <= 0 && body.Any(b => b.Contains('{', StringComparison.Ordinal)))
                        break;
                }

                var inner = string.Join('\n', body);
                var said = new List<string>();
                for (var k = i - 1; k >= 0 && Is(lines[k], @"^\s*#"); k--)
                    said.Insert(0, Sub(lines[k], @"^\s*#\s?", ""));
                var ps = ParseParamList(ParamListOf(inner));
                if (functions is not null)
                    functions[Lc(fn.Groups[1].Value)] = new Function(fn.Groups[1].Value, [.. ps.Select(x => x.Name)],
                        ps.Where(x => x.Def is not null).ToDictionary(x => Lc(x.Name), x => x.Def!), inner, file, i + 1,
                        string.Join(' ', said).Trim());
                i = j;
                continue;
            }

            var m = M(lines[i], @"^\s*foreach\s*\(\s*\$(\w+)\s+in\s+([\s\S]+)\)\s*\{\s*(.*)$");
            if (!m.Success)
            {
                Push(new Stmt { Line = i + 1, Text = lines[i], File = file });
                continue;
            }

            var loop = new List<(int Line, string Text)>();
            var d = 1;
            var jj = i;
            if (m.Groups[3].Value.Length > 0)
            {
                var t = m.Groups[3].Value;
                d += t.Count(c => c == '{') - t.Count(c => c == '}');
                loop.Add((i + 1, d <= 0 ? Sub(t, @"\}\s*$", "") : t));
            }

            while (d > 0 && ++jj < lines.Length)
            {
                d += lines[jj].Count(c => c == '{') - lines[jj].Count(c => c == '}');
                if (d > 0)
                    loop.Add((jj + 1, lines[jj]));
            }

            var items = Is(m.Groups[2].Value.Trim(), @"^\d+\.\.\d+$") ? [] : ListItems(m.Groups[2].Value, vars);
            var name = new Regex(@"\$" + m.Groups[1].Value + @"\b", RegexOptions.None, Regex.InfiniteMatchTimeout);
            foreach (var item in items)
                foreach (var b in loop)
                    Push(new Stmt { Line = b.Line, Text = name.Replace(b.Text, _ => item), Loop = item, File = file });
            i = jj;
        }
    }

    /// <summary>What a variable holds, what it is and where it came from.</summary>
    internal sealed class Var
    {
        public string? Value { get; set; }
        public string? Expr { get; set; }
        public List<string>? List { get; set; }
        public string? Kind { get; set; }
        public DeployVia? Via { get; set; }
        public bool IsParam { get; set; }
        public bool Bare { get; set; }
        public string? Name { get; set; }
    }

    internal delegate Var? Lookup(string lowerName);

    internal sealed class Stmt
    {
        public required int Line { get; init; }
        public required string Text { get; init; }
        public required string File { get; init; }
        public string? Loop { get; init; }
        public bool Failure { get; set; }
        public string? Fn { get; init; }
        public string? From { get; init; }
    }

    internal sealed record Function(
        string Name,
        IReadOnlyList<string> Params,
        IReadOnlyDictionary<string, string> Defaults,
        string Body,
        string File,
        int Line,
        string Said);
}