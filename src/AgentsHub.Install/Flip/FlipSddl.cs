using System.Globalization;

namespace AgentsHub.Install.Flip;

/// <summary>
///     Access lists as SDDL text, the form the flip records keep: read without a Windows call, so a record compares as
///     text. Text this reader does not know parses to null and the caller refuses, never guesses.
/// </summary>
internal static class FlipSddl
{
    /// <summary>Write and append data, extended attributes and attributes, delete a child, delete, the list, the owner; generic write and all; maximum allowed.</summary>
    public const int WriteMask = 0x520D0156;

    /// <summary>Modify without Synchronize: what the flip's own entry must hold.</summary>
    public const int ModifyRights = 0x301BF;

    /// <summary>The mask a flip grant adds (icacls <c>M</c>: Modify and Synchronize).</summary>
    public const int ModifyMask = 0x1301BF;

    private const string NoAccessControl = "NO_ACCESS_CONTROL";
    private const int GenericAll = 0x10000000;

    private static readonly Dictionary<string, int> Rights = new(StringComparer.Ordinal)
    {
        ["GA"] = GenericAll, ["GR"] = unchecked((int)0x80000000), ["GW"] = 0x40000000, ["GX"] = 0x20000000,
        ["RC"] = 0x20000, ["SD"] = 0x10000, ["WD"] = 0x40000, ["WO"] = 0x80000,
        ["RP"] = 0x10, ["WP"] = 0x20, ["CC"] = 0x1, ["DC"] = 0x2, ["LC"] = 0x4, ["SW"] = 0x8, ["LO"] = 0x80, ["DT"] = 0x40, ["CR"] = 0x100,
        ["FA"] = 0x1F01FF, ["FR"] = 0x120089, ["FW"] = 0x120116, ["FX"] = 0x1200A9,
        ["KA"] = 0xF003F, ["KR"] = 0x20019, ["KW"] = 0x20006, ["KX"] = 0x20019,
    };

    private static readonly string[] AceFlags = ["OI", "CI", "NP", "IO", "ID", "SA", "FA", "TP", "CR"];
    private static readonly string[] ControlFlags = ["P", "AI", "AR"];

    /// <summary>The <c>D:</c> section of a descriptor's SDDL; null when it has none.</summary>
    public static string? AccessPart(string? sddl)
    {
        if (sddl is null)
            return null;
        var start = TopLevel(sddl, 'D', 0);
        if (start < 0)
            return null;
        var end = TopLevel(sddl, 'S', start + 2);
        return sddl[start..(end < 0 ? sddl.Length : end)];
    }

    /// <summary>Null when the text is not one this reader knows.</summary>
    public static SddlAcl? Parse(string? access)
    {
        if (access is null || !access.StartsWith("D:", StringComparison.Ordinal))
            return null;
        var open = access.IndexOf('(', StringComparison.Ordinal);
        var control = open < 0 ? access[2..] : access[2..open];
        if (string.Equals(control, NoAccessControl, StringComparison.Ordinal))
            return open < 0 ? new SddlAcl(false, false, control, []) : null;
        if (Tokens(control, ControlFlags) is not { } controlTokens)
            return null;
        List<SddlAce> aces = [];
        var at = open < 0 ? access.Length : open;
        while (at < access.Length)
        {
            var close = access.IndexOf(')', at, StringComparison.Ordinal);
            if (access[at] != '(' || close < 0 || ParseAce(access[at..(close + 1)]) is not { } ace)
                return null;
            aces.Add(ace);
            at = close + 1;
        }

        return new SddlAcl(true, controlTokens.Contains("P"), control, aces);
    }

    /// <summary>An own allow entry (not inherit-only), inherited by files and directories, with every right of Modify.</summary>
    public static bool HasModify(SddlAcl acl, string sid)
    {
        return acl.Aces.Any(a => a.IsAllow && a.IsOf(sid) && !a.Inherited && !a.Has("IO") && a.Has("OI") && a.Has("CI") &&
                                 (Expand(a.Mask) & ModifyRights) == ModifyRights);
    }

