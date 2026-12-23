namespace AgentsHub.Install.Schema;

/// <summary>What a CREATE TABLE text says about a column beyond PRAGMA table_xinfo, each part on one line ("" for none).</summary>
/// <param name="Autoincrement">"True" or "False": whether the column says AUTOINCREMENT.</param>
/// <param name="Generated">"virtual (...)" or "stored (...)".</param>
/// <param name="OnConflict">The NOT NULL, PRIMARY KEY and UNIQUE ON CONFLICT clauses, joined by "; ".</param>
/// <param name="References">From REFERENCES to the definition's end.</param>
public sealed record ColumnExtras(string Collate, string Autoincrement, string Generated, string OnConflict, string References)
{
    /// <summary>A column the CREATE text does not name.</summary>
    public static readonly ColumnExtras None = new("", "", "", "", "");
}
