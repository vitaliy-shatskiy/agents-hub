using System.ComponentModel;
using System.Globalization;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     Whose facts a read sees (D144): a project's, an organisation's, or - neither named - the personal ones only.
///     Never both.
/// </summary>
[GraphQLName("FactScopeInput")]
public sealed class FactScopeInput
{
    public string? Project { get; init; }
    public string? Org { get; init; }
}

/// <summary>
///     The site's fact filter (<see cref="FactFilter" />); <see cref="Personal" /> shows the personal group,
///     <see cref="Text" /> is a
///     full-text filter over text, why and how.
/// </summary>
[GraphQLName("FactFilterInput")]
public sealed class FactFilterInput
{
    public required FactScopeInput Scope { get; init; }

    /// <summary>The facts of one card (its <c>MemoryCard</c> id).</summary>
    [ID("MemoryCard")]
    public long? Card { get; init; }

    public IReadOnlyList<FactType>? Types { get; init; }

    [DefaultValue(false)] public bool StaleOnly { get; init; }

    [DefaultValue(false)] public bool NeedsCheckOnly { get; init; }

    [DefaultValue(false)] public bool ConflictsOnly { get; init; }

    [DefaultValue(false)] public bool FileOwnedOnly { get; init; }

    [DefaultValue(true)] public bool Personal { get; init; } = true;

    [DefaultValue(false)] public bool IncludeRetired { get; init; }

    public string? Text { get; init; }

    /// <summary>The module's filter over the resolved scope.</summary>
    internal FactFilter ToFilter(FactScope scope)
    {
        return new FactFilter(scope.Scope, Card, Types, StaleOnly, NeedsCheckOnly, ConflictsOnly, FileOwnedOnly,
            Personal,
            IncludeRetired, Text);
    }
}

/// <summary>
///     A resolved scope and its loader key: one rule for every memory read of the site (the pipe's,
///     <c>MemoryGrpcService</c>).
/// </summary>
public sealed record FactScope(OrgScope Scope, string Key)
{
    public const string BothNamed = "name a project or an organisation, not both";

    public static FactScope Personal { get; } = new(OrgScope.PersonalOnly, "");

    /// <summary>
    ///     The scope a request names, resolved in the pipe's order (<c>MemoryGrpcService.ScopeAsync</c>): an organisation, or
    ///     a project, or the personal ones. <see cref="OrgScope.EveryOrganisation" /> is never built here.
    /// </summary>
    /// <exception cref="RefusedException">Both a project and an organisation.</exception>
    /// <exception cref="NotFoundException">No such project or organisation.</exception>
    public static async Task<FactScope> OfAsync(FactScopeInput input, IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (project, org) = (Named(input.Project), Named(input.Org));
        var scopes = TaskScopes.Of(context);
        if (org is not null)
        {
            var o = (await scopes.OrgsAsync(ct).ConfigureAwait(false)).FirstOrDefault(x =>
                        string.Equals(x.Name, org, StringComparison.OrdinalIgnoreCase))
                    ?? throw new NotFoundException($"organisation {org} does not exist");
            if (project is not null)
                throw new RefusedException(BothNamed);
            return new FactScope(OrgScope.Organisation(o.Id), $"o:{o.Id}");
        }

        if (project is not null)
        {
            var p = (await scopes.ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(x =>
                        string.Equals(x.Key, project, StringComparison.Ordinal))
                    ?? throw new NotFoundException($"project {project} does not exist");
            return new FactScope(OrgScope.Project(p.Id), $"p:{p.Id}");
        }

        return Personal;
    }

    /// <summary>
    ///     The site scope of a module scope a read resolved itself (the graph's, a task card's), under the key
    ///     <see cref="OfAsync" /> gives the same scope.
    /// </summary>
    /// <exception cref="ArgumentException"><see cref="OrgScope.EveryOrganisation" />: never a site scope.</exception>
    public static FactScope Of(OrgScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.Every)
            throw new ArgumentException("every organisation is not a site scope", nameof(scope));
        return scope.ProjectId is { } project ? new FactScope(scope, $"p:{project}") :
            scope.OrgId is { } org ? new FactScope(scope, $"o:{org}") : Personal;
    }

    /// <summary>The scope a <see cref="Key" /> stands for (a loader key back to its scope).</summary>
    public static FactScope FromKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length == 0)
            return Personal;
        var id = long.Parse(key.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture);
        return key[0] switch
        {
            'p' => new FactScope(OrgScope.Project(id), key),
            'o' => new FactScope(OrgScope.Organisation(id), key),
            _ => throw new ArgumentException($"'{key}' is not a scope key", nameof(key))
        };
    }

    private static string? Named(string? s)
    {
        return string.IsNullOrEmpty(s) ? null : s;
    }
}