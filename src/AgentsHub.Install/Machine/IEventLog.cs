namespace AgentsHub.Install.Machine;

/// <summary>The event source the service writes to.</summary>
public interface IEventLog
{
    bool SourceExists(string source);

    void CreateSource(string source, string log);

    void DeleteSource(string source);
}
