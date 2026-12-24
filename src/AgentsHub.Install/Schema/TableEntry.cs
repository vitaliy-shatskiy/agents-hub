namespace AgentsHub.Install.Schema;

/// <summary>A table compared by its shape; by its CREATE text only in an exact comparison.</summary>
/// <param name="Options">What follows the column list.</param>
/// <param name="Columns">Keyed case-insensitively, in column order.</param>
/// <param name="ForeignKeys">"(from) -> table(to) on update X on delete Y match Z", sorted ordinally.</param>
/// <param name="Constraints">The <see cref="TableDefinition.Constraints" />, sorted ordinally.</param>
/// <param name="Indexes">The UNIQUE and PRIMARY KEY constraints' own indexes, sorted ordinally.</param>
public sealed record TableEntry(
    string Sql,
    long Rows,
    string Options,
    IReadOnlyDictionary<string, ColumnShape> Columns,
    IReadOnlyList<string> ForeignKeys,
    IReadOnlyList<string> Constraints,
    IReadOnlyList<string> Indexes) : SchemaEntry(Sql);
