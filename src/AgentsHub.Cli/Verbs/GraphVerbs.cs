using System.CommandLine;
using System.Globalization;
using AgentsHub.Contracts;
using AgentsHub.Formats;

namespace AgentsHub.Cli.Verbs;

/// <summary>
///     <c>graph link &lt;from&gt; &lt;kind&gt; &lt;to&gt;</c> and <c>graph show &lt;node&gt;</c> (D36). Nodes are
///     <c>kind:key</c>. A link is not queued offline: an identical live link returns its id, so a retry is safe.
/// </summary>
public static class GraphVerbs
{
    private const int MaxLimit = 200;
    private static readonly string[] AgentKinds = ["relates", "references", "implements"];

    public static Command Graph(Bind bind)
    {
        return new Command("graph", "The graph of facts, cards, tasks, files and commits: link, show")
            { GraphLink(bind), GraphShow(bind) };
    }

    private static Command GraphLink(Bind bind)
    {
        var from = new Argument<string>("from") { Description = "kind:key, e.g. fact:F-311" };
        var kind = new Argument<string>("kind")
        { Description = "relates, references or implements (the other kinds come from parsers)" };
        kind.AcceptOnlyFromAmong(AgentKinds);
        var to = new Argument<string>("to") { Description = "kind:key, e.g. task:DEMO-12" };
        var org = new Option<string>("--org")
        {
            Description =
                "Both ends must be this organisation's nodes (default: the personal ones and the cwd's project's organisation)"
        };
        var command =
            new Command("link", "Link two nodes; an identical live link is kept and its id returned (writes at once)")
                { from, kind, to, org };
        bind(command, false, async run =>
        {
            var request = new GraphLinkRequest
            {
                Envelope = run.WriteEnvelope(), From = run.Value(from)!, Kind = run.Value(kind)!, To = run.Value(to)!,
                Org = run.Value(org) ?? ""
            };
            var reply = await run.Memory.GraphLinkAsync(request, run.Call);
            return await run.PrintAsync(reply,
                () => $"linked: {request.From} {request.Kind} {request.To} (edge {Invocation.Number(reply.EdgeId)})\n");
        });
        return command;
    }

    private static Command GraphShow(Bind bind)
    {
        var node = new Argument<string>("node") { Description = "kind:key, e.g. fact:F-311" };
        var hops = new Option<int>("--hops") { Description = "1 to 3 (default 1)", DefaultValueFactory = _ => 1 };
        hops.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() is var n && (n < 1 || n > 3))
                r.AddError($"--hops must be 1 to 3, not {n}");
        });
        var kinds = new Option<string[]>("--kind")
        { Description = "Only edges of this kind; repeat for more (default: every kind)" };
        var limit = new Option<int>("--limit")
        { Description = $"Rows to show, 1 to {MaxLimit} (default 30)", DefaultValueFactory = _ => 30 };
        limit.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() is var n && (n < 1 || n > MaxLimit))
                r.AddError($"--limit must be 1 to {MaxLimit}, not {n}");
        });
        var org = new Option<string>("--org")
        {
            Description =
                "Only this organisation's nodes and edges (default: the personal ones and the cwd's project's organisation)"
        };
        var command = new Command("show", "A node's neighbours within a few hops, nearest first")
            { node, hops, kinds, limit, org };
        bind(command, false, async run =>
        {
            var request = new GraphShowRequest
            {
                Envelope = run.ReadEnvelope(), Node = run.Value(node)!, Hops = run.Value(hops),
                Limit = run.Value(limit), Org = run.Value(org) ?? ""
            };
            request.EdgeKinds.Add(run.Value(kinds) ?? []);
            var reply = await run.Memory.GraphShowAsync(request, run.Call);
            return await run.PrintAsync(reply, () =>
            {
                var cut = new Lists.Cutter($"aghub graph show {Invocation.Quote(request.Node)} --json");
                var text = Toon.Table("neighbors", ["node", "label", "hops", "path", "origin"],
                [
                    .. reply.Neighbors.Select(n => (IReadOnlyList<object?>)
                        [cut.Cell(n.Node), cut.Cell(n.Label), n.Hops, string.Join(' ', n.Path), n.Origin])
                ]);
                if (reply.Truncated)
                    text += More(request);
                return text + cut.Note;
            });
        });
        return command;
    }

    private static string More(GraphShowRequest request)
    {
        var flags = string.Concat(request.EdgeKinds.Select(k => " --kind " + k)) +
                    (request.Hops > 1 ? $" --hops {request.Hops}" : "")
                    + (request.Org.Length > 0 ? " --org " + Invocation.Quote(request.Org) : "");
        var more = request.Limit < MaxLimit
            ? $"aghub graph show {Invocation.Quote(request.Node)}{flags} --limit {Math.Min(MaxLimit, request.Limit * 2).ToString(CultureInfo.InvariantCulture)}"
            : $"{MaxLimit} is the maximum; narrow with --kind or fewer --hops";
        return $"more: neighbours past the first {request.Limit.ToString(CultureInfo.InvariantCulture)} not shown - {more}\n";
    }
}