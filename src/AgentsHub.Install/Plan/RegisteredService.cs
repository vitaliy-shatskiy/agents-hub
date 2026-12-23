using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Plan;

/// <summary>The installed service as a run starts.</summary>
/// <param name="Facts">Null when no service is installed (a first install).</param>
/// <param name="Environment">The non-empty Environment lines in registry order; empty without a service.</param>
public sealed record RegisteredService(
    ServiceFacts? Facts,
    IReadOnlyList<string> Environment,
    bool KeyExists,
    int? Start,
    int? DelayedAutostart)
{
    public const string Name = "AgentsHub";

    public const string EventSource = "AgentsHub.Core";

    /// <summary>Below HKEY_LOCAL_MACHINE.</summary>
    public const string Key = @"SYSTEM\CurrentControlSet\Services\" + Name;

    public static RegisteredService Read(InstallMachine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var facts = machine.Services.Query(Name);
        var environment = machine.Registry.ReadMultiString(Key, "Environment") ?? [];
        return new RegisteredService(facts, [.. environment.Where(l => l.Length > 0)], machine.Registry.KeyExists(Key),
            machine.Registry.ReadDword(Key, "Start"), machine.Registry.ReadDword(Key, "DelayedAutostart"));
    }

    /// <summary>Null when the service starts delayed-automatic.</summary>
    public string? StartModeProblem()
    {
        if (!KeyExists)
            return $@"HKLM:\{Key} does not exist";
        return Start == 2 && DelayedAutostart == 1
            ? null
            : $"its start mode is Start={Start} DelayedAutostart={DelayedAutostart}, not delayed automatic (Start=2 DelayedAutostart=1)";
    }
}
