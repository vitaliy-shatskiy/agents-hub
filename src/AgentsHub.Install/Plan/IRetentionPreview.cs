namespace AgentsHub.Install.Plan;

/// <summary>The bin retention's dry run.</summary>
public interface IRetentionPreview
{
    /// <summary>
    ///     The lines retention would print for <paramref name="version" />, deleting nothing, with <c>current</c> read as
    ///     <paramref name="nextCurrent" />.
    /// </summary>
    IReadOnlyList<string> DryRun(string binDir, string version, IReadOnlyList<string> keep, int retain, string nextCurrent);
}
