using System.CommandLine;
using AgentsHub.Contracts;
using Grpc.Core;

namespace AgentsHub.Cli.Verbs;

/// <summary><c>aghub reopen</c>: a done or dropped task back to open, the reason as a note.</summary>
public static partial class WriteVerbs
{
    private static readonly string[] ClosedStatuses = ["done", "dropped"];

    public static Command Reopen(Bind bind)
    {
        var id = new Argument<string>("id") { Description = "Task id: DEMO-12, or a bare number of the cwd's project" };
        var positional = new Argument<string>("reason")
        { Description = "Why it is reopened (or --reason)", Arity = ArgumentArity.ZeroOrOne };
        var reason = new Option<string>("--reason") { Description = "Why it is reopened; written as a note" };
        var command = new Command("reopen",
                "Reopen a done or dropped task, the reason as a note (writes at once; refused when the task is not closed or changed since it was read)")
            { id, positional, reason };
        bind(command, true, async run =>
        {
            var typed = run.Value(id)!;
            var why = OneText("reason", run.Value(positional), run.Value(reason))
                      ?? throw new UsageException(
                          $"the reason is required: aghub reopen {typed} \"why\" (or --reason)");
            if (string.IsNullOrWhiteSpace(why))
                throw new UsageException("the reason is empty");
            var show = new ShowRequest { Envelope = run.ReadEnvelope() };
            show.Refs.Add(typed);
            if ((await run.Hub.ShowAsync(show, run.Call)).Items is not [{ Task: { } task }])
            {
                await run.Error.WriteLineAsync($"error: no task {typed}");
                return Exit.Refused;
            }

            if (!ClosedStatuses.Contains(task.Status, StringComparer.Ordinal))
            {
                await run.Error.WriteLineAsync($"error: {task.DisplayId} is {task.Status}, not closed - nothing to reopen");
                return Exit.Refused;
            }

            // sent with the revision read, so a task changed in between is refused
            var request = new SetStatusRequest
            {
                Status = "open", Note = $"reopened: {why}", ExpectedRevision = task.Revision,
                Envelope = run.WriteEnvelope()
            };
            request.Refs.Add(task.DisplayId);
            try
            {
                var reply = await run.Hub.SetStatusAsync(request, run.Call);
                return await run.PrintAsync(reply, () => $"reopened: {reply.Tasks.Single().DisplayId}\n");
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Aborted)
            {
                await run.Error.WriteLineAsync(
                    $"error: {task.DisplayId} changed since rev {task.Revision} - re-read with aghub show {task.DisplayId}");
                return Exit.Refused;
            }
        });
        return command;
    }
}
