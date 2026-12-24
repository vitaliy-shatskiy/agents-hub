using System.Text.RegularExpressions;

namespace AgentsHub.Ubt;

public static partial class LinkTypes
{
    public const string Blocks = "blocks",
        ConditionalBlocks = "conditional-blocks",
        ParentChild = "parent-child",
        WaitsFor = "waits-for";

    /// <summary>The new task (From) was found while working on To (D52): written by an agent's add, from its claim or <c>--from</c>.</summary>
    public const string DiscoveredFrom = "discovered-from";

    private static readonly HashSet<string> Readiness = [Blocks, ConditionalBlocks, ParentChild, WaitsFor];

    [GeneratedRegex(@"^[a-z][a-z0-9-]{1,39}\z")]
    private static partial Regex Pattern();

    public static bool AffectsReadiness(string type)
    {
        return Readiness.Contains(type);
    }

    // built-in and custom types share one shape: lower-kebab, 2-40 characters
    public static bool IsValid(string type)
    {
        return type is not null && Pattern().IsMatch(type);
    }
}

public sealed class LinkCycleException(long from, long to, string type)
    : InvalidOperationException($"Link {from} -{type}-> {to} would create a readiness cycle.");