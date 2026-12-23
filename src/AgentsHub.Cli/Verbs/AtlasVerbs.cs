using System.CommandLine;
using System.Globalization;
using AgentsHub.Contracts;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     <c>atlas &lt;question&gt; &lt;subject&gt;</c> (D86): the agents' map of the repositories and the Claude Code setup.
///     The subject is <c>kind:key</c>, the end of a key, or a label; the cwd's project decides which organisations are
///     seen.
/// </summary>
public static class AtlasVerbs
{
    private const int MaxLimit = 200;
    private static readonly string[] Questions = ["depends-on", "depended-on-by", "runs", "decisions"];

    /// <summary>How long <c>atlas refresh --wait</c> waits: a full source read takes as long as a push's write.</summary>
    public static readonly TimeSpan WaitDeadline = AtlasPushVerb.WriteDeadline;

    /// <summary>
    ///     <c>atlas refresh</c> (D169, D183): asks the hub to run its <c>atlas-refresh</c> now; any session of the owner's
    ///     user, the repository's git hooks call it. Exit 0 whether queued or already queued. No <c>--write</c>: the hooks
    ///     run unattended and the request writes nothing of the caller's. With <c>--wait</c>, a failed run exits 1.
    /// </summary>
    public static Command Refresh(Bind bind)
    {
        var wait = new Option<bool>("--wait")
        { Description = "Waits for the run to end and prints the generation it recorded" };
        var command = new Command("refresh",
            "Asks the hub to refresh the Atlas now (its commit dates; its sources on a hub that reads them itself); the hub's run writes at once")
        {
            wait
        };
        bind(command, false, async run =>
        {
            var waits = run.Value(wait);
            var reply = await run.Memory.AtlasRefreshAsync(
                new AtlasRefreshRequest { Envelope = run.ReadEnvelope(), Wait = waits },
                waits ? run.CallWithin(WaitDeadline) : run.Call);
            var exit = await run.PrintAsync(reply, () => (reply.Queued ? "queued\n" : "already queued\n") +
                                                         (!reply.Completed
                                                             ? ""
                                                             : reply.GenerationId > 0
                                                                 ? string.Create(CultureInfo.InvariantCulture,
                                                                     $"generation {reply.GenerationId}\n")
                                                                 : reply.Ok
                                                                     ? "no new generation: the run changed nothing\n"
                                                                     : ""));
            if (!reply.Completed || reply.Ok)
                return exit;
            await run.Error.WriteLineAsync(
                "error: the refresh run failed; its outcome is in the hub's job list (atlas-refresh)");
            return Exit.Refused;
        });
        return command;
    }

    public static Command Atlas(Bind bind)
    {
        var question = new Argument<string>("question")
        { Description = "depends-on, depended-on-by, runs or decisions" };
        question.AcceptOnlyFromAmong(Questions);
        var subject = new Argument<string>("subject")
        { Description = "kind:key (skill:brew, hook:Stop:guard), the end of a key (Tea.Cli.csproj) or a label" };
        var limit = new Option<int>("--limit")
        { Description = $"Rows to show, 1 to {MaxLimit} (default 30)", DefaultValueFactory = _ => 30 };
        limit.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() is var n && (n < 1 || n > MaxLimit))
                r.AddError($"--limit must be 1 to {MaxLimit}, not {n}");
        });
        var command = new Command("atlas",
            "The map of repositories and the Claude Code setup: what a node depends on, what depends on it, what it runs, which decisions its files cite")
        {
            question, subject, limit
        };
        command.Subcommands.Add(AtlasPushVerb.Push(bind));
        command.Subcommands.Add(Refresh(bind));
        command.Subcommands.Add(AtlasViewVerbs.ViewsCommand(bind));
        command.Subcommands.Add(AtlasViewVerbs.ViewCommand(bind));
        bind(command, false, async run =>
        {
            var request = new AtlasRequest
            {
                Envelope = run.ReadEnvelope(), Question = run.Value(question)!, Subject = run.Value(subject)!,
                Limit = run.Value(limit)
            };
            var reply = await run.Memory.AtlasAsync(request, run.Call);
            return await run.PrintAsync(reply, () =>
            {
                if (!reply.Truncated)
                    return reply.Text;
                var next = request.Limit < MaxLimit
                    ? $"aghub atlas {request.Question} {Invocation.Quote(request.Subject)} --limit {Math.Min(MaxLimit, request.Limit * 2).ToString(CultureInfo.InvariantCulture)}"
                    : $"{MaxLimit} is the maximum; ask about a narrower subject";
                return reply.Text + $"next: {next}\n";
            });
        });
        return command;
    }
}