using AgentsHub.Memory.Import;

namespace AgentsHub.Memory.Tests;

public class LinkResolverTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "aghub-links");

    private static readonly LinkTarget[] Cards =
    [
        new(P("a", "kettle.md"), "kettle", 1),
        new(P("b", "kettle.md"), "kettle", 1),
        new(P("b", "vpn.md"), "vpn", 2),
        new(P("c", "solo.md"), "solo", 1),
        new(P("d", "solo.md"), "solo", 2),
        new(P("f", "Commit-Style.md"), "Commit-Style", 1),
        new(P("g", "mixed.md"), "mixed", 2),
        new(P("h", "mixed.md"), "mixed", 1)
    ];

    private static string P(params string[] parts)
    {
        return Path.Combine([Root, .. parts]);
    }

    [Fact]
    public void Slug_ComparedIgnoringCase()
    {
        Assert.Equal(P("f", "Commit-Style.md"), LinkResolver.Resolve(P("a", "x.md"), 1, "commit-style", Cards).Target);
    }

    [Fact]
    public void SameDirectory_OnlyInTheOrganisation()
    {
        Assert.Equal(P("h", "mixed.md"), LinkResolver.Resolve(P("g", "notes.md"), 1, "mixed", Cards).Target);
        Assert.Equal(P("g", "mixed.md"), LinkResolver.Resolve(P("g", "notes.md"), 2, "mixed", Cards).Target);
    }

    [Fact]
    public void Ambiguous_ByName_InOneDirectory()
    {
        LinkTarget[] twins =
            [new(P("a", "x.md"), "twin", 1), new(P("a", "y.md"), "twin", 1), new(P("b", "z.md"), "twin", 1)];
        var r = LinkResolver.Resolve(P("a", "from.md"), 1, "twin", twins);
        Assert.False(r.IsResolved);
        Assert.Equal([P("a", "x.md"), P("a", "y.md")], r.Candidates);
    }

    [Fact]
    public void SameDirectory_First()
    {
        Assert.Equal(P("b", "kettle.md"), LinkResolver.Resolve(P("b", "notes.md"), 1, "kettle", Cards).Target);
    }

    [Fact]
    public void UniqueInTheOrganisation_Second()
    {
        Assert.Equal(P("c", "solo.md"), LinkResolver.Resolve(P("a", "x.md"), 1, "solo", Cards).Target);
    }

    [Fact]
    public void NeverAcrossOrganisations()
    {
        var r = LinkResolver.Resolve(P("a", "x.md"), 1, "vpn", Cards);
        Assert.False(r.IsResolved);
        Assert.Empty(r.Candidates);
    }

    [Fact]
    public void Ambiguous_ListsCandidates()
    {
        var r = LinkResolver.Resolve(P("e", "x.md"), 1, "kettle", Cards);
        Assert.False(r.IsResolved);
        Assert.Equal([P("a", "kettle.md"), P("b", "kettle.md")], r.Candidates);
    }

    [Fact]
    public void Dangling()
    {
        var r = LinkResolver.Resolve(P("a", "x.md"), 1, "no-such-card", Cards);
        Assert.Equal((false, 0), (r.IsResolved, r.Candidates.Count));
    }
}