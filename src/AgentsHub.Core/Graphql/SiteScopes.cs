using System.Globalization;
using System.Text.RegularExpressions;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using HotChocolate.Resolvers;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     architecture 8.1: the one place every memory field of the site asks what its scope sees, read once a request per scope.
///     V1 facts: <see cref="IMemoryService.VisibleFactsAsync" />. V2 cards: <see cref="IMemoryService.SiteCardsAsync" />, a
///     directory of the scope shows the card and every fact it holds is seen. V3 paths and names: <see cref="PathOf" />,
///     <see cref="Reasons" />, <see cref="Roots" />, <see cref="OwnsDirectory" />. V5 counts take the same sets.
/// </summary>
public sealed partial class SiteScopes
{
    /// <summary>What a stale reason says in place of a card or file the scope does not see.</summary>
    public const string Redacted = "(outside this scope)";

    private readonly HashSet<long> _cards;
    private readonly ILookup<string, long> _cardsByKey;
    private readonly IReadOnlyDictionary<long, string> _orgNames;
    private readonly HashSet<long> _personal;
    private readonly IReadOnlyList<(string Key, bool Owned)> _places;
    private readonly long? _projectOrg;
    private readonly IReadOnlyDictionary<long, ProjectView> _projects;

    private readonly OrgScope _scope;

    private SiteScopes(OrgScope scope, HashSet<long> personal, long? projectOrg, HashSet<long> cards,
        ILookup<string, long> cardsByKey, IReadOnlyList<MemoryRoot> roots,
        IReadOnlyList<(string Key, bool Owned)> places, IReadOnlyDictionary<long, string> orgNames,
        IReadOnlyDictionary<long, ProjectView> projects)
    {
        (_scope, _personal, _projectOrg, _cards, _cardsByKey, Roots, _places) =
            (scope, personal, projectOrg, cards, cardsByKey, roots, places);
        (_orgNames, _projects) = (orgNames, projects);
        HiddenSources = [.. cardsByKey.Where(at => !at.Any(cards.Contains)).Select(at => at.Key)];
        SeenCards = [.. cardsByKey.Where(at => at.Any(cards.Contains)).Select(at => at.Key)];
    }

    /// <summary>
    ///     V2 by path: the path, as the graph keys a card's node, of every card the scope sees (<see cref="SeesCardAt" />
    ///     true).
    /// </summary>
    public IReadOnlyCollection<string> SeenCards { get; }

    /// <summary>
    ///     V2 over the graph's edges: the path, as the graph stores an edge's source, of every card the scope does not see (a
    ///     deleted
    ///     card too, now and in every past picture). An edge parsed from one is no edge of the scope: not listed, not counted,
    ///     not walked.
    /// </summary>
    public IReadOnlyCollection<string> HiddenSources { get; }

    /// <summary>The configured roots the scope owns whole (a directory of the scope's, <see cref="OwnsDirectory" />).</summary>
    public IReadOnlyList<MemoryRoot> Roots { get; }

    /// <summary>
    ///     Whether a read outside the memory pages (the graph's) applies this rule: with the memory service there, unless the
    ///     hub's
    ///     switches say the memory is off. A host that registers the service without the switches keeps the rule (fails
    ///     closed).
    /// </summary>
    public static bool Applies(IMemoryService? memory, HubFeatures? features)
    {
        return memory is not null && features is not { Memory: false };
    }

    /// <summary>The request's view of <paramref name="scope" />.</summary>
    public static Task<SiteScopes> OfAsync(FactScope scope, IResolverContext context, CancellationToken ct)
    {
        return MemoryRequest.Of(context).ScopesAsync(scope, context.Services, TaskScopes.Of(context), ct);
    }

    /// <remarks>Every service is taken before the first await: the resolver's services may end before the read does.</remarks>
    /// <param name="known">
    ///     The request's organisations and projects, read once for all its reads; null outside a request (the
    ///     pipe): read here.
    /// </param>
    internal static Task<SiteScopes> LoadAsync(FactScope scope, IServiceProvider services, TaskScopes? known,
        CancellationToken ct)
    {
        return LoadAsync(scope, MemoryReads.Service<IMemoryService>(services),
            services.GetRequiredService<IUbtService>(), services.GetRequiredService<MemoryConfig>(), known, ct);
    }

