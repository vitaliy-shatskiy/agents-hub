using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Grants;

/// <summary>
///     One icacls spec string of the install log and its access entry, Synchronize included as icacls adds it. The table
///     is closed: a spec not in it is refused, never guessed.
/// </summary>
/// <param name="Text">The spec as the log stores it and the plan line prints it.</param>
/// <param name="Right">The log's <c>right</c>: read, readexecute or modify.</param>
/// <param name="Mask">The access mask the grant adds and its revoke removes.</param>
/// <param name="Inheritance">The entry's inheritance flags.</param>
public sealed record GrantSpec(string Text, string Right, int Mask, AceInheritance Inheritance)
{
    public const string ReadRight = "read";
    public const string ReadExecuteRight = "readexecute";
    public const string ModifyRight = "modify";

    /// <summary>Read data, extended attributes, attributes and the access list, plus Synchronize.</summary>
    public const int ReadMask = 0x120089;

    /// <summary>Read and execute (traverse), plus Synchronize.</summary>
    public const int ReadExecuteMask = 0x1200A9;

    /// <summary>Modify: read, write, append, the attributes, execute, delete, plus Synchronize.</summary>
    public const int ModifyMask = 0x1301BF;

    private const AceInheritance Both = AceInheritance.ObjectInherit | AceInheritance.ContainerInherit;

    /// <summary>Read, this object only (a file).</summary>
    public static readonly GrantSpec File = new("R", ReadRight, ReadMask, AceInheritance.None);

    /// <summary>Read, inherited by files and directories.</summary>
    public static readonly GrantSpec Tree = new("(OI)(CI)R", ReadRight, ReadMask, Both);

    /// <summary>Read on the directory and the files directly in it, never its subdirectories.</summary>
    public static readonly GrantSpec Files = new("(OI)(NP)R", ReadRight, ReadMask,
        AceInheritance.ObjectInherit | AceInheritance.NoPropagateInherit);

    /// <summary>Read and execute, inherited.</summary>
    public static readonly GrantSpec TreeExecute = new("(OI)(CI)RX", ReadExecuteRight, ReadExecuteMask, Both);

    public static readonly GrantSpec TreeModify = new("(OI)(CI)M", ModifyRight, ModifyMask, Both);

    private static readonly GrantSpec[] All = [File, Tree, Files, TreeExecute, TreeModify];

    /// <summary>Read, or read and execute.</summary>
    public bool IsRead => Right is ReadRight or ReadExecuteRight;

    /// <summary>Matched exactly (ordinal); null for any other text.</summary>
    public static GrantSpec? Find(string? text)
    {
        return Array.Find(All, s => string.Equals(s.Text, text, StringComparison.Ordinal));
    }

    public AccessEntry EntryFor(string sid)
    {
        return new AccessEntry(sid, AceKind.Allow, Mask, Inheritance);
    }

    /// <summary>Has no <c>:r</c>, so it merges into an existing entry.</summary>
    public string LineFor(string path, string sid)
    {
        return $"icacls.exe \"{path}\" /grant \"*{sid}:{Text}\" /Q";
    }
}
