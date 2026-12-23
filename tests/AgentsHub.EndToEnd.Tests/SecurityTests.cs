using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using AgentsHub.Contracts.Security;
using Microsoft.Win32;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The trust boundary of the installed service: what a non-elevated process of the agents' user cannot do. Runs only
///     with <c>AGHUB_SECURITY_TESTS=1</c>, elevated, after <c>aghub install --apply</c>.
/// </summary>
[Trait("Category", "Elevated")]
[SupportedOSPlatform("windows")]
public sealed class SecurityTests : IDisposable
{
    private const string Switch = "AGHUB_SECURITY_TESTS";
    private const string ServiceKey = $@"SYSTEM\CurrentControlSet\Services\{ServerIdentity.ServiceName}";
    private static readonly TimeSpan Wait = TestTimeouts.Hang;

    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "aghub-tests", "security-" + Guid.NewGuid().ToString("N"));

    private int _runs;

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    /// <summary>The control of the restricted side itself: same user, Administrators deny-only, medium integrity.</summary>
    [Fact]
    public async Task RestrictedChild_IsTheSameUser_AdministratorsDenyOnly_MediumIntegrity()
    {
        await RequireRestrictedChildAsync();
        using var identity = WindowsIdentity.GetCurrent();
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        const string medium = "S-1-16-8192";

        Assert.Equal((identity.User, true, medium), RestrictedProcess.Describe(administrators));

        // SIDs only: whoami's attribute texts follow the display language
        var user = await RestrictedAsync("whoami /user /fo csv /nh");
        var groups = await RestrictedAsync("whoami /groups /fo csv /nh");
        Assert.Equal((0, ""), (user.Exit, user.Error));
        Assert.Contains($"\"{identity.User!.Value}\"", user.Out);
        Assert.Equal(0, groups.Exit);
        Assert.Contains($"\"{administrators.Value}\"", groups.Out);
        Assert.Contains($"\"{medium}\"", groups.Out);
        Assert.DoesNotContain("\"S-1-16-12288\"", groups.Out); // high integrity: the elevated parent's
        var failing = await RestrictedAsync("cmd /d /c \"echo to stderr 1>&2 & exit 7\"");
        Assert.Equal((7, "to stderr"), (failing.Exit, failing.Error.Trim()));
    }

    [Fact]
    public async Task OwnerCannotOpenHubDb()
    {
        var service = await RequireAsync();
        Assert.True(File.Exists(service.DbPath),
            $"{service.DbPath} is not there for the elevated test process: has the service started once?");

        var read = await RestrictedAsync($"type \"{service.DbPath}\"");

        Assert.NotEqual(0, read.Exit);
        Assert.Equal("", read.Out);
    }

    [Fact]
    public async Task OwnerCannotListDataDir()
    {
        var service = await RequireAsync();
        var dataDir = Path.GetDirectoryName(service.DbPath)!;
        Assert.NotEmpty(Directory.GetFiles(dataDir));

        var list = await RestrictedAsync($"dir /b \"{dataDir}\"");

        Assert.NotEqual(0, list.Exit);
        Assert.Equal("", list.Out);
    }

    [Fact]
    public async Task OwnerCannotCreatePipeInstance()
    {
        var service = await RequireAsync();
        var script = Script("create-instance.ps1", """
                                                   param($Name)
                                                   try { $s = New-Object System.IO.Pipes.NamedPipeServerStream($Name, 'InOut', 254, 'Byte', 'Asynchronous'); $s.Dispose(); 'CREATED'; exit 0 }
                                                   catch { 'REFUSED ' + $_.Exception.GetBaseException().GetType().FullName; exit 3 }
                                                   """);

        // the probe can serve a pipe at all
        Assert.Equal((0, "CREATED"),
            Trimmed(await RestrictedAsync(PowerShell(script, $"agents-hub-test-{Guid.NewGuid():N}"))));

        Assert.Equal((3, "REFUSED System.UnauthorizedAccessException"),
            Trimmed(await RestrictedAsync(PowerShell(script, service.PipeName))));
    }

    [Fact]
    public async Task ClientRefusesSquattedPipe_AndQueues()
    {
        var service = await RequireAsync();
        var ready = Path.Combine(_dir, "squatter-ready");
        var script = Script("squat.ps1", """
                                         param($Name, $Ready)
                                         $s = New-Object System.IO.Pipes.NamedPipeServerStream($Name, 'InOut', 4, 'Byte', 'Asynchronous')
                                         try {
                                             [IO.File]::WriteAllText($Ready, 'ready')
                                             $accept = $s.BeginWaitForConnection($null, $null)
                                             if ($accept.AsyncWaitHandle.WaitOne(20000)) { $s.EndWaitForConnection($accept); 'CONNECTED' } else { 'NO CLIENT' }
                                         } finally { $s.Dispose() }
                                         """);
        await ServiceAsync("stop", service.PipeName, false);
        Task<(int Exit, string Out, string Error)>? squatter = null;
        try
        {
            squatter = RestrictedAsync(PowerShell(script, service.PipeName, ready));
            await UntilAsync(() => File.Exists(ready), "the squatter served the hub's pipe name");
            var info = AghubRunner.Info(service.PipeName, Path.Combine(_dir, "local"));
            info.Arguments = $"add --title \"security test\" --cwd \"{_dir}\"";

            var add = await AghubRunner.RunAsync(info);

            Assert.Equal((0, "CONNECTED"), Trimmed(await squatter));
            Assert.Equal(0, add.Exit);
            Assert.Matches(@"^queued: \?-\?[a-z2-7]{6} \(hub unavailable\)\n\z", add.Out);
            Assert.Contains("hub identity mismatch\n", add.Error);
        }
        finally
        {
            try
            {
                // the hub cannot start while the squatter holds the name: it ends on its own within 20 s
                if (squatter is not null)
                    await squatter;
            }
            finally
            {
                await ServiceAsync("start", service.PipeName, true);
            }
        }

        using var query = Process.Start(new ProcessStartInfo("sc.exe", $"query {ServerIdentity.ServiceName}")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        var state = await query.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await query.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Matches(@":\s+4\s+RUNNING", state);
        await using var client = new NamedPipeClientStream(".", service.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await client.ConnectAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(ServerIdentity.Translate(service.Account),
            client.GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
    }

    [Fact]
    public async Task OwnerCannotGrantOnDataDir()
    {
        var service = await RequireAsync();
        var dataDir = Path.GetDirectoryName(service.DbPath)!;

        // grants the hub account what it already has: were the change allowed, nothing would change
        var grant = await RestrictedAsync(
            $"icacls \"{dataDir}\" /grant \"*{ServerIdentity.Translate(service.Account).Value}:(OI)(CI)F\"");

        Assert.NotEqual(0, grant.Exit);
    }

    [Fact]
    public async Task OwnerCannotWriteUnderBin()
    {
        var service = await RequireAsync();
        var bin = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(service.DbPath)!)!, "bin");
        Assert.True(Directory.Exists(bin), $"{bin} is not there for the elevated test process");
        var planted = Path.Combine(bin, $"security-test-{Guid.NewGuid():N}.tmp");
        try
        {
            var write = await RestrictedAsync($"copy /y nul \"{planted}\"");

            Assert.NotEqual(0, write.Exit);
            Assert.False(File.Exists(planted));
        }
        finally
        {
            File.Delete(planted);
        }
    }

    [Fact]
    public async Task OwnerCannotWriteServiceEnvironment()
    {
        await RequireAsync();
        var before = ServiceEnvironment();
        Assert.NotEmpty(before);

        // writes the lines it already has: were the write allowed, nothing would change
        var write = await RestrictedAsync(
            $"reg add \"HKLM\\{ServiceKey}\" /v Environment /t REG_MULTI_SZ /d \"{string.Join(@"\0", before)}\" /f");

        Assert.NotEqual(0, write.Exit);
        Assert.Equal(before, ServiceEnvironment());
    }

    private static string[] ServiceEnvironment()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ServiceKey);
        return (string[]?)key?.GetValue("Environment") ?? [];
    }

    [Fact]
    public async Task OwnerCannotWriteServiceObjectName()
    {
        var service = await RequireAsync();

        // writes the value it already has: were the write allowed, nothing would change
        var write = await RestrictedAsync(
            $"reg add \"HKLM\\{ServiceKey}\" /v ObjectName /t REG_SZ /d \"{service.Account}\" /f");

        Assert.NotEqual(0, write.Exit);
        Assert.Equal(service.Account, Installed().Account);
    }

    [Fact]
    public async Task AghubWorksThroughService()
    {
        var service = await RequireAsync();

        var projects = await RestrictedAsync($"\"{AghubRunner.Exe}\" projects",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AGHUB_PIPE"] = service.PipeName, ["LOCALAPPDATA"] = Path.Combine(_dir, "local"),
                ["AGHUB_QUEUE_DIR"] = ""
            });

        Assert.Equal((0, ""), (projects.Exit, projects.Error));
    }

    /// <summary>
    ///     Skips unless switched on; the restricted child must really not be an administrator, or every "cannot" passes for
    ///     the wrong reason.
    /// </summary>
    private async Task<(string Account, string DbPath, string PipeName)> RequireAsync()
    {
        await RequireRestrictedChildAsync();
        return Installed();
    }

    /// <summary>As <see cref="RequireAsync" /> without an installed service, with a positive control of the child.</summary>
    private async Task RequireRestrictedChildAsync()
    {
        Assert.SkipUnless(string.Equals(Environment.GetEnvironmentVariable(Switch), "1", StringComparison.Ordinal),
            $"set {Switch}=1 after aghub install --apply, in an elevated process");
        using var identity = WindowsIdentity.GetCurrent();
        Assert.True(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator),
            "run the security tests from an elevated process");
        Directory.CreateDirectory(_dir);
        // readable by administrators only
        const string adminOnly = @"reg query HKU\S-1-5-19";
        using var elevated = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c {adminOnly} >nul 2>&1")
        { UseShellExecute = false, CreateNoWindow = true })!;
        await elevated.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, elevated.ExitCode);
        Assert.NotEqual(0, (await RestrictedAsync(adminOnly)).Exit);
        var probe = Path.Combine(_dir, $"control{Interlocked.Increment(ref _runs)}.txt");
        var allowed = await RestrictedAsync($"(echo control>\"{probe}\") && type \"{probe}\"");
        Assert.Equal((0, "control", ""), (allowed.Exit, allowed.Out.Trim(), allowed.Error));
    }

    /// <summary>The service's account and its <c>Hub__*</c> settings as the installer registered them.</summary>
    private static (string Account, string DbPath, string PipeName) Installed()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ServiceKey);
        Assert.True(key is not null,
            $"the {ServerIdentity.ServiceName} service is not installed: run aghub install --apply in an elevated terminal");
        var settings = ((string[]?)key.GetValue("Environment") ?? [])
            .Select(line => line.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.OrdinalIgnoreCase);
        return ((string)key.GetValue("ObjectName")!, settings["Hub__DataPath"], settings["Hub__PipeName"]);
    }

    private static async Task ServiceAsync(string verb, string pipeName, bool running)
    {
        using var sc = Process.Start(new ProcessStartInfo("sc.exe", $"{verb} {ServerIdentity.ServiceName}")
        { UseShellExecute = false, CreateNoWindow = true })!;
        await sc.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.True(sc.ExitCode == 0, $"sc.exe {verb} exited {sc.ExitCode}");
        // listing the pipe directory opens no instance
        await UntilAsync(
            () => Directory.EnumerateFiles(@"\\.\pipe\")
                .Any(p => p.EndsWith('\\' + pipeName, StringComparison.OrdinalIgnoreCase)) == running,
            $"sc.exe {verb}: the pipe {pipeName} {(running ? "is served" : "is gone")}");
    }

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        await Poll.UntilAsync(condition, what, Wait, TestContext.Current.CancellationToken);
    }

    private string Script(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static string PowerShell(string script, params string[] args)
    {
        return
            $"powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{script}\" {string.Join(' ', args.Select(a => $"\"{a}\""))}";
    }

    private static (int, string) Trimmed((int Exit, string Out, string Error) run)
    {
        return (run.Exit, run.Out.Trim());
    }

    /// <summary>The child inherits no handles, so a wrapper script redirects both streams to files.</summary>
    private async Task<(int Exit, string Out, string Error)> RestrictedAsync(string commandLine,
        Dictionary<string, string>? environment = null)
    {
        var ct = TestContext.Current.CancellationToken;
        var stem = Path.Combine(_dir, $"run{Interlocked.Increment(ref _runs)}");
        var (script, output, error) = (stem + ".cmd", stem + ".out", stem + ".err");
        var lines = new List<string> { "@echo off", "chcp 65001 >nul" };
        lines.AddRange((environment ?? []).Select(v => $"set \"{v.Key}={v.Value}\""));
        lines.Add($"{commandLine} >\"{output}\" 2>\"{error}\"");
        lines.Add("exit /b %ERRORLEVEL%");
        await File.WriteAllLinesAsync(script, lines, new UTF8Encoding(false), ct);

        var exit = await RestrictedProcess.RunAsync($"cmd.exe /d /c \"{script}\"", ct);

        return (exit, await File.ReadAllTextAsync(output, ct), await File.ReadAllTextAsync(error, ct));
    }
}
