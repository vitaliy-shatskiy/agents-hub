using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     The hub account's new password, held outside the managed heap and never as a <see cref="string" /> or a
///     <c>char[]</c>. Each use gets a stack copy that is zeroed after it; dispose zeroes and frees the buffer.
/// </summary>
public sealed class AccountPassword : IDisposable
{
    private const string Alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const string Tail = "aA1";
    private const int RandomLength = 40;
    private const int Length = RandomLength + 3;
    private IntPtr _buffer;

    private AccountPassword(IntPtr buffer)
    {
        _buffer = buffer;
    }

    public delegate void Use(ReadOnlySpan<char> password);

    public void Dispose()
    {
        if (_buffer == IntPtr.Zero)
            return;
        for (var i = 0; i < Length; i++)
            Marshal.WriteInt16(_buffer, i * sizeof(char), 0);
        Marshal.FreeHGlobal(_buffer);
        _buffer = IntPtr.Zero;
    }

    public static AccountPassword Create()
    {
        var buffer = Marshal.AllocHGlobal(Length * sizeof(char));
        for (var i = 0; i < RandomLength; i++)
            Marshal.WriteInt16(buffer, i * sizeof(char), (short)Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);
        for (var i = 0; i < Tail.Length; i++)
            Marshal.WriteInt16(buffer, (RandomLength + i) * sizeof(char), (short)Tail[i]);
        return new AccountPassword(buffer);
    }

    /// <summary>Hands the password to <paramref name="use" /> as a stack copy, zeroed after the call.</summary>
    public void Pass(Use use)
    {
        ArgumentNullException.ThrowIfNull(use);
        ObjectDisposedException.ThrowIf(_buffer == IntPtr.Zero, this);
        Span<char> copy = stackalloc char[Length];
        try
        {
            for (var i = 0; i < Length; i++)
                copy[i] = (char)Marshal.ReadInt16(_buffer, i * sizeof(char));
            use(copy);
        }
        finally
        {
            copy.Clear();
        }
    }
}
