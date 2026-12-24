using System.Globalization;
using System.Text;
using AgentsHub.Atlas;
using AgentsHub.Contracts;
using Grpc.Core;

namespace AgentsHub.Cli.Verbs;

// What atlas push sends and prints: the view counts, the dry run, the write.
public static partial class AtlasPushVerb
{
    private const int Listed = 20;

    /// <summary>The recorded generation in local time; a hub without generations says none.</summary>
    public static string GenerationLine(AtlasPushReply reply, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(reply);
        ArgumentNullException.ThrowIfNull(zone);
        if (reply.GenerationId == 0)
            return "generation: none recorded (a hub from before generations)";
        var at = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(reply.GeneratedUnixMs), zone);
        return string.Create(CultureInfo.InvariantCulture, $"generation {reply.GenerationId} at {at:dd.MM.yyyy HH:mm}");
    }

    private static async Task<int> PrintViewCountsAsync(Invocation run, Prepared push)
    {
        await run.Out.WriteLineAsync(AtlasViewCounts.Json(push.Snapshot).ReplaceLineEndings("\n"));
        return push.Clean ? Exit.Ok : Exit.Refused;
    }

    private static async Task<int> PreviewAsync(Invocation run, Prepared push)
    {
        var text = new StringBuilder();
        text.Append("DRY RUN, nothing sent: atlas push - add --write\n").Append("counts: ").Append(push.Counts())
            .Append('\n')
            .Append(CultureInfo.InvariantCulture,
                $"would replace {push.Snapshot.Slots.Count(s => !s.Keep)} slots; the hub holds {push.Plan.AtlasEdges} Atlas edges now\n");
        if (OverCap(push.Request) is { } over)
            text.Append("over the cap: --write refuses it: ").Append(over).Append('\n');
        Lists(text, push, []);
        await run.PrintAsync(push.Plan, text.ToString);
        return push.Clean ? Exit.Ok : Exit.Refused;
    }

    private static async Task<int> WriteAsync(Invocation run, Prepared push)
    {
        if (OverCap(push.Request) is { } refused)
            throw new UsageException(refused);
        if (HubTooOld(push.Snapshot, push.Plan) is { } old)
            throw new UsageException(old);
        AtlasPushReply reply;
        try
        {
            reply = await run.Memory.AtlasPushAsync(push.Request, run.CallWithin(WriteDeadline));
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.DeadlineExceeded or StatusCode.Unavailable)
        {
            await run.Error.WriteLineAsync(Unanswered(ex));
            return Exit.CouldNotRun;
        }

        var text = new StringBuilder();
        text.Append("atlas push: written\n").Append("counts: ").Append(push.Counts()).Append('\n')
            .Append(CultureInfo.InvariantCulture,
                $"written: {reply.Slots} slots, +{reply.EdgesAdded}/-{reply.EdgesRemoved} edges, {reply.SlotsDropped} slots dropped\n")
            .Append(GenerationLine(reply, TimeZoneInfo.Local)).Append('\n');
        Lists(text, push, reply.Errors);
        await run.PrintAsync(reply, text.ToString);
        return push.Clean && reply.Errors.Count == 0 ? Exit.Ok : Exit.Refused;
    }

    // a push is registered as a read (never queued offline), so the read's "within 5 s" message would be wrong
    private static string Unanswered(RpcException ex)
    {
        if (ex.StatusCode == StatusCode.DeadlineExceeded)
            return $"error: hub did not answer within {WriteDeadline.TotalMinutes:0} min - some slots may have been written; run the push again to repair it (a push replaces what it holds)";
        return NotConnected(ex)
            ? "error: hub unavailable - the push was not sent, nothing was written; start the hub and run the push again"
            : "error: hub unavailable during the push - some slots may have been written; start the hub and run the push again to repair it";
    }

    private static bool NotConnected(RpcException ex)
    {
        for (var e = ex.Status.DebugException; e is not null; e = e.InnerException)
            if (e is HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError })
                return true;
        return false;
    }

    private static void Lists(StringBuilder text, Prepared push, IReadOnlyList<string> refused)
    {
        foreach (var note in push.ProbeNotes)
            text.Append("note: ").Append(note).Append('\n');
        foreach (var file in push.NotRead)
            text.Append("not read: ").Append(file)
                .Append(" (sources.mcp.claudeJson: an MCP configuration holds secrets in its servers' environment)\n");
        foreach (var tree in push.Snapshot.Kept ?? [])
            text.Append("kept (not there now): ").Append(tree.Path).Append('\n');
        var sections = new[] { ("problems", push.Problems), ("errors", push.Snapshot.Errors), ("refused", refused) };
        foreach (var (name, list) in sections)
        {
            if (list.Count == 0)
                continue;
            text.Append(CultureInfo.InvariantCulture, $"{name}[{list.Count}]:\n");
            foreach (var line in list.Take(Listed))
                text.Append("  ").Append(line).Append('\n');
            if (list.Count > Listed)
                text.Append(CultureInfo.InvariantCulture, $"more: {list.Count - Listed} not shown\n");
        }
    }

    private sealed record Prepared(
        AtlasSnapshot Snapshot,
        AtlasPushRequest Request,
        AtlasPushReply Plan,
        IReadOnlyList<string> NotRead,
        int Repositories,
        IReadOnlyList<string> ProbeNotes)
    {
        public IReadOnlyList<string> Problems { get; } = [.. Plan.Errors, .. Snapshot.Problems];

        public bool Clean => Problems.Count + Snapshot.Errors.Count == 0;

        public string Counts()
        {
            var size = Request.CalculateSize();
            return string.Create(CultureInfo.InvariantCulture,
                $"trees {Snapshot.Trees.Count}, files {Snapshot.Files}, slots {Snapshot.Slots.Count}, edges {Snapshot.Slots.Sum(s => s.Edges.Count)}, "
                + $"nodes {Snapshot.Slots.Sum(s => s.Nodes.Count)}, repositories {Repositories}, bytes {size} of {AtlasPushLimits.MaxRequestBytes}"
                + $" ({ShareOfCap(size)} % of the cap)");
        }
    }
}
