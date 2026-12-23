using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using AgentsHub.Ubt;
using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The cursors of the task lists: base64url of <c>&lt;kind&gt;:&lt;JSON&gt;</c>, so a cursor of one list is refused by
///     another
///     (<c>BAD_CURSOR</c>, as a projects cursor).
/// </summary>
public static class TaskCursor
{
    public const string Tasks = "t", Notes = "n", History = "h", Waiting = "w", Activity = "a";

    public static string Encode<T>(string kind, T value)
    {
        return Base64Url.EncodeToString(Encoding.UTF8.GetBytes(kind + ":" + JsonSerializer.Serialize(value)));
    }

    /// <exception cref="GraphQLException">BAD_CURSOR: not a cursor of <paramref name="kind" />.</exception>
    public static T Decode<T>(string kind, string cursor)
    {
        try
        {
            if (cursor is null || !Base64Url.IsValid(cursor))
                throw Bad(kind);
            var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor));
            if (!text.StartsWith(kind + ":", StringComparison.Ordinal))
                throw Bad(kind);
            return JsonSerializer.Deserialize<T>(text.AsSpan(kind.Length + 1)) ?? throw Bad(kind);
        }
        catch (JsonException)
        {
            throw Bad(kind);
        }
    }

    public static string Of(TaskKey key)
    {
        return Encode(Tasks, key);
    }

    private static GraphQLException Bad(string kind)
    {
        return new GraphQLException(ErrorBuilder.New().SetMessage($"not a cursor of this list ({kind})")
            .SetCode("BAD_CURSOR").Build());
    }

    /// <summary><paramref name="first" /> clamped to 1..<paramref name="max" />, <paramref name="fallback" /> when not given.</summary>
    public static int Take(int? first, int fallback, int max)
    {
        return Math.Clamp(first ?? fallback, 1, max);
    }
}