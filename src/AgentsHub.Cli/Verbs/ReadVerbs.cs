using System.CommandLine;
using System.Globalization;
using AgentsHub.Contracts;
using Grpc.Core;

namespace AgentsHub.Cli.Verbs;

public static class ReadVerbs
{
    private const int MaxLimit = 200;
    private const int MaxFindLimit = 50;
    private const int MaxHistoryLimit = 100;
    private const int MinPackChars = 100, MaxPackChars = 20000, MaxBriefChars = 4000;

    private static readonly string[] LiveStatuses = ["open", "in_progress", "waiting", "deferred", "watch"];

    private static readonly string[] StatusChoices = [.. LiveStatuses, "done", "dropped", "decision", "all"];

    private static readonly string[] PackClasses = ["personal", "work", "public"];

    public static Command Ready(Bind bind)
    {
        var limit = Limit(10, MaxLimit);
        var command = new Command("ready", "Tasks of the cwd's project that nothing blocks, highest priority first")
            { limit };
        bind(command, false, async run =>
        {
            var reply = await run.Hub.ReadyAsync(
                new ReadyRequest { Envelope = run.ReadEnvelope(), Limit = run.Value(limit) }, run.Call);
            return await run.PrintAsync(reply, () =>
                Output.Ready(reply.Tasks)
                + More(reply.Tasks.Count, reply.Remaining, MaxLimit, n => $"aghub ready --limit {n}{run.Scope}",
                    $"aghub list --status open{run.Scope} pages through every open task"));
        });
        return command;
    }

    public static Command List(Bind bind)
    {
        var status = new Option<string>("--status")
        {
            Description = "A stored status, decision (needs-owner tasks not done or dropped) or all",
            DefaultValueFactory = _ => "open"
        };
        status.AcceptOnlyFromAmong(StatusChoices);
        var label = new Option<string>("--label") { Description = "Only tasks with this label" };
        var grep = new Option<string>("--grep")
        { Description = "Only tasks whose title or description contains this text" };
        var limit = Limit(50, MaxLimit);
        var after = new Option<long>("--after") { Description = "Start after this task number (paging)" };
        var afterId = new Option<long>("--after-id")
        {
            Description =
                "With --after: start after the task with this number and internal id (numbers repeat across projects)"
        };
        var command = new Command("list", "Tasks of the cwd's project (every project outside one), by number")
            { status, label, grep, limit, after, afterId };
        bind(command, false, async run =>
        {
            var s = run.Value(status)!;
            var request = new ListRequest
            {
                Envelope = run.ReadEnvelope(), Limit = run.Value(limit), AfterNumber = run.Value(after),
                AfterId = run.Value(afterId)
            };
            if (s == "decision")
            {
                // a "decision" (D45): the needs-owner label on a task that is not closed
                if (run.Given(label))
                    throw new UsageException("--status decision is the needs-owner label; drop --label");
                request.Statuses.Add(LiveStatuses);
                request.Label = "needs-owner";
            }
            else if (s != "all")
            {
                request.Statuses.Add(s);
            }

            if (run.Value(label) is { } l)
                request.Label = l;
            if (run.Value(grep) is { } g)
                request.Grep = g;
            var reply = await run.Hub.ListAsync(request, run.Call);
            return await run.PrintAsync(reply, () =>
            {
                var text = Output.Tasks(reply.Tasks);
                if (reply.Remaining == 0 || reply.Tasks.Count == 0)
                    return text;
                var next = $"aghub list --status {s}"
                           + (run.Given(label) ? $" --label {Invocation.Quote(run.Value(label)!)}" : "")
                           + (run.Given(grep) ? $" --grep {Invocation.Quote(run.Value(grep)!)}" : "")
                           + (run.Given(limit) ? $" --limit {run.Value(limit)}" : "")
                           + run.Scope
                           + $" --after {Invocation.Number(Output.NumberOf(reply.Tasks[^1].DisplayId))}"
                           + $" --after-id {Invocation.Number(reply.Tasks[^1].Id)}";
                return text + $"more: {reply.Remaining} not shown - {next}\n";
            });
        });
        return command;
    }

    public static Command Show(Bind bind)
    {
        var refs = Refs();
        var explain = new Option<bool>("--explain") { Description = "Add why each task is blocked" };
        var command = new Command("show", "Tasks with their notes and links") { refs, explain };
        bind(command, false, async run =>
        {
            var request = new ShowRequest { Envelope = run.ReadEnvelope(), Explain = run.Value(explain) };
            request.Refs.Add(run.Value(refs)!);
            var reply = await run.Hub.ShowAsync(request, run.Call);
            return await run.PrintAsync(reply, () => Output.Show(reply, run.Value(explain)));
        });
        return command;
    }

