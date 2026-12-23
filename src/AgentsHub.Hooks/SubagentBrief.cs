using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AgentsHub.Hooks;

/// <summary>
///     The dispatch brief of a subagent at <c>SubagentStart</c>. The event carries no prompt and the subagent's transcript
///     is written only after the hook ran, so the brief comes from the parent's transcript (<c>transcript_path</c>): an
///     <c>Agent</c> tool use of the agent's type with no result yet, written within <see cref="Window" /> before now. The
///     event names no tool use, so a claim (<see cref="DispatchClaims" />) settles which is this agent's: one claimed by
///     another agent is never taken, and one is taken only when it is the single unclaimed candidate. The record is written
///     asynchronously, so the tail is read again for at most <see cref="Wait" />.
/// </summary>
/// <remarks>
///     Known gap: with two dispatches of one type, when only the other agent's record is on disk and unclaimed, this agent
///     takes its brief and the other then takes this one's: the briefs are swapped, not repeated.
/// </remarks>
public static class SubagentBrief
{
    /// <summary>How much of the transcript's end is read: the dispatch is among its last records.</summary>
    public const int TailBytes = 1024 * 1024;

    /// <summary>The agent type Claude Code reports for a dispatch that names none.</summary>
    private const string DefaultType = "general-purpose";

    /// <summary>The longest the brief is waited for; the hook's budget may end it sooner.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(600);

    /// <summary>How long before now a dispatch may have been written and still be the one starting now.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(3);

