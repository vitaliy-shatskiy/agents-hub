using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>A scenario of the Dynamic view as the home's tree lists it: its ref, its key (the view's path), its label.</summary>
[GraphQLName("AtlasScenario")]
public sealed record SiteAtlasScenario(string Ref, string Key, string Label);
