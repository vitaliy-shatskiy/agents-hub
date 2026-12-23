using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AgentsHub.Graph.Parsing.Project;

public sealed partial class EfModelParser
{
    internal const string NotDerivedNoSnapshot =
        "column types, the conventions EF applies, and what the context configures outside the calls read here (helpers, loops over the model): there is no model snapshot to read them from";

    [GeneratedRegex(@"^\s*(?:""(?:[^""\\]|\\.)*""\s*,?\s*)+$")]
    private static partial Regex OnlyLiterals();

    [GeneratedRegex(@"^\(?\s*(\w+)\s*\)?\s*=>\s*([\s\S]+)$")]
    private static partial Regex Lambda();

    [GeneratedRegex(@"^new\s*\{([\s\S]*)\}$")]
    private static partial Regex AnonymousNew();

    [GeneratedRegex(
        @"^([ \t]*)((?:\[[^\]\n]*\][ \t]*)*)((?:(?:public|required|virtual|override|new|static|internal|protected|private|sealed|abstract)\s+)+)([\w<>\[\]?,. ]+?)\s+(\w+)\s*\{",
        RegexOptions.Multiline)]
    private static partial Regex PropertyDecl();

    [GeneratedRegex(@"^(bool|byte|sbyte|char|decimal|double|float|int|uint|nint|nuint|long|ulong|short|ushort)$")]
    private static partial Regex ValueKeyword();

    [GeneratedRegex(@"<([^<>]+)>")]
    private static partial Regex GenericArgs();

    /// <summary>The names of x.A, new { x.A, x.B } or string arguments; null otherwise.</summary>
    internal static List<string>? MemberList(string arg)
    {
        var a = arg.Trim();
        var lit = Strings(a);
        if (lit.Count > 0 && OnlyLiterals().IsMatch(a))
            return lit;
        var m = Lambda().Match(a);
        if (!m.Success)
            return null;
        var x0 = m.Groups[1].Value;
        var body = m.Groups[2].Value.Trim();
        var one = Regex.Match(body, string.Concat("^", x0, @"\.(\w+)$"));
        if (one.Success)
            return [one.Groups[1].Value];
        var many = AnonymousNew().Match(body);
        if (!many.Success)
            return null;
        var member = new Regex(string.Concat(@"^\s*", x0, @"\.(\w+)\s*$"), RegexOptions.None,
            Regex.InfiniteMatchTimeout);
        var parts = new List<Match>();
        foreach (var p in CsText.SplitTop(many.Groups[1].Value))
            parts.Add(member.Match(p));
        return parts.TrueForAll(x => x.Success) ? parts.ConvertAll(x => x.Groups[1].Value) : null;
    }

    private static List<Call> CallsIn(string src, string b, int from, int to, string name)
    {
        var o = new List<Call>();
        var re = new Regex(string.Concat(@"\b", name, @"\s*(?:<([^<>()]*)>)?\s*\("), RegexOptions.None,
            Regex.InfiniteMatchTimeout);
        for (var m = re.Match(b, from); m.Success && m.Index < to; m = m.NextMatch())
        {
            var open = m.Index + m.Length - 1;
            var close = ProjectText.Closing(b, open);
            if (close < 0)
                continue;
            var end = b.IndexOf(';', close, StringComparison.Ordinal);
            if (end < 0 || end > to)
                end = to;
            o.Add(new Call(m.Index, m.Groups[1].Success ? m.Groups[1].Value.Trim() : null, src[(open + 1)..close],
                src[(close + 1)..end]));
        }

        return o;
    }

