using System.Text.Json;
using AgentsHub.Atlas.Probe;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Atlas.Tests;

/// <summary>The read-only deployment probe over a fake machine; the declaration is the Cafe fixture's install script.</summary>
public sealed class DeployProbeTests
{
    private static readonly string Deploy = Path.Combine(RepoRoot.Find(), "tests", "AgentsHub.Graph.Tests", "Fixtures",
        "project", "repo", "deploy");

    private static readonly NodeRef AccountNode = new(NodeKinds.Account, "CafeSvc");
    private static readonly NodeRef Key = new(NodeKinds.RegistryKey, @"HKLM:\SYSTEM\CurrentControlSet\Services\Cafe");
    private static readonly NodeRef Data = new(NodeKinds.Directory, @"%ProgramData%\Cafe");

    private static DeployDeclaration Decl()
    {
        return DeployScript.ParseInstall(File.ReadAllText(Path.Combine(Deploy, "install-service.ps1")),
            "deploy/install-service.ps1",
            r => string.Equals(r, "deploy/_common.ps1", StringComparison.Ordinal) ? File.ReadAllText(Path.Combine(Deploy, "_common.ps1")) : null, null,
            "Cafe__PipeName");
    }

    private static Dictionary<NodeRef, JsonElement> ByNode(IReadOnlyList<NodeAttrDraft> rows)
    {
        return rows.ToDictionary(r => r.Node, r => JsonElement.Parse(r.Json));
    }

