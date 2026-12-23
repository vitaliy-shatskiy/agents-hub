namespace AgentsHub.Install.Package;

/// <summary>Exactly one of the two is set.</summary>
public sealed record PackageRead(PackageSource? Package, string? Problem);
