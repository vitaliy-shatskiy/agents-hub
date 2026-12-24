using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.TestSupport;

/// <summary>A pass-through over an interface that counts calls per method name (a DataLoader's batching, no N+1).</summary>
public class CountingProxy<T> : DispatchProxy where T : class
{
    private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.Ordinal);
    internal T? Inner { get; set; }

    public int this[string method] => _calls.TryGetValue(method, out var n) ? n : 0;

    /// <summary>
    ///     The exception a call of a method throws instead of reaching the service (a read that fails); null, or a null
    ///     answer, passes the call through.
    /// </summary>
    public Func<MethodInfo, Exception?>? Fault { get; set; }

    public void Reset()
    {
        _calls.Clear();
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        _calls.AddOrUpdate(targetMethod.Name, 1, (_, n) => n + 1);
        if (Fault?.Invoke(targetMethod) is { } fault)
            throw fault;
        try
        {
            return targetMethod.Invoke(
                Inner ?? throw new InvalidOperationException("the proxied service is not built yet"), args);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }
}

public static class CountingProxy
{
    /// <summary>
    ///     Replaces the last registration of <typeparamref name="T" /> with a singleton proxy over the instance that
    ///     registration
    ///     builds; the proxy's counter is returned.
    /// </summary>
    public static CountingProxy<T> Replace<T>(IServiceCollection services) where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        var original = services.Last(d => d.ServiceType == typeof(T));
        var proxy = DispatchProxy.Create<T, CountingProxy<T>>();
        var counter = (CountingProxy<T>)(object)proxy;
        services.Remove(original);
        services.AddSingleton(s =>
        {
            counter.Inner ??= (T)(original.ImplementationInstance ?? original.ImplementationFactory?.Invoke(s)
                ?? ActivatorUtilities.CreateInstance(s, original.ImplementationType!));
            return proxy;
        });
        return counter;
    }
}