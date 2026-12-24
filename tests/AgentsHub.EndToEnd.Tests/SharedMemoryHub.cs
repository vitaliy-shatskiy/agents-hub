using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     One <see cref="MemoryHub" /> without cards per test class; each test takes its own organisation and project. A test
///     that needs other options, cards, a restart or global state starts its own hub.
/// </summary>
public sealed class SharedMemoryHub : IAsyncLifetime
{
    private int _next;

    public MemoryHub Hub { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Hub = await MemoryHub.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Hub is not null)
            await Hub.DisposeAsync();
    }

    /// <summary>A new organisation holding one new project with its own repository folder.</summary>
    public async Task<TestProject> ProjectAsync(DataClass dataClass = DataClass.Personal)
    {
        var n = Interlocked.Increment(ref _next);
        var (key, org) = ($"T{n}", $"{dataClass}{n}");
        var repo = Hub.Root($"repo-{key}");
        var project = await Hub.Services.GetRequiredService<IUbtService>().AddProjectAsync(
            new NewProject(org, dataClass, key, $"Test {key}", repo),
            ChangeContext.Owner, TestContext.Current.CancellationToken);
        return new TestProject(key, org, project.OrgId, project.Id, repo);
    }
}
