using AgentsHub.Atlas;
using AgentsHub.Core.Graphql;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Core;

/// <summary>
///     Whose graph a read sees (D108, D153, D161): the scope's <see cref="OrgScope" />, the organisations it walks
///     (<see cref="VisibleOrgsAsync" />) and the fact filter every explorer read passes (<see cref="Admit" />).
/// </summary>
public static class GraphScopes
{
    /// <summary>The organisation filter's words; any other <c>org</c> names an organisation.</summary>
    public const string AllWord = "ALL", PersonalWord = "PERSONAL", WorkWord = "WORK";

    /// <summary>
    ///     At most this many fact ids per <see cref="IMemoryService.VisibleFactsAsync" /> call (it refuses more than
    ///     201).
    /// </summary>
    public const int VisibleChunk = 200;

    /// <summary>
    ///     The scope of a site graph read: nothing named = the personal organisations only (D161, D144); a project: those and
    ///     its own; <c>WORK</c>: the work organisation; <c>PERSONAL</c>; any other <c>org</c> by name, alone.
    /// </summary>
    /// <exception cref="RefusedException">
    ///     The filter and the project disagree, or <c>WORK</c> without a project over several work
    ///     organisations.
    /// </exception>
    /// <exception cref="NotFoundException">An unknown project or organisation.</exception>
    public static Task<OrgScope> ScopeOfAsync(IUbtService ubt, string? project, string? org, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return ScopeOfCoreAsync(ubt.OrgsAsync, ubt.ProjectsAsync, project, org, ct);
    }

    /// <summary>
    ///     <see cref="ScopeOfAsync(IUbtService, string, string, CancellationToken)" /> over a request's organisations and
    ///     projects, read once
    ///     for all its reads (<see cref="Graphql.TaskScopes" />).
    /// </summary>
    public static Task<OrgScope> RequestScopeOfAsync(TaskScopes scopes, string? project, string? org,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        return ScopeOfCoreAsync(scopes.OrgsAsync, scopes.ProjectsAsync, project, org, ct);
    }

    private static async Task<OrgScope> ScopeOfCoreAsync(Func<CancellationToken, Task<IReadOnlyList<OrgView>>> orgsOf,
        Func<CancellationToken, Task<IReadOnlyList<ProjectView>>> projectsOf,
        string? project, string? org, CancellationToken ct)
    {
        var p = string.IsNullOrWhiteSpace(project)
            ? null
            : (await projectsOf(ct).ConfigureAwait(false)).FirstOrDefault(x =>
                  string.Equals(x.Key, project.Trim(), StringComparison.Ordinal))
              ?? throw new NotFoundException($"project {project} does not exist");
        if (string.IsNullOrWhiteSpace(org) || string.Equals(org, AllWord, StringComparison.OrdinalIgnoreCase))
            return OrgScope.ForProject(p?.Id);
        var orgs = await orgsOf(ct).ConfigureAwait(false);

        bool IsWork(long id)
        {
            return orgs.FirstOrDefault(o => o.Id == id)?.DataClass == DataClass.Work;
        }

        if (string.Equals(org, WorkWord, StringComparison.OrdinalIgnoreCase))
        {
            if (p is not null)
                return IsWork(p.OrgId)
                    ? OrgScope.Organisation(p.OrgId)
                    : throw new RefusedException($"project {p.Key} is not a work project");
            var work = orgs.Where(o => o.DataClass == DataClass.Work).ToList();
            return work.Count == 1
                ? OrgScope.Organisation(work[0].Id)
                : throw new RefusedException(work.Count == 0
                    ? "this hub has no work organisation"
                    : "several work organisations: name a project");
        }

        if (string.Equals(org, PersonalWord, StringComparison.OrdinalIgnoreCase))
            return p is null ? OrgScope.PersonalOnly
                : !IsWork(p.OrgId) ? OrgScope.Project(p.Id)
                : throw new RefusedException($"project {p.Key} is not a personal project");
        if (p is not null)
            throw new RefusedException("name a project or an organisation, not both");
        return OrgScope.Organisation(
            (orgs.FirstOrDefault(o => string.Equals(o.Name, org.Trim(), StringComparison.OrdinalIgnoreCase))
             ?? throw new NotFoundException($"organisation {org} does not exist")).Id);
    }

    /// <summary>
    ///     The organisations whose graph a scope walks: the one named; else the personal ones and the project's own (as
    ///     <c>AtlasService</c> scopes a question).
    /// </summary>
    public static Task<IReadOnlyCollection<long>> VisibleOrgsAsync(IUbtService ubt, OrgScope scope,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return VisibleOrgsCoreAsync(ubt.OrgsAsync, ubt.ProjectsAsync, scope, ct);
    }

