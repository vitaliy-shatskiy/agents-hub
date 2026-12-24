namespace AgentsHub.Contracts;

/// <summary>
///     The process's standard streams for entry points outside the CLI (aghub-hook.exe, the hub, the Indexer worker):
///     with AgentsHub.Cli, the only code in src that may touch <see cref="Console" />.
/// </summary>
public static class StdIo
{
    public static TextWriter Out => Console.Out;

    public static TextWriter Error => Console.Error;

    public static Stream OpenInput()
    {
        return Console.OpenStandardInput();
    }

    public static Stream OpenOutput()
    {
        return Console.OpenStandardOutput();
    }

    public static Stream OpenError()
    {
        return Console.OpenStandardError();
    }
}
