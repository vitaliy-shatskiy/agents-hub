using AgentsHub.Atlas;
using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A node of the Atlas: its attribute rows as stored, its source (first row's file and line, else its first
///     edge's file),
///     its source-changed mark, the off feature switch of its module, its hub project keys.
/// </summary>
[GraphQLName("AtlasNode")]
public sealed record SiteAtlasNode(
    string Ref,
    string Kind,
    string Key,
    string Label,
    bool Work,
    bool Unresolved,
    IReadOnlyList<AtlasNodeAttr> Attrs,
    string? SourcePath,
    int? Line,
    AtlasSourceChange? SourceChanged,
    string? OffSwitch,
    IReadOnlyList<string> ProjectKeys);