    /// <summary>
    ///     <see cref="VisibleOrgsAsync(IUbtService, OrgScope, CancellationToken)" /> over a request's organisations and
    ///     projects (<see cref="Graphql.TaskScopes" />).
    /// </summary>
    public static Task<IReadOnlyCollection<long>> RequestVisibleOrgsAsync(TaskScopes scopes, OrgScope scope,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        return VisibleOrgsCoreAsync(scopes.OrgsAsync, scopes.ProjectsAsync, scope, ct);
    }

    private static async Task<IReadOnlyCollection<long>> VisibleOrgsCoreAsync(
        Func<CancellationToken, Task<IReadOnlyList<OrgView>>> orgsOf,
        Func<CancellationToken, Task<IReadOnlyList<ProjectView>>> projectsOf, OrgScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.OrgId is { } named)
            return [named];
        var visible = (await orgsOf(ct).ConfigureAwait(false)).Where(o => o.DataClass == DataClass.Personal)
            .Select(o => o.Id).ToHashSet();
        if (scope.ProjectId is { } pid)
            visible.Add((await projectsOf(ct).ConfigureAwait(false)).First(p => p.Id == pid).OrgId);
        return visible;
    }

    /// <summary>
    ///     The explorer's fact visibility for <paramref name="scope" />: every node that is not a fact, and the facts
    ///     <see cref="IMemoryService.VisibleFactsAsync" /> sees (at most <see cref="VisibleChunk" /> ids a call); a fact key
    ///     that does not parse
    ///     is refused. With the memory off, organisations alone (as <c>GraphShow</c>).
    /// </summary>
    public static AdmitNodes Admit(IMemoryService? memory, OrgScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return async (nodes, ct) =>
        {
            var admitted = nodes.Where(n => n.Ref.Kind != NodeKinds.Fact).Select(n => n.Id).ToHashSet();
            var facts = nodes.Where(n => n.Ref.Kind == NodeKinds.Fact).ToList();
            if (memory is null)
            {
                admitted.UnionWith(facts.Select(n => n.Id));
                return admitted;
            }

            var byFact = new Dictionary<long, List<long>>();
            foreach (var n in facts)
                if (FactOf(n.Ref) is { } id)
                {
                    if (!byFact.TryGetValue(id, out var nodeIds))
                        byFact[id] = nodeIds = [];
                    nodeIds.Add(n.Id);
                }

            foreach (var chunk in byFact.Keys.Order().Chunk(VisibleChunk))
                foreach (var seen in await memory.VisibleFactsAsync(chunk, scope, ct).ConfigureAwait(false))
                    if (byFact.TryGetValue(seen, out var nodeIds))
                        admitted.UnionWith(nodeIds);
            return admitted;
        };
    }

    /// <summary>
    ///     The one place an <see cref="Atlas.AtlasScope" /> is built (D178). A site read passes <paramref name="seen" />, the
    ///     Graph place's memory rule (architecture 8.1, V6, <c>GraphMemory</c>); without it the fact filter <see cref="Admit" /> and no
    ///     hidden source.
    /// </summary>
    /// <exception cref="RefusedException">As <see cref="ScopeOfAsync" />.</exception>
    /// <exception cref="NotFoundException">As <see cref="ScopeOfAsync" />.</exception>
    public static async Task<AtlasScope> AtlasScopeAsync(IUbtService ubt, IMemoryService? memory, string? project,
        string? org, CancellationToken ct,
        Func<OrgScope, IReadOnlyCollection<long>, CancellationToken,
            Task<(AdmitNodes Admit, IReadOnlyCollection<string> HiddenSources)>>? seen = null)
    {
        var scope = await ScopeOfAsync(ubt, project, org, ct).ConfigureAwait(false);
        var orgs = await VisibleOrgsAsync(ubt, scope, ct).ConfigureAwait(false);
        var (admit, hidden) =
            seen is null ? (Admit(memory, scope), []) : await seen(scope, orgs, ct).ConfigureAwait(false);
        return new AtlasScope(orgs, admit, $"{project?.Trim()}|{org?.Trim().ToUpperInvariant()}")
        { HiddenSources = hidden };
    }

    /// <summary>The fact a <c>fact:F-n</c> node stands for; null for any other node and for a key that does not parse.</summary>
    public static long? FactOf(NodeRef node)
    {
        return node.Kind == NodeKinds.Fact && FactRef.TryParse(node.Key, out var fact) ? fact.Id : null;
    }
}