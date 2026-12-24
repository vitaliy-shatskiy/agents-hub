using System.Globalization;
using System.Text.Json;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Lock;

/// <summary>
///     The install lock: one run at a time, since two runs would share one swap journal. A lock is stale when its process
///     is gone or started at another time (a reused id), or when it stays unreadable past <see cref="UnreadableHeld" />.
/// </summary>
public sealed class InstallLock(InstallMachine machine)
{
    public const string FileName = "install.lock";

    /// <summary>An unreadable lock (a run killed while writing it) counts as held this long after its write.</summary>
    public static readonly TimeSpan UnreadableHeld = TimeSpan.FromSeconds(60);

    /// <summary>A holder is the recorded process only when their start times agree within this.</summary>
    public static readonly TimeSpan StartTolerance = TimeSpan.FromSeconds(1);

    private const int Attempts = 2;

    public static string PathIn(string dataDir)
    {
        return Path.Join(dataDir, FileName);
    }

    /// <summary>Null when there is no lock.</summary>
    public LockHolder? Holder(string path)
    {
        var file = machine.Files.Stat(path);
        if (file is null || file.IsDirectory)
            return null;
        if (Parse(path) is not { } recorded)
            return new LockHolder(0, "unreadable", machine.Time.GetUtcNow() - file.LastWriteUtc < UnreadableHeld);
        var process = machine.Processes.Find(recorded.Pid);
        var alive = process is not null && (process.StartedUtc - recorded.Started).Duration() < StartTolerance;
        return new LockHolder(recorded.Pid,
            recorded.Started.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), alive);
    }

    /// <summary>A stale lock is removed and taken over (two tries).</summary>
    public LockEntry Enter(string path)
    {
        var self = machine.Processes.Current();
        var started = machine.Processes.Find(self.Id)?.StartedUtc ??
                      throw new InvalidOperationException($"this process {self.Id} cannot be read");
        var body = JsonSerializer.SerializeToUtf8Bytes(new LockBody(self.Id, started.ToUniversalTime().ToString("o",
            CultureInfo.InvariantCulture)));
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (machine.Files.TryCreateNew(path, body))
                return new LockTaken();
            var holder = Holder(path);
            if (holder is null)
                continue;
            if (holder.Alive)
                return new LockHeld(
                    $"another run holds {path} (process {holder.ProcessId.ToString(CultureInfo.InvariantCulture)}, started {holder.Started} UTC)");
            machine.Files.Delete(path);
        }

        return new LockHeld($"{path} could not be taken");
    }

    /// <summary>Another holder's lock is left alone.</summary>
    public void Exit(string path)
    {
        if (Holder(path) is { } holder && holder.ProcessId == machine.Processes.Current().Id)
            machine.Files.Delete(path);
    }

    private (int Pid, DateTimeOffset Started)? Parse(string path)
    {
        try
        {
            var lockBody = JsonSerializer.Deserialize<LockBody>(machine.Files.Read(path));
            return lockBody is { Started: { } text } &&
                   DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
                ? (lockBody.Pid, at.ToUniversalTime())
                : null;
        }
        catch (Exception ex) when (ex is JsonException || PortFailure.Is(ex))
        {
            // half written or unreadable: Holder judges it by its age
            return null;
        }
    }

    private sealed record LockBody(
        [property: System.Text.Json.Serialization.JsonPropertyName("pid")] int Pid,
        [property: System.Text.Json.Serialization.JsonPropertyName("started")] string? Started);
}
