using AgentsHub.Install.Grants;
using AgentsHub.Install.Lock;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Flip;

public sealed record FlipSetup(GrantGuard Guard, string DataDir, string AccountSid, IReadOnlyList<string> AccountSids)
{
    public InstallMachine Machine => Guard.Machine;

    public string LogPath => Path.Join(DataDir, InstallLog.FileName);

    public string LockPath => InstallLock.PathIn(DataDir);

    public InstallLog ReadLog()
    {
        return InstallLog.Read(Machine.Files, LogPath);
    }
}
