using System.Security.Principal;
using AgentsHub.Contracts.Security;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace AgentsHub.Core;

public static class HubHosting
{
    /// <summary>
    ///     Hosts the hub under the service control manager or as a console process, listening with HTTP/2 on
    ///     <c>Hub:PipeName</c> behind an explicit security descriptor. <c>Hub:OwnerSid</c> is the user whose agents may call;
    ///     unset is development mode, only the hub's own user.
    /// </summary>
    public static WebApplicationBuilder AddHubHosting(this WebApplicationBuilder b)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("the hub is hosted as a Windows service on a named pipe");
        var hub = b.Configuration.GetSection("Hub");
        var pipeName = Program.ServedPipe(b.Configuration);
        ITransportSecurity security =
            new WindowsTransportSecurity(hub["OwnerSid"] is { Length: > 0 } sid ? new SecurityIdentifier(sid) : null);

        const string service = ServerIdentity.ServiceName;
        b.Services.AddWindowsService(o => o.ServiceName = service);
        b.WebHost.UseNamedPipes(o =>
        {
            // Kestrel refuses an explicit descriptor together with its own current-user one
            o.CurrentUserOnly = false;
            o.PipeSecurity = security.CreatePipeSecurity();
        });
        b.WebHost.ConfigureKestrel(k => k.ListenNamedPipe(pipeName, l => l.Protocols = HttpProtocols.Http2));
        return b;
    }
}
