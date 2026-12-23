using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>A start gives the next process id; a stop-pending service refuses start and stop.</summary>
internal sealed class FakeServiceControl(CallLog log) : IServiceControl
{
    private readonly Dictionary<string, FailureActions> _failureActions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ServiceFacts> _services = new(StringComparer.OrdinalIgnoreCase);

    public int NextProcessId { get; set; } = 4000;

    public ServiceFacts? Query(string name)
    {
        log.Read($"service query {name}");
        return _services.GetValueOrDefault(name);
    }

    public void Create(ServiceDefinition definition, ReadOnlySpan<char> password)
    {
        log.Write($"service create {definition.Name} {definition.Account} {definition.ImagePath}");
        if (_services.ContainsKey(definition.Name))
            throw new InvalidOperationException($"service {definition.Name} exists (1073)");
        _services[definition.Name] = new ServiceFacts(definition.Name, ServiceState.Stopped, ServiceStartMode.Automatic,
            true, definition.ImagePath, definition.Account, null);
    }

    public void SetImagePath(string name, string imagePath)
    {
        log.Write($"service image {name} {imagePath}");
        _services[name] = Get(name) with { ImagePath = imagePath };
    }

    public void SetDelayedAutoStart(string name)
    {
        log.Write($"service delayed-auto {name}");
        _services[name] = Get(name) with { StartMode = ServiceStartMode.Automatic, DelayedAutoStart = true };
    }

    public void SetFailureActions(string name, FailureActions actions)
    {
        var delays = string.Join(',', actions.RestartDelays.Select(d => d.TotalSeconds.ToString(CultureInfo.InvariantCulture)));
        log.Write(string.Create(CultureInfo.InvariantCulture,
            $"service failure-actions {name} {delays} reset {actions.ResetPeriod.TotalSeconds}"));
        Get(name);
        _failureActions[name] = actions;
    }

    public void Start(string name)
    {
        log.Write($"service start {name}");
        var service = Accepting(name);
        if (service.State == ServiceState.Running)
            throw new InvalidOperationException($"service {name} is already running (1056)");
        _services[name] = service with { State = ServiceState.Running, ProcessId = NextProcessId++ };
    }

    public void Stop(string name)
    {
        log.Write($"service stop {name}");
        _services[name] = Accepting(name) with { State = ServiceState.Stopped, ProcessId = null };
    }

    public void Delete(string name)
    {
        log.Write($"service delete {name}");
        Get(name);
        _services.Remove(name);
        _failureActions.Remove(name);
    }

    /// <summary>Arranges without a recorded call.</summary>
    public void Set(ServiceFacts service)
    {
        _services[service.Name] = service;
    }

    /// <summary>Null when none were set.</summary>
    public FailureActions? FailureActionsOf(string name)
    {
        return _failureActions.GetValueOrDefault(name);
    }

    private ServiceFacts Accepting(string name)
    {
        var service = Get(name);
        return service.State == ServiceState.StopPending
            ? throw new InvalidOperationException(
                $"the service {name} cannot accept control messages at this time (1061)")
            : service;
    }

    private ServiceFacts Get(string name)
    {
        return _services.TryGetValue(name, out var service)
            ? service
            : throw new InvalidOperationException($"the service {name} does not exist (1060)");
    }
}
