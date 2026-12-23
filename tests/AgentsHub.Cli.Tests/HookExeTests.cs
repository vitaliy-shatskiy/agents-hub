using System.Globalization;
using System.IO.Pipes;
using System.Reflection.PortableExecutable;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>The published aghub-hook.exe fails open: exit 0 and nothing on stdout whatever the hub does, every wait bounded by the verb's budget; a fault outside the verb is exit 0 with one stderr line.</summary>
[SupportedOSPlatform("windows")]
[Collection(HookExeRunsAlone.Name)]
[Trait("Category", "Integration")]
public sealed class HookExeTests : IDisposable
{
    private const string PreTool =
        """{"session_id":"s-hx","cwd":"C:\\work\\sandbox","hook_event_name":"PreToolUse","model":"claude-test","tool_name":"Bash","tool_input":{"command":"grep -r x ."}}""";

    private const string Pushed =
        """{"hookSpecificOutput":{"hookEventName":"PreToolUse","additionalContext":"F-8 never grep the tree"}}""";

    private readonly FakeHub _hub = new();

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-hookexe-").FullName;

    public HookExeTests()
    {
        _hub.Env["LOCALAPPDATA"] = _root;
        _hub.Replies["Push"] = _ => new PushReply { Text = "F-8 never grep the tree\n", PushId = 31 };
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    /// <summary>On a loaded machine the budget can end a run before it reached the hub; that run proves nothing and is made again.</summary>
    private async Task<HookExeResult> RunToThePushAsync(string pipeName)
    {
        for (var attempt = 1; attempt <= 20; attempt++)
        {
            if (Directory.Exists(Path.Combine(_root, "AgentsHub")))
                File.Delete(Path.Combine(_root, "AgentsHub", HookCommand.CutLogFile));
            var run = await HookExeProcess.RunAsync(["pre-tool"], PreTool, HookExeProcess.Env(_hub, pipeName), _root);
            if (Rpcs().Length > 0)
                return run;
        }

        throw new InvalidOperationException("no hook run reached the hub within its budget");
    }

    [Fact]
    public void Exe_IsNativeAot_NotAManagedApphost()
    {
        // a JIT publish is an apphost plus aghub-hook.dll; NativeAOT is one native image with no CLR header
        using var pe = new PEReader(File.OpenRead(HookExeProcess.Exe));

        Assert.Null(pe.PEHeaders.CorHeader);
        Assert.False(File.Exists(Path.ChangeExtension(HookExeProcess.Exe, ".dll")),
            "a managed aghub-hook.dll sits beside the exe");
    }

    [Fact]
    public async Task Contract_PrintsTheLibrarysVersion_ReadsNoEvent()
    {
        var r = await HookExeProcess.RunAsync([HookContract.Verb], "", HookExeProcess.Env(_hub, NoPipe()), _root);

        Assert.Equal((0, HookContract.Version.ToString(CultureInfo.InvariantCulture) + "\n", ""),
            (r.ExitCode, r.Stdout, r.Stderr));
    }

    [Fact]
    public async Task NoVerb_ExitsZero_NamesTheVerbs()
    {
        var r = await HookExeProcess.RunAsync([], PreTool, HookExeProcess.Env(_hub, NoPipe()), _root);

        Assert.Equal((0, ""), (r.ExitCode, r.Stdout));
        Assert.Contains("unknown event", r.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreTool_HubDown_FailsOpen()
    {
        var r = await HookExeProcess.RunAsync(["pre-tool"], PreTool, HookExeProcess.Env(_hub, NoPipe()), _root);

        Assert.Equal((0, "", false), (r.ExitCode, r.Stdout, r.Killed));
    }

    [Fact]
    public async Task PreTool_StalledHub_TheBudgetEndsIt_NothingPrinted_CutLogged()
    {
        _hub.Stalls.Add("Push");
        await using var pipe = await StartAsync();

        var r = await RunToThePushAsync(pipe.PipeName);

        Assert.Equal((0, "", false), (r.ExitCode, r.Stdout, r.Killed));
        Assert.Equal(["Push"], Rpcs());
        var cut = Assert.Single(await File.ReadAllLinesAsync(Path.Combine(_root, "AgentsHub", HookCommand.CutLogFile),
            TestContext.Current.CancellationToken));
        Assert.Contains("\"verb\":\"pre-tool\"", cut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreTool_HubAnswersPastTheBudget_NothingPrinted_NoAck()
    {
        _hub.Delays["Push"] = HookCommand.PreToolBudget + TimeSpan.FromSeconds(1);
        await using var pipe = await StartAsync();

        var r = await RunToThePushAsync(pipe.PipeName);

        Assert.Equal((0, "", false), (r.ExitCode, r.Stdout, r.Killed));
        Assert.Equal(["Push"], Rpcs());
    }

    [Fact]
    public async Task PreTool_HubAnswers_PrintsThePush_ThenAcks()
    {
        await using var pipe = await StartAsync();

        var r = await HookExeProcess.RunAsync(["pre-tool"], PreTool, HookExeProcess.Env(_hub, pipe.PipeName), _root);

        Assert.Equal((0, Pushed + "\n", ""), (r.ExitCode, r.Stdout, r.Stderr));
        Assert.Equal(["Push", "PushAck"], Rpcs());
    }

    [Fact]
    public async Task PreTool_FaultOutsideTheVerb_ExitsZero_NothingPrinted_OneStderrLine()
    {
        // the test seam (tests\HookExeTestSeam) throws before HookCommand runs: only Program.cs's catch-all is left
        await using var pipe = await StartAsync();
        var env = HookExeProcess.Env(_hub, pipe.PipeName);
        env["AGHUB_HOOK_TEST_FAULT"] = "1";

        var r = await HookExeProcess.RunAsync(["pre-tool"], PreTool, env, _root);

        Assert.Equal((0, "", false), (r.ExitCode, r.Stdout, r.Killed));
        Assert.Equal("aghub-hook pre-tool: InvalidOperationException: test fault outside the verb\n", r.Stderr);
        Assert.Empty(Rpcs());
    }

    [Fact]
    public async Task PreTool_StdoutClosedByTheCaller_StillExitsZero()
    {
        // Windows drops a write to a pipe whose reader closed it: this run never faults, so it pins the exit code only; the
        // process's own catch-all is PreTool_FaultOutsideTheVerb_*'s

        await using var pipe = await StartAsync();

        var r = await HookExeProcess.RunAsync(["pre-tool"], PreTool, HookExeProcess.Env(_hub, pipe.PipeName), _root,
            true);

        Assert.Equal((0, false), (r.ExitCode, r.Killed));
    }

    [Fact]
    public async Task PreTool_PipeNotOwnedByTheExpectedAccount_IsTheHubDown()
    {
        // A pipe the exe must refuse: for a pipe name the hub service does not serve, the expected owner is this user
        // (ServerIdentity.ExpectedSid), so the squatter makes the Administrators group its owner (an elevated process may).
        var name = "aghub-hookexe-test-" + Guid.NewGuid().ToString("N");
        using var squatter = Squat(name);
        var waiting = squatter.WaitForConnectionAsync(Ct);

        var r = await HookExeProcess.RunAsync(["pre-tool"], PreTool, HookExeProcess.Env(_hub, name), _root);

        Assert.Equal((0, ""), (r.ExitCode, r.Stdout));
        Assert.Contains(HubClient.IdentityMismatch, r.Stderr, StringComparison.Ordinal);
        Assert.True(waiting.IsCompleted, "the exe never reached the pipe: the check was not exercised");
        Assert.Equal(0, await ReadSentAsync(squatter));
    }

    private async Task<PipeHub> StartAsync()
    {
        var pipe = await PipeHub.StartAsync(_hub, Ct);
        await HookExeParityTests.WarmAsync(pipe, _hub);
        return pipe;
    }

    private string[] Rpcs()
    {
        lock (_hub.Calls)
        {
            return [.. _hub.Calls.Select(c => c.Rpc)];
        }
    }

    private static string NoPipe()
    {
        return "aghub-hookexe-none-" + Guid.NewGuid().ToString("N");
    }

    private static NamedPipeServerStream Squat(string name)
    {
        var acl = new PipeSecurity();
        var me = WindowsIdentity.GetCurrent().User!;
        acl.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.FullControl, AccessControlType.Allow));
        try
        {
            acl.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 0, 0, acl);
        }
        // A plain token gets ERROR_INVALID_OWNER (1307) from the pipe create, surfaced as an IOException.
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException
                                       or PrivilegeNotHeldException
                                       or IOException { HResult: unchecked((int)0x8007051B) })
        {
            Assert.Skip($"needs an elevated test run to own a pipe as Administrators: {ex.Message}");
            throw;
        }
    }

    private static async Task<int> ReadSentAsync(NamedPipeServerStream pipe)
    {
        var buffer = new byte[1];
        // the exe has exited: the read ends at once, with a byte it sent or at the closed pipe; the guard only bounds a hang
        using var cts = new CancellationTokenSource(TestTimeouts.Hang);
        try
        {
            return await pipe.ReadAsync(buffer, cts.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            return 0;
        }
    }
}