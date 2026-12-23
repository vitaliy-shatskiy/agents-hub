using AgentsHub.Atlas.Tests;

[assembly: AssemblyFixture(typeof(AtlasTemplateWarm))]

namespace AgentsHub.Atlas.Tests;

public sealed class AtlasTemplateWarm() : TemplateWarm(async () => await AtlasTestHost.CreateAsync()), IAsyncLifetime;