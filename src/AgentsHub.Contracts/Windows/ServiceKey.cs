using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AgentsHub.Contracts.Windows;

/// <summary>The one reader of a service's registry key (<c>HKLM\SYSTEM\CurrentControlSet\Services\&lt;name&gt;</c>); nothing is written.</summary>
[SupportedOSPlatform("windows")]
public static class ServiceKey
{
    public const string Root = @"SYSTEM\CurrentControlSet\Services\";

    /// <summary>The service's key values; null when no key of that name exists. A refused read throws.</summary>
    public static ServiceKeyValues? Read(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(Root + name, false);
        if (key is null)
            return null;
        return new ServiceKeyValues(key.GetValue("DisplayName") as string, key.GetValue("Start") as int?,
            key.GetValue("DelayedAutostart") is 1, key.GetValue("ObjectName") as string,
            key.GetValue("ImagePath") as string, key.GetValue("Environment") as string[] ?? []);
    }
}
