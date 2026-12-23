using System.Text.Json.Nodes;

namespace AgentsHub.EndToEnd.Tests;

internal static class GraphqlGraphKit
{
    internal const string Walk =
        "query($f: String!, $m: GraphWalkMode!, $d: Int!, $s: GraphScopeInput) { graphWalk(focus: $f, mode: $m, depth: $d, scope: $s) "
        + "{ focus { ref } nodes { id ref label work task { code title status project colourSlot } fact { stale retired staleReason } } "
        + "edges { id from to kind work } rules { kind direction } nodesCapped edgesTotal edgesCapped readAt } }";

    internal const string NodeQuery =
        "query($r: String!, $s: GraphScopeInput, $first: Int, $after: String) { graphNode(ref: $r, scope: $s) { id ref label work "
        + "edges(first: $first, after: $after) { total byKind { kind count } edges { cursor node { outgoing edge { id kind work } other { ref } } } "
        + "pageInfo { hasNextPage endCursor } } } }";

    internal const string PathsQuery =
        "query($a: String!, $b: String!, $s: GraphScopeInput) { graphPaths(from: $a, to: $b, scope: $s) "
        + "{ from { ref } to { ref } paths { nodes { ref } edges { id kind } } others { id from to } maxSteps } }";

    internal const string SearchQuery =
        "query($t: String!, $s: GraphScopeInput) { graphSearch(text: $t, scope: $s) { nodes { ref } capped } }";

    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static object Wk => new { project = "WK" };

    internal static List<string> Refs(JsonNode? list)
    {
        return [.. list!.AsArray().Select(n => n!["ref"]!.GetValue<string>())];
    }

    internal static string? Code(JsonNode? body)
    {
        return body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>();
    }

    internal static Task<JsonNode?> WalkAsync(SiteSession site, string focus, int depth = 1, object? scope = null,
        string mode = "NEIGHBOURHOOD")
    {
        return site.QueryAsync(Walk, new { f = focus, m = mode, d = depth, s = scope });
    }

    internal static JsonNode Data(JsonNode? body, string field)
    {
        Assert.Null(body?["errors"]);
        return body!["data"]![field]!;
    }
}