    /// <summary>The public read-write properties of a type body; a positional record has only its parameters.</summary>
    private static List<Prop> PropertiesOf(string src, CsType type)
    {
        // a record's positional parameters are its public init properties
        var o = type.Kind == "record" ? type.Params.Select(p => new Prop(p.Name, p.Full, type.Line, "")).ToList() : [];
        var b = ProjectText.Blank(src);
        var semi = b.IndexOf(';', type.Index, StringComparison.Ordinal);
        var open = b.IndexOf('{', type.Index, StringComparison.Ordinal);
        if (open < 0 || (semi >= 0 && semi < open))
            return o;
        var close = ProjectText.Closing(b, open);
        if (close < 0)
            return o;
        var depth = 0;
        var at = open + 1;
        for (var m = PropertyDecl().Match(b, open + 1); m.Success && m.Index < close; m = m.NextMatch())
        {
            for (; at < m.Index; at++)
                if (b[at] == '{')
                    depth++;
                else if (b[at] == '}')
                    depth--;
            var brace = m.Index + m.Length - 1;
            var end = ProjectText.Closing(b, brace);
            if (end < 0)
                continue;
            var acc = b[(brace + 1)..end];
            var mods = m.Groups[3].Value.Split((char[])[' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (depth != 0 || !mods.Contains("public") || mods.Contains("static") || !Regex.IsMatch(acc, @"\bget\b") ||
                !Regex.IsMatch(acc, @"\b(set|init)\b"))
                continue;
            var lines = src[..m.Index].Split('\n');
            var attrs = new StringBuilder(src.Substring(m.Index + m.Groups[1].Length, m.Groups[2].Length));
            for (var k = lines.Length - 2; k >= 0 && Regex.IsMatch(lines[k], @"^\s*(\[|///)"); k--)
                if (Regex.IsMatch(lines[k], @"^\s*\["))
                    attrs.Append(' ').Append(lines[k]);
            o.Add(new Prop(m.Groups[5].Value, m.Groups[4].Value.Trim(),
                CsText.LineOf(src, m.Index + m.Groups[1].Length), attrs.ToString()));
        }

        return o;
    }

    private static bool HasAttr(string attrs, string name)
    {
        return Regex.IsMatch(attrs, string.Concat(@"[\[,]\s*(?:[\w.]*\.)?", name, @"(?:Attribute)?\b"),
            RegexOptions.None, Regex.InfiniteMatchTimeout);
    }

    /// <summary>
    ///     The type a name means, the given project first; two types of one name are ambiguous, never picked.
    /// </summary>
    private static (CsType? Type, List<CsDecl> Parts, List<string>? Ambiguous) TypeIn(IReadOnlyList<CsDecl> decls,
        string? project)
    {
        var own = decls.Where(x => x.Project == project).ToList();
        var l = own.Count > 0 ? own : [.. decls];
        if (l.Count == 0)
            return (null, [], null);
        var kinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var x in l)
            kinds.Add(string.Join('.', x.Type.Namespace, x.Type.Kind));
        var one = l.Count == 1 || (l.TrueForAll(x => x.Type.Mods.Contains("partial")) && kinds.Count == 1);
        return one ? (l[0].Type, l, null) : (null, [], l.ConvertAll(x => x.File));
    }

    private static void Lead(List<string> list, string text)
    {
        list.Insert(0, text);
    }

    private static string Said(string? x, IReadOnlyList<string>? ambiguous)
    {
        return ambiguous is { } amb
            ? string.Join(" ", x, "is declared more than once", "(" + string.Join(", ", amb) + ")")
            : string.Join(" ", x, "is not in the code");
    }

