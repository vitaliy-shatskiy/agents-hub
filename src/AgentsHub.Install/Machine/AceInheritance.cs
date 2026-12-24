namespace AgentsHub.Install.Machine;

/// <summary>Values are the ones Windows stores.</summary>
[Flags]
public enum AceInheritance
{
    None = 0,
    ObjectInherit = 0x1,
    ContainerInherit = 0x2,
    NoPropagateInherit = 0x4,
    InheritOnly = 0x8,
    Inherited = 0x10,
}
