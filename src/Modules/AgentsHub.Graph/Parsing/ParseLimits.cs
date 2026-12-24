namespace AgentsHub.Graph.Parsing;

/// <summary>
/// The bound on one regex match over parsed text: a runaway pattern fails that file instead of holding the run.
/// </summary>
public static class ParseLimits
{
    /// <summary>Per match, in milliseconds (the form [GeneratedRegex] takes).</summary>
    public const int MatchTimeoutMilliseconds = 2000;

    public static TimeSpan MatchTimeout { get; } = TimeSpan.FromMilliseconds(MatchTimeoutMilliseconds);
}
