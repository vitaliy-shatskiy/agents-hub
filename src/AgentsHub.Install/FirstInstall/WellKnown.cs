using AgentsHub.Install.Machine;

namespace AgentsHub.Install.FirstInstall;

/// <summary>The access entries the first install's directory closes write.</summary>
internal static class WellKnown
{
    /// <summary>Full control (<c>F</c>).</summary>
    public const int FullMask = 0x1F01FF;

    private const AceInheritance Both = AceInheritance.ObjectInherit | AceInheritance.ContainerInherit;

    /// <summary>An allow entry inherited by files and directories (<c>(OI)(CI)</c>).</summary>
    public static AccessEntry Tree(string sid, int mask)
    {
        return new AccessEntry(sid, AceKind.Allow, mask, Both);
    }
}
