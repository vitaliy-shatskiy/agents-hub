using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.FirstInstall;

/// <summary>An access entry as the journal stores it (<c>sid|kind|mask|inheritance</c>), and a SID's own entries of a list.</summary>
internal static class EntryText
{
    public static string Format(AccessEntry entry)
    {
        return string.Create(CultureInfo.InvariantCulture,
            $"{entry.Sid}|{entry.Kind}|{entry.Mask}|{(int)entry.Inheritance}");
    }

    public static AccessEntry Parse(string text)
    {
        var parts = text.Split('|');
        if (parts.Length != 4 || !Enum.TryParse<AceKind>(parts[1], false, out var kind))
            throw new FormatException($"'{text}' is not a journal access entry");
        return new AccessEntry(parts[0], kind, int.Parse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture),
            (AceInheritance)int.Parse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture));
    }

    /// <summary>The SID's entries of its own (not inherited), in list order; none for no list.</summary>
    public static IReadOnlyList<AccessEntry> Own(IReadOnlyList<AccessEntry>? dacl, string sid)
    {
        return
        [
            .. (dacl ?? []).Where(e => !e.Inheritance.HasFlag(AceInheritance.Inherited) &&
                                       string.Equals(e.Sid, sid, StringComparison.OrdinalIgnoreCase)),
        ];
    }
}
