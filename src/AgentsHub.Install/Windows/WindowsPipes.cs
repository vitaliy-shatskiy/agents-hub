using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using AgentsHub.Contracts.Windows;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Windows;

/// <summary><see cref="IPipes" />: the probe connects at Identification level, so the server cannot act as the caller.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsPipes : IPipes
{
    public bool Exists(string name)
    {
        return PipeNamespace.Exists(name);
    }

    public async Task<PipeServerFacts?> ProbeAsync(string name, TimeSpan connectTimeout, CancellationToken ct)
    {
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);
        await using var owned = client.ConfigureAwait(false);
        try
        {
            await client.ConnectAsync(connectTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }

        var owner = client.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier
                    ?? throw new InvalidOperationException($"pipe {name} names no owner");
        if (!NativeFiles.GetNamedPipeServerProcessId(client.SafePipeHandle, out var id))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"GetNamedPipeServerProcessId {name}");
        return new PipeServerFacts(owner.Value, (int)id);
    }
}
