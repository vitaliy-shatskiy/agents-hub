using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Core.Graphql;

/// <summary>A task as of an instant (read-only: no mutation takes these fields).</summary>
/// <param name="Seq">Its last log row at or before <see cref="At" />.</param>
public sealed record TaskVersion(
    long Seq,
    DateTimeOffset At,
    long Revision,
    string Title,
    string Type,
    SiteTaskStatus Status,
    Priority Priority,
    TaskSize? Size,
    double? Hours,
    string? Description,
    string? Design,
    string? Acceptance,
    DateTimeOffset? DeferUntil,
    DateTimeOffset? DueAt,
    IReadOnlyList<string> Labels,
    IReadOnlyList<SiteTaskLinkVersion> Links,
    DateTimeOffset? ClosedAt,
    string? ClosedReason)
{
    internal static TaskVersion Of(TaskVersionView v, DateTimeOffset at)
    {
        var t = v.Task;
        return new TaskVersion(v.Seq, at, t.Revision, t.Title, t.Type, SiteStatuses.FromWord(t.DisplayStatus),
            t.Priority, t.Size,
            t.Hours is { } h ? Math.Round((double)h, 2) : null, t.Description, t.Design, t.Acceptance, t.DeferUntil,
            t.DueAt, t.Labels,
            [
                .. v.Links.Select(l => new SiteTaskLinkVersion(l.Id, l.Type, l.Outgoing,
                    LinkTypes.AffectsReadiness(l.Type), l.OtherDisplayId, l.OtherTitle,
                    l.OtherStatus is { } s ? SiteStatuses.FromWord(s) : null))
            ], t.ClosedAt, t.ClosedReason);
    }
}
