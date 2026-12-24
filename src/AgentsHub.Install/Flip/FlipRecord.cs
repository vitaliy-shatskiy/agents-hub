using System.Text.Json.Nodes;
using AgentsHub.Install.Grants;

namespace AgentsHub.Install.Flip;

/// <summary>
///     The record a flip grant keeps on its install-log row: <c>before</c>, every entry of the tree before the grant (the
///     directory first), and <c>after</c>, the directory's list right after it. A malformed record
///     reads as none, never guessed.
/// </summary>
public static class FlipRecord
{
    private const string BeforeField = "before";
    private const string AfterField = "after";

    /// <summary><paramref name="directory" /> is compared as a full path, case ignored.</summary>
    public static bool IsFlipOn(GrantRow row, string directory, string sid)
    {
        ArgumentNullException.ThrowIfNull(row);
        return IsFlip(row) && string.Equals(row.Sid, sid, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(row.Path, GrantPaths.Full(directory), StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsFlip(GrantRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return string.Equals(row.Right, GrantSpec.ModifyRight, StringComparison.Ordinal);
    }

    /// <summary>In order; null when the row has none or an entry lacks path, owner or access.</summary>
    public static IReadOnlyList<RecordedEntry>? Before(GrantRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Node[BeforeField] is not JsonArray items || items.Count == 0)
            return null;
        List<RecordedEntry> entries = [];
        foreach (var item in items)
        {
            if (Text(item, "path") is not { } path || Text(item, "owner") is not { } owner || Text(item, "access") is not { } access)
                return null;
            entries.Add(new RecordedEntry(path, owner, access));
        }

        return entries;
    }

    /// <summary>Null until a grant completed it.</summary>
    public static string? After(GrantRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Text(row.Node[AfterField], null);
    }

    public static void Start(GrantRow row, IReadOnlyList<RecordedEntry> before)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(before);
        row.Node[BeforeField] = new JsonArray([
            .. before.Select(JsonNode? (e) => new JsonObject { ["path"] = e.Path, ["owner"] = e.Owner, ["access"] = e.Access }),
        ]);
        row.Node[AfterField] = null;
    }

    public static void Complete(GrantRow row, string after)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.Node[AfterField] = after;
        row.State = GrantRow.Applied;
    }

    /// <summary>Records an owner's accepted change: the revoke then finds it as recorded and leaves it.</summary>
    public static void Accept(GrantRow row, string path, string access)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Node[BeforeField] is not JsonArray items)
            return;
        foreach (var item in items.OfType<JsonObject>().Where(i => string.Equals(Text(i, "path"), path, StringComparison.OrdinalIgnoreCase)))
            item["access"] = access;
    }

    private static string? Text(JsonNode? node, string? field)
    {
        var value = field is null ? node : (node as JsonObject)?[field];
        return value is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;
    }
}
