using System.CommandLine;
using System.Globalization;
using System.Text.RegularExpressions;
using AgentsHub.Cli.Import;
using AgentsHub.Contracts;
using Grpc.Core;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     Verbs that write; each write is one rpc with its own idempotency key. Two-step forms (D45, D76), kept for
///     older scripts, print the request and write only with <c>--write</c>: <c>add</c> with <c>--item</c>,
///     <c>--item-file</c> or <c>--context</c>, and <c>add</c>, <c>note</c> or <c>close</c> with <c>--stage</c> or
///     <c>--docs</c>.
/// </summary>
public static partial class WriteVerbs
{
    private static readonly string[] Priorities = ["P0", "P1", "P2", "P3", "P4"];
    private static readonly string[] Sizes = ["XS", "S", "M", "L"];

    public static Command Add(Bind bind)
    {
        var positional = new Argument<string>("title")
        { Description = "The title (or --title)", Arity = ArgumentArity.ZeroOrOne };
        var title = new Option<string>("--title") { Description = "The title (writes at once)" };
        var item = new Option<string>("--item")
        { Description = "The whole task as one text, its first sentence the title (a dry run without --write)" };
        var itemFile = new Option<string>("--item-file") { Description = "--item read from a file" };
        var type = new Option<string>("--type") { Description = "Task type (default Task)" };
        var priority = Choice("--p", "Priority P0-P4 (default P2)", Priorities);
        var size = Choice("--size", "Size XS, S, M or L", Sizes);
        var context = new Option<string>("--context")
        { Description = "Written as the note 'context: <text>' (a dry run without --write)" };
        // --body: an alias for a common misuse
        var desc = new Option<string>("--desc", "--body") { Description = "The description" };
        var descFile = new Option<string>("--text-file", "--desc-file") { Description = "--desc read from a file" };
        var labels = new Option<string[]>("--label") { Description = "A label; repeat for more" };
        var force = new Option<bool>("--force")
        {
            Description =
                "Add even when a live task of the project nearly repeats it (an agent's add is refused otherwise)"
        };
        var from = new Option<string>("--from")
        {
            Description =
                "The task this one was found from (a discovered-from link; default: the in-progress task this session claims)"
        };
        var acceptance = new Option<string>("--acceptance")
        {
            Description =
                "Acceptance criteria, one per line (\"AC1: WHEN ... SHALL ... check: ...\"); required for P0 and P1"
        };
        var command = new Command("add",
            "Create a task in the cwd's project (the title or --title writes at once; --item, --context, --stage or --docs without --write is a dry run)")
        {
            positional, title, item, itemFile, type, priority, size, context, desc, descFile, labels, force, from,
            acceptance
        };
        bind(command, true, async run =>
        {
            var text = run.TextOrFile(item, itemFile, false);
            var description = run.TextOrFile(desc, descFile, false);
            var request = new AddRequest
            { Title = AddTitle(run.Value(positional), run.Value(title), text, description) };
            IfGiven(run.Value(type), v => request.Type = v);
            IfGiven(run.Value(priority), v => request.Priority = v);
            IfGiven(run.Value(size), v => request.Size = v);
            IfGiven(text ?? description, v => request.Description = v);
            request.Labels.Add(run.Value(labels) ?? []);
            IfGiven(run.Value(context), v => request.Notes.Add($"context: {v}"));
            request.Force = run.Value(force);
            IfGiven(run.Value(from), v => request.DiscoveredFrom = v);
            IfGiven(run.Value(acceptance), v => request.Acceptance = v);
            return await run.WriteAsync(run.AliasMode(item, itemFile, context), "Add", request, async () =>
            {
                request.Envelope = run.WriteEnvelope();
                var reply = await run.Hub.AddAsync(request, run.Call);
                // an older hub ignores the acceptance field and stores the task without it: say so; stdout stays the bare id
                if (request.HasAcceptance && string.IsNullOrEmpty(reply.Task.Acceptance))
                    await run.Error.WriteAsync(
                        $"warning: the hub did not store the acceptance of {reply.Task.DisplayId} (an older hub); "
                        + $"set it with aghub update {reply.Task.DisplayId} --rev <rev> --acceptance \"...\"\n");
                return await run.PrintAsync(reply, () => Created(reply));
            });
        });
        return command;
    }

