using AgentsHub.Memory.Domain;

namespace AgentsHub.Memory;

/// <summary>A filter over facts, keyset-paged by id.</summary>
/// <param name="Scope">Whose facts the caller may see; always given.</param>
/// <param name="AgedOnly">Only live facts that show <c>check:</c>, each with <c>FactView.AgedSince</c>.</param>
public sealed record FactQuery(
    OrgScope Scope,
    long? OrgId = null,
    long? ProjectId = null,
    FactType? Type = null,
    bool IncludeRetired = false,
    bool StaleOnly = false,
    string? Card = null,
    int Limit = 50,
    long AfterId = 0,
    bool HasCheck = false,
    string? Kind = null,
    bool AgedOnly = false);
