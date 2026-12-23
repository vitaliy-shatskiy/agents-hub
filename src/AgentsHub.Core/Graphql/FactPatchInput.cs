using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A change to a fact's wording or kind; null = unchanged, "" clears why, how and kind. A new text, why or how is a
///     new fact
///     that supersedes this one. No check fields: a check is registered code (D95).
/// </summary>
[GraphQLName("FactPatchInput")]
public sealed class FactPatchInput
{
    public string? Text { get; init; }
    public string? Why { get; init; }
    public string? HowToApply { get; init; }
    public string? Kind { get; init; }
}
