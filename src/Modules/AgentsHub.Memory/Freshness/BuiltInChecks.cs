using System.Security;
using System.Security.Cryptography;
using System.Text.Json;
using AgentsHub.Graph.Indexing;
using AgentsHub.Paths;

namespace AgentsHub.Memory.Freshness;

/// <summary>The registered checks: compiled-in kinds taking JSON arguments, never command text. Path arguments must be under a configured root.</summary>
public sealed class CheckRegistry : ICheckRegistry
{
    private readonly Dictionary<string, ICheck> _checks;

    public CheckRegistry(IReadOnlyList<string> roots, IGitRefs git)
    {
        ArgumentNullException.ThrowIfNull(roots);
        if (roots.FirstOrDefault(r => !Path.IsPathFullyQualified(r)) is { } relative)
            throw new ArgumentException($"check root '{relative}' is not a full path", nameof(roots));
        var paths = new CheckPaths([.. roots.Select(CheckPaths.Real)]);
        ICheck[] all =
        [
            new FileExistsCheck(paths), new FileContainsCheck(paths), new FileHashCheck(paths),
            new GitRefExistsCheck(paths, git)
        ];
        _checks = all.ToDictionary(c => c.Id, StringComparer.Ordinal);
        Ids = [.. _checks.Keys.Order(StringComparer.Ordinal)];
    }

    public IReadOnlyList<string> Ids { get; }

    public ICheck? Find(string id)
    {
        return _checks.GetValueOrDefault(id ?? "");
    }
}

/// <summary>
///     Argument reading shared by the checks: a JSON object with exactly the named string properties, and paths under
///     the roots.
/// </summary>
internal sealed class CheckPaths(IReadOnlyList<string> roots)
{
    /// <summary>What the hub sees at a path: present, absent (proven by listing the nearest directory), a directory, or unknown.</summary>
    /// <remarks><see cref="File.Exists"/> alone answers false on access denied, which would mark a true fact stale.</remarks>
    public enum Presence
    {
        Present,
        Absent,
        Directory,
        Unseen
    }

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static (Dictionary<string, string>? Args, string? Error) Read(string? json, params string[] names)
    {
        if (string.IsNullOrWhiteSpace(json))
            return (null, $"arguments are required: {{{string.Join(", ", names.Select(n => $"\"{n}\": \"...\""))}}}");
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return (null, "arguments must be a JSON object");
            var args = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (args.ContainsKey(p.Name))
                    return (null, $"argument '{p.Name}' is given twice");
                if (!names.Contains(p.Name, StringComparer.Ordinal))
                    return (null, $"unknown argument '{p.Name}'");
                if (p.Value.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(p.Value.GetString()))
                    return (null, $"'{p.Name}' must be a non-empty string");
                args[p.Name] = p.Value.GetString()!;
            }

            var missing = names.Where(n => !args.ContainsKey(n)).ToList();
            return missing.Count > 0
                ? (null, $"missing argument {string.Join(", ", missing.Select(m => $"'{m}'"))}")
                : (args, null);
        }
        catch (JsonException ex)
        {
            return (null, $"arguments are not JSON: {ex.Message}");
        }
    }

    /// <summary>
    /// Null when <paramref name="path"/> is inside a root, else why not. Only a fully qualified path counts; <c>..</c>, junctions and symbolic
    /// links are resolved first, so a link pointing outside a root is outside.
    /// </summary>
    public string? Allowed(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\0', StringComparison.Ordinal) ||
            !Path.IsPathFullyQualified(path))
            return $"'{path}' is not a full path";
        // the text first: a path outside every root (another drive, a UNC share) is refused without touching the file system
        try
        {
            if (!Inside(Path.GetFullPath(path)))
                return $"'{path}' is outside the configured roots";
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return $"'{path}' is not a valid path: {ex.Message}";
        }

        string real;
        try
        {
            real = Real(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            return $"'{path}' cannot be resolved: {ex.Message}";
        }

        return Inside(real) ? null : $"'{path}' is outside the configured roots";
    }

    private bool Inside(string full)
    {
        var p = full.Length > 1 ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
        return roots.Any(r =>
            string.Equals(p, r, PathComparison) ||
            p.StartsWith(r.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, PathComparison));
    }

    public static (Presence State, string Detail) FileState(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            return attributes.HasFlag(FileAttributes.Directory)
                ? (Presence.Directory, $"{path} is a directory, not a file")
                : (Presence.Present, $"{path} exists");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Absent(path);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
        {
            return (Presence.Unseen, $"{path} cannot be read by the hub ({ex.GetType().Name})");
        }
    }

    /// <summary>A directory (a repository) as <see cref="FileState" /> sees a file: present = there and listable.</summary>
    public static (Presence State, string Detail) DirectoryState(string path)
    {
        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
            entries.MoveNext();
            return (Presence.Present, $"{path} is readable");
        }
        catch (DirectoryNotFoundException)
        {
            return Absent(path);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
        {
            return (Presence.Unseen, $"{path} cannot be read by the hub ({ex.GetType().Name})");
        }
    }

    /// <summary>Absent only when the nearest existing directory can be listed: an unreadable directory may also answer "not found".</summary>
    private static (Presence State, string Detail) Absent(string path)
    {
        for (var dir = Path.GetDirectoryName(path); dir is not null; dir = Path.GetDirectoryName(dir))
            try
            {
                using var entries = Directory.EnumerateFileSystemEntries(dir).GetEnumerator();
                entries.MoveNext();
                return (Presence.Absent, $"{path} is missing");
            }
            catch (DirectoryNotFoundException)
            {
                // gone too: its parent answers
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
            {
                return (Presence.Unseen,
                    $"{path} cannot be seen: {dir} cannot be read by the hub ({ex.GetType().Name})");
            }

        return (Presence.Unseen, $"{path} cannot be seen: no directory above it can be read");
    }

    /// <summary>Null when the hub sees the file, a failure when it is absent, else did-not-run: that never marks a fact stale.</summary>
    public static CheckOutcome? Unseen(string path)
    {
        return FileState(path) switch
        {
            (Presence.Present, _) => null,
            (Presence.Absent, var detail) => new CheckOutcome(false, detail),
            var (_, detail) => CheckOutcome.DidNotRun(detail)
        };
    }

    /// <summary>
    ///     The full path with <c>..</c> and every link resolved, without a trailing separator (a drive root keeps its
    ///     own).
    /// </summary>
    public static string Real(string path)
    {
        var full = RealPaths.Resolve(Path.GetFullPath(path));
        var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed.Length == 0 || trimmed.EndsWith(':', StringComparison.Ordinal) ? full : trimmed;
    }
}

