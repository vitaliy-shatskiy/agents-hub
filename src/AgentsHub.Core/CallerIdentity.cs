using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using Grpc.Core;
using Microsoft.AspNetCore.Connections.Features;

namespace AgentsHub.Core;

/// <summary>Who is calling, taken from the transport and never from the request, which never grants authority.</summary>
public interface ICallerIdentity
{
    /// <summary>The owner acting as the owner: what an owner-only call requires.</summary>
    bool IsOwner(ServerCallContext call);

    /// <summary>A process of the owner's account, elevated or not: what a call open to the owner's processes requires.</summary>
    bool IsOwnerUser(ServerCallContext call);
}

/// <summary>
///     The owner is the <c>Hub:OwnerSid</c> account (in development mode the hub's own) in an elevated session (D65): its
///     token holds the Administrators group enabled, which a UAC-filtered token never does. The token is read by
///     impersonating the pipe client at identification level. Anything unreadable is not the owner.
/// </summary>
public sealed class PipeCallerIdentity(SecurityIdentifier? ownerSid) : ICallerIdentity
{
    public bool IsOwner(ServerCallContext call)
    {
        return Is(call, true);
    }

    public bool IsOwnerUser(ServerCallContext call)
    {
        return Is(call, false);
    }

    private bool Is(ServerCallContext call, bool elevated)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (!OperatingSystem.IsWindows())
            return false;
        HttpContext http;
        try
        {
            http = call.GetHttpContext();
        }
        catch (InvalidOperationException)
        {
            return false; // a call that did not come through the server: the queue replay
        }

        return http.Features.Get<IConnectionNamedPipeFeature>()?.NamedPipe is { } pipe &&
               IsOwnerAccount(pipe, elevated);
    }

    [SupportedOSPlatform("windows")]
    private bool IsOwnerAccount(NamedPipeServerStream pipe, bool elevated)
    {
        var owner = ownerSid ?? WindowsIdentity.GetCurrent().User;
        var result = false;
        try
        {
            pipe.RunAsClient(() =>
            {
                using var caller = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
                result = caller.User is { } user && user == owner &&
                         (!elevated || new WindowsPrincipal(caller).IsInRole(WindowsBuiltInRole.Administrator));
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException
                                       or InvalidOperationException)
        {
            return false;
        }

        return result;
    }
}