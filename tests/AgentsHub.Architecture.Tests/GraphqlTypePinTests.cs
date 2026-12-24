using System.Reflection;
using AgentsHub.Core.Graphql;

namespace AgentsHub.Architecture.Tests;

/// <summary>The Core assembly declares exactly the public types of the Graphql namespace listed in <c>GraphqlPublicTypes.txt</c>: a lost or renamed type fails here.</summary>
public sealed class GraphqlTypePinTests
{
    private const string Namespace = "AgentsHub.Core.Graphql";

    private static readonly string Pinned =
        Path.Combine(RepoRoot.Find(), "tests", "AgentsHub.Architecture.Tests", "GraphqlPublicTypes.txt");

    [Fact]
    public void GraphqlNamespace_PublicTypes_MatchThePinnedList()
    {
        var pinned = File.ReadAllLines(Pinned).Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToHashSet(StringComparer.Ordinal);
        var built = typeof(HubQuery).Assembly.GetTypes()
            .Where(t => t.IsPublic && string.Equals(t.Namespace, Namespace, StringComparison.Ordinal))
            .Select(t => $"{t.Name} {Kind(t)}")
            .ToHashSet(StringComparer.Ordinal);

        var lost = pinned.Except(built, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var added = built.Except(pinned, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        Assert.True(lost.Count == 0 && added.Count == 0,
            $"the public types of {Namespace} differ from GraphqlPublicTypes.txt; lost or changed: "
            + $"[{string.Join(", ", lost)}]; not listed: [{string.Join(", ", added)}]. A move keeps every type; "
            + "a type added, removed or renamed on purpose edits the list in the same change");
    }

    private static string Kind(Type t)
    {
        var record = t.GetMethod("PrintMembers",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is not null;
        if (t.IsInterface) return "interface";
        if (t.IsEnum) return "enum";
        if (t.IsValueType) return record ? "record struct" : "struct";
        if (record) return "record";
        return t is { IsAbstract: true, IsSealed: true } ? "static class" : "class";
    }
}
