using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.Install.Machine;
using Microsoft.Win32.SafeHandles;
using static AgentsHub.Install.Windows.NativeSecurity;

namespace AgentsHub.Install.Windows;

/// <summary>
///     <see cref="IAccessControl" /> on raw descriptors, not <c>DirectorySecurity</c>, which sorts entries. Every call opens
///     the entry itself. <c>SetSecurityInfo</c> propagates inheritable entries to the children, <c>SetKernelObjectSecurity</c>
///     does not, and <c>SetNamedSecurityInfoW</c> makes the children follow a written descriptor.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsAccessControl : IAccessControl
{
    public SecurityFacts? Read(string path)
    {
        using var handle = EntryHandle.OpenExisting(path, NativeFiles.ReadControl);
        if (handle is null)
            return null;
        var descriptor = Descriptor(handle);
        var present = descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclPresent) &&
                      descriptor.DiscretionaryAcl is not null;
        return new SecurityFacts(descriptor.Owner?.Value ?? "",
            descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected),
            present ? [.. descriptor.DiscretionaryAcl!.Cast<GenericAce>().Select(DaclEdits.Entry)] : null,
            descriptor.GetSddlForm(AccessControlSections.Owner | AccessControlSections.Access));
    }

    public void Grant(string path, AccessEntry entry)
    {
        EditOwn(path, own => DaclEdits.Grant(own, entry));
    }

    public void GrantReplacing(string path, AccessEntry entry)
    {
        EditOwn(path, own => DaclEdits.GrantReplacing(own, entry));
    }

    public void Revoke(string path, AccessEntry entry)
    {
        EditOwn(path, own => DaclEdits.Revoke(own, entry));
    }

    public void RemoveAll(string path, string sid)
    {
        EditOwn(path, own => DaclEdits.RemoveAll(own, sid));
    }

    public void Protect(string path, IReadOnlyList<AccessEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        using var handle = EntryHandle.Open(path, NativeFiles.ReadControl | NativeFiles.WriteDac);
        WriteDacl(handle, DaclEdits.ToAcl(entries.Select(DaclEdits.Ace)), true, path);
    }

    public void SetOwner(string path, string sid)
    {
        Privileges.EnsureOwnerWrites();
        WriteOwner(path, new SecurityIdentifier(sid));
    }

    public void SetOwnerTree(string path, string sid)
    {
        Privileges.EnsureOwnerWrites();
        var owner = new SecurityIdentifier(sid);
        WriteOwner(path, owner);
        if (IsDirectory(path))
            foreach (var entry in EntryTree.Below(path))
                WriteOwner(entry, owner);
    }

    public void ResetBelow(string path)
    {
        foreach (var entry in EntryTree.Below(path))
            Reset(entry);
    }

    public void Reset(string path)
    {
        using var handle = EntryHandle.Open(path, NativeFiles.ReadControl | NativeFiles.WriteDac);
        WriteDacl(handle, DaclEdits.ToAcl([]), false, path);
    }

    public void WritePropagated(string path, string sddl)
    {
        var descriptor = new RawSecurityDescriptor(sddl);
        var dacl = new byte[descriptor.DiscretionaryAcl!.BinaryLength];
        descriptor.DiscretionaryAcl.GetBinaryForm(dacl, 0);
        var info = Dacl | (descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected)
            ? ProtectedDacl
            : UnprotectedDacl);
        Check(SetNamedSecurityInfo(EntryHandle.LongForm(path), FileObject, info, IntPtr.Zero, IntPtr.Zero, dacl, IntPtr.Zero),
            $"SetNamedSecurityInfoW {path}");
    }

    public void WriteEntry(string path, string sddl)
    {
        var descriptor = new RawSecurityDescriptor(sddl);
        // the AI flag is written only with its request bit (SE_DACL_AUTO_INHERIT_REQ); without it Windows drops the flag
        if (descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclAutoInherited))
            descriptor = new RawSecurityDescriptor(
                descriptor.ControlFlags | ControlFlags.DiscretionaryAclAutoInheritRequired, descriptor.Owner,
                descriptor.Group, descriptor.SystemAcl, descriptor.DiscretionaryAcl);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        using var handle = EntryHandle.Open(path, NativeFiles.WriteDac | NativeFiles.ReadControl);
        if (!SetKernelObjectSecurity(handle, Dacl, bytes))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"SetKernelObjectSecurity {path}");
    }

    /// <summary>
    ///     Makes the directory with exactly these entries, none taken from its parent, in one call: it is never open to
    ///     others in between. Throws when it exists.
    /// </summary>
    public static void CreateDirectory(string path, string sddl)
    {
        var dacl = new RawSecurityDescriptor(sddl).DiscretionaryAcl;
        foreach (var ace in dacl ?? throw new InvalidOperationException($"no access list to make {path} with"))
            ace.AceFlags &= ~AceFlags.Inherited;
        var descriptor = new RawSecurityDescriptor(
            ControlFlags.SelfRelative | ControlFlags.DiscretionaryAclPresent | ControlFlags.DiscretionaryAclProtected, null, null, null, dacl);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        var memory = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            var security = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = memory };
            if (!NativeFiles.CreateDirectory(EntryHandle.LongForm(path), ref security))
            {
                var error = Marshal.GetLastPInvokeError();
                throw new Win32Exception(error, $"create {path}: {Marshal.GetPInvokeErrorMessage(error)}");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    /// <summary>Keeps the list's protection.</summary>
    private static void EditOwn(string path, Action<List<GenericAce>> edit)
    {
        using var handle = EntryHandle.Open(path, NativeFiles.ReadControl | NativeFiles.WriteDac);
        var descriptor = Descriptor(handle);
        var own = DaclEdits.Own(descriptor.DiscretionaryAcl);
        edit(own);
        WriteDacl(handle, DaclEdits.ToAcl(own),
            descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected), path);
    }

    private static void WriteDacl(SafeFileHandle handle, RawAcl dacl, bool isProtected, string path)
    {
        var bytes = new byte[dacl.BinaryLength];
        dacl.GetBinaryForm(bytes, 0);
        Check(SetSecurityInfo(handle, FileObject, Dacl | (isProtected ? ProtectedDacl : UnprotectedDacl), null,
            IntPtr.Zero, bytes, IntPtr.Zero), $"SetSecurityInfo {path}");
    }

    private static void WriteOwner(string path, SecurityIdentifier owner)
    {
        var bytes = new byte[owner.BinaryLength];
        owner.GetBinaryForm(bytes, 0);
        using var handle = EntryHandle.Open(path, NativeFiles.WriteOwner | NativeFiles.ReadControl);
        Check(SetSecurityInfo(handle, FileObject, Owner, bytes, IntPtr.Zero, null, IntPtr.Zero),
            $"SetSecurityInfo {path} owner");
    }

    private static RawSecurityDescriptor Descriptor(SafeFileHandle handle)
    {
        Check(GetSecurityInfo(handle, FileObject, Owner | Dacl, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
            out var descriptor), "GetSecurityInfo");
        try
        {
            var bytes = new byte[GetSecurityDescriptorLength(descriptor)];
            Marshal.Copy(descriptor, bytes, 0, bytes.Length);
            return new RawSecurityDescriptor(bytes, 0);
        }
        finally
        {
            _ = LocalFree(descriptor);
        }
    }

    private static bool IsDirectory(string path)
    {
        var attributes = File.GetAttributes(path);
        return attributes.HasFlag(FileAttributes.Directory) && !attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    private static void Check(uint status, string call)
    {
        if (status != 0)
            throw new Win32Exception((int)status, $"{call}: {new Win32Exception((int)status).Message}");
    }
}
