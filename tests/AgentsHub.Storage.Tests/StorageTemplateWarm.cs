using AgentsHub.Storage.Tests;

[assembly: AssemblyFixture(typeof(StorageTemplateWarm))]

namespace AgentsHub.Storage.Tests;

public sealed class StorageTemplateWarm() : TemplateWarm(async () => await TempHubDb.CreateAsync()), IAsyncLifetime;