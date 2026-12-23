using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Parsing.Harness;

/// <summary>
/// What the harness parsers share. Lexical: the only file system the resolver sees is the catalog snapshot.
/// </summary>
public static partial class HarnessText
{
    private const string ScriptExtensions = "js|mjs|cjs|ps1|psm1|py|sh|vbs|cmd|exe";

    private const string FrontMatterOpener = @"^---[ \t]*\r?\n";

    private static readonly ConditionalWeakTable<string, int[]> LineStarts = new();

    private static readonly ConcurrentDictionary<string, Regex> NamePatterns = new(StringComparer.Ordinal);

    public static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static StringComparison PathComparison { get; } = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    // the opener, a body, a line starting with ---
    [GeneratedRegex(FrontMatterOpener + @"(?:(?<body>[\s\S]*?)\r?\n)?---", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex FrontMatterBlock();

    [GeneratedRegex(FrontMatterOpener, RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex FrontMatterOpen();

    [GeneratedRegex(@"^(?<key>[A-Za-z0-9_-]+):\s*(?<value>.*)$", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex FrontMatterLine();

    [GeneratedRegex(@"^[>|][-+]?$", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex BlockScalar();

    // the lookbehind starts a token only where a run of token characters starts: linear, not quadratic
    [GeneratedRegex(@"(?<![\w~$%{}:.\\/@-])[\w~$%{}:.\\/@-]*[A-Za-z0-9_-]\.(?:" + ScriptExtensions +
                    @")(?![A-Za-z0-9_.-]*[A-Za-z0-9_])", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex ScriptToken();

    [GeneratedRegex(
        @"\b(?:require|import)\s*\(\s*['""](?<p>\.{1,2}/[^'""]+)['""]\s*\)|\bfrom\s+['""](?<p>\.{1,2}/[^'""]+)['""]", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex RelativeImport();

    [GeneratedRegex(@"(?:\b(?:node|pwsh|powershell|python3?|bash|sh|wscript|cscript)(?:\.exe)?|-File|&)\s+[""']?$",
        RegexOptions.IgnoreCase, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex CommandInFront();

    [GeneratedRegex(@"(?:\bpath\.(?:join|resolve)\(|\brequire\.resolve\(|\bJoin-Path\b)[^\n;|]*$", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex PathCallInFront();

    [GeneratedRegex(
        @"^(?:node|pwsh|powershell|python|python3|bash|sh|cmd|wscript|cscript|git|npx|npm|claude)\.(?:exe|cmd)$",
        RegexOptions.IgnoreCase, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex HostExecutable();

    [GeneratedRegex(@"\bmcp__(?<server>[A-Za-z0-9_-]+?)(?:__[A-Za-z0-9_*-]*|(?![A-Za-z0-9_-]))", RegexOptions.None, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex McpToolId();

    [GeneratedRegex(@"^\$\{?PSScriptRoot\}?[\\/]?|^__dirname[\\/]?", RegexOptions.IgnoreCase, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex ScriptRootVariable();

    [GeneratedRegex(@"^(?:~|\$HOME|\$env:USERPROFILE|%USERPROFILE%)(?=[\\/])", RegexOptions.IgnoreCase, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex HomeVariable();

    /// <summary>The 1-based line of a character index; line starts are computed once per text.</summary>
    public static int LineOf(string text, int index)
    {
        ArgumentNullException.ThrowIfNull(text);
        var starts = LineStarts.GetValue(text, static t =>
        {
            var list = new List<int> { 0 };
            for (var i = t.IndexOf('\n', StringComparison.Ordinal); i >= 0; i = t.IndexOf('\n', i + 1, StringComparison.Ordinal))
                list.Add(i + 1);
            return [.. list];
        });
        var at = Array.BinarySearch(starts, Math.Clamp(index, 0, text.Length));
        return at >= 0 ? at + 1 : ~at;
    }

    /// <summary>The input's text.</summary>
    /// <exception cref="FormatException">A NUL character: not a text file.</exception>
    public static string TextOf(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var nul = input.Text.IndexOf('\0', StringComparison.Ordinal);
        if (nul >= 0)
            throw new FormatException(
                $"{input.Path}: not a text file (a NUL character on line {LineOf(input.Text, nul)})");
        return input.Text;
    }

    /// <summary>Front matter key: value lines, block scalars joined; empty when there is none.</summary>
    /// <exception cref="FormatException">Opened and never closed.</exception>
    public static IReadOnlyDictionary<string, string> FrontMatter(string text, string path)
    {
        ArgumentNullException.ThrowIfNull(text);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var m = FrontMatterBlock().Match(text);
        if (!m.Success)
        {
            if (FrontMatterOpen().IsMatch(text))
                throw new FormatException(
                    $"{path}: the front matter opened on line 1 is never closed (no second '---' line)");
            return result;
        }

        string? block = null;
        foreach (var line in m.Groups["body"].Value.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            var kv = FrontMatterLine().Match(line);
            if (kv.Success)
            {
                var value = kv.Groups["value"].Value.Trim();
                if (BlockScalar().IsMatch(value))
                {
                    result[kv.Groups["key"].Value] = "";
                    block = kv.Groups["key"].Value;
                    continue;
                }

                block = null;
                result[kv.Groups["key"].Value] = Unquote(value);
            }
            else if (block is not null && line.Length > 0 && char.IsWhiteSpace(line[0]) && line.Trim().Length > 0)
            {
                result[block] += (result[block].Length > 0 ? " " : "") + line.Trim();
            }
        }

        return result;
    }

    /// <summary>The index after the closing ---, 0 when there is no front matter.</summary>
    public static int FrontMatterEnd(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var m = FrontMatterBlock().Match(text);
        return m.Success ? m.Index + m.Length : 0;
    }

    private static string Unquote(string v)
    {
        return v.Length >= 2 && ((v[0] == '"' && v[^1] == '"') || (v[0] == '\'' && v[^1] == '\'')) ? v[1..^1] : v;
    }

    /// <summary>Normalised, or the text as it is when nothing is left.</summary>
    public static string Norm(string path)
    {
        return TextRefScan.NormalizePath(path) ?? path;
    }

    /// <summary>Rooted: /x, C:/x or a UNC path, in either separator.</summary>
    public static bool IsAbsolute(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var p = path.Replace('\\', '/');
        return p.StartsWith('/', StringComparison.Ordinal) || (p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] == '/');
    }

    public static string DirectoryOf(string path)
    {
        var p = Norm(path);
        var slash = p.LastIndexOf('/', StringComparison.Ordinal);
        return slash <= 0 ? slash == 0 ? "/" : "" : p[..slash];
    }

    public static string FileNameOf(string path)
    {
        var p = Norm(path);
        return p[(p.LastIndexOf('/', StringComparison.Ordinal) + 1)..];
    }

    /// <summary>Joins a relative path, resolving . and .. textually.</summary>
    public static string Combine(string directory, string relative)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(relative);
        var joined = Norm(directory + "/" + relative);
        var rooted = joined.StartsWith('/', StringComparison.Ordinal);
        var parts = new List<string>();
        foreach (var s in joined.Split('/'))
        {
            if (s is "" or ".")
                continue;
            if (s == ".." && parts.Count > 0 && parts[^1] != ".." && !(parts.Count == 1 && parts[0].EndsWith(':', StringComparison.Ordinal)))
                parts.RemoveAt(parts.Count - 1);
            else
                parts.Add(s);
        }

        return (rooted ? "/" : "") + string.Join('/', parts);
    }

    public static bool IsDirectChildOf(string path, string directory)
    {
        return string.Equals(DirectoryOf(path), Norm(directory), PathComparison);
    }

    public static bool IsUnder(string path, string directory)
    {
        return Norm(path).StartsWith(Norm(directory).TrimEnd('/') + "/", PathComparison);
    }

    /// <summary>The executable is a shell, runtime or the hook host, not a script.</summary>
    private static bool IsHost(string name, string? hostExe)
    {
        return HostExecutable().IsMatch(name)
               || (hostExe is not null && (string.Equals(name, hostExe + ".exe", StringComparison.OrdinalIgnoreCase)
                                           || string.Equals(name, hostExe + ".cmd",
                                               StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// The script references of a text, each once at its first place. A bare name counts only where a command, a call,
    /// backticks or a link make it a reference; in prose it states nothing.
    /// </summary>
    public static IReadOnlyList<(string Token, int Index)> ScriptRefs(string text, string? hostExe)
    {
        ArgumentNullException.ThrowIfNull(text);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<(string, int)>();
        foreach (Match m in ScriptToken().Matches(text))
        {
            var t = m.Value;
            var before = text[Math.Max(0, m.Index - 3)..m.Index];
            if (t.Contains("://", StringComparison.Ordinal) || before.EndsWith(":/", StringComparison.Ordinal) ||
                before.EndsWith("://", StringComparison.Ordinal)
                || t.StartsWith("//", StringComparison.Ordinal))
                continue; // a URL
            if (IsHost(t.Split('/', '\\')[^1], hostExe))
                continue;
            if (t.IndexOfAny(['/', '\\']) < 0)
            {
                var lead = text[Math.Max(0, m.Index - 48)..m.Index];
                var next = m.Index + t.Length < text.Length ? text[m.Index + t.Length] : '\0';
                var line = lead[(lead.LastIndexOf('\n', StringComparison.Ordinal) + 1)..];
                var command = CommandInFront().IsMatch(lead);
                var pathCall = PathCallInFront().IsMatch(line);
                var marked = (lead.EndsWith('`', StringComparison.Ordinal) && next == '`') || lead.EndsWith("](", StringComparison.Ordinal);
                if (!command && !pathCall && !marked)
                    continue;
            }

            if (seen.Add(t))
                result.Add((t, m.Index));
        }

        foreach (Match m in RelativeImport().Matches(text))
            if (seen.Add(m.Groups["p"].Value))
                result.Add((m.Groups["p"].Value, m.Groups["p"].Index));
        return result;
    }

    /// <summary>
    /// The catalog file a script reference names, or null. Candidates are tried from the tools root, the referring
    /// file's folder and the shared tier; a token still holding a variable resolves to nothing.
    /// </summary>
    public static string? Resolve(string token, string fromFile, HarnessOptions options, HarnessCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(catalog);
        var t = token.Trim('\'', '"', '`');
        if (t.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
            t = t["file:///".Length..];
        var dir = DirectoryOf(fromFile);
        var markdown = fromFile.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        var candidates = new List<string>();
        var rootName = options.ToolsRoot is null ? null : FileNameOf(options.ToolsRoot) + "/";
        var slashed = t.Replace('\\', '/');
        var at = rootName is null ? -1 : FolderIndex(slashed, rootName);
        if (at >= 0)
        {
            candidates.Add(Combine(options.ToolsRoot!, slashed[(at + rootName!.Length)..]));
        }
        else
        {
            t = ScriptRootVariable().Replace(t, "./");
            var home = options.Home.Replace('\\', '/');
            t = HomeVariable().Replace(t, _ => home);
            t = t.Replace('\\', '/');
            if (IsAbsolute(t))
            {
                candidates.Add(Norm(t));
            }
            else if (t.IndexOfAny(['$', '%', '{', '}']) >= 0)
            {
                return null; // a variable the parser cannot expand
            }
            else if (t.StartsWith("./", StringComparison.Ordinal) || t.StartsWith("../", StringComparison.Ordinal))
            {
                if (!markdown)
                    candidates.Add(Combine(dir, t));
            }
            else
            {
                if (!markdown)
                    candidates.Add(Combine(dir, t));
                if (options.ToolsRoot is not null)
                {
                    candidates.Add(Combine(options.ToolsRoot, t));
                    if (options.SharedTier is not null)
                        candidates.Add(Combine(Combine(options.ToolsRoot, options.SharedTier), t));
                }
            }
        }

        foreach (var c in candidates)
            foreach (var suffix in (string[])["", ".js", "/index.js"])
                if (catalog.FileOf(c + suffix) is { } file)
                    return file;
        return null;
    }

    /// <summary>Where the tools root's folder starts in the token.</summary>
    private static int FolderIndex(string token, string rootName)
    {
        for (var i = token.IndexOf(rootName, StringComparison.OrdinalIgnoreCase);
             i >= 0;
             i = token.IndexOf(rootName, i + 1, StringComparison.OrdinalIgnoreCase))
            if (i == 0 || token[i - 1] == '/')
                return i;
        return -1;
    }

    /// <summary>The reference as stated, for an unresolved node; where it points is not guessed.</summary>
    public static string Stated(string token, HarnessOptions options)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(options);
        var t = token.Replace("\"", "", StringComparison.Ordinal).Replace("'", "", StringComparison.Ordinal).Trim('`');
        if (t.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
            t = t["file:///".Length..];
        var home = options.Home.Replace('\\', '/');
        return Norm(HomeVariable().Replace(t, _ => home));
    }

    /// <summary>
    /// The names a markdown text states. A bare word is never enough: it must be quoted, path-qualified, invoked or
    /// followed by its kind.
    /// </summary>
    public static IEnumerable<(string Name, int Index)> NameRefs(string text, string kind, IEnumerable<string> names,
        IReadOnlyList<string>? kindWords = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(names);
        foreach (var name in names)
        {
            var n = Regex.Escape(name);
            var pattern = kind switch
            {
                NodeKinds.Skill when name.Contains(':', StringComparison.Ordinal) => @"(?<![\w:-])" + n + @"(?![\w-])",
                NodeKinds.Skill => @"[`""']/?" + n + @"[`""']|(?:^|[\s(])/" + n + @"(?![\w/-]|\.\w)|\bskills[\\/]" + n +
                                   @"(?![\w-])|(?<![\w/-])" + n + @" skill\b",
                NodeKinds.Agent => @"[`""']" + n + @"[`""']|\bsubagent_type\W{1,6}" + n + @"(?![\w-])|\bagents[\\/]" +
                                   n + @"(?![\w-])|(?<![\w/-])" + n + " (?:"
                                   + string.Join('|', (kindWords ?? []).Prepend("agent").Select(Regex.Escape)) + @")\b",
                NodeKinds.Rule => @"\brules[\\/]" + n + @"\.md\b|[`""']" + n + @"\.md[`""']",
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind,
                    "names are read for skills, agents and rules")
            };
            var m = Cached(pattern).Match(text);
            if (m.Success)
                yield return (name, m.Index);
        }
    }

    // one regex per name and kind, built once; the cache is cleared past a few thousand
    private static Regex Cached(string pattern)
    {
        if (NamePatterns.TryGetValue(pattern, out var cached))
            return cached;
        if (NamePatterns.Count >= 4096)
            NamePatterns.Clear();
        return NamePatterns.GetOrAdd(pattern,
            p => new Regex(p, RegexOptions.Multiline | RegexOptions.CultureInvariant, ParseLimits.MatchTimeout));
    }

    /// <summary>MCP servers named through mcp__server__tool ids, each once.</summary>
    public static IEnumerable<(string Server, int Index)> McpRefs(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in McpToolId().Matches(text))
            if (seen.Add(m.Groups["server"].Value))
                yield return (m.Groups["server"].Value, m.Index);
    }

    public static string? McpServerOf(string toolId)
    {
        var m = McpToolId().Match(toolId);
        return m.Success && m.Index == 0 ? m.Groups["server"].Value : null;
    }

    /// <summary>
    ///     What a markdown text names; a script that resolves to nothing is dropped, as a mention is no wiring.
    /// </summary>
    public static IEnumerable<(NodeDraft Node, string Kind, int? Line)> MarkdownRefs(string text, string path,
        HarnessSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var o = setup.Options;
        var c = setup.Catalog;
        foreach (var (token, index) in ScriptRefs(text, o.Host?.Exe))
            if (Resolve(token, path, o, c) is { } file)
                yield return (Script(file), EdgeKinds.Names, LineOf(text, index));
        foreach (var (name, index) in NameRefs(text, NodeKinds.Skill, c.Skills))
            yield return (new NodeDraft(new NodeRef(NodeKinds.Skill, name), name), EdgeKinds.Names,
                LineOf(text, index));
        foreach (var (name, index) in NameRefs(text, NodeKinds.Agent, c.Agents, o.AgentKindWords))
            yield return (new NodeDraft(new NodeRef(NodeKinds.Agent, name), name), EdgeKinds.Names,
                LineOf(text, index));
        foreach (var (name, index) in NameRefs(text, NodeKinds.Rule, c.Rules))
            yield return (new NodeDraft(new NodeRef(NodeKinds.Rule, name), name), EdgeKinds.Names, LineOf(text, index));
        foreach (var (server, index) in McpRefs(text))
            if (c.McpServers.Contains(server))
                yield return (new NodeDraft(new NodeRef(NodeKinds.McpServer, server), server), EdgeKinds.Names,
                    LineOf(text, index));
    }

    /// <summary>A script node keyed as the catalog spells the file, so one file is one node.</summary>
    public static NodeDraft Script(string path, bool? unresolved = null)
    {
        var key = Norm(path);
        return new NodeDraft(new NodeRef(NodeKinds.Script, key), FileNameOf(key), unresolved);
    }

    /// <summary>
    ///     One edge per (source, kind, target) at its first line, never to itself; own drafts come first.
    /// </summary>
    public static ParseResult Collect(IEnumerable<(NodeRef From, NodeDraft Node, string Kind, int? Line)> hits,
        params IEnumerable<NodeDraft> own)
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
        foreach (var (from, node, kind, line) in hits)
        {
            if (node.Ref == from || !seen.Add((from, kind, node.Ref)))
                continue;
            if (known.Add(node.Ref))
                nodes.Add(node);
            edges.Add(new EdgeDraft(from, kind, node.Ref, Line: line));
        }

        return new ParseResult(nodes, edges);
    }

    public static NodeRef FileOf(ParseInput input)
    {
        return TextRefScan.SourceOf(input);
    }

    public static bool IsOneOf(string path, IEnumerable<string>? configured)
    {
        return configured?.Any(c => string.Equals(Norm(c), Norm(path), PathComparison)) == true;
    }

    /// <summary>
    /// The line of raw at or after cursor (after name when given), moving the cursor past it, so elements visited in
    /// document order are never found inside earlier ones.
    /// </summary>
    public static int? LineOfRaw(string text, string raw, ref int cursor, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(raw);
        var from = Math.Min(cursor, text.Length);
        if (name is not null &&
            text.IndexOf(JsonSerializer.Serialize(name), from, StringComparison.Ordinal) is var key and >= 0)
            from = key;
        var at = text.IndexOf(raw, from, StringComparison.Ordinal);
        if (at < 0)
            return null;
        cursor = at + raw.Length;
        return LineOf(text, at);
    }
}