using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace AgentsHub.Contracts.Security;

/// <summary>
///     Windows pipe security for both ends. The hub passes <paramref name="ownerSid" />, the user whose agents may call it
///     (none: development mode, the hub's own user); a client passes the <paramref name="pipeName" /> it connects to.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsTransportSecurity(
    SecurityIdentifier? ownerSid = null,
    string pipeName = ServerIdentity.DefaultPipeName,
    string serviceName = ServerIdentity.ServiceName) : ITransportSecurity
{
    /// <summary>
    ///     A pipe owned by this process's user. The owner is set explicitly because an elevated process would otherwise create
    ///     objects owned by the Administrators group, which no client expects.
    /// </summary>
    public PipeSecurity CreatePipeSecurity()
    {
        var hub = WindowsIdentity.GetCurrent().User!;
        return PipeSecurityFactory.Create(hub, ownerSid ?? hub);
    }

    /// <summary>
    ///     True when the connected pipe's owner is <see cref="ServerIdentity.ExpectedSid(string, string)" />. A process of the
    ///     agents' user can serve the hub's name while the hub is down, but cannot make the hub account its pipe's owner.
    /// </summary>
    public bool VerifyServer(NamedPipeClientStream s)
    {
        try
        {
            return s.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner &&
                   owner == ServerIdentity.ExpectedSid(pipeName, serviceName);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Fail closed: an unreadable owner or an unresolvable expected account is not a verified hub.
            return false;
        }
    }
}