using System.CommandLine;
using System.Globalization;
using System.Text.RegularExpressions;
using AgentsHub.Contracts;

namespace AgentsHub.Cli.Verbs;

public static partial class WriteVerbs
{
    /// <summary>Today in this machine's time zone, as <c>--date</c> takes it.</summary>
    private static string Today()
    {
        return TimeProvider.System.GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <exception cref="UsageException"><paramref name="date" /> is not today: the close time is always now.</exception>
    private static void RefuseNotToday(string date)
    {
        if (!string.Equals(date, Today(), StringComparison.Ordinal))
            throw new UsageException(
                $"--date {date} is not today ({Today()}): the close time is always now; drop --date");
    }

    public static Command Close(Bind bind)
    {
        var ids = ReadVerbs.Refs();
        var outcome = new Option<string>("--outcome") { Description = "What was done; stored as the closed reason" };
        var outcomeFile = new Option<string>("--outcome-file") { Description = "--outcome read from a file" };
        var where = new Option<string>("--where")
        { Description = "Where the work landed; written as the note 'where: <text>'" };
        // only today's date is accepted: a close time is never claimed for a moment the change log contradicts
        var date = new Option<string>("--date")
        {
            Description =
                "Accepted for older scripts: today's date only (YYYY-MM-DD, local time); the close time is always now"
        };
        var drop = new Option<bool>("--drop") { Description = "Close as dropped instead of done" };
        var dryRun = new Option<bool>("--dry-run")
        { Description = "Print the request and write nothing (--write beside it changes nothing)" };
        var command = new Command("close",
            "Close tasks: all of them or none (writes at once; --dry-run, or --stage or --docs without --write, previews). The outcome: the last word when it is no task id, or --outcome")
        {
            ids, outcome, outcomeFile, where, date, drop, dryRun
        };
        bind(command, true, async run =>
        {
            IfGiven(run.Value(date), RefuseNotToday);
            var words = run.Value(ids)!;
            var (refs, reason) = CloseOutcome(words, run.Value(outcome) is not null || run.Value(outcomeFile) is not null,
                option => OneText("outcome", option, run.TextOrFile(outcome, outcomeFile, false)));
            var request = new SetStatusRequest { Status = run.Value(drop) ? "dropped" : "done", Reason = reason };
            request.Refs.Add(refs);
            IfGiven(run.Value(where), v => request.Note = $"where: {v}");
            if (run.Value(dryRun))
                return await run.DryRunAsync("SetStatus", request, "drop --dry-run to close");
            // --stage or --docs without --write is a dry run (D45)
            if (run.AliasMode() && !run.WriteFlag)
                return await run.DryRunAsync("SetStatus", request, "add --write");
            request.Envelope = run.WriteEnvelope();
            var reply = await run.Hub.SetStatusAsync(request, run.Call);
            var exit = await run.PrintAsync(reply, () => Output.Closed(reply.Tasks));
            // stderr: stdout stays the closed table a reader parses
            if (Unverifiable(reason))
                await run.Error.WriteLineAsync(UnverifiableWarning(reason, reply, run.Scope));
            foreach (var t in reply.Tasks.Where(t => t.HasAcceptance && !string.IsNullOrWhiteSpace(t.Acceptance)))
                await run.Error.WriteAsync(AcceptanceItems(t.DisplayId, t.Acceptance, run.Scope));
            return exit;
        });
        return command;
    }

    /// <summary>
    ///     The ids and the outcome of a close: the last word is the outcome when it is no task id and an id stands before
    ///     it. <paramref name="text" /> merges that word with the outcome options (<see cref="OneText" />).
    /// </summary>
    /// <exception cref="UsageException">The last word looks like a mistyped id, or no outcome is given.</exception>
    private static (string[] Refs, string Reason) CloseOutcome(string[] words, bool optionGiven,
        Func<string?, string?> text)
    {
        var typed = words.Length > 1 && !TaskRef().IsMatch(words[^1]) ? words[^1] : null;
        if (typed is not null && !optionGiven && MistypedId(typed, words[..^1]) is { } meant)
            throw new UsageException(
                $"'{typed}' looks like a mistyped task id: did you mean {meant}? Give the outcome in quotes with more words, or by --outcome");
        var reason = text(typed)
                     ?? throw new UsageException(
                         $"the outcome is required: aghub close {words[0]} \"what was done, with the commit, PR or path\" (or --outcome, --outcome-file)");
        return (typed is null ? words : words[..^1], reason);
    }

    private static string UnverifiableWarning(string reason, SetStatusReply reply, string scope)
    {
        var closed = reply.Tasks.Select(t => t.DisplayId).ToList();
        var one = closed.Count == 1;
        var note = $"aghub note {(one ? closed[0] : "<id>")} \"<commit or path>\"{scope}";
        return
            $"warning: the outcome \"{reason.Trim()}\" names no commit, PR, path or URL - a later reader cannot check it; "
            + (one ? $"add one: {note}" : $"add one per task: {note}, for {string.Join(", ", closed)}");
    }

    /// <summary>A closed task's acceptance lines, with the ask to state per item what was checked or dropped; never a refusal.</summary>
    private static string AcceptanceItems(string id, string acceptance, string scope)
    {
        return
            $"acceptance of {id} - state per item what was checked or dropped (aghub note {id} \"AC1 checked by ...; AC2 dropped: ...\"{scope}):\n"
            + string.Concat(acceptance.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)
                .Select(l => $"  {l}\n"));
    }

    /// <summary>
    ///     The id <paramref name="word" /> was mistyped from (<c>demo-</c>, or <c>DEMO3</c> after <c>DEMO-1</c>); null for anything
    ///     else, such as a one-word outcome or a commit hash.
    /// </summary>
    private static string? MistypedId(string word, string[] before)
    {
        if (MistypedRef().Match(word) is not { Success: true } m)
            return null;
        var key = m.Groups["key"].Value.ToUpperInvariant();
        var number = m.Groups["n"].Value;
        var keyed = before.Any(b => b.StartsWith(key + "-", StringComparison.OrdinalIgnoreCase));
        var shown = number.Length > 0 ? number : "<number>";
        return m.Groups["dash"].Length > 0 || (number.Length > 0 && keyed) ? $"{key}-{shown}" : null;
    }

    /// <summary>Each pattern here is linear; the timeout only caps a pathological input.</summary>
    private const int RegexTimeoutMs = 1000;

    [GeneratedRegex(@"^(?<key>[A-Za-z]+)(?<dash>-?)(?<n>\d*)$", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex MistypedRef();

    /// <summary>A short outcome with no commit hash, PR, path or URL gets a note, never a refusal.</summary>
    private static bool Unverifiable(string outcome)
    {
        return outcome.Trim().Length <= 20 && !Evidence().IsMatch(outcome);
    }

    /// <summary>A commit hash, PR number, task id, path or URL, or a file name with its extension.</summary>
    [GeneratedRegex(
        @"\b[0-9a-fA-F]{7,40}\b|\bPR\s*[#!]?\d+|[#!]\d+|\b[A-Za-z][A-Za-z0-9]*-\d+\b|[\\/]|\w\.[A-Za-z][A-Za-z0-9]{0,4}\b",
        RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex Evidence();
}
