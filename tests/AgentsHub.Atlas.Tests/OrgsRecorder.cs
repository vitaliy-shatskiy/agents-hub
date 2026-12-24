using System.Reflection;
using System.Runtime.ExceptionServices;

namespace AgentsHub.Atlas.Tests;

public class OrgsRecorder : DispatchProxy
{
    public object Inner { get; set; } = null!;

    private readonly Lock _gate = new();
    private readonly List<(string Method, long[] Orgs)> _seen = [];
    private readonly List<string> _calls = [];

    public IReadOnlyList<(string Method, long[] Orgs)> Seen => _seen;

    public IReadOnlyList<string> Calls => _calls;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        lock (_gate)
        {
            _calls.Add(targetMethod.Name);
            var ps = targetMethod.GetParameters();
            for (var i = 0; i < ps.Length; i++)
                if (string.Equals(ps[i].Name, "orgs", StringComparison.Ordinal) && args![i] is IReadOnlyCollection<long> orgs)
                    _seen.Add((targetMethod.Name, [.. orgs.Distinct().Order()]));
        }

        try
        {
            return targetMethod.Invoke(Inner, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
