using AgentsHub.Memory.Tests;

[assembly: AssemblyFixture(typeof(HubTemplates))]

namespace AgentsHub.Memory.Tests;

public sealed class HubTemplates() : TemplateWarm(
    async () => await MemoryTestHost.CreateAsync(),
    async () => await TempHubDb.CreateAsync(MemoryTestHost.WithGraph, null, MemoryTestHost.Derived)), IAsyncLifetime;