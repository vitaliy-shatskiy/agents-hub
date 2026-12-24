using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The switch screen's rows: configured roots and hub directories, one per key, personal organisations first, then
///     config order; at most 200.
/// </summary>
public static class DirectoryRows
{
    public const int Max = 200;

    /// <param name="onlyKey">One directory's row only, read past the cap; null: the list.</param>
    public static async Task<IReadOnlyList<DirectoryRow>> ReadAsync(IResolverContext context, CancellationToken ct,
        string? onlyKey = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var directories = MemoryReads.Service<IMemoryDirectories>(context.Services);
        var config = context.Services.GetRequiredService<MemoryConfig>();
        var reader = context.Services.GetRequiredService<HubReader>();
        var scopes = TaskScopes.Of(context);
        var orgs = await scopes.OrgsAsync(ct).ConfigureAwait(false);
        var projects = await scopes.ProjectsAsync(ct).ConfigureAwait(false);
        var hub = await directories.ListAsync(ct).ConfigureAwait(false);
        var facts = await reader.ReadAsync<MemoryDbContext, Dictionary<long, int>>(async (db, c) =>
            (await (from v in db.CardVisibilities
                    where !v.IsRemoved
                    join cf in db.CardFacts on v.CardId equals cf.CardId
                    where !cf.IsRemoved
                    join f in db.Facts on cf.FactId equals f.Id
                    where f.ValidTo == null
                    select new { v.DirectoryId, f.Id }).Distinct().ToListAsync(c).ConfigureAwait(false))
            .GroupBy(x => x.DirectoryId).ToDictionary(g => g.Key, g => g.Count()), ct).ConfigureAwait(false);
        var running = directories.InProgress is { } path ? MemoryActions.DirectoryKey(path) : null;
        var byKey = hub.GroupBy(d => MemoryActions.DirectoryKey(d.Path), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var rows = new List<DirectoryRow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        DirectoryRow Row(string key, string rootPath, long orgId, long? projectId, int order)
        {
            var d = byKey.GetValueOrDefault(key);
            var org = orgs.FirstOrDefault(o => o.Id == orgId);
            var state = d is null ? SiteDirectoryState.NotImported
                : string.Equals(running, key, StringComparison.Ordinal) ? SiteDirectoryState.Switching
                : d.State == DirectoryState.Flipped ? SiteDirectoryState.Switched : SiteDirectoryState.Shadow;
            return new DirectoryRow(key, d?.Path ?? rootPath, d?.RealPath, orgId, org?.Name ?? "",
                org?.DataClass == DataClass.Work, d?.ProjectId ?? projectId,
                d?.Cards ?? 0, d is null ? 0 : facts.GetValueOrDefault(d.Id), state, d?.FlippedAt, order);
        }

        for (var i = 0; i < config.Roots.Count; i++)
        {
            var root = config.Roots[i];
            var key = MemoryActions.DirectoryKey(root.Path);
            // a root naming an organisation or project that does not exist (yet) is listed under no organisation
            var orgId = orgs.FirstOrDefault(o => string.Equals(o.Name, root.Org, StringComparison.OrdinalIgnoreCase))
                ?.Id ?? 0;
            var projectId = root.ProjectKey is { } pk
                ? projects.FirstOrDefault(p => string.Equals(p.Key, pk, StringComparison.OrdinalIgnoreCase))?.Id
                : null;
            if (seen.Add(key))
                rows.Add(Row(key, root.Path, byKey.GetValueOrDefault(key)?.OrgId ?? orgId, projectId, i));
        }

        var next = config.Roots.Count;
        foreach (var d in hub)
        {
            var key = MemoryActions.DirectoryKey(d.Path);
            if (seen.Add(key))
                rows.Add(Row(key, d.Path, d.OrgId, d.ProjectId, next++));
        }

        var personal = orgs.Where(o => o.DataClass == DataClass.Personal).Select(o => o.Id).ToHashSet();
        if (onlyKey is not null)
            return [.. rows.Where(r => string.Equals(r.Key, onlyKey, StringComparison.Ordinal))];
        return [.. rows.OrderBy(r => personal.Contains(r.OrgId) ? 0 : 1).ThenBy(r => r.ConfigOrder).Take(Max)];
    }
}
