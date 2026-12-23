using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Indexing;

/// <summary>
/// Fingerprints of file and commit nodes (D95). Each look is present, gone or unknown, and unknown is never a
/// change: a file is gone only when an existing directory above it lists without it. A large file is stamped by size
/// and write time instead of a hash, and an unchanged one is not read again while the process lives. Relative keys
/// and directories get no fingerprint, so they never turn a fact stale.
/// </summary>
public sealed class FileFingerprinter(ICommitProbe commits, FingerprintOptions? options = null)
    : ISourceProber, ISkipCache
{
    private readonly ConcurrentDictionary<string, (long Size, long Ticks, string Fingerprint)> _hashed =
        new(StringComparer.Ordinal);

    private readonly FingerprintOptions _options = options ?? new FingerprintOptions();
    private string? _commitCursor;

    /// <summary>A forced run hashes every file again.</summary>
    public void Forget()
    {
        _hashed.Clear();
    }

    public IReadOnlyList<string> Kinds { get; } = [NodeKinds.File, NodeKinds.Commit];

    /// <summary>Null when the source is gone; throws when it cannot tell, so unknown is never taken for gone.</summary>
    public async Task<string?> FingerprintAsync(NodeRef source, CancellationToken ct)
    {
        var probe = (await ProbeAsync([new ProbeRequest(source, null)], ct).ConfigureAwait(false))[0];
        return probe.State switch
        {
            SourceState.Present => probe.Fingerprint,
            SourceState.Gone => null,
            _ => throw new IOException($"{source} cannot be looked at: {probe.Why}")
        };
    }

    public async Task<IReadOnlyList<SourceProbe>> ProbeAsync(IReadOnlyList<ProbeRequest> sources, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var result = new SourceProbe[sources.Count];
        var wanted = new List<(int Index, string Repo, string Hash)>();
        for (var i = 0; i < sources.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var source = sources[i].Source;
            if (source.Kind == NodeKinds.File)
                result[i] = await FileAsync(source.Key, sources[i].Fingerprint, ct).ConfigureAwait(false);
            else if (source.Kind != NodeKinds.Commit)
                throw new ArgumentException($"{source} is not a file or a commit", nameof(sources));
            else if (source.Key.LastIndexOf('@', StringComparison.Ordinal) is var at && (at <= 0 || at == source.Key.Length - 1))
                result[i] = SourceProbe.Gone; // no repository or hash in the key
            else
                wanted.Add((i, source.Key[..at], source.Key[(at + 1)..]));
        }

        foreach (var repo in Capped(wanted, result).GroupBy(w => w.Repo, StringComparer.Ordinal))
        {
            var asked = repo.ToList();
            var states = await CommitsAsync(repo.Key, [.. asked.Select(w => w.Hash)], ct).ConfigureAwait(false);
            for (var k = 0; k < asked.Count; k++)
                result[asked[k].Index] = k < states.Count ? states[k] : SourceProbe.Unknown("git gave no answer");
        }

        return result;
    }

    /// <summary>At most MaxCommitsPerRun commits, round-robin across runs; the rest are deferred.</summary>
    private List<(int Index, string Repo, string Hash)> Capped(List<(int Index, string Repo, string Hash)> wanted,
        SourceProbe[] result)
    {
        var cap = Math.Max(1, _options.MaxCommitsPerRun);
        if (wanted.Count <= cap)
            return wanted;
        var ordered = wanted.OrderBy(w => w.Repo + "@" + w.Hash, StringComparer.Ordinal).ToList();
        var cursor = _commitCursor;
        var start = cursor is null
            ? 0
            : ordered.FindIndex(w => string.CompareOrdinal(w.Repo + "@" + w.Hash, cursor) > 0);
        var taken = Enumerable.Range(Math.Max(start, 0), cap).Select(k => ordered[k % ordered.Count]).ToList();
        _commitCursor = taken[^1].Repo + "@" + taken[^1].Hash;
        var chosen = taken.Select(t => t.Index).ToHashSet();
        foreach (var w in wanted.Where(w => !chosen.Contains(w.Index)))
            result[w.Index] = SourceProbe.Deferred;
        return taken;
    }

    private async Task<IReadOnlyList<SourceProbe>> CommitsAsync(string repo, IReadOnlyList<string> hashes,
        CancellationToken ct)
    {
        if (commits is ICommitStates batch)
            return await batch.StatesAsync(repo, hashes, ct).ConfigureAwait(false);
        var states = new List<SourceProbe>(hashes.Count);
        foreach (var hash in hashes)
            states.Add(await OneAsync(repo, hash, ct).ConfigureAwait(false));
        return states;
    }

    /// <summary>A one-commit probe throws when it cannot tell: unknown, never gone.</summary>
    private async Task<SourceProbe> OneAsync(string repo, string hash, CancellationToken ct)
    {
        try
        {
            return await commits.ExistsAsync(repo, hash, ct).ConfigureAwait(false)
                ? SourceProbe.Present(hash)
                : SourceProbe.Gone;
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException
                                       or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException or Win32Exception)
        {
            return SourceProbe.Unknown(ex.Message, true);
        }
    }

    private async Task<SourceProbe> FileAsync(string key, string? stored, CancellationToken ct)
    {
        if (!Path.IsPathFullyQualified(key))
            return SourceProbe.Present(null);
        try
        {
            var info = new FileInfo(key);
            if (!info.Exists)
                return Directory.Exists(key) ? SourceProbe.Present(null) : Absent(key);
            var (size, ticks) = (info.Length, info.LastWriteTimeUtc.Ticks);
            if (size > _options.MaxHashBytes)
                return SourceProbe.Present(string.Create(CultureInfo.InvariantCulture, $"stat:{size}:{ticks}"));
            if (stored is not null && _hashed.TryGetValue(key, out var last) && last == (size, ticks, stored))
                return SourceProbe.Present(stored); // unchanged since its last hash: not read
            var stream = new FileStream(key, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            string fingerprint;
            await using (stream.ConfigureAwait(false))
            {
                fingerprint = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
            }

            if (_hashed.Count > 200_000)
                _hashed.Clear();
            _hashed[key] = (size, ticks, fingerprint);
            return SourceProbe.Present(fingerprint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException
                                       or NotSupportedException)
        {
            return SourceProbe.Unknown(ex.Message);
        }
    }

    /// <summary>
    /// Gone only when the nearest existing directory above lists without the next segment; a segment that is listed, or
    /// no existing directory, is unknown, as is a refused listing.
    /// </summary>
    private static SourceProbe Absent(string key)
    {
        var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(key));
        while (true)
        {
            var parent = Path.GetDirectoryName(current);
            if (parent is null)
                return SourceProbe.Unknown(
                    $"{current} is not there: a drive or share that is not mounted for this account");
            if (Directory.Exists(parent))
            {
                var name = Path.GetFileName(current);
                if (name.AsSpan().IndexOfAny('*', '?') >= 0)
                    return SourceProbe.Unknown($"{current} cannot be looked up by name");
                return Directory.EnumerateFileSystemEntries(parent, name).Any()
                    ? SourceProbe.Unknown($"{current} is there but this account cannot open it")
                    : SourceProbe.Gone;
            }

            current = parent;
        }
    }
}

/// <summary>Whether a repository holds a commit; throws when it cannot tell, never "gone".</summary>
public interface ICommitProbe
{
    Task<bool> ExistsAsync(string repoPath, string hash, CancellationToken ct);
}

/// <summary>Whether a repository has a ref; throws when it cannot tell.</summary>
public interface IGitRefs
{
    Task<bool> RefExistsAsync(string repoPath, string gitRef, CancellationToken ct);
}