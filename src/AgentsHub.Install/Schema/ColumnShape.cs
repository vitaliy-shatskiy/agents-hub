namespace AgentsHub.Install.Schema;

/// <summary>One column: PRAGMA table_xinfo's fields as text, and the extras of its CREATE text.</summary>
/// <param name="Type">The declared type.</param>
/// <param name="NotNull">"1" for NOT NULL, else "0".</param>
/// <param name="Default">SQL, "" for none.</param>
/// <param name="PrimaryKey">Position in the primary key, "0" outside it.</param>
/// <param name="Hidden">"0" for a plain column; "2" and "3" for generated ones.</param>
public sealed record ColumnShape(string Type, string NotNull, string Default, string PrimaryKey, string Hidden, ColumnExtras Extras)
{
    /// <summary>The compared fields, by the name a difference line shows, in order.</summary>
    public static readonly IReadOnlyList<KeyValuePair<string, Func<ColumnShape, string>>> Fields =
    [
        new("type", c => c.Type),
        new("not null", c => c.NotNull),
        new("default", c => c.Default),
        new("primary key", c => c.PrimaryKey),
        new("hidden", c => c.Hidden),
        new("collate", c => c.Extras.Collate),
        new("autoincrement", c => c.Extras.Autoincrement),
        new("generated", c => c.Extras.Generated),
        new("on conflict", c => c.Extras.OnConflict),
        new("references", c => c.Extras.References),
    ];
}
