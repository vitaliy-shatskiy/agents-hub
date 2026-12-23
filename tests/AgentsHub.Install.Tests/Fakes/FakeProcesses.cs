using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>
///     Processes in memory. A waited process exits unless kept alive; a start of icacls or takeown is recorded, then fails.
/// </summary>
internal sealed class FakeProcesses(CallLog log) : IProcesses
{
    private static readonly string[] AclTools = ["icacls", "takeown"];

    private readonly HashSet<int> _alive = [];
    private readonly List<ProcessRequest> _requests = [];
    private readonly Dictionary<int, ProcessFacts> _running = [];

    public CurrentProcess Self { get; set; } =
        new(100, @"C:\ProgramData\AgentsHub\bin\v1\cli\aghub.exe", FakeAccounts.MachineDomain + "-1001");

    public Func<ProcessRequest, ProcessResult> Respond { get; set; } = _ => new ProcessResult(0, "", "", false);

    public IReadOnlyList<ProcessRequest> Requests => _requests;

    public CurrentProcess Current()
    {
        log.Read("process current");
        return Self;
    }

    public ProcessFacts? Find(int id)
    {
        log.Read($"process find {id}");
        return _running.GetValueOrDefault(id);
    }

    public IReadOnlyList<ProcessFacts> Running()
    {
        log.Read("process running");
        return [.. _running.Values.OrderBy(p => p.Id)];
    }

    public Task<bool> WaitForExitAsync(int id, DateTimeOffset startedUtc, TimeSpan timeout, CancellationToken ct)
    {
        log.Read($"process wait-exit {id}");
        if (_running.TryGetValue(id, out var process) && process.StartedUtc == startedUtc && _alive.Contains(id))
            return Task.FromResult(false);
        if (process is not null && process.StartedUtc == startedUtc)
            _running.Remove(id);
        return Task.FromResult(true);
    }

    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken ct)
    {
        log.Write($"process run {request.FileName} {string.Join(' ', request.Arguments)}".TrimEnd());
        if (AclTools.Contains(Path.GetFileNameWithoutExtension(request.FileName), StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"{request.FileName}: an access list or owner change goes through IAccessControl, never an ACL tool");
        _requests.Add(request);
        return Task.FromResult(Respond(request));
    }

    /// <summary><paramref name="staysAlive" /> keeps it running through every wait.</summary>
    public void Add(ProcessFacts process, bool staysAlive = false)
    {
        _running[process.Id] = process;
        if (staysAlive)
            _alive.Add(process.Id);
    }

    public void Exit(int id)
    {
        _running.Remove(id);
        _alive.Remove(id);
    }
}