    /// <summary>
    ///     <c>find</c> over tasks and facts (D34). <c>--tasks-only</c>, and a hub without that search
    ///     (<c>Unimplemented</c>), use the full-text search over tasks (<c>Find</c>).
    /// </summary>
    public static Command Find(Bind bind)
    {
        var query = new Argument<string>("query")
        {
            Description = "What to look for, in tasks (titles, descriptions, notes), facts and past sessions' summaries"
        };
        var allProjects = new Option<bool>("--all-projects")
        { Description = "Search every project, not only the cwd's" };
        var tasksOnly = new Option<bool>("--tasks-only")
        { Description = "Tasks only, by the words of their text (no facts, no sessions)" };
        var org = new Option<string>("--org")
        {
            Description =
                "Facts of this organisation instead of the cwd's project (out of a project only personal facts are found)"
        };
        var limit = Limit(10, MaxFindLimit);
        var command = new Command("find", "Search tasks and facts, best match first")
            { query, allProjects, tasksOnly, org, limit };
        bind(command, false, async run =>
        {
            var q = run.Value(query)!;
            var all = run.Value(allProjects) ? " --all-projects" : "";
            var named = run.Value(org);
            var explicitTasks = run.Value(tasksOnly);
            if (explicitTasks && named is not null)
                throw new UsageException("--org searches facts; drop --tasks-only");
            if (!explicitTasks && await FindAllAsync(run, new FindAllRequest
            {
                Envelope = run.ReadEnvelope(), Query = q, AllProjects = run.Value(allProjects),
                Limit = run.Value(limit), Org = named ?? ""
            }, named is null) is { } reply)
            {
                var scope = named is null ? "" : $" --org {Invocation.Quote(named)}";
                return await run.PrintAsync(reply, () =>
                    Output.Hits(reply.Hits)
                    + More(reply.Hits.Count, reply.Remaining, MaxFindLimit,
                        n => $"aghub find {Invocation.Quote(q)}{all}{scope} --limit {n}{run.Scope}",
                        "narrow the query")
                    + (reply.VectorsUsed
                        ? ""
                        : $"note: no vectors were used{(reply.NoVectorsReason.Length > 0 ? $" ({reply.NoVectorsReason})" : "")}: hits come from full text and links; recency only orders hits of equal rank\n"));
            }

            var tasks = await run.Hub.FindAsync(new FindRequest
            {
                Envelope = run.ReadEnvelope(), Query = q, AllProjects = run.Value(allProjects), Limit = run.Value(limit)
            }, run.Call);
            var flag = explicitTasks ? " --tasks-only" : "";
            return await run.PrintAsync(tasks, () =>
                Output.Hits(tasks.Hits)
                + More(tasks.Hits.Count, tasks.Remaining, MaxFindLimit,
                    n => $"aghub find {Invocation.Quote(q)}{all}{flag} --limit {n}{run.Scope}",
                    "narrow the query"));
        });
        return command;
    }

