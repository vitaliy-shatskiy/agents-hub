using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;
using AgentsHub.Storage;

namespace AgentsHub.Memory.Freshness;

/// <summary>A check with its arguments, or none; <c>Outcome</c> is the check id or a skip reason.</summary>
public sealed record CheckProposal(string? CheckId, string? CheckArgs, string Outcome)
{
    public static CheckProposal Skip(string reason)
    {
        return new CheckProposal(null, null, reason);
    }
}

/// <summary>The check a fact gets when nobody named one: one cited file gets <c>file-exists</c>, one commit <c>git-ref-exists</c>.</summary>
/// <remarks>
/// Only when it cannot mislead: a file is a backticked full path with an extension, never a placeholder, wildcard, <c>path:line</c> or
/// switch file; a commit must resolve in the card's repository now. A check the hub cannot run is not given. Never throws for a fact.
/// </remarks>
public sealed partial class DefaultChecks
{
    public const string NoCitation = "no citation";
    public const string SeveralCitations = "several citations";
    public const string PathNotInBackticks = "path not in backticks";
    public const string PathNotCheckable = "path not checkable";
    public const string SwitchFile = "switch file";
    public const string CommitWithoutRepository = "commit without a repository";
    public const string NotAllowed = "outside the check roots";
    public const string NotReadable = "not readable by the hub";
    public const string ChecksUnavailable = "checks unavailable";
    public const string ADirectory = "a directory, not a file";
    public const string CommitNotInRepository = "commit not in the card's repository";

    /// <summary>Stands for a missing repository, so a commit is still counted and then skipped.</summary>
    private const string NoRepo = "C:/no-repository";

    /// <summary>Switch and flag files: whether they exist is the switch, so naming one claims nothing.</summary>
    private static readonly HashSet<string> SwitchExtensions = new(
        [".off", ".on", ".disabled", ".enabled", ".down", ".flag", ".lock", ".pid"],
        StringComparer.OrdinalIgnoreCase);

    public const string CitationsOutOfTime = "citation search out of time";

    private readonly IGraphParser _paths;
    private readonly IGraphParser _commits;

    private readonly ICheckRegistry _checks;
    private readonly IReadOnlyList<MemoryRoot> _roots;

    /// <param name="roots">The configured memory directories.</param>
    /// <param name="paths">The path parser; null = the default one.</param>
    public DefaultChecks(ICheckRegistry checks, IReadOnlyList<MemoryRoot>? roots = null, IGraphParser? paths = null,
        IGraphParser? commits = null)
    {
        ArgumentNullException.ThrowIfNull(checks);
        _checks = checks;
        _roots = roots ?? [];
        _paths = paths ?? new PathParser();
        _commits = commits ?? new CommitParser();
    }

    /// <summary>A backtick span that reads as a path, not a lone <c>/command</c>.</summary>
    [GeneratedRegex(
        @"`(?<p>(?:[A-Za-z]:[\\/]|~[\\/]|%\w+%[\\/]|\$\{?\w+\}?[\\/]|[\\/](?=[^`\r\n]*[\w.-][\\/]))[^`\r\n]*)`")]
    private static partial Regex Backticked();

    /// <summary>A full Windows path of named segments, the last with an extension.</summary>
    [GeneratedRegex(@"^[A-Za-z]:(?:[\\/][^\\/:*?""<>|\r\n]+)+$")]
    private static partial Regex FullPath();

    [GeneratedRegex(@"\.[A-Za-z0-9]{1,8}$")]
    private static partial Regex Extension();

