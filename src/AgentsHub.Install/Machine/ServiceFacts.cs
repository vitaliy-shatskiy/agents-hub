namespace AgentsHub.Install.Machine;

/// <summary>One read of a service.</summary>
/// <param name="ImagePath">The registered image, unquoted.</param>
/// <param name="StartName">The account it runs as, as registered (<c>.\aghub</c>).</param>
/// <param name="ProcessId">The running process; null when none runs.</param>
public sealed record ServiceFacts(
    string Name,
    ServiceState State,
    ServiceStartMode StartMode,
    bool DelayedAutoStart,
    string ImagePath,
    string StartName,
    int? ProcessId);