    private static async Task<SiteScopes> LoadAsync(FactScope scope, IMemoryService memory, IUbtService ubt,
        MemoryConfig config, TaskScopes? known, CancellationToken ct)
    {
        var configured = config.Roots;
        var orgs = await (known?.OrgsAsync(ct) ?? ubt.OrgsAsync(ct)).ConfigureAwait(false);
        var projects = await (known?.ProjectsAsync(ct) ?? ubt.ProjectsAsync(ct)).ConfigureAwait(false);
        var personal = orgs.Where(o => o.DataClass == DataClass.Personal).Select(o => o.Id).ToHashSet();
        var projectOrg = scope.Scope.ProjectId is { } pid ? projects.FirstOrDefault(p => p.Id == pid)?.OrgId : null;
        // cards and card paths in one read, against the organisations and projects just read
        var set = await memory.SiteCardSetAsync(scope.Scope, orgs, projects, ct).ConfigureAwait(false);
        var cards = set.Seen.ToHashSet();
        var paths = set.Paths;
        var roots = new List<MemoryRoot>();
        var places = new List<(string Key, bool Owned)>();
        foreach (var root in configured)
        {
            var org = orgs.FirstOrDefault(o => string.Equals(o.Name, root.Org, StringComparison.OrdinalIgnoreCase));
            var project = root.ProjectKey is { } key
                ? projects.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
                : null;
            var owned = org is not null && (root.ProjectKey is null || project is not null)
                                        && SiteScope.OwnsDirectory(scope.Scope, org.Id, project?.Id, personal,
                                            projectOrg);
            if (owned)
                roots.Add(root);
            // both the configured path and the real one: a root behind a junction, where cards and stale reasons name real paths
            foreach (var place in new[] { root.Path, root.RepoPath }.OfType<string>())
                foreach (var placeKey in new[] { Key(Path.GetFullPath(place)), Key(RealPath(place)) }.Distinct(
                             StringComparer.OrdinalIgnoreCase))
                    places.Add((placeKey, owned));
        }

        return new SiteScopes(scope.Scope, personal, projectOrg, cards,
            paths.ToLookup(p => Key(p.RealPath), p => p.Id, StringComparer.OrdinalIgnoreCase),
            roots, places, orgs.ToDictionary(o => o.Id, o => o.Name), projects.ToDictionary(p => p.Id));
    }

    /// <summary>The capsule's redaction of stale reasons: <see cref="ReasonText" /> of the project's scope, outside a request.</summary>
    public static async Task<Func<string?, string?>> ProjectReasonsAsync(long projectId, IMemoryService memory,
        IUbtService ubt, MemoryConfig config, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(ubt);
        ArgumentNullException.ThrowIfNull(config);
        var scope = new FactScope(OrgScope.Project(projectId), "p:" + projectId.ToString(CultureInfo.InvariantCulture));
        return (await LoadAsync(scope, memory, ubt, config, null, ct).ConfigureAwait(false)).ReasonText;
    }

    /// <summary>The place with every link on it resolved; itself when it cannot be read (a root that is gone).</summary>
    private static string RealPath(string place)
    {
        try
        {
            return RealPaths.Resolve(place);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            return Path.GetFullPath(place);
        }
    }

    /// <summary>V3: the project is one whose directories the scope owns whole (D108).</summary>
    public bool OwnsProject(ProjectView project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return OwnsDirectory(project.OrgId, project.Id);
    }

    /// <summary>
    ///     V3 over a change-log value that is an organisation's id: its name when the scope shows that organisation's facts
    ///     (its own,
    ///     its project's, or - a project's scope - a personal one, D108), else <see cref="Redacted" />; a value that is no id
    ///     stays.
    /// </summary>
    public string? OrgLabel(string? value)
    {
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return value;
        var shown = _scope.Every || OwnsDirectory(id, null) ||
                    (_scope.ProjectId is not null && (id == _projectOrg || _personal.Contains(id)));
        return shown && _orgNames.TryGetValue(id, out var name) ? name : Redacted;
    }

    /// <summary>
    ///     V3 over a change-log value that is a project's id: its key when the scope owns the project (
    ///     <see cref="OwnsProject" />),
    ///     else <see cref="Redacted" />; a value that is no id stays.
    /// </summary>
    public string? ProjectLabel(string? value)
    {
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return value;
        return _projects.TryGetValue(id, out var project) && OwnsProject(project) ? project.Key : Redacted;
    }