    private static string? Str(JsonElement e, params string[] path)
    {
        foreach (var p in path)
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e))
                return null;
        return e.ValueKind switch
        {
            JsonValueKind.String => e.GetString(),
            JsonValueKind.Null => null,
            _ => e.GetRawText()
        };
    }

    private static ProbedService Registered(params string[] env)
    {
        return new ProbedService("Cafe", "auto", false, @".\CafeSvc", @"""C:\ProgramData\Cafe\bin\Cafe.Core.exe""",
            "RUNNING", env);
    }

    [Fact]
    public async Task Probe_UnknownService_NotObserved()
    {
        var machine = new FakeMachine();
        var rows = ByNode(await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken));
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal("not observed", Str(r.Value, "state")));
        var svc = rows[new NodeRef(NodeKinds.Service, "Cafe")];
        Assert.Equal("not installed", Str(svc, "observed", "name"));
        Assert.Null(Str(svc, "observed", "display name"));
        Assert.Null(Str(rows[new NodeRef(NodeKinds.Directory, @"%ProgramData%\Cafe")], "observed"));
        Assert.Null(Str(rows[new NodeRef(NodeKinds.Endpoint, @"\\.\pipe\cafe")], "observed"));
    }

    [Fact]
    public async Task Probe_NeverSendsCredentialNamedValues()
    {
        // Cafe__ApiKey is built from a path argument, as a readable path setting is: its name alone keeps its value on the machine
        var machine = new FakeMachine
        {
            Svc = Registered("Cafe__PipeName=cafe", @"Cafe__DataPath=C:\ProgramData\Cafe\cafe.db",
                "Cafe__Token=s3cr3t-value", "Cafe__ApiKey=s3cr3t-key",
                "X_TOKEN=xyz-value")
        };
        var decl = Decl();
        Assert.DoesNotContain("Cafe__ApiKey", decl.Readable, StringComparer.Ordinal);
        Assert.Contains("Cafe__DataPath", decl.Readable, StringComparer.Ordinal);
        var marked = new DeployDeclaration
        {
            File = decl.File, Facts =
            [
                .. decl.Facts.Select(f => f.Probe is { K: "reg.name", Name: "Cafe__ApiKey" } p
                    ? new DeployFact
                    {
                        Sec = f.Sec, T = f.T, Declared = f.Declared, Src = f.Src, From = f.From, Via = f.Via,
                        NotDerived = f.NotDerived, Probe = p with { Read = true }
                    }
                    : f)
            ],
            Sourced = decl.Sourced, Service = decl.Service, Account = decl.Account, AccountTpl = decl.AccountTpl,
            Pipe = decl.Pipe, Dirs = decl.Dirs, DirTpl = decl.DirTpl, BinRoot = decl.BinRoot,
            BinRootTpl = decl.BinRootTpl, Params = decl.Params,
            Sources = decl.Sources, Readable = [.. decl.Readable, "Cafe__ApiKey", "Cafe__Token"], Gaps = decl.Gaps
        };
        foreach (var d in new[] { decl, marked })
        {
            var rows = await DeployProbe.RunAsync(d, machine, ct: TestContext.Current.CancellationToken);
            Assert.All(rows, r => Assert.DoesNotContain("s3cr3t", r.Json, StringComparison.Ordinal));
            Assert.All(rows, r => Assert.DoesNotContain("xyz-value", r.Json, StringComparison.Ordinal));
            var key = ByNode(rows)[new NodeRef(NodeKinds.RegistryKey, @"HKLM:\SYSTEM\CurrentControlSet\Services\Cafe")];
            Assert.Equal("present",
                Str(key, "observed", "setting Cafe__PipeName"));
            Assert.Equal("present (value not read)", Str(key, "observed", "setting Cafe__ApiKey"));
        }
    }

    [Fact]
    public async Task Probe_Timeout_5s_SaysNotObserved()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), DeployProbe.Timeout);
        using var stall = new ManualResetEventSlim();
        var machine = new FakeMachine { Svc = Registered(), Stall = stall };
        IReadOnlyList<NodeAttrDraft> rows;
        try
        {
            // a probe that waits for the stalled machine instead of its timeout fails here, bounded
            rows = await DeployProbe.RunAsync(Decl(), machine, TimeSpan.FromMilliseconds(100),
                    ct: TestContext.Current.CancellationToken)
                .WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
        }
        finally
        {
            stall.Set();
        }

        Assert.NotEmpty(rows);
        Assert.All(rows, r =>
        {
            using var doc = JsonDocument.Parse(r.Json);
            Assert.Equal("not observed", Str(doc.RootElement, "state"));
            Assert.Null(Str(doc.RootElement, "observed"));
        });
    }

    [Fact]
    public async Task Probe_RegisteredValueNotDefault_OverriddenAtInstall()
    {
        var machine = new FakeMachine { Svc = Registered("Cafe__PipeName=cafe", @"Cafe__DataPath=D:\Cafe\cafe.db") };
        machine.Paths[@"D:\Cafe"] = new ProbedPath(true, @"BUILTIN\Administrators", true,
            [@"PC1\CafeSvc|Modify, Synchronize|Allow"]);
        var rows = ByNode(await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken));
        var data = rows[new NodeRef(NodeKinds.Directory, @"%ProgramData%\Cafe")];
        Assert.Equal(@"D:\Cafe", Str(data, "installed", "created"));
        Assert.Contains("created", Str(data, "overriddenAtInstall") ?? "", StringComparison.Ordinal);
        Assert.Equal(("present", "modify"),
            (Str(data, "observed", "created"), Str(data, "observed", "service account")));
        Assert.Equal("both", Str(data, "state"));
        Assert.Contains(@"path D:\Cafe", machine.Asked, StringComparer.Ordinal);
        Assert.DoesNotContain(machine.Asked,
            a => a.Contains("ProgramData", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("parser:deploy-probe", DeployProbe.Origin);
        Assert.Contains("parser:deploy-probe", AtlasIngest.NonParserOrigins, StringComparer.Ordinal);
    }

    /// <summary>
    /// A local account's entry may stand as a SID when the machine cannot read its own account domain: then no matching entry is "not observed", not a mismatch.
    /// <paramref name="declared" /> null = the fixture's account, <c>CafeSvc</c>.
    /// </summary>
    [Theory]
    [InlineData(UnnamedEntries.AnyAccount, null, null)]
    [InlineData(UnnamedEntries.None, null, "no access entry")]
    [InlineData(UnnamedEntries.OtherDomain, null, "no access entry")]
    [InlineData(UnnamedEntries.OtherDomain, @"PC1\CafeSvc", "no access entry")]
    [InlineData(UnnamedEntries.OtherDomain, @"CONTOSO\CafeSvc", null)]
    [InlineData(UnnamedEntries.OtherDomain, "CafeSvc@contoso.com", null)]
    [InlineData(UnnamedEntries.None, @"CONTOSO\CafeSvc", "no access entry")]
    public async Task Probe_AclWithUnnamedSids_NoEntryIsNotObservedOnlyWhereTheSidMayBeTheAccounts(
        UnnamedEntries unnamed, string? declared, string? access)
    {
        var machine = new FakeMachine { Svc = Registered("Cafe__PipeName=cafe", @"Cafe__DataPath=D:\Cafe\cafe.db") };
        machine.Paths[@"D:\Cafe"] = new ProbedPath(true, @"BUILTIN\Administrators", true,
            ["S-1-5-21-1-2-3-1002|Modify, Synchronize|Allow"], unnamed);
        var decl = declared is null ? Decl() : WithAccount(Decl(), declared);
        var data = ByNode(await DeployProbe.RunAsync(decl, machine, ct: TestContext.Current.CancellationToken))[
            new NodeRef(NodeKinds.Directory, @"%ProgramData%\Cafe")];
        Assert.Equal(access, Str(data, "observed", "service account"));
    }

    private static DeployDeclaration WithAccount(DeployDeclaration d, string account)
    {
        return new DeployDeclaration
        {
            File = d.File, Facts = d.Facts, Sourced = d.Sourced, Service = d.Service, Account = account,
            AccountTpl = null, Pipe = d.Pipe, Dirs = d.Dirs, DirTpl = d.DirTpl, BinRoot = d.BinRoot,
            BinRootTpl = d.BinRootTpl, Params = d.Params, Sources = d.Sources, Readable = d.Readable, Gaps = d.Gaps
        };
    }

    [Fact]
    public async Task Probe_ObservedAt_LeftOutOfTheCanonicalJson()
    {
        var machine = new FakeMachine { Svc = Registered("Cafe__PipeName=cafe") };
        var one = await DeployProbe.RunAsync(Decl(), machine, at: DateTimeOffset.UnixEpoch,
            ct: TestContext.Current.CancellationToken);
        var two = await DeployProbe.RunAsync(Decl(), machine, at: DateTimeOffset.UnixEpoch.AddDays(1),
            ct: TestContext.Current.CancellationToken);
        Assert.Equal(one.Select(r => r.Json), two.Select(r => r.Json), StringComparer.Ordinal);
        var svc = ByNode(one)[new NodeRef(NodeKinds.Service, "Cafe")];
        Assert.Equal("both", Str(svc, "state"));
        Assert.Equal("installed, running", Str(svc, "observed", "name"));
    }

    [Fact]
    public async Task Probe_AccountWithNoDescriptionRead_NotAMismatch()
    {
        var machine = new FakeMachine
        { Svc = Registered("Cafe__PipeName=cafe"), Acct = name => new ProbedAccount(name, null, null) };
        var acct =
            ByNode(await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken))[AccountNode];
        Assert.Equal("not observed", Str(acct, "state"));
        Assert.Equal("present", Str(acct, "observed", "local user"));
        Assert.Null(Str(acct, "observed", "description"));
    }

    [Theory]
    [InlineData(@"""C:\ProgramData\Cafe\bin\Cafe.Core.exe"" --api-token s3cr3t-arg")]
    [InlineData(@"C:\ProgramData\Cafe\bin\Cafe.Core.exe --api-token s3cr3t-arg")]
    public async Task Probe_ServiceArguments_NeverStored(string imagePath)
    {
        var machine = new FakeMachine
        { Svc = Registered(@"Cafe__DataPath=C:\ProgramData\Cafe\cafe.db") with { PathName = imagePath } };
        var rows = await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken);
        Assert.All(rows, r => Assert.DoesNotContain("s3cr3t-arg", r.Json, StringComparison.Ordinal));
        Assert.All(rows, r => Assert.DoesNotContain("api-token", r.Json, StringComparison.Ordinal));
        Assert.Equal(@"C:\ProgramData\Cafe\bin\Cafe.Core.exe",
            Str(ByNode(rows)[new NodeRef(NodeKinds.Service, "Cafe")], "observed", "binary"));
    }

    [Fact]
    public async Task Probe_ServiceInstalled_AMissingDeclaredFact_IsAMismatch()
    {
        var installed = new FakeMachine { Svc = Registered("Cafe__PipeName=cafe") };
        installed.Paths[@"C:\ProgramData\Cafe"] = new ProbedPath(false);
        var rows = ByNode(await DeployProbe.RunAsync(Decl(), installed, ct: TestContext.Current.CancellationToken));
        Assert.Equal("mismatch", Str(rows[Key], "state"));
        Assert.Equal("absent", Str(rows[Key], "observed", "setting Cafe__DataPath"));

        var bare = new FakeMachine();
        bare.Paths[@"C:\ProgramData\Cafe"] = new ProbedPath(false);
        var none = ByNode(await DeployProbe.RunAsync(Decl(), bare, ct: TestContext.Current.CancellationToken));
        Assert.Equal("not observed", Str(none[Key], "state"));
        Assert.Equal("not observed", Str(none[Data], "state"));
    }

    [Fact]
    public async Task Probe_ServiceInstalled_AMissingDirectory_IsAMismatch()
    {
        var machine = new FakeMachine
        { Svc = Registered("Cafe__PipeName=cafe", @"Cafe__DataPath=C:\ProgramData\Cafe\cafe.db") };
        machine.Paths[@"C:\ProgramData\Cafe"] = new ProbedPath(false);
        var rows = ByNode(await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken));
        Assert.Equal(("mismatch", "missing"), (Str(rows[Data], "state"), Str(rows[Data], "observed", "created")));
    }

    [Fact]
    public async Task Probe_DeclaredNodeObservedWithNothingToCompare_IsBoth()
    {
        var machine = new FakeMachine
        { Svc = Registered("Cafe__PipeName=cafe") with { State = "STOPPED" }, Served = false };
        var pipe = ByNode(await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken))[
            new NodeRef(NodeKinds.Endpoint, @"\\.\pipe\cafe")];
        Assert.Equal(("both", "not served"), (Str(pipe, "state"), Str(pipe, "observed", "name")));
    }

    [Fact]
    public async Task Probe_MachineThrows_NotObserved()
    {
        var machine = new FakeMachine { Svc = Registered(), Acct = _ => throw new InvalidOperationException("no SAM") };
        var rows = ByNode(await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken));
        Assert.All(rows, r => Assert.Equal("not observed", Str(r.Value, "state")));
    }

    [Fact]
    public async Task Probe_AccountLookupFailed_NotObserved()
    {
        var machine = new FakeMachine
        { Svc = Registered("Cafe__PipeName=cafe"), Acct = name => new ProbedAccount(name, null, null, false) };
        var acct =
            ByNode(await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken))[AccountNode];
        Assert.Equal("not observed", Str(acct, "state"));
    }

    [Theory]
    [InlineData(@"C:\svc\run.cmd --api-token s3cr3t-arg --child worker.exe", @"C:\svc\run.cmd")]
    [InlineData(@"""C:\Program Files\Cafe\Cafe.exe --api-token s3cr3t-arg", @"C:\Program (arguments not read)")]
    [InlineData("C:\\a\\b\t--api-token=s3cr3t-arg", @"C:\a\b (arguments not read)")]
    [InlineData(@"C:\tools\dotnet C:\app\Cafe.dll --api-key s3cr3t-arg --log C:\x\Cafe.exe.log",
        @"C:\tools\dotnet (arguments not read)")]
    [InlineData(@"C:\Program Files\Cafe\cafe --api-token s3cr3t-arg", @"C:\Program (arguments not read)")]
    [InlineData(@"C:\apps\my.exe.d\svc.exe --api-token s3cr3t-arg", @"C:\apps\my.exe.d\svc.exe")]
    [InlineData(@"C:\svc\run s3cr3t-arg worker.exe", @"C:\svc\run (arguments not read)")]
    [InlineData(@"--api-token=s3cr3t-arg C:\svc\run.exe", "not an executable (not read)")]
    public async Task Probe_ServiceCommandLine_NothingAfterTheExecutableIsStored(string imagePath, string stored)
    {
        var machine = new FakeMachine { Svc = Registered("Cafe__PipeName=cafe") with { PathName = imagePath } };
        var rows = await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken);
        Assert.All(rows, r => Assert.DoesNotContain("s3cr3t-arg", r.Json, StringComparison.Ordinal));
        Assert.Equal(stored, Str(ByNode(rows)[new NodeRef(NodeKinds.Service, "Cafe")], "observed", "binary"));
    }

    /// <summary>Property: over generated command lines the marker argument never reaches a stored row.</summary>
    [Fact]
    public async Task Probe_ServiceCommandLine_AMarkerArgumentIsNeverStored()
    {
        const string marker = "s3cr3tMARK";
        string[] exes =
        [
            @"C:\svc\run.exe", @"C:\svc\run.cmd", @"C:\svc\run", @"C:\Program Files\Cafe\Cafe.exe",
            @"C:\Program Files\Cafe\cafe", @"C:\apps\my.exe.d\svc.exe",
            @"C:\tools\dotnet", @"\\srv\share\svc.bat", "run.com"
        ];
        string[] seps = [" ", "\t", "  ", " \t ", "\u00A0", "\r\n"];
        string[] args =
        [
            $"--api-token {marker}", $"--api-token={marker}", marker, $"/k:{marker}", $"{marker}.exe", $"\"{marker}\"",
            $@"C:\x\{marker}.exe", $"-p{marker} worker.exe",
            $@"C:\app\Cafe.dll --key {marker} --log C:\x\Cafe.exe.log", $"{marker}.cmd --child C:\\svc\\other.exe"
        ];
        var decl = Decl();
        var tried = 0;
        foreach (var exe in exes)
            foreach (var sep in seps)
                foreach (var arg in args)
                    foreach (var shape in new[]
                                 { $"{exe}{sep}{arg}", $"\"{exe}\"{sep}{arg}", $"\"{exe}{sep}{arg}", $"{sep}{exe}{sep}{arg}{sep}" })
                    {
                        var machine = new FakeMachine { Svc = Registered("Cafe__PipeName=cafe") with { PathName = shape } };
                        var rows = await DeployProbe.RunAsync(decl, machine, ct: TestContext.Current.CancellationToken);
                        Assert.All(rows,
                            r => Assert.False(r.Json.Contains(marker, StringComparison.Ordinal),
                                $"stored from <{shape}>: {r.Json}"));
                        tried++;
                    }

        Assert.Equal(exes.Length * seps.Length * args.Length * 4, tried);
    }

    [Fact]
    public async Task Probe_AccountLookupFailed_SaysSo()
    {
        var machine = new FakeMachine
        { Svc = Registered("Cafe__PipeName=cafe"), Acct = name => new ProbedAccount(name, null, null, false) };
        var acct =
            ByNode(await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken))[AccountNode];
        Assert.Equal(("not observed", "lookup failed"), (Str(acct, "state"), Str(acct, "observed", "local user")));
    }


    [Fact]
    public async Task Probe_AReadableSettingThatIsNoPlainPath_ValueNotRead()
    {
        var machine = new FakeMachine
        { Svc = Registered("Cafe__PipeName=cafe", @"Cafe__DataPath=C:\ProgramData\Cafe\cafe.db;Password=hunter2") };
        var rows = await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken);
        Assert.All(rows, r => Assert.DoesNotContain("hunter2", r.Json, StringComparison.Ordinal));
        Assert.Equal("present (value not read)", Str(ByNode(rows)[Key], "observed", "setting Cafe__DataPath"));
    }

    [Fact]
    public async Task Probe_APipeNameSettingThatIsNoPlainName_ValueNotRead()
    {
        var machine = new FakeMachine { Svc = Registered("Cafe__PipeName=cafe;Password=hunter2") };
        var rows = await DeployProbe.RunAsync(Decl(), machine, ct: TestContext.Current.CancellationToken);
        Assert.All(rows, r => Assert.DoesNotContain("hunter2", r.Json, StringComparison.Ordinal));
    }

    private sealed class FakeMachine : IDeployMachine
    {
        public ProbedService? Svc { get; init; }
        public Dictionary<string, ProbedPath> Paths { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Asked { get; } = [];

        /// <summary>A service read that blocks until the test sets it: a machine that does not answer in time.</summary>
        public ManualResetEventSlim? Stall { get; init; }

        public Func<string, ProbedAccount?>? Acct { get; init; }
        public bool Served { get; init; } = true;

        public string Name => "PC1";

        public string Expand(string path)
        {
            return path.Replace("%ProgramData%", @"C:\ProgramData", StringComparison.OrdinalIgnoreCase);
        }

        public Task<ProbedService?> ServiceAsync(string name, CancellationToken ct)
        {
            Asked.Add("service " + name);
            Stall?.Wait(CancellationToken.None);
            return Task.FromResult(Svc);
        }

        public Task<string?> FailureAsync(string name, CancellationToken ct)
        {
            return Task.FromResult(Svc is null ? null : "RESET_PERIOD: 86400 FAILURE_ACTIONS: RESTART -- Delay = 5000 milliseconds.");
        }

        public ProbedPath? Path(string path)
        {
            Asked.Add("path " + path);
            return Paths.GetValueOrDefault(path);
        }

        public bool? Pipe(string name)
        {
            return Svc is null ? null : Served;
        }

        public ProbedAccount? Account(string name)
        {
            if (Acct is not null)
                return Acct(name);
            return Svc is null ? null : new ProbedAccount(name, true, "Runs the cafe");
        }

        public IReadOnlyList<string>? Versions(string directory)
        {
            return null;
        }
    }
}