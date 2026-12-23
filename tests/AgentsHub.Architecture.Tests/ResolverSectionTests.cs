namespace AgentsHub.Architecture.Tests;

/// <summary>
///     The <c>src/AgentsHub.Core/.editorconfig</c> section that turns S2325 off lists exactly the Graphql files holding
///     HotChocolate resolver types, and those files hold nothing else: S2325 is wrong only for a resolver, whose members
///     HotChocolate binds as instance members. A resolver type is a class with <c>[ExtendObjectType(</c> or a root type
///     registered by <c>AddQueryType&lt;T&gt;</c>, <c>AddMutationType&lt;T&gt;</c> or <c>AddSubscriptionType&lt;T&gt;</c>.
/// </summary>
public sealed class ResolverSectionTests
{
    private const string SectionStart = "[Graphql/{";
    private const string SectionEnd = "}.cs]";
    private const string S2325Off = "dotnet_diagnostic.S2325.severity = none";
    private const string Extension = "[ExtendObjectType(";

    private static readonly string Core = Path.Combine(RepoRoot.Find(), "src", "AgentsHub.Core");
    private static readonly string[] RootRegistrations = ["AddQueryType<", "AddMutationType<", "AddSubscriptionType<"];
    private static readonly string[] Modifiers = ["public ", "internal ", "file "];
    private static readonly string[] Kinds = [" class ", " record ", " struct ", " enum ", " interface "];

    [Fact]
    public void Section_Files_AreExactlyTheResolverFiles()
    {
        var sources = Sources();
        var roots = RootNames(sources);
        var listed = SectionFiles();
        var resolverFiles = sources.Where(s => TopLevelTypes(s.Lines, roots).Any(t => t.Resolver)).Select(s => s.Stem)
            .ToHashSet(StringComparer.Ordinal);

        var add = resolverFiles.Except(listed, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var remove = listed.Except(resolverFiles, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        Assert.True(add.Count == 0 && remove.Count == 0,
            "the S2325 section of src/AgentsHub.Core/.editorconfig is out of step with the Graphql resolver files: "
            + $"add {Names(add)}; remove {Names(remove)}");
    }

    [Fact]
    public void ListedFiles_HoldOnlyResolverTypes()
    {
        var sources = Sources();
        var roots = RootNames(sources);
        var listed = SectionFiles();

        var strays = sources.Where(s => listed.Contains(s.Stem))
            .SelectMany(s => TopLevelTypes(s.Lines, roots).Where(t => !t.Resolver).Select(t => $"{t.Name} (in {s.Stem}.cs)"))
            .ToList();

        Assert.True(strays.Count == 0,
            "a file the S2325 section lists holds a type that is not a resolver, so S2325 is off for it too; "
            + "move each into its own file: " + string.Join(", ", strays));
    }

    private sealed record Source(string Stem, string[] Lines);

    private sealed record TopLevelType(string Name, bool Resolver);

    private static List<Source> Sources()
    {
        return Directory.EnumerateFiles(Path.Combine(Core, "Graphql"), "*.cs")
            .Select(f => new Source(Path.GetFileNameWithoutExtension(f), File.ReadAllLines(f))).ToList();
    }

    /// <summary>The root types the schema registers (HubSchema.cs): they carry no attribute of their own.</summary>
    private static HashSet<string> RootNames(List<Source> sources)
    {
        var roots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in sources.SelectMany(s => s.Lines))
        {
            foreach (var call in RootRegistrations)
            {
                var at = line.IndexOf(call, StringComparison.Ordinal);
                var end = at < 0 ? -1 : line.IndexOf('>', at);
                if (end > at + call.Length) roots.Add(line[(at + call.Length)..end]);
            }
        }

        Assert.Equal(3, roots.Count);
        return roots;
    }

    /// <summary>The types of the file-scoped namespace (declared at column 0) and whether each is a resolver type.</summary>
    private static IEnumerable<TopLevelType> TopLevelTypes(string[] lines, HashSet<string> roots)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var kind = Modifiers.Any(m => line.StartsWith(m, StringComparison.Ordinal))
                ? Kinds.FirstOrDefault(k => line.Contains(k, StringComparison.Ordinal))
                : null;
            if (kind is null) continue;
            var rest = line[(line.IndexOf(kind, StringComparison.Ordinal) + kind.Length)..];
            var name = new string(rest.TakeWhile(char.IsLetterOrDigit).ToArray());
            var extension = lines.Take(i).Reverse().TakeWhile(l => l.StartsWith('['))
                .Any(l => l.StartsWith(Extension, StringComparison.Ordinal));
            yield return new TopLevelType(name, extension || (string.Equals(kind, " class ", StringComparison.Ordinal) && roots.Contains(name)));
        }
    }

    private static HashSet<string> SectionFiles()
    {
        var editorconfig = File.ReadAllLines(Path.Combine(Core, ".editorconfig"));
        var at = Array.FindIndex(editorconfig, l => l.StartsWith(SectionStart, StringComparison.Ordinal));
        Assert.True(at >= 0, $"no section starting {SectionStart} in src/AgentsHub.Core/.editorconfig");
        var header = editorconfig[at];
        Assert.EndsWith(SectionEnd, header, StringComparison.Ordinal);
        Assert.True(editorconfig.Skip(at + 1).TakeWhile(l => !l.StartsWith('['))
            .Any(l => string.Equals(l, S2325Off, StringComparison.Ordinal)), $"the {SectionStart} section lacks {S2325Off}");
        return header[SectionStart.Length..^SectionEnd.Length].Split(',').ToHashSet(StringComparer.Ordinal);
    }

    private static string Names(List<string> stems)
    {
        return stems.Count == 0 ? "nothing" : string.Join(", ", stems.Select(s => s + ".cs"));
    }
}
