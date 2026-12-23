using System.ComponentModel;
using System.Runtime.InteropServices;

namespace AgentsHub.Graph.Indexing;

internal static class Win32Failure
{
    public static Win32Exception Failed(string call)
    {
        var error = Marshal.GetLastPInvokeError();
        return new Win32Exception(error, $"{call}: error {error}");
    }
}
