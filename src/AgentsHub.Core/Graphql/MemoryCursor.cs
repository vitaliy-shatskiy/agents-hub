using AgentsHub.Memory;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The cursors of the memory lists, as <see cref="TaskCursor" />'s: base64url of <c>&lt;kind&gt;:&lt;JSON&gt;</c>, the
///     facts list's
///     JSON a <see cref="FactKey" />, one kind per order, so a cursor of another list or order answers <c>BAD_CURSOR</c>.
/// </summary>
public static class MemoryCursor
{
    public const string StaleFirst = "fs", CardOrder = "fc", History = "fh";

    public static string Kind(FactOrder order)
    {
        return order == FactOrder.CardOrder ? CardOrder : StaleFirst;
    }

    public static string Of(FactOrder order, FactKey key)
    {
        return TaskCursor.Encode(Kind(order), key);
    }

    /// <exception cref="HotChocolate.GraphQLException">BAD_CURSOR.</exception>
    public static FactKey Key(FactOrder order, string cursor)
    {
        return TaskCursor.Decode<FactKey>(Kind(order), cursor);
    }

    public static string OfHistory(long seq)
    {
        return TaskCursor.Encode(History, seq);
    }

    /// <exception cref="HotChocolate.GraphQLException">BAD_CURSOR.</exception>
    public static long HistorySeq(string cursor)
    {
        return TaskCursor.Decode<long>(History, cursor);
    }
}