    /// <summary>V2(a) for a whole directory: the scope owns it (a directory count, an import root).</summary>
    public bool OwnsDirectory(long orgId, long? projectId)
    {
        return SiteScope.OwnsDirectory(_scope, orgId, projectId, _personal, _projectOrg);
    }

    /// <summary>V2(a) for one card in a directory (a card's project is named from such a directory only).</summary>
    public bool OwnsCardIn(CardShown directory, FactType? cardType)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return SiteScope.OwnsCardIn(_scope, directory.OrgId, directory.ProjectId, cardType, _personal, _projectOrg);
    }

    /// <summary>V2: the scope sees the card.</summary>
    public bool Sees(long cardId)
    {
        return _cards.Contains(cardId);
    }

    /// <summary>
    ///     V3: <paramref name="path" /> when it is a card the scope sees, or - no card's - lies in a root the scope owns
    ///     whole; else
    ///     null (a card it does not see, a root it does not own, or no root at all).
    /// </summary>
    public string? PathOf(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        return Seen(Key(path)) is true ? path : null;
    }

    /// <summary>
    ///     V3 over stale reasons: a "&lt;source&gt; changed" or "gone" part naming an unseen card, or a file of an unowned root,
    ///     says <see cref="Redacted" />; a source in no root stays.
    /// </summary>
    public IReadOnlyList<string> Reasons(IReadOnlyList<string> reasons)
    {
        ArgumentNullException.ThrowIfNull(reasons);
        return [.. reasons.Select(Reason)];
    }

    /// <summary><see cref="Reasons" /> over one stored value (reasons joined by line breaks); null stays null.</summary>
    public string? ReasonText(string? text)
    {
        return text is null ? null : string.Join('\n', text.Split('\n').Select(Reason));
    }

    private string Reason(string reason)
    {
        return string.Join("; ", SourceEnd().Split(reason).Select(part =>
        {
            var space = part.LastIndexOf(' ', StringComparison.Ordinal);
            if (space <= 0 || part[(space + 1)..] is not ("changed" or "gone"))
                return part;
            return Seen(Key(part[..space])) is false ? $"{Redacted}{part[space..]}" : part;
        }));
    }

    /// <summary>
    ///     V2 by a card's path as the graph keys it (<see cref="CardFingerprinter.NodeKey" />): true, a card there the scope
    ///     sees;
    ///     false, a card there it does not see; null, no card there.
    /// </summary>
    public bool? SeesCardAt(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var card = key.TrimEnd('/');
        return _cardsByKey.Contains(card) ? _cardsByKey[card].Any(_cards.Contains) : null;
    }

    /// <summary>
    ///     V3 over a graph edge's source: a card's path only when the scope sees the card, else null; a source that is no card
    ///     (a
    ///     repository's file, a fact's own node) stays - the graph shows an organisation's files whole (D161).
    /// </summary>
    public string? SourceOf(string? source)
    {
        return source is not null && SeesCardAt(source) is false ? null : source;
    }

    /// <summary>
    ///     True: a seen card or a path in an owned place; false: an unseen card or a path only in unowned places; null: no card
    ///     and no configured place. A commit key "&lt;repository&gt;@&lt;hash&gt;" is judged by its repository.
    /// </summary>
    private bool? Seen(string key)
    {
        if (SeesCardAt(key) is { } card)
            return card;
        // only an '@' after the last '/': a folder named "a@b" is part of the path
        var at = key.LastIndexOf('@', StringComparison.Ordinal);
        if (at > key.LastIndexOf('/', StringComparison.Ordinal))
            key = key[..at];
        bool? seen = null;
        foreach (var (place, owned) in _places)
            if (key.Equals(place, StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith(place + "/", StringComparison.OrdinalIgnoreCase))
                seen = owned || seen is true;
        return seen;
    }

    private static string Key(string path)
    {
        return CardFingerprinter.NodeKey(path).TrimEnd('/');
    }

    /// <summary>
    ///     The "; " between two sources of one reason: only the one after "changed" or "gone", so a source whose own path
    ///     holds
    ///     "; " stays whole.
    /// </summary>
    // a lookbehind: NonBacktracking cannot run it, so a match timeout bounds it (the pattern is linear: never reached)
    [GeneratedRegex("(?<= changed| gone); ", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SourceEnd();
}