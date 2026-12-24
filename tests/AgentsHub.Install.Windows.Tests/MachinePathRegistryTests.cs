using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentsHub.Install.Machine;
using AgentsHub.Install.PathEntry;
using Microsoft.Win32;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>The Path entry on a scratch key of the current user, never the machine's: the value's kind, its unexpanded text, and the broadcast.</summary>
[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")] // the real registry and a broadcast to every window
public sealed class MachinePathRegistryTests : IDisposable
{
    private const string Entry = @"C:\ProgramData\AgentsHub\bin\current\cli";

    private readonly string _key = $@"Software\AgentsHub.Tests\{Guid.NewGuid():N}";
    private readonly MachinePath _path;
    private readonly WindowsRegistry _registry = new(RegistryHive.CurrentUser);

    public MachinePathRegistryTests()
    {
        using var made = Registry.CurrentUser.CreateSubKey(_key);
        _path = new MachinePath(_registry, _key);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_key, false);
    }

    [Theory]
    [InlineData(RegistryValueKind.ExpandString)]
    [InlineData(RegistryValueKind.String)]
    public void Add_ScratchKey_KindAndVariablesKeptEntryOnceAndChangeAnnounced(RegistryValueKind kind)
    {
        const string before = @"%SystemRoot%\system32;C:\tools";
        Set(before, kind);

        var added = Heard(() => Assert.Null(_path.Add(Entry)));

        Assert.Equal(($"{before};{Entry}", kind), Get());
        Assert.Contains("Environment", added, StringComparer.Ordinal);

        Assert.Null(_path.Add(Entry));

        Assert.Equal(($"{before};{Entry}", kind), Get());

        var removed = Heard(() => Assert.Null(_path.Remove(Entry)));

        Assert.Equal((before, kind), Get());
        Assert.Contains("Environment", removed, StringComparer.Ordinal);
    }

    [Fact]
    public void Remove_EntryWithAMachineVariable_Removed()
    {
        var directory = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"AgentsHub\bin\current\cli");
        Set(@"%SystemRoot%\system32;%ProgramData%\AgentsHub\bin\current\cli;C:\tools", RegistryValueKind.ExpandString);

        Assert.Null(_path.Remove(directory));

        Assert.Equal((@"%SystemRoot%\system32;C:\tools", RegistryValueKind.ExpandString), Get());
    }

    /// <summary>The machine Path never sees a variable of the user who runs the uninstall.</summary>
    [Fact]
    public void Remove_EntryWithAVariableOfThisProcess_Stays()
    {
        var variable = $"AGHUB_TEST_{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable(variable, Entry);
        Set($@"C:\tools;%{variable}%", RegistryValueKind.ExpandString);

        Assert.Null(_path.Remove(Entry));

        Assert.Equal(($@"C:\tools;%{variable}%", RegistryValueKind.ExpandString), Get());
    }

    [Fact]
    public void Add_MissingValue_MadeExpandable()
    {
        Assert.Equal(RegistryTextKind.Missing, _registry.ReadText(_key, "Path").Kind);

        Assert.Null(_path.Add(Entry));

        Assert.Equal((Entry, RegistryValueKind.ExpandString), Get());
    }

    [Fact]
    public void Add_AnotherKind_ValueKept()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(_key, true))
            key!.SetValue("Path", new[] { "a", "b" }, RegistryValueKind.MultiString); // made in the constructor

        Assert.NotNull(_path.Add(Entry));

        using var kept = Registry.CurrentUser.OpenSubKey(_key);
        Assert.Equal(["a", "b"], Assert.IsType<string[]>(kept?.GetValue("Path")));
    }

    private void Set(string text, RegistryValueKind kind)
    {
        using var key = Registry.CurrentUser.OpenSubKey(_key, true);
        key!.SetValue("Path", text, kind); // made in the constructor
    }

    private (string? Text, RegistryValueKind Kind) Get()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_key);
        return (key!.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string, key.GetValueKind("Path")); // made in the constructor
    }

    /// <summary>
    ///     What each WM_SETTINGCHANGE named while <paramref name="act" /> ran, heard by a hidden top-level window of this
    ///     thread: a broadcast sent from the thread itself calls its procedure directly.
    /// </summary>
    private static List<string?> Heard(Action act)
    {
        const int windowProcedure = -4;
        const uint settingChange = 0x001A;
        var heard = new List<string?>();
        var window = NativeWindow.CreateWindowEx(0, "Static", "", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (window == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateWindowExW");
        var before = IntPtr.Zero;
        NativeWindow.Procedure listen = (handle, message, wParam, lParam) =>
        {
            if (message == settingChange)
                heard.Add(Marshal.PtrToStringUni(lParam));
            return NativeWindow.CallWindowProc(before, handle, message, wParam, lParam);
        };
        before = NativeWindow.SetWindowLongPtr(window, windowProcedure, Marshal.GetFunctionPointerForDelegate(listen));
        try
        {
            act();
        }
        finally
        {
            _ = NativeWindow.SetWindowLongPtr(window, windowProcedure, before);
            _ = NativeWindow.DestroyWindow(window);
            GC.KeepAlive(listen);
        }

        return heard;
    }

    private static class NativeWindow
    {
        public delegate IntPtr Procedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr CreateWindowEx(uint extendedStyle, string className, string name, uint style, int x, int y, int width, int height,
            IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

        [DllImport("user32.dll", EntryPoint = "CallWindowProcW", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr CallWindowProc(IntPtr previous, IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyWindow(IntPtr window);
    }
}