/// <summary><c>file-exists {"path"}</c>: the file is there.</summary>
internal sealed class FileExistsCheck(CheckPaths paths) : ICheck
{
    public string Id => "file-exists";

    public string? Validate(string? argsJson)
    {
        return CheckPaths.Read(argsJson, "path") is { Args: { } a }
            ? paths.Allowed(a["path"])
            : CheckPaths.Read(argsJson, "path").Error;
    }

    public Task<CheckOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        var path = Checked(this, argsJson)["path"];
        return Task.FromResult(CheckPaths.Unseen(path) ?? new CheckOutcome(true, $"{path} exists"));
    }

    internal static Dictionary<string, string> Checked(ICheck check, string? argsJson, params string[] names)
    {
        if (check.Validate(argsJson) is { } error)
            throw new ArgumentException($"check {check.Id}: {error}", nameof(argsJson));
        return CheckPaths.Read(argsJson, names.Length == 0 ? ["path"] : names).Args!;
    }
}

/// <summary><c>file-contains {"path", "text"}</c>: the file holds the text, literally and case-sensitively.</summary>
internal sealed class FileContainsCheck(CheckPaths paths) : ICheck
{
    /// <summary>A larger file fails the check instead of being read.</summary>
    private const long MaxBytes = 16 * 1024 * 1024;

    public string Id => "file-contains";

    public string? Validate(string? argsJson)
    {
        return CheckPaths.Read(argsJson, "path", "text") switch
        {
            { Args: { } a } => paths.Allowed(a["path"]),
            var r => r.Error
        };
    }

    public async Task<CheckOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        var a = FileExistsCheck.Checked(this, argsJson, "path", "text");
        if (CheckPaths.Unseen(a["path"]) is { } unseen)
            return unseen;
        var info = new FileInfo(a["path"]);
        if (info.Length > MaxBytes)
            return new CheckOutcome(false, $"{a["path"]} is larger than {MaxBytes / (1024 * 1024)} MB: not read");
        var stream = new FileStream(a["path"], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        string text;
        await using (stream.ConfigureAwait(false))
        using (var reader = new StreamReader(stream))
        {
            text = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        }

        return text.Contains(a["text"], StringComparison.Ordinal)
            ? new CheckOutcome(true, $"{a["path"]} holds the text")
            : new CheckOutcome(false, $"{a["path"]} no longer holds \"{a["text"]}\"");
    }
}

/// <summary><c>file-hash {"path", "sha256"}</c>: the file's SHA-256 is the given one (lower-case hex).</summary>
internal sealed class FileHashCheck(CheckPaths paths) : ICheck
{
    public string Id => "file-hash";

    public string? Validate(string? argsJson)
    {
        return CheckPaths.Read(argsJson, "path", "sha256") switch
        {
            { Args: { } a } when a["sha256"].Length != 64 ||
                                 !a["sha256"].All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')) =>
                "'sha256' must be 64 lower-case hex characters",
            { Args: { } a } => paths.Allowed(a["path"]),
            var r => r.Error
        };
    }

    public async Task<CheckOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        var a = FileExistsCheck.Checked(this, argsJson, "path", "sha256");
        if (CheckPaths.Unseen(a["path"]) is { } unseen)
            return unseen;
        var stream = File.OpenRead(a["path"]);
        string hash;
        await using (stream.ConfigureAwait(false))
        {
            hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
        }

        return hash == a["sha256"]
            ? new CheckOutcome(true, $"{a["path"]} unchanged")
            : new CheckOutcome(false, $"{a["path"]} changed (sha256 {hash[..12]}...)");
    }
}

/// <summary><c>git-ref-exists {"repo", "ref"}</c>: the repository (under the roots) has the branch, tag or commit.</summary>
internal sealed class GitRefExistsCheck(CheckPaths paths, IGitRefs git) : ICheck
{
    public string Id => "git-ref-exists";

    public string? Validate(string? argsJson)
    {
        return CheckPaths.Read(argsJson, "repo", "ref") switch
        {
            { Args: { } a } => paths.Allowed(a["repo"]),
            var r => r.Error
        };
    }

    public async Task<CheckOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        var a = FileExistsCheck.Checked(this, argsJson, "repo", "ref");
        // in a repository the hub cannot list, git would fail: "not found" would be no answer
        if (CheckPaths.DirectoryState(a["repo"]) is { State: not CheckPaths.Presence.Present } repo)
            return CheckOutcome.DidNotRun(repo.State == CheckPaths.Presence.Absent
                ? $"the repository {a["repo"]} is missing"
                : repo.Detail);
        return await git.RefExistsAsync(a["repo"], a["ref"], ct).ConfigureAwait(false)
            ? new CheckOutcome(true, $"{a["ref"]} exists in {a["repo"]}")
            : new CheckOutcome(false, $"{a["ref"]} is gone from {a["repo"]}");
    }
}