<#
.SYNOPSIS
Main build gate: builds one commit in a temporary worktree - the .NET solution and the web workspace, no tests - so a
landing that breaks either build is refused. Called by tools/githooks/reference-transaction for an update of refs/heads/main.

  pwsh -NoProfile -File tools\gate-main-build.ps1 [-Commit <rev>] [-Repo <dir>] [-Steps <a,b>] [-Dotnet <exe>] [-Pnpm <exe>]

Steps, in order (-Steps picks a comma list): dotnet-build (dotnet build AgentsHub.slnx), web-install (pnpm install
--frozen-lockfile), web-build (pnpm build), web-typecheck (pnpm -r exec tsc --noEmit). The first failing step stops the run.
The worktree lives under the temp folder (AGHUB_GATE_TMP overrides) and is removed after the run: no artefact reaches the repo. A gate worktree created over 3 h ago (a killed run) is removed at the start.
pnpm = pnpm on PATH, else corepack pnpm. A step over its time limit is stopped with its child processes: 15 minutes for
dotnet-build, 10 for each web step, AGHUB_GATE_STEP_MINUTES=<over 0, up to 30> for every step.
AGHUB_GATE_HELPERS=<dir>: each step runs through that folder's load-gate.ps1 (waits for a free CPU) and with-timeout.ps1 (the
time limit). Unset, `none`, or a folder without both scripts: the steps run directly.
Every run appends one line to <git common dir>/main-gate.log.

Exit: 0 every step passed · 1 a step failed (named) · 2 did not run (bad parameter, no git/dotnet/pnpm, commit not found,
worktree not created, a time or load limit hit) - never a pass.
#>
# Parameters are read from $args, not a param() block: a mistyped parameter fails binding before any code and exits 1, not 2.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0
$AllSteps = @('dotnet-build', 'web-install', 'web-build', 'web-typecheck')
$StepMinutes = @{ 'dotnet-build' = 15; 'web-install' = 10; 'web-build' = 10; 'web-typecheck' = 10 }

function Write-Line([string]$Text) { [Console]::Out.WriteLine("main-build-gate: $Text") }

