using System.Globalization;
using System.Text.Json;
using AgentsHub.Contracts;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Import;

namespace AgentsHub.Cli.Import;

/// <summary>
///     A field whose hub value differs from the source. <see cref="ExternalId" /> is the backlog id as written (<c>7</c>,
///     <c>7~9</c>,
///     <c>L12</c>), other systems prefixed (<c>open-threads:1</c>); a missing task is the field <c>task</c>.
/// </summary>
public sealed record Mismatch(string ExternalId, string Field, string? Source, string? Hub);

public sealed record StatusCount(string Status, int Source, int Hub);

/// <summary>
///     The outcome of <see cref="ImportVerifier.Compare" />; <see cref="OtherTasks" /> counts the project's tasks of no
///     source system,
///     which are not compared.
/// </summary>
public sealed record VerifyReport(IReadOnlyList<StatusCount> Counts, IReadOnlyList<Mismatch> Mismatches, int OtherTasks)
{
    public bool Passed => Mismatches.Count == 0 && Counts.All(c => c.Source == c.Hub);
}

/// <summary>Compares the mapped source rows with the hub's export of the project, field by field per external id.</summary>
public static class ImportVerifier
{
    public static string StatusText(ItemStatus s)
    {
        return JsonNamingPolicy.SnakeCaseLower.ConvertName(s.ToString());
    }

    public static string Instant(DateTimeOffset at)
    {
        return at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Matches each row to the hub task with its external system and id and compares field by field; a row with no task
    ///     and a task with no row are mismatches of the field <c>task</c>.
    /// </summary>
    public static VerifyReport Compare(IReadOnlyList<ImportRow> source, IReadOnlyList<ExportItem> hub)
    {
        var systems = source.Select(r => r.ExternalSystem).ToHashSet(StringComparer.Ordinal);
        var imported = hub.Where(i => i.Task.HasExternalSystem && systems.Contains(i.Task.ExternalSystem)).ToList();
        var byKey = imported.ToDictionary(i => (i.Task.ExternalSystem, i.Task.ExternalId));
        var mismatches = new List<Mismatch>();
        foreach (var r in source)
        {
            var name = Name(r.ExternalSystem, r.ExternalId);
            if (!byKey.Remove((r.ExternalSystem, r.ExternalId), out var item))
            {
                mismatches.Add(new Mismatch(name, "task", "present", "missing"));
                continue;
            }

            var t = item.Task;
            Check("number", Number(r.Number), Number(Output.NumberOf(t.DisplayId)));
            Check("type", r.Type, t.Type);
            Check("status", StatusText(r.Status), t.Status);
            Check("title", r.Title, t.Title);
            Check("description", r.Description, t.HasDescription ? t.Description : null);
            Check("size", r.Size?.ToString(), t.HasSize ? t.Size : null);
            Check("closedAt", r.ClosedAt is { } closed ? Instant(closed) : null,
                t.HasClosedAt ? Instant(DateTimeOffset.FromUnixTimeMilliseconds(t.ClosedAt)) : null);
            Check("closedReason", r.ClosedReason, t.HasClosedReason ? t.ClosedReason : null);
            Check("labels", string.Join(' ', r.Labels.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)),
                string.Join(' ', t.Labels.Order(StringComparer.Ordinal)));
            var key = t.DisplayId[..t.DisplayId.LastIndexOf('-', StringComparison.Ordinal)];
            Check("links", Links(r.Links.Select(l => (l.Type, $"{key}-{Number(l.ToNumber)}"))),
                Links(item.Links.Select(l => (l.Type, l.To))));
            var notes = item.Notes.Select(n => n.Text).ToList();
            if (!notes.SequenceEqual(r.Notes))
                mismatches.Add(new Mismatch(name, "notes", string.Join('\n', r.Notes), string.Join('\n', notes)));

            void Check(string field, string? want, string? got)
            {
                if (want != got)
                    mismatches.Add(new Mismatch(name, field, want, got));
            }
        }

        foreach (var item in byKey.Values)
            mismatches.Add(new Mismatch(Name(item.Task.ExternalSystem, item.Task.ExternalId), "task", "missing",
                item.Task.DisplayId));

        var counts = Enum.GetValues<ItemStatus>().Select(StatusText)
            .Select(s => new StatusCount(s, source.Count(r => StatusText(r.Status) == s),
                imported.Count(i => i.Task.Status == s)))
            .Where(c => c.Source + c.Hub > 0).ToList();
        return new VerifyReport(counts, mismatches, hub.Count - imported.Count);
    }

    private static string Name(string system, string externalId)
    {
        return system == BacklogMapper.BacklogSystem ? externalId : $"{system}:{externalId}";
    }

    private static string Number(long n)
    {
        return n.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>A set of links from one task as text: <c>type TARGET</c>, sorted, <c>; </c>-separated.</summary>
    private static string Links(IEnumerable<(string Type, string To)> links)
    {
        return string.Join("; ",
            links.Select(l => $"{l.Type} {l.To}").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }
}