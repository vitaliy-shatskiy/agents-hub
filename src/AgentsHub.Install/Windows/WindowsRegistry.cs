using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentsHub.Install.Machine;
using Microsoft.Win32;

namespace AgentsHub.Install.Windows;

/// <summary><see cref="IRegistry" /> on the 64-bit view of <c>HKEY_LOCAL_MACHINE</c>; a test gives the current user's hive.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsRegistry(RegistryHive root = RegistryHive.LocalMachine) : IRegistry
{
    private const uint AnnounceTimeoutMs = 1000;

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

    public RegistryText ReadText(string key, string name)
    {
        using var open = Open(key, false);
        if (open?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not { } value)
            return new RegistryText(RegistryTextKind.Missing, "");
        return (open.GetValueKind(name), value) switch
        {
            (RegistryValueKind.String, string text) => new RegistryText(RegistryTextKind.Plain, text),
            (RegistryValueKind.ExpandString, string text) => new RegistryText(RegistryTextKind.Expandable, text),
            _ => new RegistryText(RegistryTextKind.Other, ""),
        };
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

    public void WriteText(string key, string name, string text, RegistryTextKind kind)
    {
        var written = kind switch
        {
            RegistryTextKind.Plain => RegistryValueKind.String,
            RegistryTextKind.Expandable => RegistryValueKind.ExpandString,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "not a text kind"),
        };
        using var open = Existing(key);
        open.SetValue(name, text, written);
    }

    public string ExpandMachineVariables(string text)
    {
        var expanded = new char[NativeEnvironment.MaxChars];
        if (!NativeEnvironment.ExpandEnvironmentStringsForUser(NativeEnvironment.MachineOnly, text, expanded, (uint)expanded.Length))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        return new string(expanded, 0, Array.IndexOf(expanded, '\0'));
    }

    public void AnnounceEnvironment()
    {
        // the value is written already: a window that hangs or refuses the message reads it at its next start
        _ = NativeMessages.SendMessageTimeout(NativeMessages.Broadcast, NativeMessages.SettingChange, IntPtr.Zero, "Environment",
            NativeMessages.AbortIfHung, AnnounceTimeoutMs, out _);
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

    private RegistryKey Existing(string key)
    {
        return Open(key, true) ?? throw new InvalidOperationException($@"{root}\{key} does not exist");
    }

    private RegistryKey? Open(string key, bool writable)
    {
        using var hive = RegistryKey.OpenBaseKey(root, RegistryView.Registry64);
        return hive.OpenSubKey(key, writable);
    }
}
