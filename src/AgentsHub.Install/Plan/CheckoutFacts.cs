using System.Globalization;

namespace AgentsHub.Install.Plan;

/// <summary>The checkout and toolchain as found; HeadVersion (the short HEAD) is the default version.</summary>
public sealed record CheckoutFacts(string Repo, string HeadVersion, int DirtyCount, bool DotnetOnPath, bool PnpmOnPath) : SourceFacts
{
    public override string Root => Repo;

    public override string Version => HeadVersion;

    public override string Name => Repo;

    public override string FirstSite => @"web build (pnpm --dir web install --frozen-lockfile, pnpm --dir web build) into <version>\wwwroot";

    public override string UpgradeSite => $@"built from {Repo}\web into <version>\wwwroot (a failed web build ends the run, nothing stopped)";

    public override IReadOnlyList<string> Blocked()
    {
        return
        [
            .. DotnetOnPath ? [] : (string[])["dotnet is not on PATH: the build cannot be published"],
            .. PnpmOnPath ? [] : (string[])["pnpm is not on PATH: the site cannot be built (corepack enable, or install pnpm)"],
        ];
    }

    public override string Note(string installed)
    {
        return DirtyCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $" - NOTE: {DirtyCount} uncommitted change(s) in the checkout are built under that name")
            : "";
    }
}
