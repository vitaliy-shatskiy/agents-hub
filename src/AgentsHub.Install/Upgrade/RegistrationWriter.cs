using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     The one writer of the service's registration. With <c>Hub__Swap</c> the Environment goes first, so a power loss
///     between the two writes never starts the new image public; otherwise the image goes first, so the line goes only
///     once the image that honours it is registered.
/// </summary>
public static class RegistrationWriter
{
    public const string EnvironmentValue = "Environment";

    public static void Write(InstallMachine machine, HubRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(registration);
        if (registration.IsPrivate)
        {
            WriteEnvironment(machine, registration);
            machine.Services.SetImagePath(HubService.Name, registration.BinPath);
        }
        else
        {
            machine.Services.SetImagePath(HubService.Name, registration.BinPath);
            WriteEnvironment(machine, registration);
        }

        // a Start=2 service gets delayed automatic again; Manual and Disabled are the owner's choice and kept
        if (machine.Registry.ReadDword(RegisteredService.Key, "Start") == (int)ServiceStartMode.Automatic)
            machine.Services.SetDelayedAutoStart(HubService.Name);
    }

    private static void WriteEnvironment(InstallMachine machine, HubRegistration registration)
    {
        machine.Registry.WriteMultiString(RegisteredService.Key, EnvironmentValue, registration.Environment);
    }
}
