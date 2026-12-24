using System.Diagnostics;
using System.Runtime.Versioning;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsEventLog : IEventLog
{
    public bool SourceExists(string source)
    {
        return EventLog.SourceExists(source);
    }

    public void CreateSource(string source, string log)
    {
        EventLog.CreateEventSource(source, log);
    }

    public void DeleteSource(string source)
    {
        EventLog.DeleteEventSource(source);
    }
}
