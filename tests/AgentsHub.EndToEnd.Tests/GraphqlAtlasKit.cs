using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using AgentsHub.Atlas;
using AgentsHub.Atlas.Domain;
using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

internal static class GraphqlAtlasKit
{
    internal const string EfModel = "parser:ef-model";

    internal const string NodeFields =
        "ref kind key label work unresolved attrs { origin sourcePath line json } sourcePath line sourceChanged { path at } offSwitch projectKeys";

    internal const string ViewQuery =
        "query($v: AtlasViewId!, $s: GraphScopeInput, $at: DateTime) { atlasView(view: $v, scope: $s, asOf: $at) { view nodes { "
        + NodeFields +
        " } edges { id from to kind origin sourcePath line attrs work } nodesCapped edgesCapped edgesTotal attrsCapped "
        + "generation { id at } asOf readAt } }";

    internal const string HomeQuery =
        "query($s: GraphScopeInput) { atlasHome(scope: $s) { views { view units { unit count } capped generatedAt stale } "
        + "generation { id at slots } readAt } }";

    internal const string SearchQuery =
        "query($t: String!, $s: GraphScopeInput) { atlasSearch(text: $t, scope: $s) { view total hits { ref } } }";

    internal const string NodeQuery =
        "query($v: AtlasViewId!, $r: String!, $s: GraphScopeInput, $at: DateTime, $first: Int, $after: String) { "
        + "atlasNode(view: $v, ref: $r, scope: $s, asOf: $at) { node { ref attrs { json } } edges(first: $first, after: $after) { total "
        + "byKind { kind count } edges { cursor node { outgoing edge { id kind } other { ref } } } pageInfo { hasNextPage endCursor } } } }";

    internal const string GenerationsQuery =
        "query($s: GraphScopeInput, $first: Int, $after: String) { atlasGenerations(scope: $s, first: $first, after: $after) { "
        + "edges { cursor node { id at slots added by counted } } pageInfo { hasNextPage endCursor } } }";

    internal const string OverlayQuery =
        "query($p: String!, $c: [String!]!, $s: GraphScopeInput) { atlasTaskOverlay(project: $p, containers: $c, scope: $s) { containers { container "
        + "counts { status count } } total readAt } }";

    internal const string GraphNodeQuery =
        "query($r: String!, $s: GraphScopeInput) { graphNode(ref: $r, scope: $s) { ref } }";

    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static NodeRef T(string key)
    {
        return new NodeRef(NodeKinds.Table, key);
    }

    internal static JsonNode Data(JsonNode? body, string field)
    {
        Assert.Null(body?["errors"]);
        return body!["data"]![field]!;
    }

    internal static string? Code(JsonNode? body)
    {
        return body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>();
    }

    internal static List<string> Refs(JsonNode? list)
    {
        return [.. list!.AsArray().Select(n => n!["ref"]!.GetValue<string>())];
    }

    internal static IAtlasService AtlasOf(GraphHub g)
    {
        return g.Hub.App.Services.GetRequiredService<IAtlasService>();
    }

    internal static AtlasGenerations Generations(GraphHub g)
    {
        return g.Hub.App.Services.GetRequiredService<AtlasGenerations>();
    }

    internal static Task<AtlasScope> ScopeAsync(GraphHub g, string? project = null, string? org = null)
    {
        return GraphScopes.AtlasScopeAsync(g.Hub.App.Services.GetRequiredService<IUbtService>(),
            g.Hub.App.Services.GetService<IMemoryService>(), project, org, Ct);
    }

    internal static Task<EdgeDiff> TablesAsync(GraphHub g, long org, string slot,
        IReadOnlyList<(string From, string To)> edges, IReadOnlyList<NodeAttrDraft>? attrs = null)
    {
        return g.Graph.ReplaceEdgesAsync(org, EfModel, $"C:/cafe{g.Suffix}/{slot}",
            [.. edges.Select(e => new EdgeDraft(T(e.From), EdgeKinds.References, T(e.To)))], null, attrs ?? [],
            ChangeContext.Owner, Ct);
    }

    internal static Task<AtlasGenerationView> RecordAsync(GraphHub g, params long[] orgs)
    {
        return Generations(g).RecordAsync(new AtlasGenerationDraft(AtlasGeneration.ByPush, g.Hub.Time.GetUtcNow(),
            orgs.ToDictionary(o => o, _ => new AtlasOrgCounts(1, 2, 0, 0, 0)), 0, 0), ChangeContext.Owner, Ct);
    }

    internal static long Decoded(string id)
    {
        return long.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(id)).Split(':')[1],
            CultureInfo.InvariantCulture);
    }

    internal static DateTimeOffset Instant(JsonNode? value)
    {
        return DateTimeOffset.Parse(value!.GetValue<string>(), CultureInfo.InvariantCulture);
    }

    internal static async Task SendAsync(ClientWebSocket socket, JsonObject message)
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text,
            true, Ct);
    }

    internal static async Task<JsonNode> NextAsync(ClientWebSocket socket)
    {
        while (true)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TestTimeouts.Hang);
            var buffer = new byte[64 * 1024];
            using var text = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, timeout.Token);
                await text.WriteAsync(buffer.AsMemory(0, result.Count), timeout.Token);
            } while (!result.EndOfMessage);

            var message = JsonNode.Parse(text.ToArray()) ?? throw new InvalidOperationException("an empty message");
            if (!string.Equals(message["type"]?.GetValue<string>(), "ping", StringComparison.Ordinal))
                return message;
            await SendAsync(socket, new JsonObject { ["type"] = "pong" });
        }
    }
}
