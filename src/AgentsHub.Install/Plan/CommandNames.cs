using System.Text;
using AgentsHub.Install.Grants;

namespace AgentsHub.Install.Plan;

/// <summary>
///     The one table of command words and option spellings every verb's messages use, in PowerShell or <c>aghub</c> style.
/// </summary>
public sealed record CommandNames(string Install, string Uninstall, string Restart, string FlipRevoke, string RestoreAccess, OptionStyle Style) : IOptionNames
{
    /// <summary>The option that turns a dry run into the run.</summary>
    public string Apply => Flag("Apply");

    /// <summary>The last word of <see cref="FlipRevoke" />, for naming it a second time.</summary>
    public string FlipRevokeShort => FlipRevoke[(FlipRevoke.LastIndexOf(' ', StringComparison.Ordinal) + 1)..];

    /// <summary>The option with the installer it belongs to (<c>aghub install --backup-dir</c>).</summary>
    public string InstallFlag(string name)
    {
        var installer = FlipRevoke.LastIndexOf(' ', StringComparison.Ordinal) is > 0 and var at ? FlipRevoke[..at] : FlipRevoke;
        return $"{installer} {Flag(name)}";
    }

    public string FlipGrant => Style == OptionStyle.PowerShell ? Flag("FlipGrant") : Install + " flip-grant";

    public string Self => Style == OptionStyle.PowerShell ? "this script" : "this command";

    /// <summary><paramref name="name" /> is PascalCase (<c>FlipGrant</c>).</summary>
    public string Flag(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Style == OptionStyle.PowerShell)
            return "-" + name;
        var kebab = new StringBuilder("--");
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]))
                kebab.Append('-');
            kebab.Append(char.ToLowerInvariant(name[i]));
        }

        return kebab.ToString();
    }
}
