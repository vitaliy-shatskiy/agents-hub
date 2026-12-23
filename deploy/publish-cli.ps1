#requires -Version 7
<#
.SYNOPSIS
Publishes the aghub CLI into the current user's own directory. FOR DEVELOPMENT ONLY.

.DESCRIPTION
Not the CLI for PATH: sessions run the aghub.exe beside the service, in <DataDir>\bin\current\cli, which aghub install
publishes and only administrators can replace. The hooks run aghub-hook.exe from there; this script does not publish it. This copy lies where any process of the user can replace it;
use it to try a build against a development hub.

Run from a checkout of the repository, elevated or not:
  pwsh -File deploy\publish-cli.ps1 [-Version <name>] [-CliRoot <dir>]

In order:
  1. aghub is published into <CliRoot>\<Version>.new (default root %LOCALAPPDATA%\AgentsHub\cli of the invoking user, default
     version the short commit id): Release, win-x64, framework-dependent, ReadyToRun;
  2. the published aghub.exe is run once (`aghub --version`) to see that it starts;
  3. the directories are swapped: an existing <CliRoot>\<Version> is renamed aside, the new one renamed in, the old one deleted.
     When the existing one is in use (a session runs its aghub.exe) it cannot be renamed: it is left exactly as it was,
     the new directory is removed and the script exits 1 - run it again when nothing runs from it, or publish under another
     -Version.
Older version directories stay; delete them by hand. PATH is never edited: the script prints the directory to put on it.

Exit: 0 published, 1 a step failed (the step is named).
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string]$CliRoot
)
$ErrorActionPreference = 'Stop'

function Test-Elevated {
    $principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Assert-ExitCode([string]$What) {
    if ($LASTEXITCODE -ne 0) { throw "$What exited $LASTEXITCODE" }
}

# Any process of the user can write here: nothing elevated may ever run a copy from it.
function Get-CliRoot {
    Join-Path $env:LOCALAPPDATA 'AgentsHub\cli'
}

# Renames instead of overwriting: a directory with a running aghub.exe refuses the rename, so the version in use is never left
# half replaced.
function Switch-PublishedDirectory([string]$New, [string]$Target) {
    $New = [IO.Path]::GetFullPath($New)
    $Target = [IO.Path]::GetFullPath($Target)
    $aside = "$Target.old-$([Guid]::NewGuid().ToString('N'))"
    $hadOld = Test-Path -LiteralPath $Target
    if ($hadOld) {
        try { [IO.Directory]::Move($Target, $aside) }
        catch {
            Remove-Item -LiteralPath $New -Recurse -Force -ErrorAction SilentlyContinue
            throw "$Target is in use ($($_.Exception.GetBaseException().Message.Trim())): the previous version stays as it was; end what runs from it and run again"
        }
    }
    try { [IO.Directory]::Move($New, $Target) }
    catch {
        if ($hadOld) { [IO.Directory]::Move($aside, $Target) }
        throw
    }
    if ($hadOld) {
        try { Remove-Item -LiteralPath $aside -Recurse -Force -ErrorAction Stop }
        catch { Write-Host "left behind, delete it by hand: $aside" }
    }
}

$step = 'checks'
trap {
    Write-Host "FAILED step '$step': $($_.Exception.Message)"
    exit 1
}
$repo = Split-Path $PSScriptRoot -Parent

$step = 'version'
if (-not $Version) {
    $Version = & git -C $repo rev-parse --short HEAD
    Assert-ExitCode 'git rev-parse'
}
if ($Version -notmatch '^[A-Za-z0-9._-]+$') { throw "version '$Version' is not a directory name" }
$CliRoot = [IO.Path]::GetFullPath($(if ($CliRoot) { $CliRoot } else { Get-CliRoot }))
$target = Join-Path $CliRoot $Version
$staging = "$target.new"

$step = 'publish'
# Beside the version in use, never into it: a session may be running its aghub.exe.
if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
New-Item -ItemType Directory -Force -Path $staging | Out-Null
Push-Location $repo
try {
    & dotnet publish (Join-Path $repo 'src\AgentsHub.Cli\AgentsHub.Cli.csproj') -c Release -r win-x64 --self-contained false -o $staging --nologo -v q
    Assert-ExitCode 'dotnet publish'
}
finally {
    Pop-Location
}
if (-not (Test-Path -LiteralPath (Join-Path $staging 'aghub.exe') -PathType Leaf)) { throw "$staging\aghub.exe was not published" }

$step = 'first start'
& (Join-Path $staging 'aghub.exe') --version | Out-Null
Assert-ExitCode 'aghub --version'

$step = 'swap'
Switch-PublishedDirectory $staging $target

Write-Host "published: aghub $Version$(if (Test-Elevated) { ' (from an elevated session, into the directory of the invoking user)' })"
Write-Host "directory: $target"
Write-Host "put this directory on PATH (this script does not): $target"
exit 0
