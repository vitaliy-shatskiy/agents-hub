using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgentsHub.Memory.Tests;

/// <summary>
/// The memory never leaves the machine: no source of the memory modules or workers names a network API, and no compiled module references a network type or starts a process.
/// The metadata scan reads what the compiler bound, so an implicit using, an alias or a qualified name cannot hide a call.
/// </summary>
public partial class SourceScanTests
{
    private const string WorkersTree = "src/Workers";

    /// <summary>The one file allowed to start a process (git with fixed arguments, local lookups only), exempt by its exact repository-relative path.</summary>
    private const string ProcessAllowedIn = "src/Modules/AgentsHub.Graph/Indexing/GitProcess.cs";

    /// <summary>The one file allowed a native process start: the container git runs in on Windows. Exempt by exact path, for <c>CreateProcessW</c> only.</summary>
    private const string NativeStartAllowedIn = "src/Modules/AgentsHub.Graph/Indexing/GitContainer.cs";

    /// <summary>The one file allowed to name HTTP/2: the Indexer worker's host, whose single endpoint is a named pipe. Exempt by exact path, for these two names only.</summary>
    private const string PipeHostAllowedIn = "src/Workers/AgentsHub.Worker.Indexer/Program.cs";

    private const string MachineTree = "src/AgentsHub.Cli/Machine";

    /// <summary>The one file of <see cref="MachineTree" /> allowed to start a process: the read-only <c>sc.exe</c> queries.</summary>
    private const string ScQueryAllowedIn = "src/AgentsHub.Cli/Machine/WindowsDeployMachine.cs";

    private static readonly string[] ModuleTrees =
    [
        "src/Modules/AgentsHub.Memory", "src/Modules/AgentsHub.Graph", "src/Modules/AgentsHub.Search",
        "src/Modules/AgentsHub.Atlas",
        "src/Modules/AgentsHub.Scheduling"
    ];

    private static readonly string[] ModuleAssemblies =
        ["AgentsHub.Memory", "AgentsHub.Graph", "AgentsHub.Search", "AgentsHub.Atlas", "AgentsHub.Scheduling"];

    /// <summary>A name lookup may ask a domain controller: only these two lines of <see cref="ScQueryAllowedIn" /> make one, each behind a local-scope check.</summary>
    private static readonly string[] TranslateAllowed =
    [
        "_ = new NTAccount(qualified).Translate(typeof(SecurityIdentifier));",
        "return sid.Translate(typeof(NTAccount)).Value;"
    ];

    [GeneratedRegex(
        @"\b(\w*Http\w*|\w*WebRequest|WebClient|\w*WebSocket\w*|Socket\w*|TcpClient|TcpListener|UdpClient|Dns|SmtpClient|NetworkStream|SslStream|Ping|GrpcChannel|Quic\w*|System\.Net(?!\.?Pipes)\b[.\w]*|Process\.Start|ProcessStartInfo|CreateProcess\w*|ShellExecute\w*|WinExec)\b")]
    private static partial Regex NetworkApi();

    private static IEnumerable<string> Trees()
    {
        var root = RepoRoot.Find();
        foreach (var t in ModuleTrees)
            yield return Path.Combine(root, t);
        if (Directory.Exists(Path.Combine(root, WorkersTree)))
            yield return Path.Combine(root, WorkersTree);
    }

    private static string Relative(string file)
    {
        return Path.GetRelativePath(RepoRoot.Find(), file).Replace('\\', '/');
    }

    private static IEnumerable<string> SourceFiles(string pattern)
    {
        return Trees().SelectMany(d => Directory.EnumerateFiles(d, pattern, SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                            StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                            StringComparison.Ordinal));
    }

    [Fact]
    public void ModuleTrees_AllExist()
    {
        Assert.All(ModuleTrees, t => Assert.True(Directory.Exists(Path.Combine(RepoRoot.Find(), t)), t));
    }