    /// <summary>The title of an add: exactly one of the positional title, <c>--title</c> or the item text (its first sentence).</summary>
    /// <exception cref="UsageException">None or several given, one blank, or <c>--desc</c> beside the item.</exception>
    private static string AddTitle(string? typed, string? title, string? text, string? description)
    {
        if (typed is not null && string.IsNullOrWhiteSpace(typed))
            throw new UsageException("the title is empty");
        if (new[] { typed, title, text }.Count(s => s is not null) != 1)
            throw new UsageException("give exactly one of a title, --title, --item, --item-file");
        if (text is not null && description is not null)
            throw new UsageException("--item is the description already; drop --desc");
        if (text is not null && string.IsNullOrWhiteSpace(text))
            throw new UsageException("the item text is empty");
        // exactly one of the three is non-null (checked above)
        return typed ?? title ?? BacklogMapper.TitleOf(text!, 0);
    }

    private static string Created(AddReply reply)
    {
        var lines = new List<string> { $"created: {reply.Task.DisplayId}" };
        if (reply.DiscoveredFrom.Length > 0)
            lines.Add($"discovered from: {reply.DiscoveredFrom}");
        if (reply.NearCheckNotRun.Length > 0)
            lines.Add($"the near-duplicate check did not run: {reply.NearCheckNotRun}");
        if (reply.NearCheckUnchecked.Length > 0)
            lines.Add($"the near-duplicate check: {reply.NearCheckUnchecked}");
        return string.Concat(lines.Select(l => l + "\n"));
    }

    private static void IfGiven(string? value, Action<string> set)
    {
        if (value is not null)
            set(value);
    }

    public static Command Update(Bind bind)
    {
        var id = new Argument<string>("id") { Description = "Task id: DEMO-12, or a bare number of the cwd's project" };
        var rev = new Option<long>("--rev")
        {
            Description =
                "The revision you read (show prints it); a newer one refuses the update. Optional for --acceptance or --acceptance-file alone: the current one is read"
        };
        var title = new Option<string>("--title");
        var type = new Option<string>("--type");
        var priority = Choice("--p", "Priority P0-P4", Priorities);
        var size = Choice("--size", "Size XS, S, M or L", Sizes);
        var hours = new Option<string>("--hours") { Description = "Estimated hours, e.g. 1.5" };
        var desc = new Option<string>("--desc");
        var design = new Option<string>("--design");
        var acceptance = new Option<string>("--acceptance");
        var acceptanceFile = new Option<string>("--acceptance-file")
        { Description = "--acceptance read from a file (UTF-8; CRLF sent as LF)" };
        var defer = new Option<string>("--defer") { Description = "Hidden from ready until YYYY-MM-DD (UTC)" };
        var due = new Option<string>("--due") { Description = "Due YYYY-MM-DD (UTC)" };
        var command = new Command("update", "Change fields of a task at a known revision (writes at once)")
        {
            id, rev, title, type, priority, size, hours, desc, design, acceptance, acceptanceFile, defer, due
        };
        bind(command, true, async run =>
        {
            var task = run.Value(id)!;
            var others = new Option[] { title, type, priority, size, hours, desc, design, defer, due };
            var criteria = run.TextOrFile(acceptance, acceptanceFile, false);
            // a file saved on Windows carries CRLF; inline text is sent as typed
            if (run.Given(acceptanceFile))
                criteria = criteria?.Replace("\r\n", "\n", StringComparison.Ordinal);
            if (criteria is null && !others.Any(run.Given))
                throw new UsageException("nothing to update: give at least one field option");
            if (!run.Given(rev) && others.Any(run.Given))
                throw new UsageException("--rev is required (aghub show prints it); only --acceptance or --acceptance-file alone may omit it");
            var read = run.Given(rev) ? run.Value(rev) : await RevisionReadNowAsync(run, task);
            if (read is not { } expected)
            {
                await run.Error.WriteLineAsync($"error: no task {task}");
                return Exit.Refused;
            }

            var request = new UpdateRequest { Ref = task, ExpectedRevision = expected };
            IfGiven(criteria, v => request.Acceptance = v);
            IfGiven(run.Value(title), v => request.Title = v);
            IfGiven(run.Value(type), v => request.Type = v);
            IfGiven(run.Value(priority), v => request.Priority = v);
            IfGiven(run.Value(size), v => request.Size = v);
            IfGiven(run.Value(hours), v => request.Hours = Hours(v));
            IfGiven(run.Value(desc), v => request.Description = v);
            IfGiven(run.Value(design), v => request.Design = v);
            IfGiven(run.Value(defer), v => request.DeferUntil = Date(defer.Name, v).ToUnixTimeMilliseconds());
            IfGiven(run.Value(due), v => request.DueAt = Date(due.Name, v).ToUnixTimeMilliseconds());
            request.Envelope = run.WriteEnvelope();
            try
            {
                var reply = await run.Hub.UpdateAsync(request, run.Call);
                return await run.PrintAsync(reply,
                    () => $"updated: {reply.Task.DisplayId} rev {reply.Task.Revision}\n");
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Aborted)
            {
                var shown = await CanonicalIdAsync(run, task);
                await run.Error.WriteLineAsync(
                    $"error: {shown} changed since rev {expected} - re-read with aghub show {shown}");
                return Exit.Refused;
            }
        });
        return command;
    }

