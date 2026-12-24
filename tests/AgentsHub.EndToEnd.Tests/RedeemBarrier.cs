using System.Reflection;
using System.Runtime.ExceptionServices;
using AgentsHub.Site;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Holds every redeem until the expected callers arrived (or 30 s), so all race the write from one point.</summary>
public class RedeemBarrier : DispatchProxy
{
    private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _arrived;
    private int _expected;
    private ISiteService? _inner;

    public int Arrived => Volatile.Read(ref _arrived);

    /// <summary>Replaces the last registration of the site service.</summary>
    public static RedeemBarrier Replace(IServiceCollection services, int expected)
    {
        var original = services.Last(d => d.ServiceType == typeof(ISiteService));
        var proxy = Create<ISiteService, RedeemBarrier>();
        var me = (RedeemBarrier)proxy;
        me._expected = expected;
        services.Remove(original);
        services.AddSingleton(s =>
        {
            me._inner ??= (ISiteService)(original.ImplementationInstance ?? original.ImplementationFactory?.Invoke(s)
                ?? ActivatorUtilities.CreateInstance(s, original.ImplementationType!));
            return proxy;
        });
        return me;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        return string.Equals(targetMethod.Name, nameof(ISiteService.RedeemSigninLinkAsync), StringComparison.Ordinal)
            ? HeldAsync(targetMethod, args)
            : Call(targetMethod, args);
    }

    private async Task<DateTimeOffset?> HeldAsync(MethodInfo method, object?[]? args)
    {
        if (Interlocked.Increment(ref _arrived) >= _expected)
            _all.TrySetResult();
        await _all.Task.WaitAsync(TestTimeouts.Hang);
        return await (Task<DateTimeOffset?>)Call(method, args)!;
    }

    private object? Call(MethodInfo method, object?[]? args)
    {
        try
        {
            return method.Invoke(_inner, args);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }
}