    /// <summary>Merges Modify the way <c>icacls /grant</c> does; every other entry stays as written, in its place.</summary>
    public static string WithModify(SddlAcl acl, string sid)
    {
        List<string> texts = [.. acl.Aces.Select(a => a.Text)];
        var aces = acl.Aces.ToList();
        var own = aces.FindIndex(a => string.Equals(a.Type, "A", StringComparison.Ordinal) && a.IsOf(sid) && a.FlagSet.SetEquals(["OI", "CI"]));
        if (own >= 0)
        {
            texts[own] = AceText(aces[own].Flags, aces[own].Mask | ModifyMask, aces[own].Sid);
        }
        else
        {
            var firstInherited = aces.FindIndex(a => a.Inherited);
            texts.Insert(firstInherited < 0 ? texts.Count : firstInherited, AceText("OICI", ModifyMask, sid));
        }

        return "D:" + acl.Control + string.Concat(texts);
    }

    /// <summary>What a revoke never undoes on a child: whether its list is protected, and its own (not inherited) entries.</summary>
    public static string OwnPart(SddlAcl acl)
    {
        return (acl.Protected ? "P " : "- ") + string.Concat(acl.Aces.Where(a => !a.Inherited).Select(a => a.Text));
    }

    /// <summary>
    ///     Empty when the entry is neither the hub account's nor gives it a write right. Any allow entry of the SID with a
    ///     write right counts, whatever deny comes first; so does having no list.
    /// </summary>
    public static IReadOnlyList<string> WriteProblems(string? owner, SddlAcl acl, string sid)
    {
        List<string> why = [];
        if (string.Equals(owner, sid, StringComparison.OrdinalIgnoreCase))
            why.Add("the hub account owns it");
        if (!acl.Present)
            why.Add("it has no access list: every right for everybody, the hub account too");
        foreach (var ace in acl.Aces.Where(a => a.IsAllow && a.IsOf(sid) && (a.Mask & WriteMask) != 0))
        {
            var how = (ace.Inherited ? "inherited" : "its own") + (ace.Has("IO") ? ", for what is created in it" : "");
            why.Add(string.Create(CultureInfo.InvariantCulture, $"an allow entry of the hub account with write rights (0x{ace.Mask:X}, {how})"));
        }

        return why;
    }

    /// <summary>Finds <c>&lt;letter&gt;:</c> outside every entry; -1 when absent.</summary>
    private static int TopLevel(string sddl, char letter, int from)
    {
        var depth = 0;
        for (var i = from; i + 1 < sddl.Length; i++)
        {
            depth += sddl[i] switch { '(' => 1, ')' => -1, _ => 0 };
            if (depth == 0 && sddl[i] == letter && sddl[i + 1] == ':')
                return i;
        }

        return -1;
    }

    private static SddlAce? ParseAce(string text)
    {
        var parts = text[1..^1].Split(';');
        if (parts.Length < 6 || Tokens(parts[1], AceFlags) is not { } flags || Mask(parts[2]) is not { } mask || parts[5].Length == 0)
            return null;
        return new SddlAce(text, parts[0], parts[1], flags, mask, parts[5]);
    }

    private static int? Mask(string text)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex) ? unchecked((int)hex) : null;
        if (text.Length > 0 && text.All(char.IsAsciiDigit))
            return uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? unchecked((int)number) : null;
        if (text.Length == 0 || text.Length % 2 != 0)
            return null;
        var mask = 0;
        for (var i = 0; i < text.Length; i += 2)
        {
            if (!Rights.TryGetValue(text.Substring(i, 2), out var right))
                return null;
            mask |= right;
        }

        return mask;
    }

    /// <summary>Null on any token not in <paramref name="known" />.</summary>
    private static HashSet<string>? Tokens(string text, string[] known)
    {
        HashSet<string> found = new(StringComparer.Ordinal);
        var at = 0;
        while (at < text.Length)
        {
            var token = Array.Find(known, k => string.CompareOrdinal(text, at, k, 0, k.Length) == 0);
            if (token is null)
                return null;
            found.Add(token);
            at += token.Length;
        }

        return found;
    }

    private static int Expand(int mask)
    {
        return (mask & GenericAll) != 0 ? mask | 0x1F01FF : mask;
    }

    private static string AceText(string flags, int mask, string sid)
    {
        return string.Create(CultureInfo.InvariantCulture, $"(A;{flags};0x{mask:x};;;{sid})");
    }
}
