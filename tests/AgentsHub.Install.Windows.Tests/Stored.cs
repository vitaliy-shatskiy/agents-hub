using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>
///     The tests' own reader and writer of a stored descriptor (<c>GetFileSecurityW</c>, <c>SetFileSecurityW</c>), none of
///     the adapter's calls: entries in their stored order, nothing sorted, merged or propagated.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Stored
{
    private const uint Owner = 0x1, Dacl = 0x4;

    /// <summary>The entries as <c>kind|flags|mask|sid</c>, in stored order.</summary>
    public static IReadOnlyList<string> Aces(string path)
    {
        var dacl = Descriptor(path).DiscretionaryAcl ?? throw new InvalidOperationException($"{path} has no access list");
        return
        [
            .. dacl.Cast<CommonAce>().Select(a => string.Create(CultureInfo.InvariantCulture,
                $"{a.AceQualifier}|{a.AceFlags}|0x{a.AccessMask:X}|{a.SecurityIdentifier}")),
        ];
    }

    public static IReadOnlyList<string> OwnAces(string path)
    {
        return [.. Aces(path).Where(a => !a.Contains("Inherited", StringComparison.Ordinal))];
    }

    public static bool IsProtected(string path)
    {
        return Descriptor(path).ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected);
    }

    public static string OwnerSid(string path)
    {
        return Descriptor(path).Owner?.Value ?? "";
    }

    /// <summary>Owner and access list as SDDL.</summary>
    public static string Sddl(string path)
    {
        return Descriptor(path).GetSddlForm(AccessControlSections.Owner | AccessControlSections.Access);
    }

    /// <summary>Protection and entries of the directory and all below it, by relative path; a link is listed, never entered.</summary>
    public static IReadOnlyList<string> Tree(string directory)
    {
        List<string> rows = [Row(directory, ".")];
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.None };
        var queue = new Queue<string>([directory]);
        while (queue.TryDequeue(out var dir))
            foreach (var entry in Directory.EnumerateFileSystemEntries(dir, "*", options).Order(StringComparer.Ordinal))
            {
                rows.Add(Row(entry, Path.GetRelativePath(directory, entry)));
                if (new DirectoryInfo(entry) is { Exists: true, LinkTarget: null })
                    queue.Enqueue(entry);
            }

        return rows;
    }

    /// <summary>Stores the access list of <paramref name="sddl" /> on the entry alone, in the order given.</summary>
    public static void Write(string path, string sddl)
    {
        var descriptor = new RawSecurityDescriptor(sddl);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        if (!SetFileSecurity(LongForm(path), Dacl, bytes))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"SetFileSecurityW {path}");
    }

    private static string Row(string path, string name)
    {
        return $"{name} protected={IsProtected(path)} {string.Join(' ', Aces(path))}";
    }

    private static RawSecurityDescriptor Descriptor(string path)
    {
        _ = GetFileSecurity(LongForm(path), Owner | Dacl, null, 0, out var needed);
        var bytes = new byte[needed];
        if (needed == 0 || !GetFileSecurity(LongForm(path), Owner | Dacl, bytes, needed, out _))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"GetFileSecurityW {path}");
        return new RawSecurityDescriptor(bytes, 0);
    }

    private static string LongForm(string path)
    {
        return @"\\?\" + path;
    }

    [DllImport("advapi32.dll", EntryPoint = "GetFileSecurityW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileSecurity(string name, uint info, [Out] byte[]? descriptor, int length, out int needed);

    [DllImport("advapi32.dll", EntryPoint = "SetFileSecurityW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileSecurity(string name, uint info, byte[] descriptor);
}