    private static string Hours(string hours)
    {
        return decimal.TryParse(hours, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)
            ? hours
            : throw new UsageException($"--hours {hours} is not a number like 1.5");
    }

    /// <summary>
    ///     The task's revision read now, for an acceptance edit without <c>--rev</c>: the write still carries it, so a change
    ///     in between is refused. The replaced acceptance is named on stderr. Null when the hub shows no such task.
    /// </summary>
    private static async Task<long?> RevisionReadNowAsync(Invocation run, string typed)
    {
        var request = new ShowRequest { Envelope = run.ReadEnvelope() };
        request.Refs.Add(typed);
        var reply = await run.Hub.ShowAsync(request, run.Call);
        if (reply.Items is not [{ Task: { } task }])
            return null;
        var first = task.Acceptance.Split('\n')[0].TrimEnd('\r');
        await run.Error.WriteLineAsync(
            $"replacing acceptance at rev {task.Revision}: {(first.Length > 0 ? first : "(none)")}");
        return task.Revision;
    }

    /// <summary>The hub's display id of <paramref name="typed" />; the id as typed when the hub cannot say.</summary>
    private static async Task<string> CanonicalIdAsync(Invocation run, string typed)
    {
        try
        {
            var request = new ShowRequest { Envelope = run.ReadEnvelope() };
            request.Refs.Add(typed);
            var reply = await run.Hub.ShowAsync(request, run.Call);
            return reply.Items is [{ Task.DisplayId: { Length: > 0 } id }, ..] ? id : typed;
        }
        catch (RpcException)
        {
            return typed;
        }
    }

    public static Command Note(Bind bind)
    {
        var ids = ReadVerbs.Refs();
        var text = new Option<string>("--text") { Description = "The note" };
        var textFile = new Option<string>("--text-file") { Description = "The note read from a file" };
        var command =
            new Command("note",
                    "Add a note to tasks, one write per task (writes at once; --stage or --docs without --write is a dry run). The note: the last word when it is no task id, or --text, --text-file")
                { ids, text, textFile };
        bind(command, true, async run =>
        {
            var words = run.Value(ids)!;
            // read as close reads its outcome, so a second id is never written as the note
            var typed = words.Length > 1 && !TaskRef().IsMatch(words[^1]) ? words[^1] : null;
            var note = OneText("note", typed, run.TextOrFile(text, textFile, false))
                       ?? throw new UsageException(
                           $"the note is required: aghub note {words[0]} \"text\" (or --text, --text-file)");
            var tasks = typed is null ? words : words[..^1];
            // all or none on a missing id: every id is read before the first write
            if (tasks.Length > 1)
            {
                var show = new ShowRequest { Envelope = run.ReadEnvelope() };
                show.Refs.Add(tasks);
                await run.Hub.ShowAsync(show, run.Call);
            }

            foreach (var task in tasks)
            {
                var request = new NoteRequest { Ref = task, Text = note };
                await run.WriteAsync(run.AliasMode(), "Note", request, async () =>
                {
                    request.Envelope = run.WriteEnvelope();
                    var reply = await run.Hub.NoteAsync(request, run.Call);
                    return await run.PrintAsync(reply, () => $"noted: {reply.DisplayId}\n");
                });
            }

            return Exit.Ok;
        });
        return command;
    }

    public static Command Claim(Bind bind, bool release)
    {
        var id = new Argument<string>("id") { Description = "Task id: DEMO-12, or a bare number of the cwd's project" };
        var force = new Option<bool>("--force")
        { Description = release ? "Release someone else's claim" : "Take over someone else's claim" };
        var command = release
            ? new Command("release", "Drop the claim on a task (writes at once)") { id, force }
            : new Command("claim", "Claim a task for this session and set it in progress (writes at once)")
                { id, force };
        bind(command, true, async run =>
        {
            var envelope = run.WriteEnvelope();
            if (release)
            {
                var released = await run.Hub.ReleaseAsync(
                    new ReleaseRequest { Envelope = envelope, Ref = run.Value(id)!, Force = run.Value(force) },
                    run.Call);
                return await run.PrintAsync(released, () => $"released: {released.Task.DisplayId}\n");
            }

            var claimed = await run.Hub.ClaimAsync(
                new ClaimRequest { Envelope = envelope, Ref = run.Value(id)!, Force = run.Value(force) }, run.Call);
            return await run.PrintAsync(claimed, () => $"claimed: {claimed.Task.DisplayId}\n");
        });
        return command;
    }

