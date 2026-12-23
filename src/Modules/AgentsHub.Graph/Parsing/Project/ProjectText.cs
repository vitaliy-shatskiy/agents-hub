using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Harness;

namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// What the project parsers share: C# with strings and comments blanked, bracket matching, member segments, MSBuild
/// XML and shared node keys.
/// </summary>
public static partial class ProjectText
{
    private static readonly ConcurrentDictionary<string, Regex> SegmentEnds = new(StringComparer.Ordinal);

    [GeneratedRegex(@"([a-z0-9])([A-Z])")]
    private static partial Regex CaseBoundary();

    [GeneratedRegex(@"\b(?<recv>\w+)\s*\.\s*(?<name>\w+)Async\(")]
    private static partial Regex AsyncCall();

    public static string Kebab(string s)
    {
        return new string([.. CaseBoundary().Replace(s, "$1-$2").Select(char.ToLowerInvariant)]);
    }

    public static string? RepoOf(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.RepoPath is null ? null : HarnessText.Norm(input.RepoPath);
    }

    /// <summary>A key inside a repository: &lt;repo&gt;@&lt;name&gt;, or the bare name.</summary>
    public static string InRepo(string? repo, string name)
    {
        return repo is null ? name : $"{repo}@{name}";
    }

    /// <summary>A project node keyed by its .csproj path; a test-project under a declared tests folder.</summary>
    public static NodeDraft ProjectNode(string csproj, string? repo, ProjectOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var key = HarnessText.Norm(csproj);
        var test = repo is not null &&
                   options.TestsDirs?.Any(d => HarnessText.IsUnder(key, HarnessText.Combine(repo, d))) == true;
        var name = HarnessText.FileNameOf(key);
        var label = name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ? name[..^".csproj".Length] : name;
        return new NodeDraft(new NodeRef(test ? NodeKinds.TestProject : NodeKinds.SolutionProject, key), label);
    }

    /// <summary>A stated project; a path holding an MSBuild property or glob stays an unresolved node.</summary>
    public static NodeDraft StatedProject(string directory, string stated, string? repo, ProjectOptions options,
        RepoFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var path = PathFrom(directory, stated);
        return Unexpanded(stated)
            ? ProjectNode(path, repo, options) with { IsUnresolved = true }
            : ProjectNode(facts.Spell(path, repo), repo, options);
    }

    public static bool Unexpanded(string stated)
    {
        ArgumentNullException.ThrowIfNull(stated);
        return stated.IndexOfAny(['*', '?']) >= 0 || stated.Contains("$(", StringComparison.Ordinal) ||
               stated.Contains("@(", StringComparison.Ordinal)
               || stated.Contains("%(", StringComparison.Ordinal);
    }

    /// <summary>A path an MSBuild file states, relative to directory unless rooted.</summary>
    public static string PathFrom(string directory, string stated)
    {
        ArgumentNullException.ThrowIfNull(stated);
        var p = stated.Replace('\\', '/');
        return HarnessText.IsAbsolute(p) ? HarnessText.Combine(p, ".") : HarnessText.Combine(directory, p);
    }

