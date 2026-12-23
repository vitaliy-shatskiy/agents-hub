using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using AgentsHub.Contracts.Windows;
using AgentsHub.Install.Machine;
using Microsoft.Win32;

namespace AgentsHub.Install.Windows;

/// <summary>
///     <see cref="IAccounts" /> on netapi32, LSA and userenv. A password reaches the system only from a
///     <see cref="PasswordBuffer" />.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsAccounts : IAccounts
{
    private const string ProfileList = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    public LocalAccount? Find(string name)
    {
        if (LocalUsers.Info(name) is not { } info)
            return null;
        // qualified with this PC's name: a local user, never a domain account of the same name
        var sid = (SecurityIdentifier)new NTAccount(Environment.MachineName, name).Translate(typeof(SecurityIdentifier));
        return new LocalAccount(name, sid.Value, info.Description, info.Enabled, LocalUsers.InAdministrators(sid));
    }

    public void Create(string name, string description, ReadOnlySpan<char> password)
    {
        using var secret = PasswordBuffer.CopyOf(password);
        LocalUserWrites.Add(name, description, secret.Pointer);
    }

    public void ResetPassword(string name, ReadOnlySpan<char> password)
    {
        using var secret = PasswordBuffer.CopyOf(password);
        LocalUserWrites.SetPassword(name, secret.Pointer);
    }

    public void Delete(string name)
    {
        LocalUserWrites.Delete(name);
    }

    public IReadOnlyList<string> Rights(string sid)
    {
        return LsaRights.Of(sid);
    }

    public void AddRight(string sid, string right)
    {
        LsaRights.Add(sid, right);
    }

    public void RemoveAllRights(string sid)
    {
        LsaRights.RemoveAll(sid);
    }

    public ProfileRemoval DeleteProfile(string sid)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"{ProfileList}\{sid}", false);
        return key is null ? ProfileRemoval.NotFound : Remove(sid);
    }

    public ProfileRemoval DeleteProfileFolder(string accountName)
    {
        using var list = Registry.LocalMachine.OpenSubKey(ProfileList, false);
        var orphans = (list?.GetSubKeyNames() ?? [])
            .Where(sid => FolderName(list!, sid) is { } folder &&
                          string.Equals(folder, accountName, StringComparison.OrdinalIgnoreCase) && !Maps(sid))
            .ToList();
        var results = orphans.Select(Remove).ToList();
        if (results.Count == 0)
            return ProfileRemoval.NotFound;
        return results.Contains(ProfileRemoval.HiveLoaded) ? ProfileRemoval.HiveLoaded : ProfileRemoval.Removed;
    }

    /// <summary>A profile whose hive is loaded stays until a reboot unloads it.</summary>
    private static ProfileRemoval Remove(string sid)
    {
        using (var hive = Registry.Users.OpenSubKey(sid, false))
        {
            if (hive is not null)
                return ProfileRemoval.HiveLoaded;
        }

        if (!NativeSecurity.DeleteProfile(sid, null, null))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"DeleteProfile {sid}");
        return ProfileRemoval.Removed;
    }

    private static string? FolderName(RegistryKey list, string sid)
    {
        using var entry = list.OpenSubKey(sid, false);
        return entry?.GetValue("ProfileImagePath") is string path ? Path.GetFileName(path.TrimEnd('\\')) : null;
    }

    private static bool Maps(string sid)
    {
        try
        {
            _ = new SecurityIdentifier(sid).Translate(typeof(NTAccount));
            return true;
        }
        catch (IdentityNotMappedException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return true; // a key that is no SID (a .bak copy): never removed by this name
        }
    }
}
