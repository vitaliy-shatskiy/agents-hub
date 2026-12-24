using AgentsHub.Search.Tests;

[assembly: AssemblyFixture(typeof(SearchTemplateWarm))]

namespace AgentsHub.Search.Tests;

public sealed class SearchTemplateWarm() : TemplateWarm(
    async () => await SearchTestHost.CreateAsync(),
    async () => await TempHubDb.CreateAsync(SearchTestHost.UbtAndMemory, null, SearchTestHost.Derived)), IAsyncLifetime;