    /// <exception cref="FormatException">No XML, or another root element.</exception>
    public static XDocument Xml(string text, string path, string root)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(text, LoadOptions.SetLineInfo);
        }
        catch (XmlException ex)
        {
            throw new FormatException($"{path}: not valid XML (line {ex.LineNumber}): {ex.Message}", ex);
        }

        if (doc.Root?.Name.LocalName != root)
            throw new FormatException($"{path}: the root element is <{doc.Root?.Name.LocalName}>, not <{root}>");
        return doc;
    }

    public static int? LineOf(XObject x)
    {
        return x is IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : null;
    }

    public static IEnumerable<(string Value, int? Line)> Items(XDocument doc, string name, string attribute)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return from e in doc.Descendants()
               where e.Name.LocalName == name
               let a = e.Attributes().FirstOrDefault(x => x.Name.LocalName == attribute)
               where a is not null && a.Value.Length > 0
               select (a.Value, LineOf(e));
    }

    /// <summary>
    ///     Same-length text with comments and literal contents blanked, so brackets are read only where they are code.
    /// </summary>
    public static string Blank(string s)
    {
        return Blank(s, true);
    }

    /// <summary>Same-length text with only comments blanked: a SQL statement lives in a string.</summary>
    public static string BlankComments(string s)
    {
        return Blank(s, false);
    }

    private static string Blank(string s, bool strings)
    {
        ArgumentNullException.ThrowIfNull(s);
        var o = new StringBuilder(s.Length);
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            var d = i + 1 < s.Length ? s[i + 1] : '\0';
            if (c == '/' && d == '/')
            {
                var j = s.IndexOf('\n', i, StringComparison.Ordinal);
                j = j < 0 ? s.Length : j;
                Pad(i, j);
                i = j;
            }
            else if (c == '/' && d == '*')
            {
                var j = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                j = j < 0 ? s.Length : j + 2;
                Pad(i, j);
                i = j;
            }
            else if (c == '"' && !Verbatim(i) &&
                     string.CompareOrdinal(s, i, "\"\"\"", 0, 3) == 0) // @"""" is a verbatim string of one quote
            {
                var j = s.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
                j = j < 0 ? s.Length : j + 3;
                o.Append('"');
                Body(i + 1, j - 1);
                o.Append('"');
                i = j;
            }
            else if (c == '"')
            {
                var verbatim = Verbatim(i);
                var j = i + 1;
                while (j < s.Length)
                {
                    if (verbatim)
                    {
                        if (s[j] == '"' && j + 1 < s.Length && s[j + 1] == '"')
                        {
                            j += 2;
                            continue;
                        }

                        if (s[j] == '"')
                            break;
                    }
                    else
                    {
                        if (s[j] == '\\')
                        {
                            j += 2;
                            continue;
                        }

                        if (s[j] is '"' or '\n')
                            break;
                    }

                    j++;
                }

                j = Math.Min(j, s.Length);
                o.Append('"');
                Body(i + 1, j);
                if (j < s.Length && s[j] == '"')
                    o.Append('"');
                i = j < s.Length && s[j] == '"' ? j + 1 : j; // a string the line ends keeps its newline
            }
            else if (c == '\'' && ((i + 2 < s.Length && s[i + 2] == '\'') ||
                                   (d == '\\' && i + 3 < s.Length && s[i + 3] == '\'')))
            {
                var j = s[i + 2] == '\'' ? i + 3 : i + 4;
                o.Append('\'');
                Body(i + 1, j - 1);
                o.Append('\'');
                i = j;
            }
            else
            {
                o.Append(c);
                i++;
            }
        }

        return o.ToString();

        // whether the quote at q opens a verbatim string
        bool Verbatim(int q)
        {
            return (q >= 1 && s[q - 1] == '@') || (q >= 2 && s[q - 1] == '$' && s[q - 2] == '@');
        }

        void Pad(int from, int to)
        {
            for (var k = from; k < to && k < s.Length; k++)
                o.Append(s[k] == '\n' ? '\n' : ' ');
        }

        // literal contents: blanked, or kept when only comments are blanked
        void Body(int from, int to)
        {
            if (strings)
                Pad(from, to);
            else
                o.Append(s, from, Math.Max(0, Math.Min(to, s.Length) - from));
        }
    }

    /// <summary>The index of the closing bracket in blanked text; -1 when never closed.</summary>
    public static int Closing(string blanked, int open)
    {
        ArgumentNullException.ThrowIfNull(blanked);
        var o = blanked[open];
        var c = o switch { '(' => ')', '{' => '}', '[' => ']', _ => '>' };
        var depth = 0;
        for (var i = open; i < blanked.Length; i++)
            if (blanked[i] == o)
                depth++;
            else if (blanked[i] == c && --depth == 0)
                return i;
        return -1;
    }

    /// <summary>A member ends where the next line of the same indentation starts with a letter, [ or /.</summary>
    public static IEnumerable<(Match Match, string Body)> Segments(string text, Regex start)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(start);
        foreach (Match m in start.Matches(text))
        {
            var indent = m.Groups[1].Value;
            var endOf = SegmentEnds.GetOrAdd(indent,
                i => new Regex("^" + Regex.Escape(i) + "(?=[A-Za-z\\[/])", RegexOptions.Multiline,
                    Regex.InfiniteMatchTimeout));
            var end = endOf.Match(text, m.Index + m.Length);
            yield return (m, end.Success ? text[m.Index..end.Index] : text[m.Index..]);
        }
    }

    /// <summary>
    ///     Rpc calls of a member, each once. A call on a receiver declared as a repository type with that member
    ///     is no rpc call and is left out.
    /// </summary>
    public static IEnumerable<(string Rpc, int Index)> RpcCalls(string body, string fileText, int bodyStart,
        RepoFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in AsyncCall().Matches(body))
        {
            var name = m.Groups["name"].Value;
            if (!facts.Rpcs.ContainsKey(name) || seen.Contains(name))
                continue;
            if (facts.OwnMembers.TryGetValue(name, out var owners) && Regex.IsMatch(fileText,
                    @"\b(?:" + string.Join('|', owners.Select(Regex.Escape)) + @")\b[\w.<>?]*\s+" +
                    Regex.Escape(m.Groups["recv"].Value) + @"\b",
                    RegexOptions.None, Regex.InfiniteMatchTimeout))
                continue;
            seen.Add(name);
            yield return (name, bodyStart + m.Index);
        }
    }

    /// <summary>One target per declaring service at confidence 1/n: neither is chosen silently.</summary>
    public static IEnumerable<(NodeDraft Node, double Confidence)> RpcTargets(string rpc, RepoFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var rpcs = facts.Rpcs[rpc];
        return rpcs.Select(r => (new NodeDraft(new NodeRef(NodeKinds.Rpc, r.Key), r.Label), 1.0 / rpcs.Count));
    }
}

public readonly record struct Hit(NodeRef From, NodeDraft Node, string Kind, int? Line, double Confidence = 1);

public static class Hits
{
    /// <summary>
    ///     One edge per (source, kind, target) at its first line, never to itself; own drafts come first.
    /// </summary>
    public static ParseResult Collect(IEnumerable<Hit> hits, params IEnumerable<NodeDraft> own)
    {
        ArgumentNullException.ThrowIfNull(hits);
        ArgumentNullException.ThrowIfNull(own);
        var nodes = new List<NodeDraft>();
        var known = new HashSet<NodeRef>();
        foreach (var n in own)
            if (known.Add(n.Ref))
                nodes.Add(n);
        var edges = new List<EdgeDraft>();
        var seen = new HashSet<(NodeRef, string, NodeRef)>();
        foreach (var h in hits)
        {
            if (h.Node.Ref == h.From || !seen.Add((h.From, h.Kind, h.Node.Ref)))
                continue;
            if (known.Add(h.Node.Ref))
                nodes.Add(h.Node);
            edges.Add(new EdgeDraft(h.From, h.Kind, h.Node.Ref, h.Confidence, h.Line));
        }

        return new ParseResult(nodes, edges);
    }
}