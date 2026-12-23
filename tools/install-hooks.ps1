<#
.SYNOPSIS
Installs the git hook dispatcher: writes the dispatcher templates into <git common dir>/hooks-dispatch (LF endings,
untracked, out of every branch's reach) and points core.hooksPath at that folder in the common repository's config, so every
linked worktree uses it. The dispatcher runs main's committed tools/githooks/reference-transaction for a move of refs/heads/main
and forwards post-checkout, post-commit, post-merge and pre-push to the working-tree copies in tools/githooks; a checkout without
tools/githooks/pre-push gets the pre-push of the global core.hooksPath.
The templates are main's committed tools/githooks-dispatch/* (git show), never the running checkout's, so a branch cannot install
its own dispatcher; only while main has none, this script's tools/githooks-dispatch/ is used (bootstrap).
Idempotent: a re-run rewrites only what differs. Re-run it after main's tools/githooks-dispatch changes and after moving the
repository (core.hooksPath is absolute; a missing folder silently disables every hook).

  pwsh -File tools/install-hooks.ps1 [-Repo <checkout>] [-Force] [-WhatIf]
  pwsh -File tools/install-hooks.ps1 [-Repo <checkout>] -Check

-Repo: any checkout or linked worktree of the repository (default: this script's). -Force replaces a core.hooksPath that is
neither the dispatcher nor tools/githooks.
Exit: 0 installed or up to date (-WhatIf: nothing written), 1 another core.hooksPath is configured (pass -Force) or a
worktree-level setting overrides it, 2 could not run.
-Check writes nothing. Exit: 0 installed and current, 1 missing or stale (core.hooksPath, the folder, a file or its version),
2 could not check.
Undo: git config --local core.hooksPath tools/githooks
#>
[CmdletBinding(SupportsShouldProcess)]
param([string]$Repo, [switch]$Force, [switch]$Check)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
Set-StrictMode -Version 3.0
# Installed file = its template; `forward` finds the hook to run by the name it is installed under.
$Dispatch = [ordered]@{
    'reference-transaction' = 'reference-transaction'
    'post-checkout'         = 'forward'
    'post-commit'           = 'forward'
    'post-merge'            = 'forward'
    'pre-push'              = 'forward'
}
$Legacy = 'tools/githooks'
$VersionLine = '(?m)^# aghub-hook-dispatch-version: (\d+)$'

function Get-GitLine([string[]]$GitArgs) {
    $out = & git @GitArgs 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    "$out".Trim()
}

# Exact stdout: PowerShell's own capture splits lines and drops the final newline.
function Invoke-GitText([string[]]$GitArgs) {
    $psi = [Diagnostics.ProcessStartInfo]::new('git')
    foreach ($a in $GitArgs) { $psi.ArgumentList.Add($a) }
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    $p = [Diagnostics.Process]::Start($psi)
    $errTask = $p.StandardError.ReadToEndAsync()
    $text = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit(); $null = $errTask.Result
    @{ Rc = $p.ExitCode; Text = $text }
}

# Main's committed template, so a branch cannot install its own; this checkout's copy only while main has none.
function Get-Template([string]$Name) {
    $path = "tools/githooks-dispatch/$Name"
    $text = $null
    if (Get-GitLine @('-C', $Repo, 'rev-parse', '-q', '--verify', 'refs/heads/main^{commit}')) {
        $listed = Invoke-GitText @('-C', $Repo, 'ls-tree', 'refs/heads/main', '--', $path)
        if ($listed.Rc -ne 0) { throw "main's tree is not readable (git ls-tree exit $($listed.Rc))" }
        if ($listed.Text.Trim()) {
            $shown = Invoke-GitText @('-C', $Repo, 'show', "refs/heads/main:$path")
            if ($shown.Rc -ne 0) { throw "main's $path is not readable (git show exit $($shown.Rc))" }
            $text = $shown.Text
        }
    }
    if ($null -eq $text) {
        $local = Join-Path $PSScriptRoot "githooks-dispatch/$Name"
        if (-not (Test-Path -LiteralPath $local)) { throw "template not found in main or at $local" }
        $text = [IO.File]::ReadAllText($local)
    }
    $text = $text -replace "`r", ''
    if ($text -notmatch $VersionLine) { throw "no version line in the template $Name" }
    $text
}

function Get-Version([string]$Text) { $m = [regex]::Match($Text, $VersionLine); if ($m.Success) { $m.Groups[1].Value } else { 'none' } }

function Write-Dispatcher([string]$Dir, [hashtable]$Texts) {
    $changed = 0
    if (-not (Test-Path -LiteralPath $Dir) -and $PSCmdlet.ShouldProcess($Dir, 'create folder')) { $null = New-Item -ItemType Directory -Path $Dir }
    foreach ($name in $Dispatch.Keys) {
        $text = $Texts[$name]
        $target = Join-Path $Dir $name
        if ((Test-Path -LiteralPath $target) -and [IO.File]::ReadAllText($target) -ceq $text) { continue }
        if ($PSCmdlet.ShouldProcess($target, 'write hook dispatcher')) {
            [IO.File]::WriteAllText($target, $text, [Text.UTF8Encoding]::new($false))
            if (-not $IsWindows) { & chmod +x $target }
            $changed++
        }
    }
    $changed
}

# The dispatcher reads this marker: once main carried its committed hook, main without it is refused.
function Write-GatedMarker([string]$Dir) {
    $marker = Join-Path $Dir 'main-gated'
    if (Test-Path -LiteralPath $marker) { return }
    if (-not (Get-GitLine @('-C', $Repo, 'rev-parse', '-q', '--verify', 'refs/heads/main^{commit}'))) { return }
    $listed = Invoke-GitText @('-C', $Repo, 'ls-tree', 'refs/heads/main', '--', 'tools/githooks/reference-transaction')
    if ($listed.Rc -ne 0) { throw "main's tree is not readable (git ls-tree exit $($listed.Rc))" }
    if ($listed.Text.Trim() -and $PSCmdlet.ShouldProcess($marker, 'mark main as gated')) { [IO.File]::WriteAllText($marker, '') }
}

function Get-Problem([string]$Dir, [string]$Want, [hashtable]$Texts) {
    $problems = [Collections.Generic.List[string]]::new()
    $effective = Get-GitLine @('-C', $Repo, 'config', '--get', 'core.hooksPath')
    if ($effective -cne $Want) { $problems.Add("core.hooksPath is '$effective', not $Want") }
    if (-not (Test-Path -LiteralPath $Dir -PathType Container)) { $problems.Add("folder missing: $Dir"); return , $problems }
    foreach ($name in $Dispatch.Keys) {
        $target = Join-Path $Dir $name
        if (-not (Test-Path -LiteralPath $target)) { $problems.Add("missing: $target"); continue }
        $have = [IO.File]::ReadAllText($target)
        if ($have -cne $Texts[$name]) { $problems.Add("stale: $target (v$(Get-Version $have), v$(Get-Version $Texts[$name]) expected)") }
    }
    , $problems
}

try {
    if ($PSVersionTable.PSVersion -lt [version]'7.6') { throw "PowerShell 7.6 or later needed, this is $($PSVersionTable.PSVersion)" }
    if (-not $Repo) { $Repo = Get-GitLine @('-C', $PSScriptRoot, 'rev-parse', '--show-toplevel') }
    if (-not $Repo) { throw 'not inside a git repository' }
    $common = Get-GitLine @('-C', $Repo, 'rev-parse', '--path-format=absolute', '--git-common-dir')
    if (-not $common) { throw "not a git repository: $Repo" }
    $common = [IO.Path]::GetFullPath($common)
    $texts = @{}
    foreach ($name in $Dispatch.Keys) { $texts[$name] = Get-Template $Dispatch[$name] }
    $dir = Join-Path $common 'hooks-dispatch'
    $want = $dir.Replace('\', '/')
    if ($Check) {
        $problems = Get-Problem $dir $want $texts
        foreach ($p in $problems) { [Console]::Out.WriteLine("hook dispatcher: $p") }
        if ($problems.Count) { [Console]::Out.WriteLine('Fix: pwsh -File tools/install-hooks.ps1'); exit 1 }
        [Console]::Out.WriteLine("hook dispatcher installed and current: $want")
        exit 0
    }
    $config = Join-Path $common 'config'
    $current = Get-GitLine @('config', '--file', $config, '--get', 'core.hooksPath')
    if ($current -and $current -cne $want -and $current -cne $Legacy -and -not $Force) {
        [Console]::Out.WriteLine("core.hooksPath is '$current'; re-run with -Force to replace it")
        exit 1
    }
    $changed = Write-Dispatcher $dir $texts
    if (Test-Path -LiteralPath $dir) { Write-GatedMarker $dir }
    if ($current -cne $want -and $PSCmdlet.ShouldProcess($config, "set core.hooksPath = $want")) {
        & git config --file $config core.hooksPath $want
        if ($LASTEXITCODE -ne 0) { throw "git config failed ($LASTEXITCODE)" }
        $changed++
    }
    if ($WhatIfPreference) { exit 0 }
    $effective = Get-GitLine @('-C', $Repo, 'config', '--get', 'core.hooksPath')
    if ($effective -cne $want) {
        [Console]::Out.WriteLine("core.hooksPath seen from $Repo is '$effective', not $want (a worktree or global setting overrides it)")
        exit 1
    }
    $state = if ($changed) { 'installed' } else { 'up to date' }
    [Console]::Out.WriteLine("hook dispatcher $state`: core.hooksPath = $want ($($Dispatch.Keys -join ', '))")
    exit 0
}
catch { Write-Error $_ -ErrorAction Continue; exit 2 }