    /// <summary>
    /// The entities of a context's DbSet and Entity calls with tables, columns, keys, indexes, checks and foreign keys;
    /// what is left out is said.
    /// </summary>
    internal static List<ContextRead> ReadContext(string src, string file, CSharpIndex ix, string? project,
        bool? nullableSetting)
    {
        var b = ProjectText.Blank(src);
        var names = new List<string>();
        foreach (Match m in Regex.Matches(b, @"\bDbSet<\s*(\w+)\s*>"))
            if (!names.Contains(m.Groups[1].Value))
                names.Add(m.Groups[1].Value);
        foreach (Match m in Regex.Matches(b, @"\bEntity<\s*(\w+)\s*>"))
            if (!names.Contains(m.Groups[1].Value))
                names.Add(m.Groups[1].Value);
        var entityNames = names.ToHashSet(StringComparer.Ordinal);

        (CsType? Type, List<CsDecl> Parts, List<string>? Ambiguous) Find(string n)
        {
            return TypeIn(ix.DeclsOf(n), project);
        }

        string FullName(string n)
        {
            return Find(n).Type is { } t && t.Namespace.Length > 0 ? string.Join('.', t.Namespace, n) : n;
        }

        string At(int i)
        {
            return string.Join(':', file, CsText.LineOf(src, i));
        }

        var result = new List<ContextRead>();
        var foreign = new List<(string Dependent, ErForeignKey Fk)>();
        foreach (var name in names)
        {
            var spans = new List<(int, int)>();
            foreach (Match m in Regex.Matches(b, string.Concat(@"\bEntity<\s*", name, @"\s*>\s*\(")))
            {
                var close = ProjectText.Closing(b, m.Index + m.Length - 1);
                if (close < 0)
                    continue;
                var end = b.IndexOf(';', close, StringComparison.Ordinal);
                spans.Add((m.Index, end < 0 ? b.Length : end));
            }

            List<Call> All(string call)
            {
                var calls = new List<Call>();
                foreach (var (from, to) in spans)
                    calls.AddRange(CallsIn(src, b, from, to, call));
                return calls;
            }

            var set = Regex.Match(b, string.Concat(@"\bDbSet<\s*", name, @"\s*>"));
            var firstAt = spans.Count > 0 ? spans[0].Item1 : set.Success ? set.Index : 0;
            (string? Name, int Index) table = (null, 0);
            foreach (var c in All("ToTable"))
                if (Strings(c.Arg) is [var t0, ..])
                {
                    table = (t0, c.Index);
                    break;
                }

            var hit = Find(name);
            var notDerived = new List<string> { NotDerivedNoSnapshot };
            var e = new ErEntity(hit.Type is null ? name : FullName(name), CsText.LineOf(src, firstAt))
            {
                Table = table.Name,
                TableLine = table.Name is null ? null : CsText.LineOf(src, table.Index)
            };
            var props = new List<Prop>();
            if (hit.Type is not null)
            {
                var chain = new List<List<CsDecl>>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var cur = hit;
                while (cur.Type is { } ct)
                {
                    seen.Add(ct.Name);
                    chain.Insert(0, cur.Parts);
                    (CsType? Type, List<CsDecl> Parts, List<string>? Ambiguous) next = (null, [], null);
                    foreach (var x in ct.Bases)
                    {
                        var h = Find(x);
                        if (h.Type is not null)
                        {
                            if (h.Type.Kind != "interface" && next.Type is null)
                                next = h;
                            continue;
                        }

                        notDerived.Add(string.Join(" ", "columns inherited from", x + ", if it is a class:",
                            Said(x, h.Ambiguous)));
                    }

                    if (next.Type is { } nt && (seen.Contains(nt.Name) || chain.Count >= 8))
                    {
                        notDerived.Add(string.Join(" ", "columns inherited from",
                            nt.Name + ": the chain of base classes is not followed further"));
                        next = (null, [], null);
                    }

                    cur = next;
                }

                foreach (var parts in chain)
                    foreach (var part in parts)
                        props.AddRange(PropertiesOf(part.Text, part.Type));
            }
            else
            {
                Lead(notDerived, string.Join(" ", "columns: the class", Said(name, hit.Ambiguous)));
            }

            List<string> ArgsOf(string full)
            {
                var args = new List<string>();
                foreach (Match g in GenericArgs().Matches(full))
                    args.AddRange(CsText.SplitTop(g.Groups[1].Value).ConvertAll(CsText.BareType));
                return args;
            }

            bool IsNav(string full)
            {
                return entityNames.Contains(CsText.BareType(full)) || ArgsOf(full).Exists(entityNames.Contains);
            }

            var config = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var c in All("Property"))
                if (MemberList(c.Arg) is [var one])
                    config[one] = string.Concat(config.GetValueOrDefault(one, ""), c.Chain);
            // e.Ignore(x => x.P) maps no column
            var ignored = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in All("Ignore"))
                if (MemberList(c.Arg) is [var ig])
                    ignored.Add(ig);
            foreach (var pr in props)
            {
                if (HasAttr(pr.Attrs, "NotMapped") || IsNav(pr.Full) || ignored.Contains(pr.Name))
                    continue;
                var said = config.GetValueOrDefault(pr.Name, "");
                var colAttr = Regex.Match(pr.Attrs, @"\bColumn(?:Attribute)?\(\s*""([^""]+)""");
                var col = Regex.Match(said, @"\.HasColumnName\(""([^""]+)""\)");
                var max = Regex.Match(said, @"\.HasMaxLength\((\d+)\)");
                var conv = Regex.Match(said, @"\.HasConversion\s*(?:<\s*([\w.]+)\s*>)?\s*\(");
                var bare = CsText.BareType(pr.Full);
                var kind = pr.Full.IndexOfAny(['<', '[']) >= 0 ? null : Find(bare).Type;
                var isValue = ValueKeyword().IsMatch(bare) || kind?.Kind is "enum" or "struct";
                if (kind?.Kind is "class" or "record" && !conv.Success)
                {
                    notDerived.Add(string.Join(" ", "property", pr.Name + ": its type", bare,
                        "is a class of the code and no entity of the model (owned or complex): its columns are not derived"));
                    continue;
                }

                if (HasAttr(pr.Attrs, "ForeignKey"))
                    notDerived.Add(string.Join(" ", "property", pr.Name,
                        "carries [ForeignKey]: that relationship is not read"));
                bool? nullable;
                if (pr.Full.EndsWith('?', StringComparison.Ordinal))
                    nullable = true;
                else if (said.Contains(".IsRequired()", StringComparison.Ordinal) || HasAttr(pr.Attrs, "Required") ||
                         isValue || nullableSetting == true)
                    nullable = false;
                else if (nullableSetting == false && (bare == "string" ||
                                                      pr.Full.EndsWith("[]", StringComparison.Ordinal) ||
                                                      kind is not null))
                    nullable = true;
                else
                    nullable = null;
                e.Columns.Add(new ErColumn(
                    col.Success ? col.Groups[1].Value : colAttr.Success ? colAttr.Groups[1].Value : pr.Name, pr.Name,
                    pr.Full, "", nullable, false,
                    said.Contains(".IsConcurrencyToken()", StringComparison.Ordinal) ||
                    HasAttr(pr.Attrs, "ConcurrencyCheck"),
                    max.Success ? int.Parse(max.Groups[1].Value, CultureInfo.InvariantCulture) : null, null, pr.Line));
            }

