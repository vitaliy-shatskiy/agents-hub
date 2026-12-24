using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.TestSupport;

/// <summary>Test hubs build the GraphQL schema on its first use, not at start: most tests never query it, and the eager build compiles every resolver once per hub.</summary>
public static class LazyGraphql
{
    public static void Apply(WebApplicationBuilder b)
    {
        ArgumentNullException.ThrowIfNull(b);
        b.Services.AddGraphQLServer().ModifyOptions(o => o.LazyInitialization = true)
            .ModifyRequestOptions(o => o.ExecutionTimeout = TestTimeouts.Hang);
    }
}
