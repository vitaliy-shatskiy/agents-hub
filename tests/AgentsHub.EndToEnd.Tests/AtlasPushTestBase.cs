using System.Security.Principal;

namespace AgentsHub.EndToEnd.Tests;

/// <summary><c>aghub atlas push</c> from the real executable to a hub on its own pipe; each test has its own temp tree.</summary>
public abstract class AtlasPushTestBase : IAsyncDisposable
{
    private protected const string NeedsThePipe = "the hub is hosted on a Windows named pipe: this runs on Windows";

    protected string Tmp { get; } = Directory.CreateTempSubdirectory("aghub-e2e-atlas-push-").FullName;

    private protected string Config => Path.Combine(Tmp, "landscape", "landscape.config.local.json");

    private protected string Home => Path.Combine(Tmp, "home");

    private protected string LocalAppData => Path.Combine(Tmp, "local");

    public ValueTask DisposeAsync()
    {
        TempDirs.DeleteTree(Tmp);
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    private protected void Write(string relative, string text)
    {
        var path = Path.Combine(Tmp, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private protected void Settings(bool withStop)
    {
        Write("home/profile/settings.json", withStop
            ? """{ "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "node ~/tools/shared/stopper.js" } ] } ] } }"""
            : """{ "hooks": {} }""");
    }

    private protected void Fixture()
    {
        Settings(true);
        Write("home/tools/shared/stopper.js", "const util = require('./lib/util.js');\nutil.stop();\n");
        Write("home/tools/shared/lib/util.js", "module.exports = { stop() {} };\n");
        Write("landscape/landscape.config.local.json", """
                                                       {
                                                         "sources": {
                                                           "hooks": { "settings": "~/profile/settings.json" },
                                                           "tools": { "root": "~/tools" },
                                                           "rules": { "registry": false },
                                                           "mcp": { "claudeJson": false }
                                                         },
                                                         "project": false
                                                       }
                                                       """);
    }

    private protected async Task<(int Exit, string Out, string Error)> AghubAsync(TestHub hub, string commandLine)
    {
        var info = AghubRunner.Info(hub.PipeName, LocalAppData);
        info.Arguments = commandLine;
        return await AghubRunner.RunHereAsync(info);
    }

    private protected static bool Elevated()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
