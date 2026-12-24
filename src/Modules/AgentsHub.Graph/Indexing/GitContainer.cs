using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using AgentsHub.Storage;
using Microsoft.Win32.SafeHandles;
using static AgentsHub.Graph.Indexing.Win32Failure;

namespace AgentsHub.Graph.Indexing;

/// <summary>A started git; disposing ends what still runs of its tree and removes the call's hooks folder.</summary>
internal abstract class GitRun : IDisposable
{
    /// <summary>The hooks folder made for this call, removed on dispose.</summary>
    public string? Hooks { get; set; }

    public abstract int Id { get; }

    public abstract StreamWriter Input { get; }

    public abstract StreamReader Output { get; }

    public abstract StreamReader Error { get; }

    public abstract int ExitCode { get; }

    public void Dispose()
    {
        try
        {
            Release();
        }
        finally
        {
            if (Hooks is { } hooks)
                GitProcess.Remove(hooks);
        }
    }

    /// <summary>Ends the whole process tree; no error when it ended meanwhile.</summary>
    public abstract void Kill();

    /// <summary>Completes when git exits; throws when ct is cancelled, even if git exited meanwhile.</summary>
    public abstract Task WaitAsync(CancellationToken ct);

    protected abstract void Release();
}

/// <summary>
/// The AppContainer every git of the hub runs in on Windows: it has no capabilities, so the OS refuses every file
/// its SID was not granted, whatever a repository's .git points at. A process gets only its three pipe handles, is
/// born in a kill-on-close job, and starts on the container's own desktop: a service's desktop admits no container
/// and git would die in DLL start (0xC0000142).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class GitContainer
{
    /// <summary>One registration and one grant at a time.</summary>
    private static readonly Lock Gate = new();

    private readonly byte[] _sid;

    private GitContainer(string name, byte[] sid)
    {
        Name = name;
        _sid = sid;
        Sid = new SecurityIdentifier(sid, 0);
        Desktop = GitDesktop.Create(Sid);
    }

    public string Name { get; }

    /// <summary>The desktop every git of this container starts on, held for its life.</summary>
    public GitDesktop Desktop { get; }

    public SecurityIdentifier Sid { get; }

    /// <summary>Registers the profile (existing is fine) and derives its SID.</summary>
    public static GitContainer Register(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (Gate)
        {
            var result = NativeMethods.CreateAppContainerProfile(name, name, "git started by Agents Hub", IntPtr.Zero,
                0, out var made);
            if (made != IntPtr.Zero)
                NativeMethods.FreeSid(made);
            if (result != 0 && result != NativeMethods.AlreadyExists)
                throw new Win32Exception(result, $"CreateAppContainerProfile {name}: 0x{result:X8}");
        }

        return new GitContainer(name, SidBytes(name));
    }

    /// <summary>The SID of the container name, registered or not.</summary>
    public static SecurityIdentifier SidOf(string name)
    {
        return new SecurityIdentifier(SidBytes(name), 0);
    }

    /// <summary>Removes the profile (used for a test's own container).</summary>
    public static void Delete(string name)
    {
        lock (Gate)
        {
            var result = NativeMethods.DeleteAppContainerProfile(name);
            if (result != 0)
                throw new Win32Exception(result, $"DeleteAppContainerProfile {name}: 0x{result:X8}");
        }
    }

    private static byte[] SidBytes(string name)
    {
        var result = NativeMethods.DeriveAppContainerSidFromAppContainerName(name, out var sid);
        if (result != 0)
            throw new Win32Exception(result, $"DeriveAppContainerSidFromAppContainerName {name}: 0x{result:X8}");
        try
        {
            var bytes = new byte[NativeMethods.GetLengthSid(sid)];
            Marshal.Copy(sid, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            NativeMethods.FreeSid(sid);
        }
    }

    /// <summary>Grants read and execute on folder, inherited by everything in it.</summary>
    public void GrantRead(string folder)
    {
        lock (Gate)
        {
            var directory = new DirectoryInfo(folder);
            var access = directory.GetAccessControl(AccessControlSections.Access);
            access.AddAccessRule(new FileSystemAccessRule(Sid, FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
                AccessControlType.Allow));
            directory.SetAccessControl(access);
        }
    }

    /// <summary>Starts executable in the container; on failure nothing is left running or open.</summary>
    public GitRun Start(string executable, IReadOnlyList<string> arguments, string directory,
        IReadOnlyDictionary<string, string> environment)
    {
        return Start(executable, arguments, directory, environment, Desktop.Path);
    }

    /// <summary>As Start, on a given station\desktop: never an inherited one.</summary>
    internal GitRun Start(string executable, IReadOnlyList<string> arguments, string directory,
        IReadOnlyDictionary<string, string> environment, string desktop)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(desktop);
        SafeFileHandle? inRead = null, inWrite = null, outRead = null, outWrite = null, errRead = null, errWrite = null;
        SafeWaitHandle? job = null, process = null, thread = null;
        IntPtr list = IntPtr.Zero,
            handles = IntPtr.Zero,
            capabilities = IntPtr.Zero,
            block = IntPtr.Zero,
            commandLine = IntPtr.Zero,
            jobs = IntPtr.Zero,
            desktopName = IntPtr.Zero;
        var listReady = false;
        var sid = GCHandle.Alloc(_sid, GCHandleType.Pinned);
        // no other inheriting start may run while git's pipe ends are open in the hub
        var gate = ChildStarts.Gate;
        ChildStarts.Enter();
        var gated = true;
        try
        {
            Pipe(out inRead, out inWrite);
            Pipe(out outRead, out outWrite);
            Pipe(out errRead, out errWrite);
            job = NewJob();

            // attributes: the handle list, the container, and the job the process and its children are born in
            var size = IntPtr.Zero;
            NativeMethods.InitializeProcThreadAttributeList(IntPtr.Zero, 3, 0, ref size);
            list = Marshal.AllocHGlobal(size);
            if (!NativeMethods.InitializeProcThreadAttributeList(list, 3, 0, ref size))
                throw Failed("InitializeProcThreadAttributeList");
            listReady = true;
            handles = Marshal.AllocHGlobal(3 * IntPtr.Size);
            Marshal.WriteIntPtr(handles, 0, inRead.DangerousGetHandle());
            Marshal.WriteIntPtr(handles, IntPtr.Size, outWrite.DangerousGetHandle());
            Marshal.WriteIntPtr(handles, 2 * IntPtr.Size, errWrite.DangerousGetHandle());
            if (!NativeMethods.UpdateProcThreadAttribute(list, 0, NativeMethods.AttributeHandleList, handles,
                    3 * IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                throw Failed("UpdateProcThreadAttribute (handles)");
            capabilities = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.SecurityCapabilities>());
            Marshal.StructureToPtr(
                new NativeMethods.SecurityCapabilities { AppContainerSid = sid.AddrOfPinnedObject() }, capabilities,
                false);
            if (!NativeMethods.UpdateProcThreadAttribute(list, 0, NativeMethods.AttributeSecurityCapabilities,
                    capabilities,
                    Marshal.SizeOf<NativeMethods.SecurityCapabilities>(), IntPtr.Zero, IntPtr.Zero))
                throw Failed("UpdateProcThreadAttribute (container)");
            jobs = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(jobs, job.DangerousGetHandle());
            if (!NativeMethods.UpdateProcThreadAttribute(list, 0, NativeMethods.AttributeJobList, jobs, IntPtr.Size,
                    IntPtr.Zero, IntPtr.Zero))
                throw Failed("UpdateProcThreadAttribute (job)");

            var startup = new NativeMethods.StartupInfoEx { AttributeList = list };
            startup.Info.Cb = Marshal.SizeOf<NativeMethods.StartupInfoEx>();
            startup.Info.Flags = NativeMethods.UseStdHandles;
            startup.Info.StdInput = inRead.DangerousGetHandle();
            startup.Info.StdOutput = outWrite.DangerousGetHandle();
            startup.Info.StdError = errWrite.DangerousGetHandle();
            startup.Info.Desktop = desktopName = Marshal.StringToHGlobalUni(desktop);

            block = Marshal.StringToHGlobalUni(string.Concat(environment
                .OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
                .Select(e => $"{e.Key}={e.Value}\0")) + "\0");
            commandLine = Marshal.StringToHGlobalUni(string.Join(' ', arguments.Prepend(executable).Select(Quote)));

            // git's pipe ends are inheritable only for its creation
            foreach (var end in new[] { inRead, outWrite, errWrite })
                if (!NativeMethods.SetHandleInformation(end, NativeMethods.HandleFlagInherit,
                        NativeMethods.HandleFlagInherit))
                    throw Failed("SetHandleInformation");
            if (!NativeMethods.CreateProcessW(executable, commandLine, IntPtr.Zero, IntPtr.Zero, true,
                    NativeMethods.ExtendedStartupInfoPresent | NativeMethods.CreateNoWindow |
                    NativeMethods.CreateUnicodeEnvironment,
                    block, directory, ref startup, out var information))
                throw Failed("CreateProcessW");
            // from here a failure ends git: the finally closes the job's only handle
            process = new SafeWaitHandle(information.Process, true);
            thread = new SafeWaitHandle(information.Thread, true);
            inRead.Dispose();
            outWrite.Dispose();
            errWrite.Dispose();
            gate.Exit();
            gated = false;
            var run = new Run(job, process, information.ProcessId, inWrite, outRead, errRead);
            (job, process, inWrite, outRead, errRead) = (null, null, null, null, null); // the run owns them now
            return run;
        }
        finally
        {
            if (gated)
            {
                // git's ends are closed before any other inheriting start may run
                inRead?.Dispose();
                outWrite?.Dispose();
                errWrite?.Dispose();
                gate.Exit();
            }

            thread?.Dispose();
            job?.Dispose();
            process?.Dispose();
            inRead?.Dispose();
            inWrite?.Dispose();
            outRead?.Dispose();
            outWrite?.Dispose();
            errRead?.Dispose();
            errWrite?.Dispose();
            if (listReady)
                NativeMethods.DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
            Marshal.FreeHGlobal(handles);
            Marshal.FreeHGlobal(capabilities);
            Marshal.FreeHGlobal(jobs);
            Marshal.FreeHGlobal(block);
            Marshal.FreeHGlobal(commandLine);
            Marshal.FreeHGlobal(desktopName);
            sid.Free();
        }
    }

    private static void Pipe(out SafeFileHandle read, out SafeFileHandle write)
    {
        if (!NativeMethods.CreatePipe(out read, out write, IntPtr.Zero, 0))
            throw Failed("CreatePipe");
    }

    /// <summary>A job whose processes all end when its last handle closes.</summary>
    private static SafeWaitHandle NewJob()
    {
        var job = NativeMethods.CreateJobObjectW(IntPtr.Zero, IntPtr.Zero);
        if (job.IsInvalid)
        {
            var failed = Failed("CreateJobObjectW");
            job.Dispose();
            throw failed;
        }

        var limits = new NativeMethods.ExtendedLimitInformation();
        limits.Basic.LimitFlags = NativeMethods.KillOnJobClose;
        if (!NativeMethods.SetInformationJobObject(job, NativeMethods.ExtendedLimitInformationClass, ref limits,
                Marshal.SizeOf<NativeMethods.ExtendedLimitInformation>()))
        {
            var failed = Failed("SetInformationJobObject");
            job.Dispose();
            throw failed;
        }

        return job;
    }

    // C runtime argument rules: quote on space, tab or quote; double the backslashes before a quote
    private static string Quote(string argument)
    {
        if (argument.Length > 0 && argument.AsSpan().IndexOfAny(' ', '\t', '"') < 0)
            return argument;
        var quoted = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }

            quoted.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
            slashes = 0;
            quoted.Append(c);
        }

        return quoted.Append('\\', slashes * 2).Append('"').ToString();
    }

    private sealed class Exit : WaitHandle
    {
        public Exit(SafeWaitHandle process)
        {
            SafeWaitHandle = process;
        }
    }

    private sealed class Run : GitRun
    {
        private static readonly UTF8Encoding Utf8 = new(false);
        private readonly Exit _exit;
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly Lock _gate = new();
        private readonly SafeWaitHandle _job, _process;
        private readonly RegisteredWaitHandle _registered;
        private bool _released;

        public Run(SafeWaitHandle job, SafeWaitHandle process, int id, SafeFileHandle input, SafeFileHandle output,
            SafeFileHandle error)
        {
            (_job, _process, Id) = (job, process, id);
            Input = new StreamWriter(new FileStream(input, FileAccess.Write, 4096, false), Utf8) { AutoFlush = true };
            Output = new StreamReader(new FileStream(output, FileAccess.Read, 4096, false), Utf8, false);
            Error = new StreamReader(new FileStream(error, FileAccess.Read, 4096, false), Utf8, false);
            _exit = new Exit(process);
            _registered = ThreadPool.RegisterWaitForSingleObject(_exit,
                (state, _) => ((TaskCompletionSource)state!).TrySetResult(), _exited,
                Timeout.Infinite, true);
        }

        public override int Id { get; }

        public override StreamWriter Input { get; }

        public override StreamReader Output { get; }

        public override StreamReader Error { get; }

        public override int ExitCode =>
            NativeMethods.GetExitCodeProcess(_process, out var code) ? code : throw Failed("GetExitCodeProcess");

        public override void Kill()
        {
            lock (_gate)
            {
                if (!_released)
                    NativeMethods.TerminateJobObject(_job, 1);
            }
        }

        public override Task WaitAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return _exited.Task.WaitAsync(ct);
        }

        protected override void Release()
        {
            lock (_gate)
            {
                if (_released)
                    return;
                _released = true;
                _registered.Unregister(null);
                _job.Dispose(); // the job's last handle: what still runs of the tree ends here
            }

            try
            {
                Input.Dispose();
            }
            catch (IOException ex)
            {
                Trace.TraceWarning($"git: its input pipe was closed already: {ex.Message}");
            }

            Output.Dispose();
            Error.Dispose();
            _exit.Dispose();
        }
    }

    private static class NativeMethods
    {
        public const int AlreadyExists = unchecked((int)0x800700B7);

        public const uint ExtendedStartupInfoPresent = 0x00080000,
            CreateNoWindow = 0x08000000,
            CreateUnicodeEnvironment = 0x00000400;

        public const int UseStdHandles = 0x100;
        public const uint HandleFlagInherit = 1, KillOnJobClose = 0x2000;
        public const int ExtendedLimitInformationClass = 9;

        public static readonly IntPtr AttributeHandleList = 0x00020002,
            AttributeSecurityCapabilities = 0x00020009,
            AttributeJobList = 0x0002000D;

        [DllImport("userenv.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int CreateAppContainerProfile(string name, string displayName, string description,
            IntPtr capabilities, int count,
            out IntPtr sid);

        [DllImport("userenv.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int DeleteAppContainerProfile(string name);

        [DllImport("userenv.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int DeriveAppContainerSidFromAppContainerName(string name, out IntPtr sid);

        [DllImport("advapi32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr FreeSid(IntPtr sid);

        [DllImport("advapi32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int GetLengthSid(IntPtr sid);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr attributes,
            int size);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value,
            IntPtr size, IntPtr previous,
            IntPtr returned);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern void DeleteProcThreadAttributeList(IntPtr list);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateProcessW(string application, IntPtr commandLine, IntPtr processAttributes,
            IntPtr threadAttributes,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, IntPtr environment, string directory,
            ref StartupInfoEx startup,
            out ProcessInformation information);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeWaitHandle CreateJobObjectW(IntPtr attributes, IntPtr name);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetInformationJobObject(SafeWaitHandle job, int informationClass,
            ref ExtendedLimitInformation information, int length);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool TerminateJobObject(SafeWaitHandle job, uint code);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetExitCodeProcess(SafeWaitHandle process, out int code);

        [StructLayout(LayoutKind.Sequential)]
        public struct StartupInfo
        {
            public int Cb;
            public IntPtr Reserved, Desktop, Title;
            public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
            public short ShowWindow, CbReserved2;
            public IntPtr Reserved2, StdInput, StdOutput, StdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct StartupInfoEx
        {
            public StartupInfo Info;
            public IntPtr AttributeList;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ProcessInformation
        {
            public IntPtr Process, Thread;
            public int ProcessId, ThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SecurityCapabilities
        {
            public IntPtr AppContainerSid, Capabilities;
            public int CapabilityCount, Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BasicLimitInformation
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ExtendedLimitInformation
        {
            public BasicLimitInformation Basic;
            public ulong ReadOperations, WriteOperations, OtherOperations, ReadTransfer, WriteTransfer, OtherTransfer;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }
    }
}