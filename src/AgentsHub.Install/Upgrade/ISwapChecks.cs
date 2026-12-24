namespace AgentsHub.Install.Upgrade;

/// <summary>The checks the swap runs inside its window.</summary>
public interface ISwapChecks
{
    /// <summary>Throws naming the problem.</summary>
    Task<IReadOnlyList<string>> VerifyAsync(HubRegistration next, string swapPipe, CancellationToken ct);

    /// <summary>Why <c>bin\current\cli</c> must not go on PATH; null when it may.</summary>
    string? CliPathProblem(string versionDir);
}
