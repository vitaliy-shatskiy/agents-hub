using AgentsHub.Install.Grants;

namespace AgentsHub.Install.Flip;

/// <summary>
///     The entry a flip grant recorded for a path from the command line, or why there is none to act on. The newest
///     grant wins. The flip directory itself is refused: its list propagates, so only flip-revoke writes it.
/// </summary>
internal sealed record RecordedLookup(GrantRow? Row, RecordedEntry? Entry, string? Refusal)
{
    public static RecordedLookup Find(FlipSetup setup, InstallLog log, string path)
    {
        if (PathData.HasLoneSurrogate(path))
            return Refused($"the path {PathData.Format(path)} holds a lone surrogate: no entry is compared with it");
        var full = GrantPaths.Full(path);
        var found = log.Rows.Where(FlipRecord.IsFlip)
            .SelectMany(r => (FlipRecord.Before(r) ?? []).Where(e => string.Equals(e.Path, full, StringComparison.OrdinalIgnoreCase)).Select(e => (Row: r, Entry: e)))
            .LastOrDefault();
        if (found.Row is null)
            return Refused($"no flip grant in {log.Path} recorded the entry {PathData.Format(full)}");
        if (GrantPaths.Same(found.Entry.Path, found.Row.Path))
            return Refused($"{PathData.Format(found.Entry.Path)} is the flip directory itself: flip-revoke puts its list back (so its children follow), never restore-access");
        if (setup.Guard.Resolve(found.Row.Path).Link is { } link)
            return Refused($"the flip directory {PathData.Format(found.Row.Path)} is a link or lies behind the link {PathData.Format(link)} now");
        if (FlipRestore.OutsideOrRedirected(setup.Guard, found.Row.Path, found.Entry.Path) is { } why)
            return Refused($"the entry {PathData.Format(found.Entry.Path)} is not written: {why}");
        if (setup.Machine.Files.Stat(found.Entry.Path) is null)
            return Refused($"the entry {PathData.Format(found.Entry.Path)} no longer exists");
        return new RecordedLookup(found.Row, found.Entry, null);
    }

    private static RecordedLookup Refused(string why)
    {
        return new RecordedLookup(null, null, why);
    }
}
