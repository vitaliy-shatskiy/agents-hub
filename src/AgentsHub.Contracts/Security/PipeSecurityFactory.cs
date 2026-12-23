using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace AgentsHub.Contracts.Security;

/// <summary>Builds the access control list of the hub's pipe.</summary>
[SupportedOSPlatform("windows")]
public static class PipeSecurityFactory
{
    /// <summary>
    ///     <paramref name="hubSid" /> owns the pipe with full control and <paramref name="ownerSid" /> (the user running the
    ///     agents) reads and writes; nobody else has access. Without <see cref="PipeAccessRights.CreateNewInstance" /> the
    ///     agents' user cannot serve an instance of the name while the hub does.
    /// </summary>
    public static PipeSecurity Create(SecurityIdentifier hubSid, SecurityIdentifier ownerSid)
    {
        var security = new PipeSecurity();
        security.SetOwner(hubSid);
        security.AddAccessRule(new PipeAccessRule(hubSid, PipeAccessRights.FullControl, AccessControlType.Allow));
        if (ownerSid != hubSid)
            security.AddAccessRule(new PipeAccessRule(ownerSid, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return security;
    }
}