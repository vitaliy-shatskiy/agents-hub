using System.Runtime.Versioning;
using AgentsHub.Install.Machine;
using Microsoft.Win32;

namespace AgentsHub.Install.Windows;

/// <summary><see cref="IRegistry" /> on the 64-bit view of <c>HKEY_LOCAL_MACHINE</c>.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsRegistry : IRegistry
{
    public bool KeyExists(string key)
    {
        using var open = Open(key, false);
        return open is not null;
    }

    public IReadOnlyList<string> ValueNames(string key)
    {
        using var open = Open(key, false);
        return open?.GetValueNames() ?? [];
    }

    public string? ReadString(string key, string name)
    {
        using var open = Open(key, false);
        return open?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    public int? ReadDword(string key, string name)
    {
        using var open = Open(key, false);
        return open?.GetValue(name) as int?;
    }

    public IReadOnlyList<string>? ReadMultiString(string key, string name)
    {
        using var open = Open(key, false);
        return open?.GetValue(name) as string[];
    }

    public void WriteDword(string key, string name, int value)
    {
        using var open = Existing(key);
        open.SetValue(name, value, RegistryValueKind.DWord);
    }

    public void WriteMultiString(string key, string name, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        using var open = Existing(key);
        open.SetValue(name, lines.ToArray(), RegistryValueKind.MultiString);
    }

    public void DeleteValue(string key, string name)
    {
        using var open = Existing(key);
        open.DeleteValue(name, false);
    }

    private static RegistryKey Existing(string key)
    {
        return Open(key, true) ?? throw new InvalidOperationException($@"HKLM\{key} does not exist");
    }

    private static RegistryKey? Open(string key, bool writable)
    {
        using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        return hive.OpenSubKey(key, writable);
    }
}
