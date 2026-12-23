using System.Text.RegularExpressions;

namespace AgentsHub.Install.Schema;

/// <summary>Patterns over masked SQL (quotes and comments blanked) unless said otherwise.</summary>
internal static partial class SchemaPatterns
{
    private const int Timeout = 1000;
    private const RegexOptions Keywords = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;
    private const RegexOptions Statement = Keywords | RegexOptions.Singleline;

    /// <summary>One line: whitespace to one space, none around '(', ')' and ',', one between ')' and a word.</summary>
    public static string Compact(string code)
    {
        return ParenBeforeWord().Replace(AroundPunctuation().Replace(Whitespace().Replace(code, " "), "${p}"), ") ");
    }

    [GeneratedRegex(@"\s+", RegexOptions.None, Timeout)]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"\s*(?<p>[(),])\s*", RegexOptions.ExplicitCapture, Timeout)]
    private static partial Regex AroundPunctuation();

    [GeneratedRegex(@"\)(?=\w)", RegexOptions.None, Timeout)]
    private static partial Regex ParenBeforeWord();

    /// <summary>A table-level constraint clause of a CREATE TABLE column list.</summary>
    [GeneratedRegex(@"^\s*(CONSTRAINT\s+\S+\s+)?(PRIMARY\s+KEY|UNIQUE|CHECK|FOREIGN\s+KEY)\b", Statement, Timeout)]
    public static partial Regex TableConstraint();

    [GeneratedRegex(@"^(?:""[^""]*""|`[^`]*`|\[[^\]]*\]|\S+)", RegexOptions.None, Timeout)]
    public static partial Regex ColumnName();

    [GeneratedRegex(@"\bCHECK\s*\(", Keywords, Timeout)]
    public static partial Regex Check();

    [GeneratedRegex(@"\bCOLLATE\s+(?<name>\S+)", Keywords, Timeout)]
    public static partial Regex Collate();

    [GeneratedRegex(@"\b(?:GENERATED\s+ALWAYS\s+)?AS\s*\(", Keywords, Timeout)]
    public static partial Regex GeneratedAs();

    [GeneratedRegex(@"^\s*STORED\b", Keywords, Timeout)]
    public static partial Regex Stored();

    [GeneratedRegex(@"\b(NOT\s+NULL|PRIMARY\s+KEY(?:\s+(?:ASC|DESC))?|UNIQUE)\s+ON\s+CONFLICT\s+\w+", Keywords, Timeout)]
    public static partial Regex OnConflict();

    [GeneratedRegex(@"\bREFERENCES\b", Keywords, Timeout)]
    public static partial Regex References();

    [GeneratedRegex(@"\bAUTOINCREMENT\b", Keywords, Timeout)]
    public static partial Regex Autoincrement();

    /// <summary>Unmasked text.</summary>
    [GeneratedRegex(@"^\s*CREATE\s+VIRTUAL\s+TABLE\b", Statement, Timeout)]
    public static partial Regex VirtualTable();

    [GeneratedRegex(@"^\s*CREATE\s+VIRTUAL\s+TABLE\b.*\bUSING\s+fts5\b", Statement, Timeout)]
    public static partial Regex Fts5Table();

    /// <summary>A dflt_value that is none: empty, NULL or (NULL).</summary>
    [GeneratedRegex(@"^\s*\(?\s*(NULL)?\s*\)?\s*$", Keywords, Timeout)]
    public static partial Regex NoDefault();

    /// <summary>Unmasked text; the table is group "table".</summary>
    [GeneratedRegex(@"^\s*CREATE\s+UNIQUE\s+INDEX\s+(?:IF\s+NOT\s+EXISTS\s+)?\S+\s+ON\s+[""`\[]?(?<table>\w+)[""`\]]?", Statement, Timeout)]
    public static partial Regex UniqueIndexOn();
}
