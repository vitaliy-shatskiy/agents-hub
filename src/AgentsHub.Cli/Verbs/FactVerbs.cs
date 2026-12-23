using System.CommandLine;
using System.Globalization;
using System.Text;
using AgentsHub.Contracts;
using AgentsHub.Formats;
using Grpc.Core;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     <c>fact add|update|retire|show|list</c> (D81). Each write is one rpc with one idempotency key, queued offline
///     while the hub is down, like the task writes.
/// </summary>
public static class FactVerbs
{
    private const int MaxLimit = 200;

    private static readonly string[] Types = ["user", "feedback", "project", "reference"];

    private static readonly string[] InstantFormats =
        ["yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm'Z'", "yyyy-MM-dd'T'HH:mm:ss'Z'"];

    /// <summary>A backfill over every live fact outlasts an ordinary call.</summary>
    private static readonly TimeSpan BackfillDeadline = TimeSpan.FromMinutes(5);

    public static Command Fact(Bind bind)
    {
        return new Command("fact", "Facts of the memory (spec 4.3): add, update, retire, show, list")
        {
            FactAdd(bind), FactUpdate(bind), FactRetire(bind), FactShow(bind), FactList(bind), FactBackfillChecks(bind)
        };
    }

    /// <summary>
    ///     One-off, hidden: a dry run prints the counts; <c>--write</c> applies (owner, elevated). Never queued: it is a
    ///     decision of the moment. A second run assigns nothing new.
    /// </summary>
    private static Command FactBackfillChecks(Bind bind)
    {
        var command = new Command("backfill-checks",
            "One-off: give live facts without a check the default one (one cited file: file-exists; one cited commit: git-ref-exists). "
            + "Prints the counts and the skipped by reason; a dry run without --write (the write: owner only)")
        {
            Hidden = true
        };
        bind(command, false, async run =>
        {
            var write = run.WriteFlag;
            var request = new BackfillChecksRequest
            { Envelope = write ? run.WriteEnvelope() : run.ReadEnvelope(), Write = write };
            BackfillChecksReply reply;
            try
            {
                reply = await run.Memory.BackfillChecksAsync(request, run.CallWithin(BackfillDeadline));
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.DeadlineExceeded && write)
            {
                await run.Error.WriteLineAsync(
                    $"error: the hub did not answer within {BackfillDeadline.TotalMinutes:0} min - the write may have been applied; run aghub fact backfill-checks to see what is left");
                return Exit.CouldNotRun;
            }

            return await run.PrintAsync(reply, () =>
                Toon.Fields("backfill_checks",
                [
                    ("written", reply.Written), ("facts", reply.Facts), ("file_exists", reply.FileExists),
                    ("git_ref_exists", reply.GitRefExists),
                    ("assigned", reply.Assigned)
                ])
                + Toon.Table("skipped", ["reason", "count"],
                    [.. reply.Skipped.Select(s => (IReadOnlyList<object?>)[s.Reason, s.Count])])
                + (write || reply.FileExists + reply.GitRefExists == 0
                    ? ""
                    : "next: aghub fact backfill-checks --write (owner only, from an elevated terminal)\n"));
        });
        return command;
    }

