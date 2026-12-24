using System.Globalization;
using System.Text.Json;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     The verified backup the upgrade stands on. The copy the serving hub reports is accepted only when verified, a file
///     directly in the service's backup directory (another hub's reply names a copy elsewhere) and written by this call.
/// </summary>
public static class VerifiedBackup
{
    /// <summary>Allowance for the file system's time granularity.</summary>
    public static readonly TimeSpan Granularity = TimeSpan.FromSeconds(2);

    public static async Task<string> TakeAsync(InstallMachine machine, string binDir, string versionDir, string backupDir, string pipe,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var startedUtc = machine.Time.GetUtcNow();
        var run = await HubCli.CheckAsync(machine, binDir, versionDir, ["backup", "--now", "--json"], pipe, null, ct).ConfigureAwait(false);
        return Copy(machine.Files, run.Output, backupDir, startedUtc);
    }

    /// <summary>Throws unless the copy the reply names passes every check.</summary>
    public static string Copy(IFiles files, string json, string backupDir, DateTimeOffset startedUtc)
    {
        ArgumentNullException.ThrowIfNull(files);
        var (verified, lastPath) = Reply(json);
        if (!verified || lastPath is not { Length: > 0 })
            throw new InvalidOperationException("the backup reply names no verified copy: nothing was stopped or deleted");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(backupDir));
        var copy = Path.IsPathRooted(lastPath) ? Path.GetFullPath(lastPath) : Path.Join(root, lastPath);
        if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(copy) ?? ""), root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"the copy {copy} is not in the service's backup directory {root} (another hub answered?): nothing was stopped or deleted");
        if (files.Stat(copy) is not { IsDirectory: false } facts)
            throw new FileNotFoundException($"the copy {copy} does not exist: nothing was stopped or deleted", copy);
        if (facts.LastWriteUtc < startedUtc - Granularity)
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"the copy {copy} was written before this backup call ({facts.LastWriteUtc.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC): it is not a copy of the database as it is now; nothing was stopped or deleted"));
        return copy;
    }

    private static (bool Verified, string? LastPath) Reply(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (false, null);
            var verified = Property(root, "lastVerified") is { } v && v.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.String => v.GetString() is { Length: > 0 },
                _ => false,
            };
            var path = Property(root, "lastPath") is { ValueKind: JsonValueKind.String } p ? p.GetString() : null;
            return (verified, path);
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException($"the backup reply is not JSON: {json}", e);
        }
    }

    private static JsonElement? Property(JsonElement root, string name)
    {
        foreach (var property in root.EnumerateObject())
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        return null;
    }
}