    /// <summary>
    ///     <c>pack</c>: the facts for a brief - those it names (fact ids, task ids, file paths) with what the graph links to
    ///     them, then what find ranks for its text, each with its organisation's data class. Records nothing, so the same
    ///     brief gives the same pack.
    /// </summary>
    public static Command Pack(Bind bind)
    {
        var brief = new Option<string>("--for") { Description = "The brief file", Required = true };
        var dataClass = new Option<string>("--class")
        { Description = "Only facts of this data class: personal, work or public", Required = true };
        var budget = new Option<int>("--budget")
        { Description = $"The most characters the pack takes ({MinPackChars}-{MaxPackChars})", Required = true };
        var command = new Command("pack", "The facts for a brief within a budget, each with its data class")
            { brief, dataClass, budget };
        bind(command, false, async run =>
        {
            var c = run.Value(dataClass)!.Trim();
            if (!PackClasses.Contains(c, StringComparer.Ordinal))
                throw new UsageException($"--class is one of {string.Join(", ", PackClasses)}, not '{c}'");
            var n = run.Value(budget);
            if (n is < MinPackChars or > MaxPackChars)
                throw new UsageException($"--budget is {MinPackChars} to {MaxPackChars} characters, not {n}");
            var path = run.FullPath(run.Value(brief)!);
            string text;
            try
            {
                text = await File.ReadAllTextAsync(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new UsageException($"cannot read the brief {path}: {ex.Message}");
            }

            var request = new PackRequest
            {
                Envelope = run.ReadEnvelope(), Brief = text[..Math.Min(text.Length, MaxBriefChars)], DataClass = c,
                BudgetChars = n
            };
            var (tasks, paths, named) = HookCommand.Anchors(text, run.Cwd, run.Projects?.Keys());
            request.TaskIds.AddRange(tasks);
            request.Paths.AddRange(paths);
            request.FactRefs.AddRange(named);
            var reply = await run.Memory.PackAsync(request, run.Call);
            return await run.PrintAsync(reply, () => reply.Text.Length > 0
                ? reply.Text
                : "no facts for this brief" +
                  (c == "public"
                      ? ": no fact carries the class public (a fact's class is its organisation's)"
                      : "") + "\n");
        });
        return command;
    }

    /// <summary>The search over tasks and facts; null when the hub does not serve it and <paramref name="fallBack" /> allows the task search.</summary>
    private static async Task<FindAllReply?> FindAllAsync(Invocation run, FindAllRequest request, bool fallBack)
    {
        try
        {
            return await run.Memory.FindAllAsync(request, run.Call);
        }
        catch (RpcException ex) when (fallBack && ex.StatusCode == StatusCode.Unimplemented)
        {
            return null;
        }
    }

    public static Command History(Bind bind)
    {
        var id = new Argument<string>("id") { Description = "A task id: DEMO-12, or a bare number of the cwd's project" };
        var limit = Limit(20, MaxHistoryLimit);
        var before = new Option<long>("--before") { Description = "Start before this change's seq (paging)" };
        var command = new Command("history", "A task's changes, newest first, with who made each")
            { id, limit, before };
        bind(command, false, async run =>
        {
            var reply = await run.Hub.HistoryAsync(new HistoryRequest
            {
                Envelope = run.ReadEnvelope(), Ref = run.Value(id)!, Limit = run.Value(limit),
                BeforeSeq = run.Value(before)
            }, run.Call);
            return await run.PrintAsync(reply, () =>
            {
                var text = Output.History(reply);
                if (!reply.HasMore || reply.Entries.Count == 0)
                    return text;
                var next = $"aghub history {reply.DisplayId}" +
                           (run.Given(limit) ? $" --limit {run.Value(limit)}" : "") + run.Scope
                           + $" --before {Invocation.Number(reply.Entries[^1].Seq)}";
                var left = run.Given(before)
                    ? "older changes"
                    : string.Create(CultureInfo.InvariantCulture, $"{reply.Total - reply.Entries.Count}");
                return text + $"more: {left} not shown - {next}\n";
            });
        });
        return command;
    }

    public static Command Capsule(Bind bind)
    {
        var command = new Command("capsule", "The session capsule the cwd would get now (writes nothing)");
        bind(command, false, async run =>
        {
            var reply = await run.Hub.CapsuleAsync(new PeekCapsuleRequest { Envelope = run.ReadEnvelope() }, run.Call);
            return await run.PrintAsync(reply, () => reply.Text.EndsWith('\n') ? reply.Text : reply.Text + "\n");
        });
        return command;
    }

    public static Command Projects(Bind bind)
    {
        var command = new Command("projects", "Registered projects");
        bind(command, false, async run =>
        {
            var reply = await run.Hub.ProjectsAsync(new ProjectsRequest { Envelope = run.ReadEnvelope() }, run.Call);
            return await run.PrintAsync(reply, () => Output.Projects(reply.Projects));
        });
        return command;
    }

    internal static Argument<string[]> Refs()
    {
        return new Argument<string[]>("id")
        { Description = "Task ids: DEMO-12, or a bare number of the cwd's project", Arity = ArgumentArity.OneOrMore };
    }

    private static Option<int> Limit(int fallback, int max)
    {
        var limit = new Option<int>("--limit")
        { Description = $"Rows to show, 1 to {max} (default {fallback})", DefaultValueFactory = _ => fallback };
        limit.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() is var n && (n < 1 || n > max))
                r.AddError($"--limit must be 1 to {max}, not {n}");
        });
        return limit;
    }

    /// <summary>
    ///     The truncation line: rows left out, the total and the command that shows them, or <paramref name="atMaximum" />
    ///     when no limit fits them; empty when nothing was left out.
    /// </summary>
    private static string More(int shown, int remaining, int max, Func<int, string> next, string atMaximum)
    {
        if (remaining <= 0)
            return "";
        var total = shown + remaining;
        var head = string.Create(CultureInfo.InvariantCulture, $"more: {remaining} not shown ({total} in all) - ");
        return head +
               (total <= max
                   ? next(total)
                   : string.Create(CultureInfo.InvariantCulture, $"{max} is the maximum; {atMaximum}")) + "\n";
    }
}