    /// <summary>Adds or removes a label; the hub logs it as a label change.</summary>
    public static Command Label(Bind bind)
    {
        var id = new Argument<string>("id") { Description = "Task id: DEMO-12, or a bare number of the cwd's project" };
        var label = new Argument<string>("label") { Description = "The label, e.g. needs-owner" };
        var remove = new Option<bool>("--remove") { Description = "Remove the label instead of adding it" };
        var command = new Command("label",
                "Add a label to a task, or remove it with --remove (writes at once; removing needs-owner: owner only, from an elevated terminal)")
            { id, label, remove };
        bind(command, true, async run =>
        {
            var request = new LabelRequest
            {
                Envelope = run.WriteEnvelope(), Ref = run.Value(id)!, Label = run.Value(label)!,
                Present = !run.Value(remove)
            };
            var reply = await run.Hub.LabelAsync(request, run.Call);
            return await run.PrintAsync(reply, () => request.Present
                ? $"label added: {request.Label} to {request.Ref}\n"
                : $"label removed: {request.Label} from {request.Ref}\n");
        });
        return command;
    }

    /// <summary>A text given as a positional word or by its option: at most once, never blank; null when neither.</summary>
    private static string? OneText(string what, string? positional, string? option)
    {
        if (positional is not null && option is not null)
            throw new UsageException($"give the {what} once: as a word or by its option, not both");
        if (positional is not null && string.IsNullOrWhiteSpace(positional))
            throw new UsageException($"the {what} is empty");
        return positional ?? option;
    }

    /// <summary>A task id as the hub reads it: DEMO-12, demo-12, #12 or a bare number.</summary>
    [GeneratedRegex(@"^#?(?:[A-Za-z][A-Za-z0-9]*-)?\d+$", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex TaskRef();

    public static Command Link(Bind bind)
    {
        var parts = new Argument<string[]>("link")
        { Description = "<from> <type> <to>, e.g. DEMO-1 blocks DEMO-2", Arity = new ArgumentArity(0, 3) };
        var remove = new Option<long?>("--remove") { Description = "Remove the link with this id (show lists them)" };
        var command = new Command("link", "Link two tasks, or remove a link (writes at once)") { parts, remove };
        bind(command, true, async run =>
        {
            var p = run.Value(parts) ?? [];
            if (run.Value(remove) is { } linkId)
            {
                if (p.Length > 0)
                    throw new UsageException("--remove takes no <from> <type> <to>");
                var unlinked =
                    await run.Hub.UnlinkAsync(new UnlinkRequest { Envelope = run.WriteEnvelope(), LinkId = linkId },
                        run.Call);
                return await run.PrintAsync(unlinked, () => $"unlinked: link {linkId}\n");
            }

            if (p.Length != 3)
                throw new UsageException("link needs <from> <type> <to>, or --remove <linkId>");
            var linked =
                await run.Hub.LinkAsync(
                    new LinkRequest { Envelope = run.WriteEnvelope(), From = p[0], Type = p[1], To = p[2] }, run.Call);
            return await run.PrintAsync(linked,
                () => $"linked: {linked.From} {p[1]} {linked.To} (link {linked.LinkId})\n");
        });
        return command;
    }

    public static Command RepairBlocked(Bind bind)
    {
        var command = new Command("repair-blocked",
            "Recompute every task's blocked flag from its links (writes at once)");
        bind(command, true, async run =>
        {
            var reply = await run.Hub.RepairBlockedAsync(new RepairBlockedRequest { Envelope = run.WriteEnvelope() },
                run.Call);
            return await run.PrintAsync(reply, () => $"repaired: {reply.Changed}\n");
        });
        return command;
    }

    private static Option<string> Choice(string name, string description, string[] values)
    {
        var option = new Option<string>(name) { Description = description };
        option.AcceptOnlyFromAmong(values);
        return option;
    }

    /// <summary>A <c>YYYY-MM-DD</c> date as 00:00 UTC.</summary>
    private static DateTimeOffset Date(string option, string text)
    {
        return DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? new DateTimeOffset(d, TimeSpan.Zero)
            : throw new UsageException($"{option} {text} is not a date like 2026-10-06");
    }
}
