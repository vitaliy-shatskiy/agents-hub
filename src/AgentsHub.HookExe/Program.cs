// aghub-hook.exe <verb>: one Claude Code hook event through AgentsHub.Hooks in a NativeAOT process. Verbs: session-start,
// prompt, pre-tool, post-tool, end, subagent-start, contract. Exit 0 always: a fault of this process's own is one stderr
// line, so it never blocks or adds to a call.

using System.Text;
using AgentsHub.Contracts;
using AgentsHub.Contracts.Security;
using AgentsHub.Hooks;

// The budget counts from where the event reaches this code; the image load before it (tens of ms) is outside, and every
// budget plus that load stays well inside the hook's timeout in the settings.
var started = TimeProvider.System.GetUtcNow().UtcDateTime;
var utf8 = new UTF8Encoding(false);
var error = new StreamWriter(StdIo.OpenError(), utf8) { NewLine = "\n" };
try
{
    if (!OperatingSystem.IsWindows())
        throw new PlatformNotSupportedException("aghub-hook reaches the hub over a Windows named pipe");
    var trace = HookTrace.FromEnvironment(Environment.GetEnvironmentVariable);
#if AGHUB_HOOK_TEST_SEAM
    AgentsHub.HookExe.HookExeTestSeam.LateMain();
#endif
    // Mark main at the budget's start, not here: on a loaded machine the statements above can stall past the trace's slack,
    // and a late mark would make a full budget look cut short.
    trace?.Mark("main", started);
#if AGHUB_HOOK_TEST_SEAM
    AgentsHub.HookExe.HookExeTestSeam.Fault();
#endif
    await using var output = new StreamWriter(StdIo.OpenOutput(), utf8) { NewLine = "\n" };
    var pipeName = HubClient.PipeName(Environment.GetEnvironmentVariable);
    using var hub = new HubClient(pipeName, new WindowsTransportSecurity(pipeName: pipeName), error,
        () => trace?.Mark("connect"));
    // The install's bin dir (<bin>\<version>\cli), where session-start looks for an interrupted swap's journal.
    var host = new HookHost(output, error, Environment.GetEnvironmentVariable, hub.Invoker,
        SwapJournal.BinDirOf(AppContext.BaseDirectory));
    await using var stdin = StdIo.OpenInput();
    var budgetFrom = started;
#if AGHUB_HOOK_TEST_SEAM
    AgentsHub.HookExe.HookExeTestSeam.BudgetStart(ref budgetFrom);
#endif
    await JournalledHook.RunAsync(args, stdin, host, trace, budgetFrom);
}
catch (Exception ex)
{
    await SayAsync(error, $"aghub-hook {string.Join(' ', args)}: {ex.GetType().Name}: {ex.Message}");
}
finally
{
    await CloseAsync(error);
}

return 0;

// The caller may have closed stderr: then the line is lost, never the exit code.
static async Task SayAsync(StreamWriter error, string line)
{
    try
    {
        await error.WriteLineAsync(line.ReplaceLineEndings(" "));
    }
    catch (Exception ex) when (ex is IOException or ObjectDisposedException)
    {
        // nothing is left to report to
    }
}

static async Task CloseAsync(StreamWriter error)
{
    try
    {
        await error.DisposeAsync();
    }
    catch (IOException)
    {
        // nothing is left to report to
    }
}