    private static Command FactAdd(Bind bind)
    {
        var text = new Option<string>("--text") { Description = "The fact, 1-3 lines" };
        var textFile = new Option<string>("--text-file") { Description = "--text read from a file" };
        var type = new Option<string>("--type")
        { Description = "user, feedback, project or reference", Required = true };
        type.AcceptOnlyFromAmong(Types);
        var why = new Option<string>("--why") { Description = "Why it holds, one line" };
        var how = new Option<string>("--how") { Description = "How to apply it, one line" };
        var kind = new Option<string>("--kind")
        {
            Description =
                "A finer kind, lower-kebab (D99); standing = a preference every session capsule that sees the fact shows first"
        };
        var card = new Option<string>("--card")
        { Description = "A card slug or real path the fact joins as its last fact (none: a fact in no file)" };
        var check = new Option<string>("--check")
        { Description = "A registered check: file-exists, file-contains, file-hash or git-ref-exists" };
        var checkArgs = new Option<string>("--check-args")
        { Description = "The check's JSON arguments, e.g. {\"path\":\"C:\\\\work\\\\x.cs\"}" };
        var project = new Option<string>("--project")
        {
            Description = "Project key (default: the cwd's project); beside --card it can only make the fact stricter"
        };
        var force = new Option<bool>("--force")
        {
            Description =
                "Add even when a live fact holds the same or nearly the same words (the duplicate check refuses it otherwise)"
        };
        var (triggerTool, triggerMatch) = TriggerOptions();
        var subagents = SubagentsOption();
        var expires =
            Expires(
                "From then on pushes and the capsule show the fact with check:, UTC: 2026-12-31 or 2026-12-31T14:30Z");
        var command = new Command("add",
            "Add a fact to the cwd's project, or to a card (the fact then takes the card's organisation); writes at once")
        {
            text, textFile, type, why, how, kind, card, check, checkArgs, project, force, triggerTool, triggerMatch,
            subagents, expires
        };
        bind(command, true, async run =>
        {
            var request = new FactAddRequest { Type = run.Value(type)!, Text = run.TextOrFile(text, textFile, true)! };
            if (string.IsNullOrWhiteSpace(request.Text))
                throw new UsageException("the fact text is empty");
            request.Why = run.Value(why) ?? "";
            request.HowToApply = run.Value(how) ?? "";
            request.Kind = run.Value(kind) ?? "";
            request.Card = run.Value(card) ?? "";
            request.CheckId = run.Value(check) ?? "";
            request.CheckArgs = run.Value(checkArgs) ?? "";
            request.ProjectKey = run.Value(project) ?? "";
            request.Force = run.Value(force);
            request.TriggerTool = run.Value(triggerTool) ?? "";
            request.TriggerMatch = run.Value(triggerMatch) ?? "";
            request.TriggerSubagents = run.Value(subagents);
            if (run.Value(expires) is { } e)
                request.ExpiresAt = ExpiryOf(e) ??
                                    throw new UsageException(
                                        $"--expires {e} is not an instant like 2026-12-31 or 2026-12-31T14:30Z");
            request.Envelope = run.WriteEnvelope();
            var reply = await run.Memory.FactAddAsync(request, run.Call);
            return await run.PrintAsync(reply, () => $"created: {reply.Fact.DisplayId}\n"
                                                     + (reply.NearCheckNotRun.Length > 0
                                                         ? $"the near-duplicate check did not run: {reply.NearCheckNotRun}\n"
                                                         : ""));
        });
        return command;
    }

    private static Command FactUpdate(Bind bind)
    {
        var id = FactId();
        var rev = new Option<long>("--rev")
        {
            Description = "The revision you read (fact show prints it); a newer one refuses the update", Required = true
        };
        var text = new Option<string>("--text") { Description = "New wording: the fact is superseded by a new one" };
        var why = new Option<string>("--why") { Description = "New why (\"\" clears it): supersedes too" };
        var how = new Option<string>("--how") { Description = "New how to apply (\"\" clears it): supersedes too" };
        var kind = new Option<string>("--kind")
        {
            Description =
                "New kind (\"\" clears it), changed in place; standing = shown first in every session capsule that sees the fact"
        };
        var check = new Option<string>("--check")
        { Description = "New registered check (\"\" clears it), changed in place" };
        var checkArgs = new Option<string>("--check-args") { Description = "The check's JSON arguments" };
        var (triggerTool, triggerMatch) = TriggerOptions();
        var subagents = SubagentsOption();
        var expires =
            Expires(
                "New expiry (\"\" clears it), changed in place: from then on pushes and the capsule show the fact with check:, UTC: 2026-12-31 or 2026-12-31T14:30Z");
        var command = new Command("update", "Change a fact at a known revision (writes at once)")
        {
            id, rev, text, why, how, kind, check, checkArgs, triggerTool, triggerMatch, subagents, expires
        };
        bind(command, true, async run =>
        {
            var fact = run.Value(id)!;
            var expected = run.Value(rev);
            var request = new FactUpdateRequest { Fact = fact, ExpectedRevision = expected };
            SetIfGiven(run.Value(text), t => request.Text = NewText(t));
            SetIfGiven(run.Value(why), w => request.Why = w);
            SetIfGiven(run.Value(how), h => request.HowToApply = h);
            SetIfGiven(run.Value(kind), k => request.Kind = k);
            SetIfGiven(run.Value(check), c => request.CheckId = c);
            SetIfGiven(run.Value(checkArgs), a => request.CheckArgs = a);
            SetIfGiven(run.Value(triggerTool), tt => request.TriggerTool = tt);
            SetIfGiven(run.Value(triggerMatch), tm => request.TriggerMatch = tm);
            if (run.Given(subagents))
                request.TriggerSubagents = run.Value(subagents);
            SetIfGiven(run.Value(expires), e => request.ExpiresAt = NewExpiry(e));
            if (!new Option[] { text, why, how, kind, check, checkArgs, triggerTool, triggerMatch, subagents, expires }
                    .Any(run.Given))
                throw new UsageException("nothing to update: give at least one field option");
            request.Envelope = run.WriteEnvelope();
            try
            {
                var reply = await run.Memory.FactUpdateAsync(request, run.Call);
                // new wording is a new fact that supersedes this one; other fields change in place
                return await run.PrintAsync(reply, () => string.Equals(reply.Fact.DisplayId, Canonical(fact), StringComparison.Ordinal)
                    ? $"updated: {reply.Fact.DisplayId} rev {reply.Fact.Revision}\n"
                    : $"updated: {Canonical(fact)} is superseded by {reply.Fact.DisplayId} rev {reply.Fact.Revision}\n");
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Aborted)
            {
                await run.Error.WriteLineAsync(
                    $"error: {Canonical(fact)} changed since rev {expected} - re-read with aghub fact show {Canonical(fact)}");
                return Exit.Refused;
            }
        });
        return command;
    }

