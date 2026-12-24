using System.Globalization;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Flip;

/// <summary>
///     A flip grant may be taken back only when the hub proves its directory unflipped; any other answer refuses, since a
///     flipped directory the hub cannot write fails its writes.
/// </summary>
public static class FlipState
{
    /// <summary>Null when the hub proves the directory unflipped; else why the grant must stay.</summary>
    public static async Task<string?> StillFlippedRefusalAsync(string directory, FlipAsk ask, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ask);
        var path = GrantPaths.Full(directory);
        ProcessResult run;
        try
        {
            run = await ask(path, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (PortFailure.Is(e) || e is TimeoutException)
        {
            run = new ProcessResult(-1, "", e.Message, false);
        }

        if (run.ExitCode == 0 && !run.TimedOut)
            return null;
        if (run.ExitCode == 3)
            return $"still flipped: {PathData.Format(path)} - unflip it first: aghub memory unflip --dir <that directory> --write";
        var said = string.Join(' ', new[] { run.Error.Trim(), run.Output.Trim() }.Where(s => s.Length > 0));
        var exit = run.ExitCode.ToString(CultureInfo.InvariantCulture) + (said.Length > 0 ? ": " + said : "");
        return $"the hub could not say whether {PathData.Format(path)} is still flipped (aghub memory flipped exited {exit}): " +
               "start the hub, ask aghub memory flipped --dir <that directory>, and unflip it with --write if it is";
    }

    /// <summary>
    ///     A refusal per flip-granted directory the hub does not prove unflipped, limited to <paramref name="directory" /> and
    ///     <paramref name="sid" /> when both are given.
    /// </summary>
    public static async Task<IReadOnlyList<string>> RecordRefusalsAsync(InstallLog log, FlipAsk ask, string? directory, string? sid,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(log);
        var rows = log.Rows.Where(r => directory is null || sid is null ? FlipRecord.IsFlip(r) : FlipRecord.IsFlipOn(r, directory, sid));
        List<string> refusals = [];
        foreach (var path in rows.Select(r => r.Path).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (await StillFlippedRefusalAsync(path, ask, ct).ConfigureAwait(false) is { } refusal)
                refusals.Add(refusal);
        }

        return refusals;
    }
}
