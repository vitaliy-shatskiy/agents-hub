using System.Globalization;
using System.Text.Json;
using AgentsHub.Cli.Verbs;
using AgentsHub.Contracts;
using Google.Protobuf;
using Grpc.Core;

namespace AgentsHub.Cli.Queue;

/// <summary>
///     A write the hub could not receive goes to the <see cref="LocalQueue" />; after a successful call the
///     <see cref="ProjectCache" /> is refreshed and the hub is asked to replay a waiting queue.
/// </summary>
public static class OfflineWrites
{
    /// <summary>
    ///     Queues the write <paramref name="run" /> sent last, with the same idempotency key, and prints the placeholder or
    ///     rpc name.
    /// </summary>
    /// <returns>0 queued; 2 when the line is too large or the queue cannot be written.</returns>
    public static async Task<int> QueueAsync(Invocation run, LocalQueue queue, string rpc, IMessage request)
    {
        var envelopeField = request.Descriptor.FindFieldByName("envelope");
        var envelope = (Envelope)envelopeField.Accessor.GetValue(request);
        var key = envelope.IdempotencyKey;
        string? placeholder = null;
        try
        {
            if (request is AddRequest add)
            {
                var projectKey = add.ProjectKey.Length > 0 ? add.ProjectKey : run.Projects?.KeyFor(envelope.Cwd);
                placeholder = LocalQueue.Placeholder(projectKey, key);
                // a placeholder must name one task: another pending add holding it gets this one a new key
                while (queue.Mentions(placeholder))
                {
                    key = Guid.CreateVersion7().ToString();
                    placeholder = LocalQueue.Placeholder(projectKey, key);
                }
            }

            if (!queue.Append(new QueuedWrite(key, TimeProvider.System.GetUtcNow(), rpc, envelope, request, placeholder)))
            {
                await run.Error.WriteLineAsync("error: too large to queue; hub unavailable").ConfigureAwait(false);
                return Exit.CouldNotRun;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await run.Error
                .WriteLineAsync(
                    $"error: hub unavailable and the queue {queue.Directory} cannot be written: {ex.Message}")
                .ConfigureAwait(false);
            return Exit.CouldNotRun;
        }

        if (run.Json)
            await run.Out.WriteLineAsync(JsonSerializer.Serialize(new Dictionary<string, string?>
            { ["queued"] = rpc, ["placeholder"] = placeholder }))
                .ConfigureAwait(false);
        else
            await run.Out.WriteLineAsync($"queued: {placeholder ?? rpc} (hub unavailable)").ConfigureAwait(false);
        return Exit.Ok;
    }

    /// <summary>
    ///     After a run whose hub calls succeeded: records the directory -> project key pairs they revealed and, when queue
    ///     files wait,
    ///     asks the hub to replay them. Neither changes the run's outcome; a failure is a warning on stderr.
    /// </summary>
    public static async Task AfterSuccessAsync(Invocation run)
    {
        if (run.Succeeded.Count == 0)
            return;
        if (run.Projects is { } projects)
            try
            {
                projects.Record(run.Succeeded.SelectMany(c => Learned(c.Request, c.Reply)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await run.Error.WriteLineAsync($"warning: project cache {projects.Path} not updated: {ex.Message}")
                    .ConfigureAwait(false);
            }

        if (run.Queue is not { } queue || !queue.HasPending())
            return;
        try
        {
            var replay = await run.Hub
                .ReplayQueueAsync(new ReplayQueueRequest { Envelope = run.ReadEnvelope() }, run.Call)
                .ConfigureAwait(false);
            // a refused line is not retried: it waits in the side file with the hub's reason
            if (replay.Rejected > 0)
                await run.Error.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                        $"warning: {replay.Rejected} queued write{(replay.Rejected == 1 ? " was" : "s were")} not applied: the hub set {(replay.Rejected == 1 ? "it" : "them")} aside, each with its reason, in {Path.Combine(queue.Directory, "*.rejected.jsonl")}"))
                    .ConfigureAwait(false);
        }
        catch (RpcException ex)
        {
            await run.Error
                .WriteLineAsync(
                    $"warning: queued writes wait - the hub did not replay them ({ex.StatusCode}: {ex.Status.Detail})")
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     The directory -> key pairs a successful call proves: a registered repository, or the project the hub found for
    ///     the cwd.
    /// </summary>
    private static IEnumerable<(string, string)> Learned(IMessage request, IMessage reply)
    {
        return (request, reply) switch
        {
            (ProjectAddRequest r, _) when r.HasRepoPath => [(r.RepoPath, r.Key)],
            (RepoAddRequest r, _) => [(r.Path, r.ProjectKey)],
            (AddRequest { ProjectKey.Length: 0 } r, AddReply a) when r.Envelope is { Cwd.Length: > 0 } =>
                [(r.Envelope.Cwd, a.Task.ProjectKey)],
            (ReadyRequest { ProjectKey.Length: 0 } r, ReadyReply { Tasks.Count: > 0 } a) when r.Envelope is
            { Cwd.Length: > 0 } => [(r.Envelope.Cwd, a.Tasks[0].ProjectKey)],
            (PeekCapsuleRequest r, CapsuleReply { HasProjectKey: true } c) when r.Envelope is { Cwd.Length: > 0 } =>
                [(r.Envelope.Cwd, c.ProjectKey)],
            (SessionStartRequest r, CapsuleReply { HasProjectKey: true } c) when r.Envelope is { Cwd.Length: > 0 } =>
                [(r.Envelope.Cwd, c.ProjectKey)],
            _ => []
        };
    }
}