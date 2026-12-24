namespace AgentsHub.Core;

/// <summary>Endpoint metadata: reachable over the named pipe only (<see cref="SiteHosting.UseTransportGate" />).</summary>
public sealed class PipeOnly
{
    public override string ToString()
    {
        return "pipe only";
    }
}
