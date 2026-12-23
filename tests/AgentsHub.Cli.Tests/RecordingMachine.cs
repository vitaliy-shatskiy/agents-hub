using System.Reflection;
using AgentsHub.Install.Machine;

namespace AgentsHub.Cli.Tests;

public class RecordingMachine : DispatchProxy
{
    private ICollection<string> _calls = [];

    public static InstallMachine Create(ICollection<string> calls)
    {
        return new InstallMachine(Port<IServiceControl>(calls), Port<IAccounts>(calls), Port<IAccessControl>(calls), Port<ILinks>(calls),
            Port<IEventLog>(calls), Port<IProcesses>(calls), Port<IFiles>(calls), Port<IPipes>(calls), Port<IRegistry>(calls),
            new RecordingTime(calls));
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        _calls.Add($"{targetMethod?.DeclaringType?.Name}.{targetMethod?.Name}");
        throw new InvalidOperationException("the machine was read");
    }

    private static T Port<T>(ICollection<string> calls)
        where T : class
    {
        var port = Create<T, RecordingMachine>();
        ((RecordingMachine)(object)port)._calls = calls;
        return port;
    }
}

file sealed class RecordingTime(ICollection<string> calls) : TimeProvider
{
    public override DateTimeOffset GetUtcNow()
    {
        calls.Add("time");
        return base.GetUtcNow();
    }

    public override long GetTimestamp()
    {
        calls.Add("timestamp");
        return base.GetTimestamp();
    }
}
