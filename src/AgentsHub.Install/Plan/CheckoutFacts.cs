namespace AgentsHub.Install.Plan;

/// <summary>The checkout and toolchain as found; HeadVersion (the short HEAD) is the default version.</summary>
public sealed record CheckoutFacts(string Repo, string HeadVersion, int DirtyCount, bool DotnetOnPath, bool PnpmOnPath);
