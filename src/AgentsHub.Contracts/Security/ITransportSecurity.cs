using System.IO.Pipes;

namespace AgentsHub.Contracts.Security;

/// <summary>
///     What protects the hub's pipe on one platform: the server's access control list and the client's check that the
///     pipe it reached belongs to the hub.
/// </summary>
public interface ITransportSecurity
{
    /// <summary>The security descriptor the hub creates its pipe with; null where the platform has none.</summary>
    PipeSecurity? CreatePipeSecurity();

    /// <summary>True when the connected pipe is served by the hub's identity; false means "treat the hub as down".</summary>
    bool VerifyServer(NamedPipeClientStream s);
}