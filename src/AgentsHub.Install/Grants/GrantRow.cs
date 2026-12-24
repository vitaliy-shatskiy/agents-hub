using System.Text.Json.Nodes;

namespace AgentsHub.Install.Grants;

/// <summary>
///     One install-log row over its JSON object, so it is written back with every field it was read with, in order.
/// </summary>
public sealed class GrantRow(JsonObject node)
{
    public const string Pending = "pending";
    public const string Applied = "applied";

    public JsonObject Node { get; } = node;

    public string Path => Text("path") ?? "";

    public string Sid => Text("sid") ?? "";

    /// <summary>file, directory, or files (a directory and the files directly in it).</summary>
    public string Kind => Text("kind") ?? "";

    public string Right => Text("right") ?? "";

    public string SpecText => Text("spec") ?? "";

    /// <summary>Null for a spec the table does not know; such a row is never revoked by guesswork.</summary>
    public GrantSpec? Spec => GrantSpec.Find(SpecText);

    public string State
    {
        get => Text("state") ?? "";
        set => Node["state"] = value;
    }

    public string? Purpose => Text("purpose");

    public string? Holder => Text("holder");

    /// <summary>State pending; purpose and holder are written only when given.</summary>
    public static GrantRow Create(PlannedGrant grant, DateTimeOffset utc)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var node = new JsonObject
        {
            ["path"] = grant.Path,
            ["sid"] = grant.Sid,
            ["kind"] = grant.Kind,
            ["right"] = grant.Spec.Right,
            ["spec"] = grant.Spec.Text,
            ["line"] = grant.Line,
            ["state"] = Pending,
            ["utc"] = utc.UtcDateTime.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
        };
        if (grant.Purpose is not null)
            node["purpose"] = grant.Purpose;
        if (grant.Holder is not null)
            node["holder"] = grant.Holder;
        return new GrantRow(node);
    }

    /// <summary>Same path, SID and right.</summary>
    public bool Matches(PlannedGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        return string.Equals(Path, grant.Path, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(Sid, grant.Sid, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(Right, grant.Spec.Right, StringComparison.Ordinal);
    }

    public string Whose
    {
        get
        {
            if (Holder is { } holder)
                return holder + "'s";
            return string.Equals(Right, GrantSpec.ReadExecuteRight, StringComparison.Ordinal) ? "the owner's user's" : "the hub account's";
        }
    }

    private string? Text(string name)
    {
        return Node[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }
}
