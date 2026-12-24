namespace AgentsHub.Atlas.Probe;

/// <summary>Whether an account name is another domain's, by its form alone: nothing is looked up.</summary>
public static class AccountScope
{
    public static IReadOnlyList<string> LocalAuthorities { get; } = ["NT AUTHORITY", "NT SERVICE", "BUILTIN"];

    /// <summary>True for a scope that is neither this machine's nor a local authority, or for user@domain.</summary>
    public static bool IsForeign(string name, string machineName)
    {
        ArgumentNullException.ThrowIfNull(name);
        var slash = name.LastIndexOf('\\', StringComparison.Ordinal);
        var (scope, rest) = slash < 0 ? (".", name) : (name[..slash], name[(slash + 1)..]);
        if (string.Equals(scope, ".", StringComparison.Ordinal)
            || string.Equals(scope, machineName, StringComparison.OrdinalIgnoreCase))
            return rest.Contains('@', StringComparison.Ordinal);
        return !LocalAuthorities.Contains(scope, StringComparer.OrdinalIgnoreCase);
    }
}
