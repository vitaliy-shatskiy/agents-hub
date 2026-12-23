using System.Diagnostics;
using System.Globalization;

namespace AgentsHub.Hooks;

/// <summary>
///     Where a hook run's time goes: named points in milliseconds since process start. Only with
///     <c>AGHUB_HOOK_TRACE=1</c>; the run then ends with one extra stderr line.
/// </summary>
public sealed class HookTrace
{
    public const string Variable = "AGHUB_HOOK_TRACE";
    private readonly List<(string Name, double Ms)> _marks = [];

    private readonly DateTime _start;

    private HookTrace(DateTime start)
    {
        _start = start;
    }

    /// <summary>A trace when the variable is <c>1</c>, else null.</summary>
    public static HookTrace? FromEnvironment(Func<string, string?> env)
    {
        if (env(Variable) != "1")
            return null;
        using var self = Process.GetCurrentProcess();
        return new HookTrace(self.StartTime.ToUniversalTime());
    }

    /// <summary>Records that <paramref name="name" /> is reached now. A connect callback may call it from another thread.</summary>
    public void Mark(string name)
    {
        Mark(name, TimeProvider.System.GetUtcNow().UtcDateTime);
    }

    /// <summary>
    ///     Records that <paramref name="name" /> was reached at <paramref name="atUtc" />: a point taken before the trace
    ///     existed, such as the budget's start (the <c>main</c> point).
    /// </summary>
    public void Mark(string name, DateTime atUtc)
    {
        var ms = (atUtc - _start).TotalMilliseconds;
        lock (_marks)
        {
            _marks.Add((name, ms));
        }
    }

    /// <summary><c>trace (ms since process start): main=41 input=44 ...</c> in the order reached.</summary>
    public string Line()
    {
        lock (_marks)
        {
            return "trace (ms since process start): " + string.Join(' ',
                _marks.Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.Name}={m.Ms:0}")));
        }
    }
}