            if (hit.Type is not null && e.Columns.Count == 0)
                Lead(notDerived,
                    string.Join(" ", "columns: no public read-write property of", name, "is read as a column"));
            List<string>? hk = null;
            foreach (var c in All("HasKey"))
                if ((hk = MemberList(c.Arg)) is not null)
                    break;
            var keyAttr = props.Where(p => HasAttr(p.Attrs, "Key")).Select(p => p.Name).ToList();
            if (hk is not null)
                e.Key = hk;
            else if (keyAttr.Count > 0)
                e.Key = keyAttr;
            else if ((props.Find(p => p.Name == "Id") ?? props.Find(p => p.Name == name + "Id")) is { } conventional)
                e.Key = [conventional.Name];
            else if (hit.Type is not null)
                Lead(notDerived,
                    string.Join(" ", "primary key: no HasKey in the context, no [Key] and no property named Id or",
                        name + "Id"));
            foreach (var c in All("HasIndex"))
            {
                if (MemberList(c.Arg) is not { } cols)
                {
                    notDerived.Add(string.Join(" ", "an index at", At(c.Index) + ": its columns are an expression"));
                    continue;
                }

                var filter = Regex.Match(c.Chain, @"\.HasFilter\(""((?:[^""\\]|\\.)*)""\)");
                var dbName = Regex.Match(c.Chain, @"\.HasDatabaseName\(""([^""]+)""\)");
                e.Indexes.Add(new ErIndex(cols, c.Chain.Contains(".IsUnique()", StringComparison.Ordinal),
                    filter.Success ? filter.Groups[1].Value : null,
                    dbName.Success ? dbName.Groups[1].Value : null, CsText.LineOf(src, c.Index)));
            }

