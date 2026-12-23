using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.UpgradeFinish;

/// <summary>
///     Runs the data directory's reclose once, at the start of the swap's private registration: the last moment of the
///     stopped window before the new build runs. A failure throws there, so the swap restores the previous version. A
///     restore's or an open's start never triggers it.
/// </summary>
/// <remarks>Pattern: Decorator.</remarks>
internal sealed class RecloseOnStartDecorator(IServiceControl inner, IRegistry registry, Func<HubRegistration?> stage, Func<string?> reclose)
    : IServiceControl
{
    private bool _done;

    public void Start(string name)
    {
        if (!_done && IsStagePrivate(name))
        {
            _done = true;
            if (reclose() is { } failure)
                throw new InvalidOperationException(failure);
        }

        inner.Start(name);
    }

    public ServiceFacts? Query(string name)
    {
        return inner.Query(name);
    }

    public void Create(ServiceDefinition definition, ReadOnlySpan<char> password)
    {
        inner.Create(definition, password);
    }

    public void SetImagePath(string name, string imagePath)
    {
        inner.SetImagePath(name, imagePath);
    }

    public void SetDelayedAutoStart(string name)
    {
        inner.SetDelayedAutoStart(name);
    }

    public void SetFailureActions(string name, FailureActions actions)
    {
        inner.SetFailureActions(name, actions);
    }

    public void Stop(string name)
    {
        inner.Stop(name);
    }

    public void Delete(string name)
    {
        inner.Delete(name);
    }

    /// <summary>The swap's private start of the new build.</summary>
    private bool IsStagePrivate(string name)
    {
        if (stage() is not { } next || inner.Query(name)?.ImagePath is not { } image)
            return false;
        return string.Equals(image, next.BinPath, StringComparison.OrdinalIgnoreCase) &&
               HubRegistration.IsPrivateLines(registry.ReadMultiString(RegisteredService.Key, "Environment") ?? []);
    }
}