    private static void SetIfGiven(string? value, Action<string> set)
    {
        if (value is not null)
            set(value);
    }

    private static string NewText(string text)
    {
        return string.IsNullOrWhiteSpace(text)
            ? throw new UsageException("--text cannot be empty; retire the fact instead")
            : text;
    }

    private static long NewExpiry(string expires)
    {
        return expires.Length == 0
            ? 0
            : ExpiryOf(expires) ?? throw new UsageException(
                $"--expires {expires} is not an instant like 2026-12-31 or 2026-12-31T14:30Z, or \"\" to clear it");
    }

    private static Command FactRetire(Bind bind)
    {
        var id = FactId();
        // --why: an alias for a common misuse
        var reason = new Option<string>("--reason", "--why")
        { Description = "Why it no longer holds (default: retired)" };
        var command =
            new Command("retire", "Retire a fact: it leaves its cards and stays in the history (writes at once)")
                { id, reason };
        bind(command, true, async run =>
        {
            var request = new FactRetireRequest
            { Envelope = run.WriteEnvelope(), Fact = run.Value(id)!, Reason = run.Value(reason) ?? "" };
            var reply = await run.Memory.FactRetireAsync(request, run.Call);
            return await run.PrintAsync(reply, () => $"retired: {Canonical(request.Fact)}\n");
        });
        return command;
    }

    private static Command FactShow(Bind bind)
    {
        var id = FactId();
        var asOf = new Option<string>("--as-of")
        { Description = "The fact as it was then, UTC: 2026-10-07 or 2026-10-07T14:30Z (from the change log)" };
        var org = new Option<string>("--org")
        {
            Description =
                "The fact's organisation, to show a fact the cwd's project does not see (out of a project only personal facts are shown)"
        };
        var command = new Command("show", "A fact with its cards and history fields") { id, asOf, org };
        bind(command, false, async run =>
        {
            var request = new FactShowRequest
            { Envelope = run.ReadEnvelope(), Fact = run.Value(id)!, Org = run.Value(org) ?? "" };
            if (run.Value(asOf) is { } at)
                request.AsOf = DateTimeOffset.TryParseExact(at, InstantFormats, CultureInfo.InvariantCulture,
                                   DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                                   out var instant) &&
                               instant.ToUnixTimeMilliseconds() > 0
                    ? instant.ToUnixTimeMilliseconds()
                    : throw new UsageException($"--as-of {at} is not an instant like 2026-10-07 or 2026-10-07T14:30Z");
            var reply = await run.Memory.FactShowAsync(request, run.Call);
            return await run.PrintAsync(reply, () => Show(reply.Fact));
        });
        return command;
    }

