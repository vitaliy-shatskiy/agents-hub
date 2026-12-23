using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

// the P/Invokes below load advapi32 and kernel32 from System32 only
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     Runs a command line without administrator rights and without a window (the token of
///     <c>runas /trustlevel:0x20000</c> at medium integrity). runas itself always opens a visible console.
/// </summary>
[SupportedOSPlatform("windows")]
public static class RestrictedProcess
{
    private const uint SaferScopeUser = 2;
    private const uint SaferLevelNormalUser = 0x20000;
    private const uint SaferLevelOpen = 1;
    private const uint CreateNoWindow = 0x08000000;
    private const uint WaitObject0 = 0;
    private const int TokenGroups = 2;
    private const int TokenIntegrityLevel = 25;
    private const uint GroupUseForDenyOnly = 0x10;
    private const uint GroupIntegrity = 0x20;
    private const string MediumIntegritySid = "S-1-16-8192";
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(25);

    /// <summary>The token's user, whether <paramref name="group" /> is in it as deny-only, and its integrity SID.</summary>
    public static (SecurityIdentifier User, bool DenyOnly, string Integrity) Describe(SecurityIdentifier group)
    {
        using var token = Token();
        using var identity = new WindowsIdentity(token.DangerousGetHandle());
        var denyOnly = Groups(token, TokenGroups)
            .Any(g => g.Sid.Equals(group) && (g.Attributes & GroupUseForDenyOnly) != 0);
        return (identity.User!, denyOnly, Groups(token, TokenIntegrityLevel, true).Single().Sid.Value);
    }

    /// <summary>The child inherits environment and directory, no handles. Cancelling ends it.</summary>
    public static async Task<int> RunAsync(string commandLine, CancellationToken ct)
    {
        using var token = Token();
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        // CreateProcess may write into the command line
        var buffer = (commandLine + '\0').ToCharArray();
        if (!CreateProcessAsUserW(token, null, buffer, 0, 0, false, CreateNoWindow, 0, null, ref startup, out var info))
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                $"CreateProcessAsUser for the restricted run of {commandLine}");
        CloseHandle(info.Thread);
        using var process = new SafeProcessHandle(info.Process, true);
        try
        {
            while (WaitForSingleObject(process, 0) != WaitObject0)
                await Task.Delay(Poll, ct);
        }
        catch (OperationCanceledException)
        {
            TerminateProcess(process, 1);
            throw;
        }

        return GetExitCodeProcess(process, out var exit)
            ? (int)exit
            : throw new Win32Exception(Marshal.GetLastWin32Error(), "GetExitCodeProcess");
    }

    /// <summary>The Safer "normal user" token of this process, lowered to medium integrity.</summary>
    private static SafeAccessTokenHandle Token()
    {
        if (!SaferCreateLevel(SaferScopeUser, SaferLevelNormalUser, SaferLevelOpen, out var level, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "SaferCreateLevel");
        SafeAccessTokenHandle token;
        try
        {
            if (!SaferComputeTokenFromLevel(level, 0, out var handle, 0, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "SaferComputeTokenFromLevel");
            token = new SafeAccessTokenHandle(handle);
        }
        finally
        {
            SaferCloseLevel(level);
        }

        try
        {
            // an elevated caller's token stays high integrity through the Safer level
            if (!ConvertStringSidToSidW(MediumIntegritySid, out var sid))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "ConvertStringSidToSid");
            try
            {
                var label = new SidAndAttributes { Sid = sid, Attributes = GroupIntegrity };
                if (!SetTokenInformation(token, TokenIntegrityLevel, ref label,
                        Marshal.SizeOf<SidAndAttributes>() + GetLengthSid(sid)))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "SetTokenInformation(TokenIntegrityLevel)");
            }
            finally
            {
                LocalFree(sid);
            }

            return token;
        }
        catch
        {
            token.Dispose();
            throw;
        }
    }

    private static List<(SecurityIdentifier Sid, uint Attributes)> Groups(SafeAccessTokenHandle token, int infoClass,
        bool single = false)
    {
        GetTokenInformation(token, infoClass, 0, 0, out var size);
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!GetTokenInformation(token, infoClass, buffer, size, out _))
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"GetTokenInformation({infoClass})");
            // TOKEN_GROUPS: a count, then the entries at pointer alignment
            var count = single ? 1 : Marshal.ReadInt32(buffer);
            var first = single ? buffer : buffer + IntPtr.Size;
            var result = new List<(SecurityIdentifier, uint)>(count);
            for (var i = 0; i < count; i++)
            {
                var entry = Marshal.PtrToStructure<SidAndAttributes>(first + i * Marshal.SizeOf<SidAndAttributes>());
                result.Add((new SecurityIdentifier(entry.Sid), entry.Attributes));
            }

            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SaferCreateLevel(uint scopeId, uint levelId, uint openFlags, out nint level,
        nint reserved);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SaferComputeTokenFromLevel(nint level, nint inToken, out nint outToken, uint flags,
        nint reserved);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SaferCloseLevel(nint level);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSidToSidW(string text, out nint sid);

    [DllImport("advapi32.dll")]
    private static extern int GetLengthSid(nint sid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetTokenInformation(SafeAccessTokenHandle token, int infoClass,
        ref SidAndAttributes info, int length);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int infoClass, nint info, int length,
        out int needed);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessAsUserW(SafeAccessTokenHandle token, string? application,
        char[] commandLine, nint processAttributes,
        nint threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, nint environment,
        string? directory,
        ref StartupInfo startup, out ProcessInformation info);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint memory);

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        public nint Sid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2Size;
        public nint Reserved2, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }
}
