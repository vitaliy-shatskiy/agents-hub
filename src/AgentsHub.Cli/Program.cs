using System.Text;
using AgentsHub.Cli;
using AgentsHub.Contracts.Security;

var trace = HookTrace.FromEnvironment(Environment.GetEnvironmentVariable);
trace?.Mark("main");
// UTF-8 without touching the console's code page: titles carry any script
var utf8 = new UTF8Encoding(false);
await using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { NewLine = "\n" };
await using var error = new StreamWriter(Console.OpenStandardError(), utf8) { NewLine = "\n" };
if (!OperatingSystem.IsWindows())
    throw new PlatformNotSupportedException("aghub reaches the hub over a Windows named pipe");
var pipeName = HubClient.PipeName(Environment.GetEnvironmentVariable);
using var hub = new HubClient(pipeName, new WindowsTransportSecurity(pipeName: pipeName), error,
    () => trace?.Mark("connect"));
var host = new CliHost(output, error, Environment.GetEnvironmentVariable, Environment.CurrentDirectory, hub.Invoker,
    HubBinDir: SwapJournal.BinDirOf(AppContext.BaseDirectory));
// aghub hook --help goes to the parser, which lists the hook events
if (Aghub.HookArgs(args) is { } hookArgs)
{
    // a hook run has its own budget, no command-line parser, and exits 0 whatever happens
    await using var stdin = Console.OpenStandardInput();
    await JournalledHook.RunAsync(hookArgs, stdin, host, trace);
    return Exit.Ok;
}

return await Aghub.RunAsync(args, host);