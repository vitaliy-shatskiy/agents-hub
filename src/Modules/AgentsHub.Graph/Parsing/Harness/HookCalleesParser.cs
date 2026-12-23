using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Parsing.Harness;

/// <summary>
/// hook-callees: every script reference of a script that resolves to a file is a runs edge. Test files and
/// dependency or build folders are not read. The file implements its script node, so its freshness reaches the
/// script. A NUL character throws FormatException.
/// </summary>
public sealed partial class HookCalleesParser(HarnessSetup setup) : IGraphParser
{
    public string Name => "hook-callees";

    public bool Accepts(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var name = HarnessText.FileNameOf(path);
        if (!ScriptExtension().IsMatch(name) || IsTestFile(name))
            return false;
        var o = setup.Options;
        var root = (o.ToolsRoot is null ? [] : new[] { o.ToolsRoot }).Concat(o.ScriptRoots ?? [])
            .Where(r => HarnessText.IsUnder(path, r)).MaxBy(r => HarnessText.Norm(r).Length);
        if (root is null)
            return false;
        var relative = HarnessText.Norm(path)[(HarnessText.Norm(root).TrimEnd('/').Length + 1)..];
        return !relative.Split('/').SkipLast(1).Any(SkippedDirectory().IsMatch);
    }

    public ParseResult Parse(ParseInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = HarnessText.TextOf(input);
        var o = setup.Options;
        var catalog = setup.Catalog;
        var self = HarnessText.Script(catalog.FileOf(input.Path) ?? input.Path, false);
        return HarnessText.Collect(
            new[] { (HarnessText.FileOf(input), self, EdgeKinds.Implements, (int?)1) }.Concat(
                from r in HarnessText.ScriptRefs(text, o.Host?.Exe)
                let file = HarnessText.Resolve(r.Token, input.Path, o, catalog)
                where file is not null
                select (self.Ref, HarnessText.Script(file), EdgeKinds.Runs, (int?)HarnessText.LineOf(text, r.Index))),
            self);
    }

    [GeneratedRegex(@"\.(?:js|mjs|cjs|ps1|psm1|py|sh|vbs|cmd)$", RegexOptions.IgnoreCase, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex ScriptExtension();

    [GeneratedRegex(@"\.test\.[cm]?js$|\.tests?\.ps1$|^test-.*\.ps1$", RegexOptions.IgnoreCase, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex TestFile();

    [GeneratedRegex(@"^(?:node_modules|bin|obj|\.git|archive|logs?|\.venv|venv|site-packages|__pycache__|dist)$",
        RegexOptions.IgnoreCase, ParseLimits.MatchTimeoutMilliseconds)]
    private static partial Regex SkippedDirectory();

    internal static bool IsTestFile(string name)
    {
        return TestFile().IsMatch(name);
    }
}