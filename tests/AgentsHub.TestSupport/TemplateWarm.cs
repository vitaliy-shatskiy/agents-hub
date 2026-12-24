namespace AgentsHub.TestSupport;

/// <summary>
/// Base of an assembly fixture that builds the per-process <see cref="TempHubDb" /> templates before the first test, so no test pays the migration and the first EF model build.
/// A subclass adds <c>IAsyncLifetime</c>, which these public members implement (this project stays free of xunit).
/// </summary>
public abstract class TemplateWarm(params Func<Task<IAsyncDisposable>>[] builds) : IAsyncDisposable
{
    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    public async ValueTask InitializeAsync()
    {
        foreach (var build in builds)
            await (await build()).DisposeAsync();
    }
}