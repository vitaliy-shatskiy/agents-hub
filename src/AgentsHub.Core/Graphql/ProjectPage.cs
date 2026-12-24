using System.Buffers.Text;
using System.Text;
using AgentsHub.Ubt;
using HotChocolate;

namespace AgentsHub.Core.Graphql;

internal static class ProjectPage
{
    public const int DefaultFirst = 50;
    public const int MaxFirst = 100;

    /// <summary>
    ///     The projects after the key in <paramref name="after" />, by key (ordinal), <paramref name="first" /> of them
    ///     (capped).
    /// </summary>
    /// <exception cref="GraphQLException">The cursor is not one this field gave out.</exception>
    public static async Task<ProjectConnection> ReadAsync(IUbtService ubt, int? first, string? after,
        CancellationToken ct)
    {
        var take = Math.Clamp(first ?? DefaultFirst, 1, MaxFirst);
        var from = after is null ? null : Key(after);
        var page = (await ubt.ProjectsAsync(ct).ConfigureAwait(false))
            .Where(p => from is null || string.CompareOrdinal(p.Key, from) > 0)
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Take(take + 1)
            .ToList();
        var edges = page.Take(take).Select(p => new ProjectEdge(Cursor(p.Key), new ProjectNode(p))).ToList();
        return new ProjectConnection(edges, PageInfo.Forward(edges, e => e.Cursor, page.Count > take));
    }

    private static string Cursor(string key)
    {
        return Base64Url.EncodeToString(Encoding.UTF8.GetBytes(key));
    }

    private static string Key(string cursor)
    {
        return Base64Url.IsValid(cursor)
            ? Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor))
            : throw new GraphQLException(ErrorBuilder.New().SetMessage("not a projects cursor").SetCode("BAD_CURSOR")
                .Build());
    }
}
