namespace Cafe.Cli.Hooks;

static class HookCommand
{
    static async Task SessionStartAsync(HookRun run)
    {
        var menu = await run.Menu.ListAsync(new(), run.Call);
        run.Print(menu);
    }

    static async Task EndAsync(HookRun run) => await Task.CompletedTask;

    static async Task OtherAsync(string text) => await run.Menu.ListAsync(new(), default);
}
