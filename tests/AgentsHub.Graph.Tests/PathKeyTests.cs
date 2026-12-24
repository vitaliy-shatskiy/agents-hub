using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>One function makes every path key; two casings of a Windows path are one node.</summary>
public sealed class PathKeyTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-keys-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Theory]
    [InlineData("./x//y/", "x/y")]
    [InlineData(@"x\y\", "x/y")]
    [InlineData(" / ", null)]
    [InlineData("", null)]
    public void Canonical_OneForm(string raw, string? expected)
    {
        Assert.Equal(expected, PathKeys.Canonical(raw));
        Assert.Equal(expected, TextRefScan.NormalizePath(raw)); // the same function, not a second one
    }

    [Fact]
    public void Canonical_Windows_ExistingPath_OneKeyForEverySpelling()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "paths ignore case on Windows; on Linux two spellings are two files");
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "Sub")).FullName, "Notes.md");
        File.WriteAllText(file, "x");
        var key = PathKeys.Canonical(file)!;
        Assert.EndsWith("/Sub/Notes.md", key, StringComparison.Ordinal);
        Assert.True(char.IsAsciiLetterUpper(key[0]) && PathKeys.IsRooted(key));
        Assert.Equal(key, PathKeys.Canonical(file.ToUpperInvariant()));
        Assert.Equal(key,
            PathKeys.Canonical(file.Replace("Notes.md", "nOTES.MD", StringComparison.Ordinal)
                .Replace("Sub", "sUB", StringComparison.Ordinal).Replace('\\', '/')));
        Assert.Equal(key, PathKeys.Canonical(char.ToLowerInvariant(file[0]) + file[1..] + "\\"));
        // what does not exist keeps the spelling it was given, under the disk's casing of what does
        Assert.Equal(PathKeys.Canonical(Path.Combine(_root, "Sub")) + "/Gone/File.CS",
            PathKeys.Canonical(Path.Combine(_root.ToUpperInvariant(), "SUB", "Gone", "File.CS")));
    }

    [Fact]
    public void Canonical_OtherSystems_CaseKept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "paths are case-sensitive off Windows");
        var file = Path.Combine(_root, "Notes.md");
        File.WriteAllText(file, "x");
        Assert.NotEqual(PathKeys.Canonical(file), PathKeys.Canonical(Path.Combine(_root, "notes.md")));
        Assert.False(PathKeys.IgnoreCase);
    }

    /// <summary>Two spellings of a missing file are one node, never renamed back and forth.</summary>
    [Fact]
    public async Task Store_Windows_TwoSpellingsOfAMissingFile_OneNode()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "paths ignore case on Windows; on Linux two spellings are two files");
        await using var h = await GraphTestHost.CreateAsync();
        var (upper, lower) = (PathKeys.Canonical(Path.Combine(_root, "Gone", "File.cs"))!,
            PathKeys.Canonical(Path.Combine(_root, "gone", "file.cs"))!);
        Assert.NotEqual(upper, lower);
        var first = await h.Graph.UpsertNodesAsync(h.Personal,
            [new NodeDraft(new NodeRef(NodeKinds.File, upper), upper)], ChangeContext.Hub, None);
        var before = (await h.Db.LogAsync()).Count;
        var second = await h.Graph.UpsertNodesAsync(h.Personal,
            [new NodeDraft(new NodeRef(NodeKinds.File, lower), lower)], ChangeContext.Hub, None);
        Assert.Equal(first, second);
        Assert.Equal(before, (await h.Db.LogAsync()).Count);
        Assert.Equal(upper, (await h.Graph.NodeAsync(new NodeRef(NodeKinds.File, lower), None))!.Ref.Key);
        // a key that is no path is matched exactly, as before
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(new NodeRef(NodeKinds.CardRef, "Slug"), "Slug")],
            ChangeContext.Hub, None);
        Assert.Null(await h.Graph.NodeAsync(new NodeRef(NodeKinds.CardRef, "slug"), None));
    }

    /// <summary>Inside a run's scope the disk's casing is read once per entry; outside it every call reads.</summary>
    [Fact]
    public void DiskCasing_ReadOncePerRun()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "only Windows keys take the disk's casing");
        var file = Path.Combine(_root, "Case.md");
        File.WriteAllText(file, "x");
        string? during;
        using (PathKeys.CacheDiskCasing())
        {
            Assert.EndsWith("/Case.md", PathKeys.Canonical(file.ToUpperInvariant()), StringComparison.Ordinal);
            File.Move(file, Path.Combine(_root, "case.md"));
            during = PathKeys.Canonical(file.ToUpperInvariant());
        }

        Assert.EndsWith("/Case.md", during, StringComparison.Ordinal); // the run keeps what it saw first
        Assert.EndsWith("/case.md", PathKeys.Canonical(file.ToUpperInvariant()), StringComparison.Ordinal);
    }

    /// <summary>SQLite folds ASCII only; a name in another script is still one node under either case.</summary>
    [Fact]
    public async Task Store_Windows_NonAsciiSpellings_OneNode_OneEdgeSet()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "paths ignore case on Windows; on Linux two spellings are two files");
        await using var h = await GraphTestHost.CreateAsync();
        var (upper, lower) = (PathKeys.Canonical(Path.Combine(_root, "Gone", "Нотатки.md"))!,
            PathKeys.Canonical(Path.Combine(_root, "Gone", "нотатки.md"))!);
        Assert.NotEqual(upper, lower);
        var first = await h.Graph.UpsertNodesAsync(h.Personal,
            [new NodeDraft(new NodeRef(NodeKinds.File, upper), upper)], ChangeContext.Hub, None);
        var second = await h.Graph.UpsertNodesAsync(h.Personal,
            [new NodeDraft(new NodeRef(NodeKinds.File, lower), lower)], ChangeContext.Hub, None);
        Assert.Equal(first, second);
        Assert.Equal(first[0], (await h.Graph.NodeAsync(new NodeRef(NodeKinds.File, lower), None))!.Id);

        var target = new NodeRef(NodeKinds.CardRef, "b");
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:t", upper,
            [new EdgeDraft(new NodeRef(NodeKinds.File, upper), EdgeKinds.LinksTo, target)], ChangeContext.Hub, None);
        var diff = await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:t", lower,
            [new EdgeDraft(new NodeRef(NodeKinds.File, lower), EdgeKinds.LinksTo, target)], ChangeContext.Hub, None);
        Assert.Equal(new EdgeDiff(0, 0, 1), diff);
        var other = PathKeys.Canonical(Path.Combine(_root, "other.md"))!;
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:t", other,
            [new EdgeDraft(new NodeRef(NodeKinds.File, other), EdgeKinds.Cites, new NodeRef(NodeKinds.File, upper))],
            ChangeContext.Hub, None);
        Assert.Equal(first[0],
            Assert.Single(await h.Graph.CitedNodesAsync([new NodeRef(NodeKinds.File, lower)], true, None)).Id);
    }
}
