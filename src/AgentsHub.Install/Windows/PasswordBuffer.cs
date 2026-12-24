using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentsHub.Install.Windows;

/// <summary>
///     A password with its terminating zero outside the managed heap, zeroed and freed on dispose. Copied char by char,
///     never through a <see cref="string" /> or a <c>char[]</c>.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class PasswordBuffer : IDisposable
{
    private readonly int _bytes;

    private PasswordBuffer(IntPtr pointer, int bytes)
    {
        Pointer = pointer;
        _bytes = bytes;
    }

    /// <summary>Zero-terminated UTF-16; <see cref="IntPtr.Zero" /> once disposed.</summary>
    public IntPtr Pointer { get; private set; }

    public void Dispose()
    {
        if (Pointer == IntPtr.Zero)
            return;
        for (var i = 0; i < _bytes; i++)
            Marshal.WriteByte(Pointer, i, 0);
        Marshal.FreeHGlobal(Pointer);
        Pointer = IntPtr.Zero;
    }

    public static PasswordBuffer CopyOf(ReadOnlySpan<char> password)
    {
        var bytes = (password.Length + 1) * sizeof(char);
        var pointer = Marshal.AllocHGlobal(bytes);
        for (var i = 0; i < password.Length; i++)
            Marshal.WriteInt16(pointer, i * sizeof(char), (short)password[i]);
        Marshal.WriteInt16(pointer, password.Length * sizeof(char), 0);
        return new PasswordBuffer(pointer, bytes);
    }
}
