using AgentsHub.Atlas.Probe;
using Grpc.Core;

namespace AgentsHub.Cli;

/// <summary>
///     Everything a run touches besides its arguments; the hub connection opens on first use, so a dry run or a usage
///     error never connects. <paramref name="HubBinDir" />: the bin directory of the service this CLI is installed
///     beside, where the session-start hook looks for a cut swap's journal; null for none.
/// </summary>
public sealed record CliHost(
    TextWriter Out,
    TextWriter Error,
    Func<string, string?> Env,
    string CurrentDirectory,
    Func<CallInvoker> Connect,
    Func<IDeployMachine?>? DeployMachine = null,
    string? HubBinDir = null)
{
    /// <summary>The part of this host a hook run touches (<see cref="HookCommand" />, in <c>AgentsHub.Hooks</c>).</summary>
    public HookHost ToHookHost()
    {
        return new HookHost(Out, Error, Env, Connect, HubBinDir);
    }

    public static implicit operator HookHost(CliHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.ToHookHost();
    }
}