    /// <summary>
    ///     A package a module only pulls in through a reference (Contracts brings Grpc.Net.Client) escapes both scans: the
    ///     lock
    ///     file lists every package the build resolves, direct and transitive.
    /// </summary>
    [Fact]
    public void LockFiles_NoNetworkPackage()
    {
        var root = RepoRoot.Find();
        var locks = ModuleTrees.Select(t => Path.Combine(root, t, "packages.lock.json")).Where(File.Exists).ToList();
        Assert.Contains(locks, l => l.Contains("AgentsHub.Memory", StringComparison.Ordinal));
        var hits = new List<string>();
        foreach (var l in locks)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(l));
            foreach (var framework in doc.RootElement.GetProperty("dependencies").EnumerateObject())
                foreach (var package in framework.Value.EnumerateObject())
                    if (package.Name.StartsWith("Grpc.", StringComparison.OrdinalIgnoreCase) ||
                        package.Name.StartsWith("System.Net.", StringComparison.OrdinalIgnoreCase)
                        || package.Name.Equals("AgentsHub.Contracts", StringComparison.OrdinalIgnoreCase))
                        hits.Add($"{Relative(l)}: {package.Name}");
        }

        Assert.Empty(hits);
    }

    [Fact]
    public void SourceScan_NoNetworkApis()
    {
        var files = SourceFiles("*.cs").ToList();
        Assert.Contains(files,
            f => f.EndsWith("MemoryService.cs", StringComparison.Ordinal));
        var hits = files.SelectMany(f => File.ReadAllLines(f).Select((line, i) => (f, i, line)))
            .Where(x => NetworkApi().Matches(x.line).Any(m =>
                !(Relative(x.f) == ProcessAllowedIn && m.Value is "ProcessStartInfo" or "Process.Start")
                && !(Relative(x.f) == NativeStartAllowedIn && m.Value is "CreateProcessW")
                && !(Relative(x.f) == PipeHostAllowedIn && m.Value is "HttpProtocols" or "Http2")))
            .Select(x => $"{Path.GetRelativePath(RepoRoot.Find(), x.f)}:{x.i + 1}: {x.line.Trim()}")
            .ToList();
        Assert.Empty(hits);
    }

    [Fact]
    public void SourceScan_ProjectsAndBuildPropsReferenceNoNetworkPackage()
    {
        var root = RepoRoot.Find();
        var files = SourceFiles("*.csproj").Append(Path.Combine(root, "Directory.Build.props")).ToList();
        Assert.True(files.Count > ModuleTrees.Length);
        Assert.All(files,
            p => Assert.DoesNotMatch(
                @"Include=""(System\.Net|Grpc\.Net\.Client|Microsoft\.Extensions\.Http|RestSharp|Flurl)",
                File.ReadAllText(p)));
    }

    [Theory]
    [InlineData("using var client = new HttpClient();")]
    [InlineData("var h = new HttpMessageInvoker(new HttpClientHandler());")]
    [InlineData("services.AddHttpClient();")]
    [InlineData("var l = new HttpListener();")]
    [InlineData("var s = new System.Net.Mail.SmtpClient();")]
    [InlineData("using N = System.Net.Sockets;")]
    [InlineData("var w = new ClientWebSocket();")]
    [InlineData("var f = (FtpWebRequest)WebRequest.Create(u);")]
    [InlineData("new Ping().Send(host);")]
    [InlineData("Process.Start(\"curl\", url);")]
    [InlineData("if (!NativeMethods.CreateProcessW(exe, line, 0, 0, true, 0, 0, dir, ref startup, out var info))")]
    [InlineData("static extern bool CreateProcessAsUser(IntPtr token, string application);")]
    [InlineData("var c = GrpcChannel.ForAddress(u);")]
    public void Scan_CatchesANetworkCall(string line)
    {
        Assert.Matches(NetworkApi(), line);
    }

    [Theory]
    [InlineData("using var pipe = new NamedPipeClientStream(\".\", name);")]
    [InlineData("using System.IO.Pipes;")]
    [InlineData("var text = await File.ReadAllTextAsync(path, ct);")]
    public void Scan_LetsLocalIoThrough(string line)
    {
        Assert.DoesNotMatch(NetworkApi(), line);
    }

    private static IEnumerable<string> ReferencedTypes(string assemblyName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, assemblyName + ".dll");
        using var pe = new PEReader(File.OpenRead(path));
        var md = pe.GetMetadataReader();
        foreach (var h in md.TypeReferences)
        {
            var t = md.GetTypeReference(h);
            yield return $"{md.GetString(t.Namespace)}.{md.GetString(t.Name)}";
        }
    }

    [Fact]
    public void MetadataScan_NoModuleReferencesANetworkTypeOrAProcess()
    {
        var hits = ModuleAssemblies.SelectMany(a => ReferencedTypes(a)
                .Where(t => t.StartsWith("System.Net.", StringComparison.Ordinal) ||
                            t.StartsWith("Grpc.", StringComparison.Ordinal)
                            // the graph's git runner is the one process (its source file is the only one the source scan lets through)
                            || (a != "AgentsHub.Graph" &&
                                t is "System.Diagnostics.Process" or "System.Diagnostics.ProcessStartInfo"))
                .Select(t => $"{a}: {t}"))
            .ToList();
        Assert.Empty(hits);
        Assert.Contains("Microsoft.EntityFrameworkCore.DbContext",
            ReferencedTypes("AgentsHub.Memory"));
    }

    /// <summary>
    ///     What asks a directory or a domain controller: the directory services, and the lookups that take a server or
    ///     find one.
    /// </summary>
    [GeneratedRegex(
        @"\b(DirectoryServices|DirectoryEntry|DirectorySearcher|PrincipalContext|UserPrincipal|GroupPrincipal|DsGetDcName\w*|NetGetDCName|NetGetAnyDCName|NetServerEnum|WNet\w+|LookupAccount\w+)\b")]
    private static partial Regex DirectoryApi();

    /// <summary>The machine reader reads this machine only: no network API, nothing that asks a directory or a domain controller.</summary>
    [Fact]
    public void SourceScan_TheMachineReaderReachesNoNetwork()
    {
        var files = Directory
            .EnumerateFiles(Path.Combine(RepoRoot.Find(), MachineTree), "*.cs", SearchOption.AllDirectories).ToList();
        Assert.Contains(files, f => Relative(f) == ScQueryAllowedIn);
        var hits = files.SelectMany(f => File.ReadAllLines(f).Select((line, i) => (f, i, line)))
            .Where(x => DirectoryApi().IsMatch(x.line) || RemoteLookup(Relative(x.f), x.line)
                                                       || NetworkApi().Matches(x.line).Any(m =>
                                                           !(Relative(x.f) == ScQueryAllowedIn &&
                                                             m.Value is "ProcessStartInfo" or "Process.Start")))
            .Select(x => $"{Relative(x.f)}:{x.i + 1}: {x.line.Trim()}")
            .ToList();
        Assert.Empty(hits);
        Assert.Equal(TranslateAllowed.Length, files.Where(f => Relative(f) == ScQueryAllowedIn)
            .SelectMany(File.ReadAllLines)
            .Count(l => TranslateAllowed.Contains(l.Trim(),
                StringComparer.Ordinal)));
    }

    /// <summary>
    ///     A <c>Net*</c> call whose first argument (the server) is not <c>null</c>: it asks another machine. The buffer free
    ///     takes no
    ///     server; an <c>extern</c> declaration is no call.
    /// </summary>
    [GeneratedRegex(@"\bNet(?!ApiBufferFree\b)\w+\(\s*(?!null\b)")]
    private static partial Regex NetCallWithServer();

    [GeneratedRegex(@"\bTranslate\(|typeof\(NTAccount\)")]
    private static partial Regex TranslateCall();

    private static bool RemoteLookup(string file, string line)
    {
        return (TranslateCall().IsMatch(line) &&
                !(file == ScQueryAllowedIn && TranslateAllowed.Contains(line.Trim(), StringComparer.Ordinal)))
               || (NetCallWithServer().IsMatch(line) && !line.Contains(" extern ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("using var context = new PrincipalContext(ContextType.Domain);")]
    [InlineData("using System.DirectoryServices.AccountManagement;")]
    [InlineData("if (NativeMethods.DsGetDcNameW(null, domain, 0, null, 0, out var info) != 0)")]
    [InlineData("if (!NativeMethods.LookupAccountNameW(server, name, sid, ref size, domain, ref chars, out _))")]
    public void Scan_CatchesADirectoryLookup(string line)
    {
        Assert.Matches(DirectoryApi(), line);
    }

    [Theory]
    [InlineData("var name = sid.Translate(typeof(NTAccount)).Value;", true)]
    [InlineData("var owner = acl.GetOwner(typeof(NTAccount));", true)] // an ACL read by names translates every SID
    [InlineData("if (NativeMethods.NetUserGetInfo(server, name, 1, out var buffer) != 0)", true)]
    [InlineData("if (NativeMethods.NetUserModalsGet(\"\\\\\\\\dc1\", 2, out var buffer) != 0)", true)]
    [InlineData("if (NativeMethods.NetUserGetInfo(null, name, 1, out var buffer) != 0)", false)]
    [InlineData("_ = NativeMethods.NetApiBufferFree(buffer);", false)]
    [InlineData("public static extern int NetUserModalsGet(string? serverName, int level, out IntPtr buffer);", false)]
    [InlineData("_ = new NTAccount(qualified).Translate(typeof(SecurityIdentifier));", false)] // an allowed line
    public void Scan_CatchesARemoteLookup(string line, bool caught)
    {
        Assert.Equal(caught, RemoteLookup(ScQueryAllowedIn, line));
    }

    /// <summary>The machine reader lives in the CLI, never in the hub: the Atlas module holds its interface and the pure probe only.</summary>
    [Fact]
    public void MetadataScan_TheAtlasModuleHoldsNoMachineReader()
    {
        // DllImportAttribute is not listed: it is a pseudo-attribute - the compiler writes an import-map row, never a type
        // reference - so the import map below is what catches a platform invoke; a source-generated import leaves its attribute
        Assert.DoesNotContain(ReferencedTypes("AgentsHub.Atlas"), t =>
            t.StartsWith("Microsoft.Win32.", StringComparison.Ordinal)
            || t.StartsWith("System.ServiceProcess.", StringComparison.Ordinal) ||
            t.StartsWith("System.Management.", StringComparison.Ordinal)
            || t is "System.Runtime.InteropServices.LibraryImportAttribute");
        using var pe = new PEReader(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "AgentsHub.Atlas.dll")));
        var md = pe.GetMetadataReader();
        Assert.DoesNotContain(md.MethodDefinitions, h => !md.GetMethodDefinition(h).GetImport().Module.IsNil);
        Assert.DoesNotContain(md.TypeDefinitions.Select(h => md.GetString(md.GetTypeDefinition(h).Name)),
            n => n.EndsWith("DeployMachine", StringComparison.Ordinal) && n != "IDeployMachine");
    }
}