    /// <summary>How far after now a dispatch's time may lie (the same machine's clock: rounding only).</summary>
    private static readonly TimeSpan Skew = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);

    /// <summary>
    ///     The brief, or null: no transcript, no claim store, no dispatch of that type this agent may take within
    ///     <see cref="Wait" />, or <paramref name="ct" /> ended.
    /// </summary>
    public static async Task<string?> ReadAsync(string? transcriptPath, string? agentType, string session,
        string agentId, DispatchClaims? claims,
        CancellationToken ct)
    {
        if (transcriptPath is not { Length: > 0 } || agentType is not { Length: > 0 } || claims is null ||
            !Path.IsPathFullyQualified(transcriptPath))
            return null;
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(Wait);
        try
        {
            while (true)
            {
                if (await TailAsync(transcriptPath, wait.Token).ConfigureAwait(false) is { } tail
                    && Choose(Pending(tail, agentType), TimeProvider.System.GetUtcNow(), session, agentId, claims) is { } brief)
                    return brief;
                await Task.Delay(Poll, wait.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    ///     The prompt of the dispatch this agent may take, claiming it; null when there is none yet: all are outside the
    ///     window or claimed, or more than one is unclaimed. A dispatch this agent claimed before (a second hook run) is its
    ///     own.
    /// </summary>
    public static string? Choose(IReadOnlyList<SubagentDispatch> pending, DateTimeOffset now, string session,
        string agentId, DispatchClaims claims)
    {
        ArgumentNullException.ThrowIfNull(pending);
        ArgumentNullException.ThrowIfNull(claims);
        var fresh = pending.Where(d => now - d.At <= Window && d.At - now <= Skew).ToList();
        var owners = fresh.Select(d => (Dispatch: d, Owner: claims.Owner(session, d.ToolUseId))).ToList();
        if (owners.FirstOrDefault(o => o.Owner == agentId).Dispatch is { } mine)
            return mine.Prompt;
        var open = owners.Where(o => o.Owner is null).Select(o => o.Dispatch).ToList();
        return open.Count == 1 && claims.TryClaim(session, open[0].ToolUseId, agentId) ? open[0].Prompt : null;
    }

    /// <summary>
    ///     The <c>Agent</c> tool uses of <paramref name="agentType" /> in <paramref name="tail" /> that have no result, with
    ///     their record's time (one without a readable time is left out). Lines that are not whole JSON are skipped.
    /// </summary>
    public static IReadOnlyList<SubagentDispatch> Pending(string tail, string agentType)
    {
        ArgumentNullException.ThrowIfNull(tail);
        var uses = new List<SubagentDispatch>();
        var answered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in tail.Split('\n'))
        {
            if (!line.Contains("\"tool_use", StringComparison.Ordinal) &&
                !line.Contains("\"tool_result\"", StringComparison.Ordinal))
                continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
                                                                     || !message.TryGetProperty("content",
                                                                         out var content) || content.ValueKind !=
                                                                     JsonValueKind.Array)
                    continue;
                var at = Text(root, "timestamp") is { } stamp
                         && DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal,
                             out var t)
                    ? t
                    : (DateTimeOffset?)null;
                foreach (var block in content.EnumerateArray())
                {
                    if (block.ValueKind != JsonValueKind.Object || !block.TryGetProperty("type", out var type))
                        continue;
                    if (type.ValueEquals("tool_result") && Text(block, "tool_use_id") is { } answer)
                        answered.Add(answer);
                    else if (type.ValueEquals("tool_use") && at is { } when &&
                             Text(block, "name") is "Agent" or "Task" && Text(block, "id") is { } id
                             && block.TryGetProperty("input", out var input) && input.ValueKind == JsonValueKind.Object
                             && (Text(input, "subagent_type") ?? DefaultType) == agentType &&
                             Text(input, "prompt") is { Length: > 0 } prompt)
                        uses.Add(new SubagentDispatch(id, prompt, when));
                }
            }
            catch (JsonException)
            {
                // The tail's cut first line, or a record still being written.
            }
        }

        return [.. uses.Where(u => !answered.Contains(u.ToolUseId))];
    }

    private static string? Text(JsonElement e, string name)
    {
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    /// <summary>The file's last <see cref="TailBytes" /> as text, read while Claude Code writes it; null when unreadable now.</summary>
    private static async Task<string?> TailAsync(string path, CancellationToken ct)
    {
        try
        {
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                64 * 1024, true);
            await using var closing = file.ConfigureAwait(false);
            var start = Math.Max(0, file.Length - TailBytes);
            file.Seek(start, SeekOrigin.Begin);
            var buffer = new byte[file.Length - start];
            var read = 0;
            while (read < buffer.Length &&
                   await file.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false) is var n and > 0)
                read += n;
            return Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>An unanswered <c>Agent</c> tool use of the agent's type.</summary>
public sealed record SubagentDispatch(string ToolUseId, string Prompt, DateTimeOffset At);

/// <summary>
///     Which agent took which dispatch:
///     <c>%LOCALAPPDATA%\AgentsHub\hook\claims\&lt;hash of session and tool use&gt;.claim</c>
///     holding the agent id, created only when absent. Claims older than a day are swept.
/// </summary>
public sealed class DispatchClaims(string directory)
{
    private const int SweepLimit = 256;
    private const string Suffix = ".claim";
    private static readonly TimeSpan Kept = TimeSpan.FromDays(1);

    /// <summary>The claims of this environment; null without <c>LOCALAPPDATA</c> (then no brief is taken).</summary>
    public static DispatchClaims? For(Func<string, string?> env)
    {
        return env("LOCALAPPDATA") is { Length: > 0 } local
            ? new DispatchClaims(Path.Combine(local, "AgentsHub", "hook", "claims"))
            : null;
    }

    private string PathFor(string session, string toolUseId)
    {
        return Path.Combine(directory,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(session + "\n" + toolUseId)))[..32] +
            Suffix);
    }

    /// <summary>The agent that claimed the dispatch; null when none did, or the claim cannot be read now.</summary>
    public string? Owner(string session, string toolUseId)
    {
        try
        {
            return File.ReadAllText(PathFor(session, toolUseId));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // None yet (FileNotFound is an IOException), or being written.
            return null;
        }
    }

    /// <summary>
    ///     Claims the dispatch for <paramref name="agentId" />: true when this call created the claim or it is already the
    ///     agent's; false when another agent holds it or it cannot be written.
    /// </summary>
    public bool TryClaim(string session, string toolUseId, string agentId)
    {
        var path = PathFor(session, toolUseId);
        try
        {
            Directory.CreateDirectory(directory);
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            {
                file.Write(Encoding.UTF8.GetBytes(agentId));
            }

            Sweep();
            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            return Owner(session, toolUseId) == agentId;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Sweep()
    {
        var old = TimeProvider.System.GetUtcNow().UtcDateTime - Kept;
        foreach (var file in Directory.EnumerateFiles(directory, "*" + Suffix).Take(SweepLimit))
            try
            {
                if (File.GetLastWriteTimeUtc(file) < old)
                    File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Open in another hook run: left for a later sweep.
            }
    }
}