    private static Command FactList(Bind bind)
    {
        var project = new Option<string>("--project")
        {
            Description =
                "The facts this project sees (default: the cwd's project; out of a project only personal facts)"
        };
        var org = new Option<string>("--org")
        { Description = "Every fact of this organisation instead of a project's" };
        var type = new Option<string>("--type") { Description = "Only facts of this type" };
        type.AcceptOnlyFromAmong(Types);
        var stale = new Option<bool>("--stale") { Description = "Only stale facts" };
        var aged = new Option<bool>("--aged")
        {
            Description =
                "Only facts shown with check: by age (no citation, no check, unused for Memory:AgingDays plus the fact's own 0 to Memory:AgingSpreadDays days), past their expiry, or naming a fact superseded or retired since"
        };
        var retired = new Option<bool>("--retired") { Description = "Retired facts too" };
        var card = new Option<string>("--card") { Description = "Only facts of this card (slug or real path)" };
        var kind = new Option<string>("--kind") { Description = "Only facts of this kind, e.g. standing" };
        var limit = new Option<int>("--limit")
        { Description = $"Rows to show, 1 to {MaxLimit} (default 50)", DefaultValueFactory = _ => 50 };
        limit.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() is var n && (n < 1 || n > MaxLimit))
                r.AddError($"--limit must be 1 to {MaxLimit}, not {n}");
        });
        var after = new Option<string>("--after") { Description = "Start after this fact (paging): F-12" };
        var command = new Command("list", "Facts by id, bounded and paged")
            { project, org, type, stale, aged, retired, card, kind, limit, after };
        bind(command, false, async run =>
        {
            if (run.Given(project) && run.Given(org))
                throw new UsageException("name --project or --org, not both");
            var request = new FactListRequest
            {
                Envelope = run.ReadEnvelope(), ProjectKey = run.Value(project) ?? "", Org = run.Value(org) ?? "",
                Type = run.Value(type) ?? "", StaleOnly = run.Value(stale),
                IncludeRetired = run.Value(retired), Card = run.Value(card) ?? "", Kind = run.Value(kind) ?? "",
                Limit = run.Value(limit), Aged = run.Value(aged)
            };
            if (run.Value(after) is { } a)
                request.AfterId = IdOf(a) ?? throw new UsageException($"--after {a} is not a fact id like F-12");
            var reply = await run.Memory.FactListAsync(request, run.Call);
            return await run.PrintAsync(reply, () =>
            {
                var cut = new Lists.Cutter("aghub fact show <id>");
                var text = Toon.Table("facts", ["id", "org", "type", "stale", "text"],
                [
                    .. reply.Facts.Select(f => (IReadOnlyList<object?>)
                        [f.DisplayId, f.Org, f.Type, f.IsStale, cut.Cell(OneLine(f.Text))])
                ]);
                if (reply.Remaining > 0 && reply.Facts.Count > 0)
                {
                    var next = NextPage(run, [project, org, type, card, kind], [stale, aged, retired], limit,
                        reply.Facts[^1].DisplayId);
                    text += string.Create(CultureInfo.InvariantCulture,
                        $"more: {reply.Remaining} not shown - {next}\n");
                }

                return text + cut.Note;
            });
        });
        return command;
    }

    private static StringBuilder NextPage(Invocation run, Option<string>[] values, Option<bool>[] flags,
        Option<int> limit, string lastId)
    {
        var next = new StringBuilder("aghub fact list");
        foreach (var option in values)
            if (run.Value(option) is { } value)
                next.Append(' ').Append(option.Name).Append(' ').Append(Invocation.Quote(value));
        foreach (var flag in flags.Where(f => run.Value(f)))
            next.Append(' ').Append(flag.Name);
        if (run.Given(limit))
            next.Append(CultureInfo.InvariantCulture, $" --limit {run.Value(limit)}");
        return next.Append(" --after ").Append(lastId);
    }

    internal static string Show(FactInfo f)
    {
        // (shown, key, value) in print order: a row not shown is left out
        (bool Shown, string Key, object? Value)[] rows =
        [
            (true, "id", f.DisplayId), (true, "type", f.Type), (f.Kind.Length > 0, "kind", f.Kind),
            (true, "text", f.Text), (f.Why.Length > 0, "why", f.Why), (f.HowToApply.Length > 0, "how", f.HowToApply),
            (true, "org", f.Org), (f.ProjectKey.Length > 0, "project", f.ProjectKey), (true, "rev", f.Revision),
            (true, "valid_from", Instant(f.ValidFrom)), (f.HasValidTo, "valid_to", Instant(f.ValidTo)),
            (f.RetireReason.Length > 0, "retired", f.RetireReason),
            (f.HasMergedIntoId, "merged_into", "F-" + Invocation.Number(f.MergedIntoId)),
            (f.HasSupersedesId, "supersedes", "F-" + Invocation.Number(f.SupersedesId)),
            (true, "source", f.SourceRef.Length > 0 ? $"{f.SourceKind}:{f.SourceRef}" : f.SourceKind),
            (f.IsStale, "stale", StaleValue(f)), (f.HasVerifiedAt, "verified", Instant(f.VerifiedAt)),
            (f.CheckId.Length > 0, "check", f.CheckArgs.Length > 0 ? $"{f.CheckId} {f.CheckArgs}" : f.CheckId),
            (f.TriggerTool.Length > 0, "trigger", $"{f.TriggerTool} {f.TriggerMatch}"),
            (f.TriggerSubagents, "trigger_subagents", true), (f.HasExpiresAt, "expires", Instant(f.ExpiresAt)),
            (f.HasAgedSince, "aged_since", Instant(f.AgedSince)),
            (f.SourceChanged.Length > 0, "source_changed", f.SourceChanged)
        ];
        List<(string, object?)> fields = [.. rows.Where(r => r.Shown).Select(r => (r.Key, r.Value))];
        return Toon.Fields("fact", fields)
               + Lists.Column("cards", "card", f.Cards, $"aghub fact show {f.DisplayId} --json");
    }

    private static object StaleValue(FactInfo f)
    {
        if (f.StaleReason.Length > 0)
            return f.StaleReason;
        return true;
    }

    private static Argument<string> FactId()
    {
        return new Argument<string>("id") { Description = "Fact id: F-12" };
    }

    private static (Option<string> Tool, Option<string> Match) TriggerOptions()
    {
        return (
            new Option<string>("--trigger-tool")
            {
                Description =
                    "Rule trigger (owner only): the tools it fires on, names separated by | (Bash|PowerShell), * as a glob; \"\" on update clears the trigger"
            },
            new Option<string>("--trigger-match")
            {
                Description =
                    "Rule trigger (owner only): a regex over the call's governed arguments (Bash/PowerShell command, Grep/Glob pattern and path, Read/Edit/Write file_path, Agent type and prompt); case ignored, no lookaround"
            });
    }

    private static Option<bool> SubagentsOption()
    {
        return new Option<bool>("--trigger-subagents")
        {
            Description =
                "Rule trigger (owner only): fire in subagents too, once per subagent (default: the main session only); --trigger-subagents false on update turns it off"
        };
    }

    private static Option<string> Expires(string description)
    {
        return new Option<string>("--expires") { Description = description };
    }

    /// <summary>
    ///     An <see cref="InstantFormats" /> instant in Unix ms; null when it is not one, or is not after 1970 (0 is
    ///     "none" on the wire).
    /// </summary>
    private static long? ExpiryOf(string text)
    {
        return DateTimeOffset.TryParseExact(text, InstantFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var at) && at.ToUnixTimeMilliseconds() is var ms and > 0
            ? ms
            : null;
    }

    private static string Canonical(string typed)
    {
        return typed.StartsWith("f-", StringComparison.Ordinal) ? "F-" + typed[2..] : typed;
    }

    private static long? IdOf(string text)
    {
        return Canonical(text) is var c && c.StartsWith("F-", StringComparison.Ordinal)
                                        && long.TryParse(c.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture,
                                            out var n) && n > 0
            ? n
            : null;
    }

    private static string OneLine(string text)
    {
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", " / ", StringComparison.Ordinal);
    }

    private static DateTimeOffset Instant(long unixMs)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(unixMs);
    }
}