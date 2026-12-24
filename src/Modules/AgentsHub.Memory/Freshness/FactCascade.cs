using System.Globalization;
using System.Text.RegularExpressions;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentsHub.Memory.Freshness;

/// <summary>When a fact is superseded or retired, marks the live facts whose words name it (<c>F-n</c>) as "changed".</summary>
/// <remarks>
/// The mark is no stale reason. Only facts of the same organisation (and project, when both have one) count: ids of another are never
/// carried into it. Depth and marks per write are capped.
/// </remarks>
public sealed partial class FactCascade
{
    public const int DefaultDepth = 1;
    public const int MaxDepth = 3;
    public const int DefaultCap = 20;
    public const int MaxCap = 500;

    private const int LoggedIds = 20;

    private readonly ILogger _log;

    /// <param name="depth">How many levels of dependents are marked; 0 = off.</param>
    /// <param name="cap">The most facts one write marks.</param>
    public FactCascade(int depth = DefaultDepth, int cap = DefaultCap, ILogger<FactCascade>? log = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(depth);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(depth, MaxDepth);
        ArgumentOutOfRangeException.ThrowIfLessThan(cap, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cap, MaxCap);
        (Depth, Cap, _log) = (depth, cap, log ?? (ILogger)NullLogger.Instance);
    }

    public int Depth { get; }

    public int Cap { get; }

    /// <summary>
    ///     A hub fact id as the hub writes it: <c>F-</c> and a number with no leading zero, not glued to a word, a dash
    ///     or a digit.
    /// </summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}_-])F-([1-9][0-9]{0,17})(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex FactId();

    public static IReadOnlySet<long> Named(params ReadOnlySpan<string?> texts)
    {
        var ids = new HashSet<long>();
        foreach (var text in texts)
            if (text is not null)
                foreach (Match m in FactId().Matches(text))
                    if (long.TryParse(m.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture,
                            out var id))
                        ids.Add(id);
        return ids;
    }

    /// <summary>The mark's line: the fact that changed, and the marked fact it was reached through below the first level.</summary>
    public static string Line(long source, long? via)
    {
        return via is { } v
            ? $"{new FactRef(source)} changed (via {new FactRef(v)})"
            : $"{new FactRef(source)} changed";
    }

    /// <summary>Marks the dependents of the facts this write retired or superseded, on tracked entities; the caller saves.</summary>
    /// <returns>How many got a new mark and how many the cap left out.</returns>
    internal async Task<(int Marked, int Capped)> MarkAsync(MemoryDbContext db, IReadOnlyCollection<Fact> changed,
        DateTimeOffset now, CancellationToken ct)
    {
        var sources = changed.Where(f => f.ValidTo is not null).DistinctBy(f => f.Id).OrderBy(f => f.Id).ToList();
        if (Depth == 0 || sources.Count == 0)
            return (0, 0);
        var changedIds = sources.Select(f => f.Id).ToHashSet();
        var candidates = await db.Facts.AsNoTracking()
            .Where(f => f.ValidTo == null && (f.Text.Contains("F-") || (f.Why != null && f.Why.Contains("F-")) ||
                                              (f.HowToApply != null && f.HowToApply.Contains("F-"))))
            .OrderBy(f => f.Id)
            .Select(f => new Candidate(f.Id, f.OrgId, f.ProjectId, f.SupersedesId, f.Text, f.Why, f.HowToApply))
            .ToListAsync(ct).ConfigureAwait(false);
        var naming = new Dictionary<long, List<Candidate>>();
        foreach (var c in candidates)
            foreach (var id in Named(c.Text, c.Why, c.HowToApply))
                if (id != c.Id)
                    (naming.TryGetValue(id, out var list) ? list : naming[id] = []).Add(c);

        // a successor is never a dependent, including one this write set and has not saved yet, or the fact a merge kept
        var successors = db.ChangeTracker.Entries<Fact>().Select(e => e.Entity)
            .Where(f => f.SupersedesId is { } p && changedIds.Contains(p)).Select(f => f.Id)
            .Concat(sources.Where(s => s.MergedIntoId is not null).Select(s => s.MergedIntoId!.Value)).ToHashSet();

        // each dependent once, at its nearest level; every level is held to the changed fact's organisation and project
        var seen = new HashSet<long>(changedIds);
        var marks = new Dictionary<long, string>();
        var capped = new List<long>();
        var level = sources.Select(s => (Id: s.Id, s.OrgId, s.ProjectId, Root: s.Id)).ToList();
        for (var depth = 1; depth <= Depth && level.Count > 0; depth++)
        {
            var next = new List<(long Id, long OrgId, long? ProjectId, long Root)>();
            foreach (var from in level)
            {
                if (!naming.TryGetValue(from.Id, out var dependents))
                    continue;
                foreach (var d in dependents)
                {
                    if (d.OrgId != from.OrgId || (from.ProjectId is { } p && d.ProjectId is { } q && p != q)
                                              || (d.SupersedesId is { } prev && changedIds.Contains(prev)) ||
                                              successors.Contains(d.Id) || !seen.Add(d.Id))
                        continue;
                    if (marks.Count >= Cap)
                    {
                        capped.Add(d.Id);
                        continue;
                    }

                    marks[d.Id] = Line(from.Root, depth == 1 ? null : from.Id);
                    next.Add((d.Id, from.OrgId, from.ProjectId, from.Root));
                }
            }

            level = next;
        }

        if (capped.Count > 0)
            LogCapped(_log, marks.Count, capped.Count, Cap,
                string.Join(", ", capped.Take(LoggedIds).Select(id => new FactRef(id).ToString())));
        if (marks.Count == 0)
            return (0, capped.Count);

        var ids = marks.Keys.ToList();
        var marked = 0;
        foreach (var fact in await db.Facts.Where(f => ids.Contains(f.Id)).ToListAsync(ct).ConfigureAwait(false))
        {
            // retired by this write and not saved yet: it shows nothing any more
            if (fact.ValidTo is not null)
                continue;
            if (Add(fact, marks[fact.Id], now))
            {
                fact.UpdatedAt = now;
                marked++;
            }
        }

        return (marked, capped.Count);
    }

    private static bool Add(Fact fact, string line, DateTimeOffset now)
    {
        var lines = fact.SourceChanged is { Length: > 0 } text ? text.Split('\n') : [];
        if (lines.Contains(line, StringComparer.Ordinal))
            return false;
        (fact.SourceChanged, fact.SourceChangedAt) = (string.Join('\n', [.. lines, line]), fact.SourceChangedAt ?? now);
        return true;
    }

    /// <summary>A new wording stands, or the fact was verified.</summary>
    internal static void Clear(Fact fact)
    {
        (fact.SourceChanged, fact.SourceChangedAt) = (null, null);
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "fact cascade: {Marked} dependents marked, {Capped} more past the cap of {Cap} left unmarked: {Ids}")]
    static partial void LogCapped(ILogger logger, int marked, int capped, int cap, string ids);

    private sealed record Candidate(
        long Id,
        long OrgId,
        long? ProjectId,
        long? SupersedesId,
        string Text,
        string? Why,
        string? HowToApply);
}