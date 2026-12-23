using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;

namespace AgentsHub.Contracts.Security;

/// <summary>Which account a client expects behind a hub pipe.</summary>
[SupportedOSPlatform("windows")]
public static class ServerIdentity
{
    /// <summary>The hub's Windows service.</summary>
    public const string ServiceName = "AgentsHub";

    /// <summary>The hub's pipe when nothing names another.</summary>
    public const string DefaultPipeName = "agents-hub";

    private const string PipeSetting = "Hub__PipeName=";

    /// <summary>
    ///     The account that must own the pipe <paramref name="pipeName" />, read from the service's <c>HKLM</c> key, which
    ///     the agents' user cannot write: for a pipe the service serves (<see cref="IsServicePipe" />) the service's account;
    ///     for any other pipe, or with no such service (development), the current user.
    /// </summary>
    /// <exception cref="InvalidOperationException">The service key names no account.</exception>
    /// <exception cref="IdentityNotMappedException">The account does not exist.</exception>
    public static SecurityIdentifier ExpectedSid(string pipeName, string serviceName = ServiceName)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
        return key is null
            ? WindowsIdentity.GetCurrent().User!
            : ExpectedSid(pipeName, key.GetValue("Environment") as string[], key.GetValue("ObjectName") as string,
                serviceName);
    }

    /// <summary>
    ///     <see cref="ExpectedSid(string, string)" /> for a service registered with these <c>Environment</c> lines and
    ///     <c>ObjectName</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The pipe is the service's and <paramref name="objectName" /> is null.</exception>
    /// <exception cref="IdentityNotMappedException">The account does not exist.</exception>
    public static SecurityIdentifier ExpectedSid(string pipeName, string[]? environment, string? objectName,
        string serviceName = ServiceName)
    {
        return !IsServicePipe(pipeName, environment)
            ? WindowsIdentity.GetCurrent().User!
            : Translate(objectName ?? throw new InvalidOperationException($"service {serviceName} names no account"));
    }

    /// <summary>
    ///     True for the pipe a service's <c>Environment</c> lines register (<see cref="ServicePipeName" />) and, while they
    ///     carry <see cref="SwapPipe.Setting" />, for its swap pipe (<see cref="SwapPipe.Name" />).
    /// </summary>
    public static bool IsServicePipe(string pipeName, string[]? environment)
    {
        ArgumentNullException.ThrowIfNull(pipeName);
        var served = ServicePipeName(environment);
        var swap =
            environment?.FirstOrDefault(l => l.StartsWith(SwapPipe.Setting, StringComparison.OrdinalIgnoreCase))?[
                SwapPipe.Setting.Length..];
        return pipeName.Equals(served, StringComparison.OrdinalIgnoreCase)
               || (swap is { Length: > 0 } &&
                   pipeName.Equals(SwapPipe.Name(served, swap), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     The pipe a service serves, from its <c>Environment</c> registry value (<c>NAME=value</c> lines): the
    ///     <c>Hub__PipeName</c> setting, else <see cref="DefaultPipeName" />.
    /// </summary>
    public static string ServicePipeName(string[]? environment)
    {
        return environment?.FirstOrDefault(line => line.StartsWith(PipeSetting, StringComparison.OrdinalIgnoreCase))?
            [PipeSetting.Length..] is { Length: > 0 } name
            ? name
            : DefaultPipeName;
    }

    /// <summary>
    ///     The SID of a service account name as the service control manager stores it: <c>LocalSystem</c>, <c>.\name</c> for a
    ///     local account, or a full account name.
    /// </summary>
    public static SecurityIdentifier Translate(string objectName)
    {
        if (objectName.Equals("LocalSystem", StringComparison.OrdinalIgnoreCase))
            return new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var account = objectName.StartsWith(@".\", StringComparison.Ordinal)
            ? new NTAccount(Environment.MachineName, objectName[2..])
            : new NTAccount(objectName);
        return (SecurityIdentifier)account.Translate(typeof(SecurityIdentifier));
    }
}