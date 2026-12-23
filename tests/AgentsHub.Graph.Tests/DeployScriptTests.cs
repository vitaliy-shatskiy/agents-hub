using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>The deployment the install scripts declare, over the Cafe fixture's scripts and the function cases.</summary>
/// <param name="cafe">the Cafe install script read once per class: tests only read it.</param>
public sealed class DeployScriptTests(DeployCafeRead cafe) : IClassFixture<DeployCafeRead>
{
    private const string Data = @"%ProgramData%\Cafe";

    // ------------------------------------------------------------------------------------------------ the function cases

    private const string Common = """
                                  # Where a build goes: the directory itself when it is free, else a sibling next to it.
                                  function Get-Stage([string]$Dir) {
                                      if (-not (Test-Path -LiteralPath $Dir)) { return $Dir }
                                      "$Dir.next"
                                  }

                                  function New-Bin([string]$Target) {
                                      New-Item -ItemType Directory -Path $Target | Out-Null
                                      & dotnet publish (Join-Path $Repo 'src\Hub.Core\Hub.Core.csproj') -c Release -o $Target --nologo
                                  }

                                  function Never-Called {
                                      New-Item -ItemType Directory -Force -Path 'C:\never' | Out-Null
                                  }
                                  """;

    private const string Install = """
                                   param(
                                       [string]$DataDir = (Join-Path $env:ProgramData 'Hub')
                                   )
                                   . (Join-Path $PSScriptRoot 'common.ps1')
                                   $repo = Split-Path $PSScriptRoot -Parent
                                   # Closes the data directory.
                                   function Init-Data {
                                   New-Item -ItemType Directory -Force -Path $DataDir | Out-Null
                                   & icacls.exe $DataDir /inheritance:r /Q | Out-Null
                                   }
                                   if ($fresh) {
                                       Init-Data
                                   } else {
                                       Init-Data
                                   }
                                   $bin = Get-Stage (Join-Path $DataDir 'bin')
                                   New-Bin $bin
                                   Missing-Function $bin
                                   $exe = Join-Path $bin 'Hub.Core.exe'
                                   New-Service -Name 'Hub' -BinaryPathName $exe -DisplayName 'The Hub' -StartupType Automatic
                                   """;

    private static readonly string Repo =
        TextRefScan.NormalizePath(Path.Combine(AppContext.BaseDirectory, "Fixtures", "project", "repo"))!;

    private static readonly ProjectSetup Setup = SetupFor(Repo, "deploy/install-service.ps1", "Cafe__PipeName");

    private static ProjectOptions OptionsFor(string repo, string install, string? pipe)
    {
        return new ProjectOptions([repo], ["tests"], InstallScript: install, PipeSetting: pipe);
    }

    private static ProjectSetup SetupFor(string repo, string install, string? pipe)
    {
        var s = new ProjectSetup(OptionsFor(repo, install, pipe));
        _ = s.Refresh();
        return s;
    }

    internal static ParseResult Cafe()
    {
        var p = new DeployScriptParser(Setup);
        var path = Repo + "/deploy/install-service.ps1";
        Assert.True(p.Accepts(path));
        return p.Parse(new ParseInput(path, File.ReadAllText(path), 1, RepoPath: Repo));
    }

    private static JsonElement AttrOf(ParseResult r, string kind, string key)
    {
        var a = Assert.Single(r.Attrs!, a => a.Node == new NodeRef(kind, key));
        return JsonElement.Parse(a.Json);
    }

