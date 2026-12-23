namespace AgentsHub.Install.Grants;

/// <summary>One planned grant, or the reason there is none.</summary>
/// <param name="Path">The entry the grant goes on.</param>
/// <param name="Kind">file, directory, or files (a directory and the files directly in it), as the log stores it.</param>
/// <param name="Spec">The icacls spec and its access entry.</param>
/// <param name="Sid">Who gets it.</param>
/// <param name="Why">What needs it (printed after the line).</param>
/// <param name="Action">Grant, present, covered or skip.</param>
/// <param name="Reason">Why not granted, or why nothing is to do.</param>
/// <param name="Deny">The deny entries on the path, left alone.</param>
/// <param name="Readable">The holder reads it today.</param>
/// <param name="Blocks">A skip that blocks the run.</param>
/// <param name="Purpose">What a feature's stale filter selects its rows by (repository).</param>
/// <param name="Holder">Who holds the grant, as its lines name it; null = the hub account (or the owner's user for bin).</param>
public sealed record PlannedGrant(
    string Path,
    string Kind,
    GrantSpec Spec,
    string Sid,
    string Why,
    GrantAction Action,
    string? Reason,
    IReadOnlyList<string> Deny,
    bool Readable,
    bool Blocks,
    string? Purpose = null,
    string? Holder = null)
{
    public const string FileKind = "file";
    public const string DirectoryKind = "directory";
    public const string FilesKind = "files";

    /// <summary>Any other kind is refused, never guessed.</summary>
    public static bool IsKnownKind(string kind)
    {
        return kind is FileKind or DirectoryKind or FilesKind;
    }

    public string Line => Spec.LineFor(Path, Sid);

    public PlannedGrant Skipped(string reason, bool blocks = false)
    {
        return this with { Action = GrantAction.Skip, Reason = reason, Blocks = blocks };
    }
}
