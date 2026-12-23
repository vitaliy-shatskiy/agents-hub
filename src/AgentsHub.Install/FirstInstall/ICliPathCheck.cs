namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     Nobody but administrators and SYSTEM may change what lies on the way to <c>bin\current\cli</c>, since that
///     directory goes on PATH.
/// </summary>
public interface ICliPathCheck
{
    /// <summary>The first problem found; null when the way to the CLI is closed.</summary>
    string? Problem(string binDir, string versionDir);
}
