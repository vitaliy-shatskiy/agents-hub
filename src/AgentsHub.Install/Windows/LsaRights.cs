using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using static AgentsHub.Install.Windows.NativeSecurity;

namespace AgentsHub.Install.Windows;

/// <summary>An account's LSA rights.</summary>
[SupportedOSPlatform("windows")]
internal static class LsaRights
{
    public static IReadOnlyList<string> Of(string sid)
    {
        return WithPolicy(sid, (policy, bytes) =>
        {
            var status = LsaEnumerateAccountRights(policy, bytes, out var rights, out var count);
            if (status == StatusObjectNameNotFound)
                return [];
            Check(status, "LsaEnumerateAccountRights");
            try
            {
                var size = Marshal.SizeOf<LsaUnicodeString>();
                return Enumerable.Range(0, (int)count)
                    .Select(i => Marshal.PtrToStructure<LsaUnicodeString>(rights + (i * size)))
                    .Select(s => Marshal.PtrToStringUni(s.Buffer, s.Length / sizeof(char)))
                    .ToList();
            }
            finally
            {
                _ = LsaFreeMemory(rights);
            }
        });
    }

    public static void Add(string sid, string right)
    {
        _ = WithPolicy(sid, (policy, bytes) =>
        {
            var name = new LsaUnicodeString
            {
                Buffer = Marshal.StringToHGlobalUni(right),
                Length = checked((ushort)(right.Length * sizeof(char))),
                MaximumLength = checked((ushort)((right.Length + 1) * sizeof(char))),
            };
            try
            {
                Check(LsaAddAccountRights(policy, bytes, [name], 1), $"LsaAddAccountRights {right}");
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(name.Buffer);
            }
        });
    }

    /// <summary>Also removes the account's policy entry; holding none is no failure.</summary>
    public static void RemoveAll(string sid)
    {
        _ = WithPolicy(sid, (policy, bytes) =>
        {
            var status = LsaRemoveAccountRights(policy, bytes, true, IntPtr.Zero, 0);
            if (status != StatusObjectNameNotFound)
                Check(status, "LsaRemoveAccountRights");
            return true;
        });
    }

    private static T WithPolicy<T>(string sid, Func<IntPtr, byte[], T> call)
    {
        var identifier = new SecurityIdentifier(sid);
        var bytes = new byte[identifier.BinaryLength];
        identifier.GetBinaryForm(bytes, 0);
        var attributes = new LsaObjectAttributes();
        Check(LsaOpenPolicy(IntPtr.Zero, ref attributes, PolicyAccess, out var policy), "LsaOpenPolicy");
        try
        {
            return call(policy, bytes);
        }
        finally
        {
            _ = LsaClose(policy);
        }
    }

    private static void Check(uint status, string call)
    {
        if (status != 0)
            throw new Win32Exception(LsaNtStatusToWinError(status), $"{call}: NTSTATUS 0x{status:X8}");
    }
}
