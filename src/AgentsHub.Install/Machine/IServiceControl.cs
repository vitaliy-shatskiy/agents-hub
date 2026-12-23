namespace AgentsHub.Install.Machine;

/// <summary>
///     The service manager. A control call returns once the request is sent; the caller waits for the state on the
///     machine's <see cref="TimeProvider" />.
/// </summary>
public interface IServiceControl
{
    /// <summary>Null when not installed.</summary>
    ServiceFacts? Query(string name);

    /// <summary>
    ///     Delayed automatic start; <paramref name="password" /> is held outside managed memory and zeroed by the caller.
    /// </summary>
    void Create(ServiceDefinition definition, ReadOnlySpan<char> password);

    /// <summary>The image write of the registration order.</summary>
    void SetImagePath(string name, string imagePath);

    /// <summary>A re-registration clears the delayed flag, so it is set again.</summary>
    void SetDelayedAutoStart(string name);

    /// <summary>The failure count resets after the actions' period.</summary>
    void SetFailureActions(string name, FailureActions actions);

    void Start(string name);

    /// <summary>Throws when the service cannot accept the stop control now.</summary>
    void Stop(string name);

    /// <summary>The service stays listed while a handle to it is open.</summary>
    void Delete(string name);
}
