using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentsHub.Contracts.Windows;
using AgentsHub.Install.Machine;
using static AgentsHub.Install.Windows.NativeServices;

namespace AgentsHub.Install.Windows;

/// <summary><see cref="IServiceControl" /> on the service manager (advapi32); the registration is read from the service key.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsServiceControl : IServiceControl
{
    public ServiceFacts? Query(string name)
    {
        using var manager = Manager(ManagerConnect);
        using var service = OpenService(manager, name, QueryStatus | QueryConfig);
        if (service.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            return error == ErrorServiceDoesNotExist ? null : throw new Win32Exception(error, $"OpenService {name}");
        }

        if (!QueryServiceStatusEx(service, 0, out var status, Marshal.SizeOf<ServiceStatusProcess>(), out _))
            throw Failed($"QueryServiceStatusEx {name}");
        var key = ServiceKey.Read(name) ?? throw new InvalidOperationException($"service {name} has no registry key");
        return new ServiceFacts(name, (ServiceState)(status.CurrentState - 1), (ServiceStartMode)(key.Start ?? 3),
            key.DelayedAutostart, Unquoted(key.ImagePath ?? ""), key.ObjectName ?? "",
            status.ProcessId == 0 ? null : (int)status.ProcessId);
    }

    public void Create(ServiceDefinition definition, ReadOnlySpan<char> password)
    {
        ArgumentNullException.ThrowIfNull(definition);
        using var secret = PasswordBuffer.CopyOf(password);
        using var manager = Manager(ManagerConnect | ManagerCreateService);
        using var service = CreateService(manager, definition.Name, definition.DisplayName, AllAccess,
            Win32OwnProcess, AutoStart, ErrorNormal, Quoted(definition.ImagePath), null, IntPtr.Zero, null,
            definition.Account, secret.Pointer);
        if (service.IsInvalid)
            throw Failed($"CreateService {definition.Name}");
        SetDescription(service, definition.Description);
        SetDelayed(service);
    }

    public void SetImagePath(string name, string imagePath)
    {
        using var service = Open(name, ChangeConfig);
        if (!ChangeServiceConfig(service, NoChange, NoChange, NoChange, Quoted(imagePath), null, IntPtr.Zero, null,
                null, IntPtr.Zero, null))
            throw Failed($"ChangeServiceConfig {name} image");
    }

    public void SetDelayedAutoStart(string name)
    {
        using var service = Open(name, ChangeConfig);
        if (!ChangeServiceConfig(service, NoChange, AutoStart, NoChange, null, null, IntPtr.Zero, null, null,
                IntPtr.Zero, null))
            throw Failed($"ChangeServiceConfig {name} start");
        SetDelayed(service);
    }

    public void SetFailureActions(string name, FailureActions actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        // SC_ACTION_RESTART needs SERVICE_START on the handle as well
        using var service = Open(name, ChangeConfig | NativeServices.Start);
        var size = Marshal.SizeOf<ScAction>();
        var array = Marshal.AllocHGlobal(size * Math.Max(1, actions.RestartDelays.Count));
        var info = Marshal.AllocHGlobal(Marshal.SizeOf<ServiceFailureActions>());
        try
        {
            for (var i = 0; i < actions.RestartDelays.Count; i++)
                Marshal.StructureToPtr(new ScAction
                { Type = ScActionRestart, Delay = checked((uint)actions.RestartDelays[i].TotalMilliseconds) },
                    array + (i * size), false);
            Marshal.StructureToPtr(new ServiceFailureActions
            {
                ResetPeriod = checked((uint)actions.ResetPeriod.TotalSeconds),
                ActionCount = (uint)actions.RestartDelays.Count,
                Actions = array,
            }, info, false);
            if (!ChangeServiceConfig2(service, ConfigFailureActions, info))
                throw Failed($"ChangeServiceConfig2 {name} failure actions");
        }
        finally
        {
            Marshal.FreeHGlobal(info);
            Marshal.FreeHGlobal(array);
        }
    }

    public void Start(string name)
    {
        using var service = Open(name, NativeServices.Start);
        if (!StartService(service, 0, IntPtr.Zero))
            throw Failed($"StartService {name}");
    }

    public void Stop(string name)
    {
        using var service = Open(name, NativeServices.Stop);
        if (!ControlService(service, ControlStop, out _))
            throw Failed($"ControlService {name} stop");
    }

    public void Delete(string name)
    {
        using var service = Open(name, NativeServices.Delete);
        if (!DeleteService(service))
            throw Failed($"DeleteService {name}");
    }

    private static ServiceHandle Manager(uint access)
    {
        var manager = OpenSCManager(null, null, access);
        if (!manager.IsInvalid)
            return manager;
        var failed = Failed("OpenSCManager");
        manager.Dispose();
        throw failed;
    }

    private static ServiceHandle Open(string name, uint access)
    {
        using var manager = Manager(ManagerConnect);
        var service = OpenService(manager, name, access);
        if (!service.IsInvalid)
            return service;
        var failed = Failed($"OpenService {name}");
        service.Dispose();
        throw failed;
    }

    private static void SetDescription(ServiceHandle service, string description)
    {
        var text = Marshal.StringToHGlobalUni(description);
        var info = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(info, text); // SERVICE_DESCRIPTIONW: one LPWSTR
            if (!ChangeServiceConfig2(service, ConfigDescription, info))
                throw Failed("ChangeServiceConfig2 description");
        }
        finally
        {
            Marshal.FreeHGlobal(info);
            Marshal.FreeHGlobal(text);
        }
    }

    private static void SetDelayed(ServiceHandle service)
    {
        var info = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            Marshal.WriteInt32(info, 1); // SERVICE_DELAYED_AUTO_START_INFO: one BOOL
            if (!ChangeServiceConfig2(service, ConfigDelayedAutoStart, info))
                throw Failed("ChangeServiceConfig2 delayed start");
        }
        finally
        {
            Marshal.FreeHGlobal(info);
        }
    }

    private static string Quoted(string imagePath)
    {
        return $"\"{imagePath}\"";
    }

    private static string Unquoted(string imagePath)
    {
        return imagePath.Length >= 2 && imagePath[0] == '"' && imagePath[^1] == '"' ? imagePath[1..^1] : imagePath;
    }

    private static Win32Exception Failed(string call)
    {
        var error = Marshal.GetLastPInvokeError();
        return new Win32Exception(error, $"{call}: {new Win32Exception(error).Message}");
    }
}
