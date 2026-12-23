using System.Text.RegularExpressions;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Package;

/// <summary>A package's version: what a build is stamped with and the name of its directory in <c>bin\</c>.</summary>
internal static partial class PackageVersion
{
    public const string Form = "<major>.<minor>.<patch>[-<prerelease>]";

    public static bool IsValid(string version)
    {
        return Pattern().IsMatch(version) && !OptionResolver.IsStampOrLeftover(version);
    }

    [GeneratedRegex(@"\A\d{1,5}\.\d{1,5}\.\d{1,5}(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?\z",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture | RegexOptions.NonBacktracking)]
    private static partial Regex Pattern();
}