function Read-Options([object[]]$Argv) {
    $o = @{ Commit = 'HEAD'; Repo = (Get-Location).Path; Steps = $AllSteps; Dotnet = $null; Pnpm = $null }
    for ($i = 0; $i -lt $Argv.Count; $i += 2) {
        $name = "$($Argv[$i])" -replace '^-', ''
        if ($name -notin @('Commit', 'Repo', 'Steps', 'Dotnet', 'Pnpm') -or $i + 1 -ge $Argv.Count) { throw "bad parameter: $($Argv[$i])" }
        $o[$name] = "$($Argv[$i + 1])"
    }
    $o.Steps = @("$($o.Steps -join ',')".Split(',', [StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { $_.Trim() })
    foreach ($s in $o.Steps) { if ($s -notin $AllSteps) { throw "unknown step: $s (known: $($AllSteps -join ', '))" } }
    return $o
}

function Resolve-Tool([string]$Name) {
    if (-not $Name) { return $null }
    $c = Get-Command $Name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($c) { return $c.Source }
    return $null
}

function Get-Helpers {
    $dir = $env:AGHUB_GATE_HELPERS
    if (-not $dir -or $dir -ceq 'none') { return $null }
    $lg = Join-Path $dir 'load-gate.ps1'; $wt = Join-Path $dir 'with-timeout.ps1'
    if ((Test-Path -LiteralPath $lg) -and (Test-Path -LiteralPath $wt)) { return @{ LoadGate = $lg; WithTimeout = $wt } }
    Write-Line "AGHUB_GATE_HELPERS=$dir does not hold load-gate.ps1 and with-timeout.ps1: the steps run directly"
    return $null
}

# At most 30: four steps with their load waits stay under the 3 h after which a gate worktree counts as stale.
function Read-StepMinutes {
    if (-not $env:AGHUB_GATE_STEP_MINUTES) { return $StepMinutes }
    $m = 0.0
    $read = [double]::TryParse($env:AGHUB_GATE_STEP_MINUTES, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$m)
    if (-not ($read -and $m -gt 0 -and $m -le 30)) { throw "AGHUB_GATE_STEP_MINUTES=$env:AGHUB_GATE_STEP_MINUTES is not a number over 0 and up to 30" }
    $all = @{}
    foreach ($s in $AllSteps) { $all[$s] = $m }
    return $all
}

# Both runners return the exit code, the output lines and, when a limit was hit, the line that says so.
function Invoke-ThroughHelpers([string]$Exe, [string[]]$Argv, [double]$Minutes, $Helpers) {
    $PSNativeCommandUseErrorActionPreference = $false
    $pwsh = (Get-Process -Id $PID).Path
    $out = & $pwsh -NoProfile -File $Helpers.LoadGate -MaxPct 60 -WaitMinutes 10 $pwsh -NoProfile -File $Helpers.WithTimeout $Minutes $Exe @Argv 2>&1
    $rc = $LASTEXITCODE
    $lines = @($out | ForEach-Object { "$_" })
    $limit = @($lines | Where-Object { $_ -match '^(with-timeout: (TIMEOUT|usage|could not)|load-gate: (no free slot|CPU stayed|cannot read|no command))' })
    return @{ Rc = $rc; Lines = @($lines | Select-Object -Last 40); Limit = $(if ($rc -eq 2 -and $limit.Count -gt 0) { $limit[0] }) }
}

function Invoke-Direct([string]$Exe, [string[]]$Argv, [double]$Minutes) {
    $start = [Diagnostics.ProcessStartInfo]::new($Exe)
    $start.UseShellExecute = $false; $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
    $start.WorkingDirectory = (Get-Location).ProviderPath
    foreach ($a in $Argv) { $start.ArgumentList.Add($a) }
    $p = [Diagnostics.Process]::Start($start)
    try {
        $streams = [Threading.Tasks.Task[string][]]@($p.StandardOutput.ReadToEndAsync(), $p.StandardError.ReadToEndAsync())
        $ended = $p.WaitForExit([int][Math]::Ceiling($Minutes * 60000))
        if (-not $ended) { $p.Kill($true) }
        # A process the step left behind may hold its output open: the exit code decides, the text is only shown.
        $null = [Threading.Tasks.Task]::WaitAll($streams, 10000)
        $lines = foreach ($s in $streams) { if ($s.IsCompletedSuccessfully) { $s.Result.TrimEnd() -split '\r?\n' | Where-Object { $_ } | Select-Object -Last 40 } }
        return @{ Rc = $(if ($ended) { $p.ExitCode }); Lines = @($lines); Limit = $(if (-not $ended) { "stopped at its time limit of $($Minutes.ToString([Globalization.CultureInfo]::InvariantCulture)) min" }) }
    }
    finally { $p.Dispose() }
}

# Returns 0 passed, 1 failed, 2 did not run (a time or load limit hit). A step that cannot start throws.
function Invoke-Step([string]$Name, [string]$Exe, [string[]]$Argv, [string]$Cwd, [double]$Minutes, $Helpers) {
    $started = [Diagnostics.Stopwatch]::StartNew()
    # corepack picks the pnpm version from the package.json of the working directory, not from --dir.
    Push-Location -LiteralPath $Cwd
    try { $run = if ($Helpers) { Invoke-ThroughHelpers $Exe $Argv $Minutes $Helpers } else { Invoke-Direct $Exe $Argv $Minutes } }
    finally { Pop-Location }
    $secs = [int]$started.Elapsed.TotalSeconds
    if ($run.Rc -is [int] -and $run.Rc -eq 0) { Write-Line "step $Name passed ($secs s)"; return 0 }
    $run.Lines | ForEach-Object { [Console]::Out.WriteLine("  | $_") }
    if ($run.Limit) { Write-Line "step $Name DID NOT RUN to its end ($secs s): $($run.Limit)"; return 2 }
    Write-Line "step $Name FAILED (exit $($run.Rc), $secs s)"
    return 1
}

function Get-StepCommand([string]$Name, [string]$Root, $Tools) {
    $web = Join-Path $Root 'web'
    $p = $Tools.PnpmPrefix
    switch ($Name) {
        'dotnet-build' { return @{ Exe = $Tools.Dotnet; Argv = @('build', (Join-Path $Root 'AgentsHub.slnx'), '-nologo', '/v:q', '/clp:ErrorsOnly', '--disable-build-servers') } }
        # The slash forms: pwsh -File argument passing (the helpers) splits a '-name:value' token at the colon.
        'web-install' { return @{ Exe = $Tools.Pnpm; Argv = $p + @('--dir', $web, 'install', '--frozen-lockfile', '--prefer-offline') } }
        'web-build' { return @{ Exe = $Tools.Pnpm; Argv = $p + @('--dir', $web, 'build') } }
        'web-typecheck' { return @{ Exe = $Tools.Pnpm; Argv = $p + @('--dir', $web, '-r', 'exec', 'tsc', '--noEmit') } }
    }
}

function Write-GateLog([string]$CommonDir, [string]$Text) {
    if (-not $CommonDir) { return }
    try { [IO.File]::AppendAllText((Join-Path $CommonDir 'main-gate.log'), "$([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')) $Text`n") } catch { Write-Line "log not written: $($_.Exception.Message)" }
}

function Remove-GateWorktree([string]$Repo, [string]$Dir) {
    $PSNativeCommandUseErrorActionPreference = $false
    git -C $Repo worktree remove --force $Dir 2>&1 | Out-Null
    if (Test-Path -LiteralPath $Dir) { Remove-Item -LiteralPath $Dir -Recurse -Force -ErrorAction SilentlyContinue }
    git -C $Repo worktree prune 2>&1 | Out-Null
    if (Test-Path -LiteralPath $Dir) { Write-Line "temporary worktree left behind: $Dir" }
}

# A run killed mid-build leaves its worktree and the hook's temp files behind. Stale = over 3 h old, past every step and load
# limit, so a gate that is running right now keeps its own.
function Remove-StaleGateWorktrees([string]$Repo, [string]$Tmp, [string]$CommonDir) {
    $PSNativeCommandUseErrorActionPreference = $false
    $cutoff = (Get-Date).AddHours(-3)
    $listed = @(git -C $Repo worktree list --porcelain 2>$null | Where-Object { $_ -like 'worktree *' } | ForEach-Object { $_.Substring(9) })
    $inTmp = @(Get-ChildItem -LiteralPath $Tmp -Directory -Filter 'ah-main-gate-*' -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
    foreach ($d in @($listed | Where-Object { (Split-Path $_ -Leaf) -like 'ah-main-gate-*' }) + $inTmp | Select-Object -Unique) {
        $item = Get-Item -LiteralPath $d -ErrorAction SilentlyContinue
        if ($item -and $item.CreationTime -gt $cutoff) { continue }
        Write-Line "removing a stale gate worktree: $d"
        Remove-GateWorktree $Repo $d
    }
    git -C $Repo worktree prune 2>&1 | Out-Null
    foreach ($f in @(Get-ChildItem -LiteralPath $CommonDir -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'main-gate-*.ps1' -or $_.Name -like 'main-gate-hook-*.sh' })) {
        if ($f.LastWriteTime -gt $cutoff) { continue }
        Write-Line "removing a stale gate temp file: $($f.FullName)"
        Remove-Item -LiteralPath $f.FullName -Force -ErrorAction SilentlyContinue
    }
}

$commonDir = $null; $sha = '?'; $dir = $null; $o = $null; $minutes = $null
$clock = [Diagnostics.Stopwatch]::StartNew()
try {
    if ($PSVersionTable.PSVersion.Major -lt 7) { throw "PowerShell 7 needed, this is $($PSVersionTable.PSVersion)" }
    # A hook runs with git's own variables set (GIT_DIR, GIT_INDEX_FILE): they would point the worktree commands at the caller.
    foreach ($v in 'GIT_DIR', 'GIT_WORK_TREE', 'GIT_INDEX_FILE', 'GIT_PREFIX', 'GIT_COMMON_DIR') { Remove-Item "Env:$v" -ErrorAction SilentlyContinue }
    $o = Read-Options $args
    $minutes = Read-StepMinutes
    $PSNativeCommandUseErrorActionPreference = $false
    if (-not (Resolve-Tool 'git')) { throw 'git not found on PATH' }
    $commonDir = git -C $o.Repo rev-parse --path-format=absolute --git-common-dir 2>$null
    if ($LASTEXITCODE -ne 0) { $commonDir = $null; throw "not a git repository: $($o.Repo)" }
    $sha = git -C $o.Repo rev-parse --verify --quiet "$($o.Commit)^{commit}"
    if ($LASTEXITCODE -ne 0 -or -not $sha) { $sha = '?'; throw "commit not found: $($o.Commit)" }
    $tools = @{ Dotnet = Resolve-Tool $(if ($o.Dotnet) { $o.Dotnet } else { 'dotnet' }); Pnpm = $null; PnpmPrefix = @() }
    if ($o.Pnpm) { $tools.Pnpm = Resolve-Tool $o.Pnpm }
    elseif ($tools.Pnpm = Resolve-Tool 'pnpm') { }
    elseif ($tools.Pnpm = Resolve-Tool 'corepack') { $tools.PnpmPrefix = @('pnpm') }
    if ($o.Steps -contains 'dotnet-build' -and -not $tools.Dotnet) { throw 'dotnet not found (the .NET SDK is needed for step dotnet-build)' }
    if (@($o.Steps | Where-Object { $_ -like 'web-*' }).Count -gt 0 -and -not $tools.Pnpm) { throw 'pnpm not found (neither pnpm nor corepack on PATH; steps web-*)' }
    $tmp = if ($env:AGHUB_GATE_TMP) { $env:AGHUB_GATE_TMP } else { [IO.Path]::GetTempPath() }
    Remove-StaleGateWorktrees $o.Repo $tmp $commonDir
    $dir = Join-Path $tmp "ah-main-gate-$($sha.Substring(0, 10))-$([Guid]::NewGuid().ToString('N').Substring(0, 6))"
    $add = git -C $o.Repo worktree add --detach $dir $sha 2>&1
    if ($LASTEXITCODE -ne 0) { throw "temporary worktree not created: $($add -join ' ')" }
    if ($tools.PnpmPrefix) {
        # web/package.json's build calls `pnpm` itself, so corepack needs a pnpm.cmd shim on PATH.
        $shim = Join-Path $dir '.gate-bin'
        New-Item -ItemType Directory -Path $shim | Out-Null
        [IO.File]::WriteAllText((Join-Path $shim 'pnpm.cmd'), "@`"$($tools.Pnpm)`" pnpm %*`r`n")
        $env:PATH = "$shim;$env:PATH"
        $tools.Pnpm = Join-Path $shim 'pnpm.cmd'; $tools.PnpmPrefix = @()
    }
}
catch {
    Write-Line "DID NOT RUN: $($_.Exception.Message)"
    Write-GateLog $commonDir "$sha did-not-run $($_.Exception.Message)"
    if ($dir -and $o) { Remove-GateWorktree $o.Repo $dir }
    exit 2
}

$result = 0; $failedStep = ''
try {
    Write-Line "building $($sha.Substring(0, 10)) in $dir, steps $($o.Steps -join ', ')"
    $helpers = Get-Helpers
    foreach ($step in $o.Steps) {
        $cmd = Get-StepCommand $step $dir $tools
        $result = Invoke-Step $step $cmd.Exe $cmd.Argv $(if ($step -like 'web-*') { Join-Path $dir 'web' } else { $dir }) $minutes[$step] $helpers
        if ($result -ne 0) { $failedStep = $step; break }
    }
}
catch { Write-Line "DID NOT RUN: $($_.Exception.Message)"; $result = 2; $failedStep = 'gate' }
finally { Remove-GateWorktree $o.Repo $dir }

$secs = [int]$clock.Elapsed.TotalSeconds
$verdict = @('passed', 'FAILED', 'DID NOT RUN')[$result]
Write-Line ($(if ($result -eq 0) { "passed ($secs s)" } else { "$verdict at step $failedStep ($secs s)" }))
Write-GateLog $commonDir "$sha $(@('passed', 'failed', 'did-not-run')[$result]) $failedStep ${secs}s"
exit $result
