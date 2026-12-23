using System.ComponentModel;
using System.Globalization;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>
///     The ordered record of what a <see cref="FakeMachine" />'s fakes were asked, and the failures a test injects by call
///     name. A failing call is recorded and throws before the fake changes any state.
/// </summary>
internal sealed class CallLog
{
    private readonly List<string> _calls = [];
    private readonly Dictionary<string, Func<string, Exception>> _failures = new(StringComparer.Ordinal);
    private readonly List<string> _writes = [];

    /// <summary>Reads and writes, each <c>"&lt;port&gt; &lt;member&gt; &lt;arguments&gt;"</c>.</summary>
    public IReadOnlyList<string> Calls => _calls;

    /// <summary>Empty after a dry run.</summary>
    public IReadOnlyList<string> Writes => _writes;

    /// <summary>Later calls of this name throw access denied as a <see cref="Win32Exception" />, what the Windows adapters throw.</summary>
    public void Fail(string call)
    {
        Fail(call, c => new Win32Exception(5, string.Create(CultureInfo.InvariantCulture, $"injected failure: {c}")));
    }

    public void Fail(string call, Func<string, Exception> failure)
    {
        _failures[call] = failure;
    }

    public void Heal(string call)
    {
        _failures.Remove(call);
    }

    public void Read(string call)
    {
        _calls.Add(call);
        ThrowIfFailing(call);
    }

    public void Write(string call)
    {
        _calls.Add(call);
        _writes.Add(call);
        ThrowIfFailing(call);
    }

    private void ThrowIfFailing(string call)
    {
        if (_failures.TryGetValue(call, out var failure))
            throw failure(call);
    }
}
