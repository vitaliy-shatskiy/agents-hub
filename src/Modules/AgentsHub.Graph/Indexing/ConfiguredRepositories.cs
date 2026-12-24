namespace AgentsHub.Graph.Indexing;

public static class ConfiguredRepositories
{
    /// <summary>Unset paths dropped, full paths normalised and compared without case, in first-named order.</summary>
    public static IReadOnlyList<string> Distinct(IEnumerable<string?> repoPaths)
    {
        ArgumentNullException.ThrowIfNull(repoPaths);
        return repoPaths.OfType<string>()
            .Select(p => Path.IsPathFullyQualified(p) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)) : p)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
