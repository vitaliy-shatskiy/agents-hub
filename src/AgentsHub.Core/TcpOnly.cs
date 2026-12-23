namespace AgentsHub.Core;

/// <summary>Endpoint metadata: reachable over the site's TCP listener only (<see cref="SiteHosting.UseTransportGate" />).</summary>
public sealed class TcpOnly
{
    public override string ToString()
    {
        return "TCP only";
    }
}
