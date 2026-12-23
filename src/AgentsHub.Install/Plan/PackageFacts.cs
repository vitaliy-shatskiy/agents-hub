using AgentsHub.Install.Package;
using AgentsHub.Install.Retention;

namespace AgentsHub.Install.Plan;

/// <summary>A package whose files hold: copied, never built.</summary>
public sealed record PackageFacts(PackageSource Package) : SourceFacts
{
    public override string Root => Package.Root;

    public override string Version => Package.Manifest.Version;

    public override string Name => $"the package {Root}";

    public override string FirstSite => @"the site copied with the package into <version>\wwwroot";

    public override string UpgradeSite => @"copied with the package into <version>\wwwroot";

    public override string Note(string installed)
    {
        return string.Equals(VersionName.Parse(installed)?.Key, Version, StringComparison.OrdinalIgnoreCase)
            ? " - the installed version: its files are copied again"
            : "";
    }
}
