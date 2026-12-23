using AgentsHub.Install.Publish;

namespace AgentsHub.Install.Package;

/// <summary>A package of the clean checkout <paramref name="Repo" /> at <paramref name="Commit" />, written into the directory <paramref name="Out" />.</summary>
/// <param name="VsInstallerDir">As in <see cref="PublishRequest" />.</param>
/// <param name="SearchPath">This process's PATH, for the hook exe's publish.</param>
public sealed record PackRequest(string Repo, string Commit, string Version, string Out, PublishTools Tools, string VsInstallerDir, string? SearchPath);