    [GeneratedRegex(@"[A-Za-z][A-Za-z0-9+.-]*://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    /// <summary>Reads the file system and, for a commit, runs git: call it outside every writer transaction.</summary>
    public async Task<CheckProposal> ProposeAsync(string text, string? why, string? how, string? repo,
        CancellationToken ct)
    {
        var all = string.Join('\n', new[] { text, why, how }.OfType<string>());
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        // backticked paths first, then blanked, so the paths parser does not read pieces of them again
        var quoted = new List<string>();
        var rest = Backticked().Replace(all, m =>
        {
            quoted.Add(m.Groups["p"].Value.Trim());
            return new string(' ', m.Length);
        });
        var citations = new HashSet<string>(comparer);
        foreach (var q in quoted)
            citations.Add("file:" + (TextRefScan.NormalizePath(q) ?? q));
        List<string> bare, commits;
        try
        {
            bare = [.. _paths.Parse(new ParseInput("fact.md", rest, 0, RepoPath: repo)).Nodes.Select(n => n.Ref.Key)];
            commits =
            [
                .. _commits.Parse(new ParseInput("fact.md", Url().Replace(all, m => new string(' ', m.Length)), 0,
                        RepoPath: repo ?? NoRepo))
                    .Nodes.Select(n => n.Ref.Key[(n.Ref.Key.LastIndexOf('@', StringComparison.Ordinal) + 1)..]).Distinct(StringComparer.Ordinal)
            ];
        }
        catch (RegexMatchTimeoutException)
        {
            return CheckProposal.Skip(CitationsOutOfTime);
        }

        foreach (var key in bare)
            citations.Add("file:" + key);
        foreach (var hash in commits)
            citations.Add("commit:" + hash);

        if (citations.Count == 0)
            return CheckProposal.Skip(NoCitation);
        if (citations.Count > 1)
            return CheckProposal.Skip(SeveralCitations);
        if (commits.Count == 1)
            return repo is null
                ? CheckProposal.Skip(CommitWithoutRepository)
                : await CommitAsync(repo, commits[0], ct).ConfigureAwait(false);
        if (quoted.Count == 0)
            return CheckProposal.Skip(PathNotInBackticks);
        var path = quoted[0];
        if (!FullPath().IsMatch(path) || !Extension().IsMatch(path) ||
            path.Split('\\', '/').Any(s => s.Length > 0 && s.All(c => c == '.')))
            return CheckProposal.Skip(PathNotCheckable);
        if (SwitchExtensions.Contains(Path.GetExtension(path)))
            return CheckProposal.Skip(SwitchFile);
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return CheckProposal.Skip(PathNotCheckable);
        }

        var (check, json, refused) = Valid("file-exists", new { path = full });
        if (refused is not null)
            return refused;
        // a check the hub's account could never run is no check; a directory at the path is no file claim
        return CheckPaths.FileState(full).State switch
        {
            CheckPaths.Presence.Unseen => CheckProposal.Skip(NotReadable),
            CheckPaths.Presence.Directory => CheckProposal.Skip(ADirectory),
            _ => new CheckProposal(check!.Id, json, check.Id)
        };
    }

    /// <summary>A commit the text cites may be another repository's: only one that resolves here gets a check.</summary>
    private async Task<CheckProposal> CommitAsync(string repo, string hash, CancellationToken ct)
    {
        var (check, json, refused) = Valid("git-ref-exists", new { repo, @ref = hash });
        if (refused is not null)
            return refused;
        CheckOutcome outcome;
        try
        {
            outcome = await check!.RunAsync(json, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // git that cannot answer (no git configured, a timeout) is no check, never a failed add or import
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return CheckProposal.Skip(NotReadable);
        }

        return outcome switch
        {
            { Ran: false } => CheckProposal.Skip(NotReadable),
            { Holds: false } => CheckProposal.Skip(CommitNotInRepository),
            _ => new CheckProposal(check.Id, json, check.Id)
        };
    }

    private (ICheck? Check, string Json, CheckProposal? Refused) Valid(string id, object args)
    {
        var json = JsonSerializer.Serialize(args);
        try
        {
            if (_checks.Find(id) is not { } check)
                return (null, json, CheckProposal.Skip(ChecksUnavailable));
            // a path the hub cannot resolve is not refused as outside the roots
            if (check.Validate(json) is { } why)
                return (null, json,
                    CheckProposal.Skip(why.Contains("cannot be resolved", StringComparison.Ordinal)
                        ? NotReadable
                        : NotAllowed));
            return (check, json, null);
        }
        catch (RefusedException)
        {
            return (null, json,
                CheckProposal.Skip(ChecksUnavailable)); // the check roots cannot be resolved on this hub
        }
    }

    /// <summary>The repository of the deepest memory directory holding <paramref name="cardPath"/>; null when none.</summary>
    public string? RepoOf(string? cardPath)
    {
        if (string.IsNullOrEmpty(cardPath))
            return null;
        var card = TextRefScan.NormalizePath(cardPath);
        if (card is null)
            return null;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return _roots
            .Select(r => (Root: r, Paths: DirForms(r.Path)))
            .Where(x => x.Paths.Any(p => card.StartsWith(p.TrimEnd('/') + "/", comparison)))
            .OrderByDescending(x => x.Paths.Max(p => p.Length))
            .Select(x => x.Root.RepoPath)
            .FirstOrDefault();
    }

    /// <summary>A directory as configured and as resolved: a junction gives the card's real path another start.</summary>
    private static IReadOnlyList<string> DirForms(string dir)
    {
        var forms = new List<string>();
        if (TextRefScan.NormalizePath(dir) is { } p)
            forms.Add(p);
        try
        {
            if (TextRefScan.NormalizePath(RealPaths.Resolve(dir)) is { } real)
                forms.Add(real);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            // the configured form alone
        }

        return forms;
    }
}