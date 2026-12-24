using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Parsing.Harness;

/// <summary>
/// claude-md: a CLAUDE.md or CLAUDE.local.md under an index root names what its text states and references its
/// @path imports outside code. An import needs a "/" or an extension, so an @mention or e-mail is none.
/// Front matter is not read: Claude Code loads the whole file.
/// </summary>
public sealed partial class ClaudeMdParser(HarnessSetup setup) : IGraphParser
{
    /// <summary>A git listing keeps these even when ignore rules hide them.</summary>
    public static IReadOnlySet<string> FileNames { get; } =
        new HashSet<string>(["CLAUDE.md", "CLAUDE.local.md"], StringComparer.Ordinal);

    public string Name => "claude-md";

    public bool Accepts(string path)
    {
        return FileNames.Contains(HarnessText.FileNameOf(path));
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        var key = HarnessText.Norm(input.Path);
        var dir = HarnessText.DirectoryOf(key);
        var self = new NodeDraft(new NodeRef(NodeKinds.ClaudeMd, key),
            $"{HarnessText.FileNameOf(dir)}/{HarnessText.FileNameOf(key)}");
        var imports =
            from l in TextRefScan.ProseLines(text)
            from Match m in Import().Matches(l.Text)
            let target = Target(m.Groups["p"].Value.TrimEnd('.', ',', ';', ':'), dir)
            where target is not null
            select (self.Ref, new NodeDraft(new NodeRef(NodeKinds.File, target), HarnessText.FileNameOf(target)),
                EdgeKinds.References, (int?)l.Line);
        return HarnessText.Collect(
            HarnessText.MarkdownRefs(text, input.Path, setup).Select(r => (self.Ref, r.Node, r.Kind, r.Line))
                .Concat(imports), self);
    }

    [GeneratedRegex(@"(?<![\w@./\\-])@(?<p>[~\w./\\:+-]+)")]
    private static partial Regex Import();

    private string? Target(string path, string dir)
    {
        var p = path.Replace('\\', '/');
        if (!p.Contains('/', StringComparison.Ordinal) && !HasExtension(p))
            return null;
        if (p.StartsWith("~/", StringComparison.Ordinal))
            return HarnessText.Combine(setup.Options.Home, p[2..]);
        return HarnessText.IsAbsolute(p) ? HarnessText.Combine(p, ".") : HarnessText.Combine(dir, p);
    }

    private static bool HasExtension(string name)
    {
        var dot = name.LastIndexOf('.', StringComparison.Ordinal);
        return dot > 0 && dot < name.Length - 1 && name[(dot + 1)..].All(char.IsAsciiLetterOrDigit);
    }
}