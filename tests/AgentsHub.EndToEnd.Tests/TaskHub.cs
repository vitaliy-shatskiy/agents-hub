using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A Development hub (text queries run) with the owner's personal project DM.</summary>
internal static class TaskHub
{
    public static async Task<LiveHubFixture> StartAsync(Action<WebApplicationBuilder>? configure = null,
        IReadOnlyList<string>? args = null)
    {
        var dev = await LiveHubFixture.StartAsync(environment: "Development", configure: configure, args: args);
        await Ubt(dev).AddProjectAsync(new NewProject("Personal", DataClass.Personal, "DM", "Demo"),
            ChangeContext.Owner, TestContext.Current.CancellationToken);
        return dev;
    }

    public static IUbtService Ubt(LiveHubFixture hub)
    {
        return hub.App.Services.GetRequiredService<IUbtService>();
    }

    /// <summary><paramref name="n" /> tasks by the owner.</summary>
    public static async Task ManyAsync(LiveHubFixture hub, int n, string project = "DM")
    {
        var ubt = Ubt(hub);
        for (var i = 1; i <= n; i++)
            await ubt.CreateTaskAsync(new NewTask(project, $"task {i}"), ChangeContext.Owner,
                TestContext.Current.CancellationToken);
    }
}