            foreach (var c in All("HasCheckConstraint"))
            {
                var parts = CsText.SplitTop(c.Arg).ConvertAll(x => x.Trim());

                static string? Lit(string? x)
                {
                    return x is not null && Regex.IsMatch(x, @"^""(?:[^""\\]|\\.)*""$") ? Strings(x)[0] : null;
                }

                var checkName = Lit(parts.ElementAtOrDefault(0));
                var checkText = Lit(parts.ElementAtOrDefault(1));
                if (checkName is not null && checkText is not null)
                    e.Checks.Add(new ErCheck(checkName, checkText));
                else
                    notDerived.Add(string.Join(" ", "check constraint", checkName ?? "(unnamed)",
                        ": its text is an expression"));
            }

            foreach (var c in All("Owns(?:One|Many)"))
                notDerived.Add(string.Join(" ", "an owned type at", At(c.Index) + ": its columns are not derived"));

            string? NavType(string arg, bool many)
            {
                return MemberList(arg) is [var l] && props.Find(x => x.Name == l) is { } p
                    ? (many ? ArgsOf(p.Full).FirstOrDefault() : CsText.BareType(p.Full))
                    : null;
            }

            foreach (var kindName in new[] { "HasOne", "HasMany" })
                foreach (var c in All(kindName))
                {
                    var other = c.Generic is not null ? CsText.BareType(c.Generic) : NavType(c.Arg, kindName == "HasMany");
                    var fk = Regex.Match(c.Chain, @"\.HasForeignKey\s*(?:<\s*(\w+)\s*>)?\s*\(([^()]*)\)");
                    var del = Regex.Match(c.Chain, @"\.OnDelete\(DeleteBehavior\.(\w+)\)");
                    var cols = fk.Success ? MemberList(fk.Groups[2].Value) : null;
                    if (other is null || cols is null)
                    {
                        notDerived.Add(string.Join(" ", "a relationship at",
                            At(c.Index) + ": its other entity or its foreign key is not read"));
                        continue;
                    }

                    var dependent = fk.Groups[1].Success ? fk.Groups[1].Value : kindName == "HasMany" ? other : name;
                    var principal = dependent == name ? other : name;
                    var rel = new ErForeignKey(cols, FullName(principal), del.Success ? del.Groups[1].Value : null,
                        c.Chain.Contains(".IsRequired()", StringComparison.Ordinal),
                        kindName == "HasOne" && c.Chain.Contains(".WithOne(", StringComparison.Ordinal),
                        CsText.LineOf(src, c.Index));
                    if (dependent == name)
                        e.Fks.Add(rel);
                    else
                        foreign.Add((dependent, rel));
                }

            result.Add(new ContextRead(e, notDerived, hit.Parts.FirstOrDefault()?.Project));
        }

        foreach (var (dependent, fk) in foreign)
            if (result.Find(x => x.Entity.Cls == dependent) is { } d)
                d.Entity.Fks.Add(fk);
        return result;
    }

    /// <summary>An entity read from source, with what was not derived and its class's project.</summary>
    internal sealed record ContextRead(ErEntity Entity, List<string> NotDerived, string? Project);

    private sealed record Call(int Index, string? Generic, string Arg, string Chain);

    private sealed record Prop(string Name, string Full, int Line, string Attrs);
}