    private static string? Str(JsonElement e, params string[] path)
    {
        foreach (var p in path)
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e))
                return null;
        if (e.ValueKind == JsonValueKind.String)
            return e.GetString();
        return e.ValueKind == JsonValueKind.Null ? null : e.GetRawText();
    }

    [Fact]
    public void Deploy_ServiceAndAccount_FromNewService()
    {
        var r = cafe.Result;
        var svc = AttrOf(r, NodeKinds.Service, "Cafe");
        Assert.Equal(("declared", "Cafe", "automatic", @".\CafeSvc"),
            (Str(svc, "state"), Str(svc, "declared", "display name"), Str(svc, "declared", "start"),
                Str(svc, "declared", "runs as")));
        Assert.Equal(@"%ProgramData%\Cafe\bin\Cafe.Core.exe",
            Str(svc, "declared", "binary")); // the default's value, no words of ours in it
        Assert.Equal("restart after 5000 ms; failure count reset after 86400 s", Str(svc, "declared", "on failure"));
        Assert.Null(Str(svc, "observed"));
        Assert.Null(Str(svc, "installed"));
        var acct = AttrOf(r, NodeKinds.Account, "CafeSvc");
        Assert.Equal(("CafeSvc", "Runs the cafe"),
            (Str(acct, "declared", "local user"), Str(acct, "declared", "description")));
        Assert.Contains(r.Edges, e => e.From == new NodeRef(NodeKinds.File, Repo + "/deploy/install-service.ps1") &&
                                      string.Equals(e.Kind, EdgeKinds.Implements, StringComparison.Ordinal)
                                      && e.To == new NodeRef(NodeKinds.Service, "Cafe") && e.Line == 22);
        Assert.Contains(r.Edges,
            e => e.From == new NodeRef(NodeKinds.Service, "Cafe") && string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal) &&
                 e.To == new NodeRef(NodeKinds.Account, "CafeSvc"));
        // the pipe, the registry key and the binary, each a node the service references
        Assert.Contains(r.Edges,
            e => string.Equals(e.From.Kind, NodeKinds.Service, StringComparison.Ordinal) && e.To == new NodeRef(NodeKinds.Endpoint, @"\\.\pipe\cafe"));
        Assert.Contains(r.Edges,
            e => string.Equals(e.From.Kind, NodeKinds.Service, StringComparison.Ordinal) && e.To == new NodeRef(NodeKinds.RegistryKey,
                @"HKLM:\SYSTEM\CurrentControlSet\Services\Cafe"));
        Assert.Contains(r.Edges,
            e => string.Equals(e.From.Kind, NodeKinds.Service, StringComparison.Ordinal) &&
                 e.To == new NodeRef(NodeKinds.File, @"%ProgramData%\Cafe\bin\Cafe.Core.exe"));
        Assert.Equal(
            "Get-Stage (deploy/_common.ps1:2): Where a build goes: the directory itself when it is free, else a sibling next to it.",
            Str(svc, "chosenBy", "binary"));
    }

    [Fact]
    public void Deploy_DirectoryGrants_AsAccessAttrs()
    {
        var r = cafe.Result;
        var data = AttrOf(r, NodeKinds.Directory, Data);
        Assert.Equal(("M", "F"),
            (Str(data, "access", "hub"),
                Str(data, "access", "owner"))); // the service account's and the installing user's
        Assert.Equal(("created", "removed", "modify, inherited by files and subfolders"),
            (Str(data, "declared", "created"), Str(data, "declared", "inheritance from the parent"),
                Str(data, "declared", "service account")));
        var logs = AttrOf(r, NodeKinds.Directory, Data + @"\logs");
        Assert.Equal("R", Str(logs, "access", "hub"));
        Assert.Null(Str(logs, "access", "owner"));
        // the access line of the service to each directory is quiet, with the service account's right
        var edge = Assert.Single(r.Edges,
            e => e.From == new NodeRef(NodeKinds.Service, "Cafe") && e.To == new NodeRef(NodeKinds.Directory, Data));
        Assert.Equal(AttrJson.Canonical("""{"quiet":true,"access":"M"}"""), edge.Attrs);
        // a directory with no grant has no access line attributes
        Assert.Null(Assert.Single(r.Edges, e => e.To == new NodeRef(NodeKinds.Directory, Data + @"\bin")).Attrs);
    }

    [Fact]
    public void Deploy_DefaultArgument_IsATemplate()
    {
        var r = cafe.Result;
        // the data directory is the -DataDir default: a fresh install's value, the template says what an install may set otherwise
        Assert.Equal("{DataDir}", Str(AttrOf(r, NodeKinds.Directory, Data), "templates", "created"));
        Assert.Equal(@"{DataDir}\bin\Cafe.Core.exe", Str(AttrOf(r, NodeKinds.Service, "Cafe"), "templates", "binary"));
        Assert.Equal(@".\{Account}", Str(AttrOf(r, NodeKinds.Service, "Cafe"), "templates", "runs as"));
        Assert.Equal(@"{DataDir}\cafe.db",
            Str(AttrOf(r, NodeKinds.RegistryKey, @"HKLM:\SYSTEM\CurrentControlSet\Services\Cafe"), "templates",
                "setting Cafe__DataPath"));
        Assert.Null(Str(AttrOf(r, NodeKinds.Service, "Cafe"), "templates",
            "display name")); // a literal of the script is a fixed fact
    }

    [Fact]
    public void Deploy_Unresolved_NotDerived()
    {
        var r = cafe.Result;
        // a directory whose path nothing assigns: not derived, never a placeholder; its node is unresolved
        var spool = AttrOf(r, NodeKinds.Directory, "$Spool");
        Assert.Equal("not derived", Str(spool, "state"));
        Assert.Matches(@"\$Spool is assigned neither in deploy/install-service\.ps1 nor in a script it dot-sources",
            Str(spool, "notDerived", "created"));
        Assert.True(Assert.Single(r.Nodes, n => n.Ref == new NodeRef(NodeKinds.Directory, "$Spool")).IsUnresolved);
        // a setting built from an unassigned variable: that one fact is not derived, the key's other facts stay declared
        var key = AttrOf(r, NodeKinds.RegistryKey, @"HKLM:\SYSTEM\CurrentControlSet\Services\Cafe");
        Assert.Equal("declared", Str(key, "state"));
        Assert.Equal("$Secret", Str(key, "declared", "setting Cafe__Token"));
        Assert.NotNull(Str(key, "notDerived", "setting Cafe__Token"));
        Assert.Null(Str(key, "notDerived", "setting Cafe__PipeName"));
    }

    [Fact]
    public void Deploy_OnlyTheDeclaredInstallScript_IsRead()
    {
        var p = new DeployScriptParser(Setup);
        Assert.False(p.Accepts(Repo + "/deploy/_common.ps1"));
        var none = new DeployScriptParser(SetupFor(Repo, null!, null));
        Assert.False(none.Accepts(Repo + "/deploy/install-service.ps1")); // no install script declared: nothing is read
    }

    private static (DeployDeclaration D, List<string> Warnings) ParseJs(Func<string, string?> read)
    {
        var warnings = new List<string>();
        return (DeployScript.ParseInstall(Install, "deploy/install.ps1", read, warnings.Add, null), warnings);
    }

    private static string? CommonRead(string r)
    {
        return string.Equals(r, "deploy/common.ps1", StringComparison.Ordinal) ? Common : null;
    }

    private static DeployFact? FactOf(DeployDeclaration d, string sec, string t)
    {
        return d.Facts.FirstOrDefault(f => string.Equals(f.Sec, sec, StringComparison.Ordinal) && string.Equals(f.T, t, StringComparison.Ordinal));
    }

    [Fact]
    public void ACalledFunctionRunsWhereItIsCalled_ItsDirectoriesAccessAndPublishAreFacts_EachWithItsOwnLine()
    {
        var (d, _) = ParseJs(CommonRead);
        var data = FactOf(d, "Directories", @"%ProgramData%\Hub")!;
        Assert.Equal(("created", "deploy/install.ps1:8"),
            (data.Declared, data.Src)); // the line inside the function body
        Assert.Equal(@"src\Hub.Core\Hub.Core.csproj", FactOf(d, "Binary", "published from")!.Declared);
        Assert.Equal("deploy/common.ps1:9", FactOf(d, "Binary", "published from")!.Src);
    }

    [Fact]
    public void AFunctionCalledFromTwoBranches_StatesEachOfItsNotesOnce()
    {
        var (d, _) = ParseJs(CommonRead);
        Assert.Single(d.Facts, f => string.Equals(f.T, @"%ProgramData%\Hub: inheritance from the parent", StringComparison.Ordinal));
    }

    [Fact]
    public void XEqualsFnArgs_TheValueOfItsFirstReturn_SaidToBeChosenAtInstallByThatFunction_InItsOwnWords()
    {
        var (d, _) = ParseJs(CommonRead);
        var bin = FactOf(d, "Service", "binary")!;
        Assert.Equal(@"%ProgramData%\Hub\bin\Hub.Core.exe", bin.Declared); // no words of ours in the declared value
        Assert.Equal(new[] { "Get-Stage" }, bin.Via!.Select(v => v.Fn), StringComparer.Ordinal);
        Assert.Equal("deploy/common.ps1:2", bin.Via![0].Src);
        Assert.Matches("the directory itself when it is free, else a sibling", bin.Via[0].Said);
        Assert.Equal(new[] { "Get-Stage" }, FactOf(d, "Binary", "published to")!.Via!.Select(v => v.Fn), StringComparer.Ordinal);
        Assert.Equal("Hub", FactOf(d, "Service", "name")!.Declared);
        Assert.Null(FactOf(d, "Service", "name")!.Via); // a value no function chose says nothing of one
    }

    [Fact]
    public void AFunctionNobodyCallsAddsNothing_ACallOfAFunctionDefinedNowhereInventsNothing()
    {
        var (d, _) = ParseJs(CommonRead);
        Assert.DoesNotContain(d.Facts, f => (f.T + f.Declared).Contains("never", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(d.Facts, f => (f.T + f.Declared).Contains("Missing-Function", StringComparison.Ordinal));
    }

    [Fact]
    public void TheDotSourcedScriptIsAbsent_ItsFunctionsAreUnknown_NothingOfThemIsInvented_AndTheGapIsSaid()
    {
        var (d, warnings) = ParseJs(_ => null);
        Assert.Null(FactOf(d, "Binary", "published to")); // no publish fact without the script that publishes
        Assert.DoesNotContain(d.Facts, f => f.Via is not null);
        Assert.Matches(@"\$bin", FactOf(d, "Service", "binary")!.NotDerived ?? "");
        Assert.Contains(warnings, w => w.Contains("common.ps1 was not read", StringComparison.Ordinal));
    }

    private static (DeployDeclaration D, List<string> Warnings) Run(string install, string? common = null)
    {
        var warnings = new List<string>();
        return (
            DeployScript.ParseInstall(install, "deploy/install.ps1", r => string.Equals(r, "deploy/common.ps1", StringComparison.Ordinal) ? common : null,
                warnings.Add, null), warnings);
    }

    private static string[] DirsOf(DeployDeclaration d)
    {
        return [.. d.Facts.Where(f => string.Equals(f.Sec, "Directories", StringComparison.Ordinal) && string.Equals(f.Declared, "created", StringComparison.Ordinal)).Select(f => f.T)];
    }

    /// <summary>A path built from the installing user's SID is never readable: the probe would carry the SID off.</summary>
    [Fact]
    public void ASettingBuiltFromTheInstallingUsersSid_IsNotReadable()
    {
        var (d, _) = Run(string.Join('\n', "param(", "    [string]$DataDir = 'C:\\ProgramData\\Cafe'", ")",
            "$identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()", "$ownerSid = $identity.User.Value",
            "$settings = @(",
            "    \"Cafe__DataPath=$DataDir\\cafe.db\"", "    \"Cafe__OwnerDir=$DataDir\\$ownerSid\"", ")",
            "New-ItemProperty -Path 'HKLM:\\X' -Name Environment -PropertyType MultiString -Value $settings -Force | Out-Null"));
        Assert.Contains("Cafe__DataPath", d.Readable, StringComparer.Ordinal);
        Assert.DoesNotContain("Cafe__OwnerDir", d.Readable, StringComparer.Ordinal);
        Assert.NotNull(FactOf(d, "Registry", "Cafe__OwnerDir"));
    }

    [Fact]
    public void TheSettingsRegisteredAsAValueBuiltFromLiteralArrays_AreTheLinesOfThoseArrays_EachWithItsLine()
    {
        var (d, _) = Run(string.Join('\n', "$fixed = @(", "    \"Hub__PipeName=agents-hub\"",
            "    \"Hub__DataPath=C:\\D\\hub.db\"", ")",
            "$all = @(Merge-Settings $old $fixed $Enable)",
            "New-ItemProperty -Path 'HKLM:\\X' -Name Environment -PropertyType MultiString -Value $all -Force | Out-Null"));
        var reg = d.Facts.Where(f => string.Equals(f.Sec, "Registry", StringComparison.Ordinal) && !string.Equals(f.T, "value", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "Hub__PipeName=agents-hub", @"Hub__DataPath=C:\D\hub.db" },
            reg.Select(f => $"{f.T}={f.Declared}"), StringComparer.Ordinal);
        Assert.Equal(new[] { "deploy/install.ps1:2", "deploy/install.ps1:3" }, reg.Select(f => f.Src), StringComparer.Ordinal);
    }

    [Fact]
    public void EachCallHasItsOwnScope_TwoCallsOfOneFunctionGiveBothDirectories_ItsLocalsNeverReachTheScript()
    {
        var (d, _) = Run(string.Join('\n', ". (Join-Path $PSScriptRoot 'common.ps1')", "$d = 'C:\\GLOBAL'",
                "New-Owned 'C:\\A'", "New-Owned 'C:\\B'",
                "New-Item -ItemType Directory -Force -Path $d | Out-Null"),
            string.Join('\n', "function New-Owned([string]$Root) {", "    $d = Join-Path $Root 'data'",
                "    New-Item -ItemType Directory -Force -Path $d | Out-Null", "}"));
        Assert.Equal(new[] { @"C:\A\data", @"C:\B\data", @"C:\GLOBAL" }, DirsOf(d));
    }

    /// <summary>A path that is a member of an object is computed at run time; <c>icacls.exe</c> in a message is no command.</summary>
    [Fact]
    public void ParseInstall_ComputedPathOrIcaclsInAString_NoRawExpressionAsADirectory()
    {
        var (d, warnings) = Run(string.Join('\n', ". (Join-Path $PSScriptRoot 'common.ps1')", "$plan = Get-Plan",
                "Mk $plan",
                "Say 'x' \"grant read: icacls.exe `\"$(Split-Path $Snap -Parent)`\" /grant `\"*<sid>:R`\" /Q\"",
                "New-Item -ItemType Directory -Force -Path 'C:\\KEPT' | Out-Null"),
            string.Join('\n', "function Mk($Plan) {", "    New-Item -ItemType Directory -Path $Plan.Path | Out-Null",
                "}"));
        Assert.Equal(new[] { @"C:\KEPT" }, d.Dirs);
        var computed = Assert.Single(d.Facts, f => string.Equals(f.T, "$plan.Path", StringComparison.Ordinal));
        Assert.Contains("computed when the script runs", computed.NotDerived, StringComparison.Ordinal);
        Assert.Null(computed.Probe);
        Assert.Equal("1 directory did not resolve", d.Gaps["paths"]);
        Assert.DoesNotContain(d.Facts, f => Regex.IsMatch(f.T + f.Declared, @"__c\d|`", RegexOptions.NonBacktracking));
        Assert.Contains(warnings, w => w.Contains("computed when the script runs", StringComparison.Ordinal));
    }

    /// <summary>A path PowerShell expands as written resolves.</summary>
    [Fact]
    public void ParseInstall_ExpandableBarePathsAndQuotedPaths_Resolve()
    {
        var (d, warnings) = Run(string.Join('\n', "$Root = 'C:\\R'",
            "New-Item -ItemType Directory -Force -Path $Root\\logs | Out-Null",
            "& icacls.exe $Root\\logs /inheritance:r /Q | Out-Null",
            "& icacls.exe $env:ProgramData\\X /inheritance:r /Q | Out-Null",
            "$d = 'C:\\$Store\\x'", "New-Item -ItemType Directory -Path $d | Out-Null",
            "New-Item -ItemType Directory -Force -Path \"C:\\Program Files\\X\" | Out-Null"));
        Assert.Equal(new[] { @"C:\R\logs", @"%ProgramData%\X", @"C:\$Store\x", @"C:\Program Files\X" }, DirsOf(d));
        Assert.Contains(d.Facts, f => string.Equals(f.T, @"C:\R\logs: inheritance from the parent", StringComparison.Ordinal) && f.NotDerived is null);
        Assert.DoesNotContain(warnings, w => w.Contains("computed when the script runs", StringComparison.Ordinal));
    }

    /// <summary><c>icacls.exe</c> is a command after an assignment or a wrapper, not inside a message string.</summary>
    [Fact]
    public void ParseInstall_IcaclsAfterAssignmentOrWrapper_IsACommand()
    {
        var (d, _) = Run(string.Join('\n', "$null = icacls.exe C:\\A /inheritance:r /Q",
            "$out = icacls.exe C:\\B /inheritance:r /Q", "Invoke-Native icacls.exe C:\\C /inheritance:r /Q",
            "Say 'x' \"run this (icacls.exe C:\\M /inheritance:r) by hand\"",
            "Write-Host \"step; icacls.exe C:\\N /inheritance:r\""));
        Assert.Equal(new[] { @"C:\A", @"C:\B", @"C:\C" }, DirsOf(d));
    }

    [Fact]
    public void ParametersWithAttributesAndDefaultsBind_AParameterTheCallLeavesOutTakesItsDefault()
    {
        var (d, _) = Run(
            string.Join('\n', ". (Join-Path $PSScriptRoot 'common.ps1')", "$dir = 'C:\\GLOBAL'", "Mk 'C:\\ARG'"),
            string.Join('\n', "function Mk {", "    param([Parameter(Mandatory)][string]$Dir, [string]$Sub = 'logs')",
                "    New-Item -ItemType Directory -Force -Path (Join-Path $Dir $Sub) | Out-Null", "}"));
        Assert.Equal(new[] { @"C:\ARG\logs" }, DirsOf(d));
    }

    [Fact]
    public void ArgumentsGoInByMeaning_AnExpressionArgumentInsideADoubleQuotedPath_ASingleQuotedNameStaysLiteral()
    {
        var (d, _) = Run(
            string.Join('\n', ". (Join-Path $PSScriptRoot 'common.ps1')", "New-Logs (Join-Path 'C:\\X' 'y')"),
            string.Join('\n', "function New-Logs([string]$Root) {",
                "    New-Item -ItemType Directory -Force -Path \"$Root\\logs\" | Out-Null",
                "    New-Item -ItemType Directory -Force -Path '$Root' | Out-Null", "}"));
        Assert.Equal(new[] { @"C:\X\y\logs", "$Root" }, DirsOf(d));
    }

    [Fact]
    public void AReturnInACommentOrAHereStringIsNoReturn_ABareReturnIsNoValueAndSaysSo()
    {
        var common = string.Join('\n', "function Get-P([string]$D) {", "    # return the directory itself when free",
            "    return $D", "}",
            "function Get-Q([string]$D) {", "    if ($D) { return }", "}");
        var (d, warnings) = Run(string.Join('\n', ". (Join-Path $PSScriptRoot 'common.ps1')", "$a = Get-P 'C:\\P'",
            "$b = Get-Q 'C:\\Q'",
            "New-Item -ItemType Directory -Force -Path $a | Out-Null",
            "New-Item -ItemType Directory -Force -Path $b | Out-Null"), common);
        Assert.Contains(@"C:\P", DirsOf(d), StringComparer.Ordinal);
        Assert.DoesNotContain("", DirsOf(d), StringComparer.Ordinal); // never an empty directory
        Assert.Contains(warnings, w => w.Contains("Get-Q has no return with a value", StringComparison.Ordinal));
    }

    [Fact]
    public void ACallThatRunsOnlyOnFailureIsNoInstallStep_AHelperThatDoesNothingThisViewReadsIsNotFollowed()
    {
        var common = string.Join('\n', "function Undo-All {",
            "    New-Item -ItemType Directory -Force -Path 'C:\\UNDO' | Out-Null", "}",
            "function Assert-Ok([string]$What) {", "    if ($LASTEXITCODE) { throw \"$What failed\" }", "}");
        var install = string.Join('\n', ". (Join-Path $PSScriptRoot 'common.ps1')", "trap {", "    Undo-All",
            "    break", "}", "try {",
            "    New-Item -ItemType Directory -Force -Path 'C:\\OK' | Out-Null", "} catch {", "    Undo-All", "}",
            "Assert-Ok 'sc.exe failure'");
        Assert.Equal(new[] { @"C:\OK" }, DirsOf(Run(install, common).D));
    }

    [Fact]
    public void AFactFromACalledFunctionSaysWhereItWasCalledFrom()
    {
        var (d, _) = ParseJs(CommonRead);
        Assert.Matches(@"^deploy/install\.ps1:17 \(New-Bin\)$", FactOf(d, "Binary", "published from")!.From);
    }
}
