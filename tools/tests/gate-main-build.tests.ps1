#requires -Version 7
<#
.SYNOPSIS
Tests of tools\gate-main-build.ps1 and tools\githooks\reference-transaction on a temporary git repository with fake dotnet and
pnpm (.cmd files that log their arguments and fail on demand): step order, the failing step named, exit 0/1/2, the temporary
worktree removed, and the hook gating only refs/heads/main from the main checkout. No real build runs. Then the same repository
under the hook dispatcher (tools/install-hooks.ps1): a branch's own copy of the hook never judges its landing.

  pwsh -NoProfile -File tools\tests\gate-main-build.tests.ps1

Exit: 0 every test passed, 1 a test failed, 2 the tests could not run.
#>
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
try {
    $tools = Split-Path $PSScriptRoot -Parent
    $gateSrc = Join-Path $tools 'gate-main-build.ps1'
    $hookSrc = Join-Path $tools 'githooks/reference-transaction'
    foreach ($f in $gateSrc, $hookSrc) { if (-not (Test-Path -LiteralPath $f)) { throw "not found: $f" } }
    $temp = Join-Path ([IO.Path]::GetTempPath()) "aghub-gate-tests-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
    $repo = Join-Path $temp 'repo'; $bin = Join-Path $temp 'bin'; $env:FAKE_LOG = Join-Path $temp 'calls.log'
    New-Item -ItemType Directory -Path $repo, $bin, (Join-Path $repo 'tools/githooks'), (Join-Path $repo 'web') | Out-Null
    $fake = "@echo off`r`necho {0} %*>>""%FAKE_LOG%""`r`nif defined FAKE_HANG ping -n 61 127.0.0.1 >nul`r`nif not defined FAKE_FAIL exit /b 0`r`necho {0} %*| findstr /C:""%FAKE_FAIL%"" >nul && (echo planted failure: {0} %* & exit /b 1)`r`nexit /b 0`r`n"
    [IO.File]::WriteAllText((Join-Path $bin 'dotnet.cmd'), ($fake -f 'dotnet'))
    [IO.File]::WriteAllText((Join-Path $bin 'pnpm.cmd'), ($fake -f 'pnpm'))
    # Fake helpers: load-gate passes the command through, with-timeout reports a time limit hit.
    $helpers = Join-Path $temp 'helpers'; New-Item -ItemType Directory -Path $helpers | Out-Null
    [IO.File]::WriteAllText((Join-Path $helpers 'load-gate.ps1'), '$c = @($args | Select-Object -Skip 4); & $c[0] @($c | Select-Object -Skip 1); exit $LASTEXITCODE')
    [IO.File]::WriteAllText((Join-Path $helpers 'with-timeout.ps1'), "Write-Output 'with-timeout: TIMEOUT wall limit after 1 s'; exit 2")
    Copy-Item -LiteralPath $gateSrc -Destination (Join-Path $repo 'tools/gate-main-build.ps1')
    [IO.File]::WriteAllText((Join-Path $repo 'tools/githooks/reference-transaction'), [IO.File]::ReadAllText($hookSrc))
    [IO.File]::WriteAllText((Join-Path $repo 'AgentsHub.slnx'), "<Solution />`n")
    [IO.File]::WriteAllText((Join-Path $repo 'web/package.json'), "{}`n")
    New-Item -ItemType Directory -Path (Join-Path $repo 'src'), (Join-Path $repo 'docs') | Out-Null
    [IO.File]::WriteAllText((Join-Path $repo 'src/file.txt'), "base`n")
    function Invoke-Git { git -C $repo @args 2>&1 | ForEach-Object { "$_" } }
    $null = Invoke-Git init -q -b main
    $null = Invoke-Git config user.email t@t; $null = Invoke-Git config user.name t; $null = Invoke-Git config core.autocrlf false
    $null = Invoke-Git add -A; $null = Invoke-Git commit -q -m base
    if ($LASTEXITCODE -ne 0) { throw 'base commit failed' }
    $null = Invoke-Git config core.hooksPath tools/githooks
    $env:PATH = "$bin;$env:PATH"
    $env:AGHUB_GATE_HELPERS = 'none'
    $env:AGHUB_GATE_TMP = $temp
    Remove-Item Env:AGHUB_SKIP_MAIN_GATE, Env:AGHUB_GATE_STEP_MINUTES, Env:FAKE_FAIL, Env:FAKE_HANG -ErrorAction SilentlyContinue
}
catch { [Console]::Out.WriteLine("could not run: $($_.Exception.Message)"); exit 2 }

$failed = [Collections.Generic.List[string]]::new(); $passed = 0
function Test([string]$Name, [scriptblock]$Body) {
    Remove-Item -LiteralPath $env:FAKE_LOG -ErrorAction SilentlyContinue
    Remove-Item Env:FAKE_FAIL, Env:AGHUB_SKIP_MAIN_GATE -ErrorAction SilentlyContinue
    try { & $Body; $script:passed++ }
    catch { $failed.Add($Name); [Console]::Out.WriteLine("FAIL $Name`n     $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))") }
}
function Eq($Actual, $Expected, [string]$What) { if ("$Actual" -cne "$Expected") { throw "$What`: expected '$Expected', got '$Actual'" } }
function True($Condition, [string]$What) { if (-not $Condition) { throw "not true: $What" } }
function Invoke-Gate { $out = pwsh -NoProfile -File (Join-Path $repo 'tools/gate-main-build.ps1') -Repo $repo @args 2>&1 | ForEach-Object { "$_" }; @{ Rc = $LASTEXITCODE; Out = ($out -join "`n") } }
function Get-Calls { if (Test-Path -LiteralPath $env:FAKE_LOG) { @(Get-Content -LiteralPath $env:FAKE_LOG | ForEach-Object { ($_ -split ' ')[0..2] -join ' ' }) } else { @() } }
function Get-WorktreeCount { @(Invoke-Git worktree list).Count }
function Get-Main { (Invoke-Git rev-parse main) -join '' }
# src/ is a build input: a change there makes the gate build.
function New-Change([string]$Text, [string]$Path = 'src/file.txt') { [IO.File]::WriteAllText((Join-Path (Get-Location).Path $Path), $Text); $null = git add -- $Path 2>&1 }
function Get-GateLog { $f = Join-Path $repo '.git/main-gate.log'; if (Test-Path -LiteralPath $f) { Get-Content -Raw -LiteralPath $f } else { '' } }

Test 'all steps pass: exit 0, four steps in order, worktree removed' {
    $r = Invoke-Gate
    Eq $r.Rc 0 'exit'
    $calls = @(Get-Calls)
    Eq $calls.Count 4 'calls'
    Eq ($calls[0] -split ' ')[1] 'build' 'first call is dotnet build'
    True ($calls[0] -like 'dotnet *') 'dotnet first'
    True ($r.Out -match 'step web-typecheck passed') 'last step named'
    Eq (Get-WorktreeCount) 1 'worktrees after the run'
}
Test 'dotnet build fails: exit 1, step named, no web step runs' {
    $env:FAKE_FAIL = 'dotnet build'
    $r = Invoke-Gate
    Eq $r.Rc 1 'exit'
    True ($r.Out -match 'FAILED at step dotnet-build') "verdict names the step: $($r.Out)"
    True ($r.Out -match 'planted failure') 'tool output shown'
    Eq (@(Get-Calls | Where-Object { $_ -like 'pnpm*' }).Count) 0 'pnpm calls'
    Eq (Get-WorktreeCount) 1 'worktrees after the run'
}
Test 'web build fails: exit 1, step web-build named' {
    $env:FAKE_FAIL = ' build'
    $r = Invoke-Gate -Steps 'web-install,web-build,web-typecheck'
    Eq $r.Rc 1 'exit'
    True ($r.Out -match 'FAILED at step web-build') "verdict: $($r.Out)"
}
Test 'dotnet missing: exit 2, named' {
    $r = Invoke-Gate -Dotnet (Join-Path $temp 'nope/dotnet.exe')
    Eq $r.Rc 2 'exit'
    True ($r.Out -match 'DID NOT RUN: dotnet not found') "line: $($r.Out)"
    Eq (Get-WorktreeCount) 1 'worktrees'
}
Test 'pnpm missing: exit 2, named' {
    $r = Invoke-Gate -Pnpm (Join-Path $temp 'nope/pnpm.cmd')
    Eq $r.Rc 2 'exit'
    True ($r.Out -match 'DID NOT RUN: pnpm not found') "line: $($r.Out)"
}
Test 'unknown commit, bad parameter, unknown step: exit 2' {
    Eq (Invoke-Gate -Commit 'no-such-rev').Rc 2 'unknown commit'
    Eq (Invoke-Gate -Bogus 1).Rc 2 'bad parameter'
    Eq (Invoke-Gate -Steps 'tests').Rc 2 'unknown step'
}
Test 'a time limit hit in the helpers: exit 2, not 1' {
    $env:AGHUB_GATE_HELPERS = $helpers
    try { $r = Invoke-Gate -Steps 'dotnet-build' } finally { $env:AGHUB_GATE_HELPERS = 'none' }
    Eq $r.Rc 2 'exit'
    True ($r.Out -match 'DID NOT RUN at step dotnet-build') "verdict: $($r.Out)"
}
Test 'no helpers set: the steps run directly, a failing step is refused' {
    Remove-Item Env:AGHUB_GATE_HELPERS
    try {
        Eq (Invoke-Gate -Steps 'dotnet-build').Rc 0 'exit of a passing step'
        $env:FAKE_FAIL = 'dotnet build'
        $r = Invoke-Gate -Steps 'dotnet-build'
    }
    finally { $env:AGHUB_GATE_HELPERS = 'none' }
    Eq $r.Rc 1 'exit'
    True ($r.Out -match 'FAILED at step dotnet-build') "verdict: $($r.Out)"
    True ($r.Out -match 'planted failure') 'tool output shown'
}
Test 'a helpers folder without the two scripts: said in one line, the steps run directly, a failing step is refused' {
    $env:AGHUB_GATE_HELPERS = Join-Path $temp 'no-helpers-here'; $env:FAKE_FAIL = 'dotnet build'
    try { $r = Invoke-Gate -Steps 'dotnet-build' } finally { $env:AGHUB_GATE_HELPERS = 'none' }
    Eq $r.Rc 1 'exit'
    Eq @($r.Out -split "`n" | Where-Object { $_ -match 'AGHUB_GATE_HELPERS=.*no-helpers-here.*run directly' }).Count 1 "lines naming the folder: $($r.Out)"
}
Test 'a step that cannot start: exit 2, never passed' {
    $broken = Join-Path $temp 'broken.exe'; [IO.File]::WriteAllText($broken, 'not a program')
    $r = Invoke-Gate -Steps 'dotnet-build' -Dotnet $broken
    Eq $r.Rc 2 'exit'
    True ($r.Out -match 'DID NOT RUN') "verdict: $($r.Out)"
    Eq (Get-WorktreeCount) 1 'worktrees after the run'
}
Test 'a hung step without helpers is cut at its time limit: exit 2, its processes gone' {
    $env:FAKE_HANG = '1'; $env:AGHUB_GATE_STEP_MINUTES = '0.05'
    try { $r = Invoke-Gate -Steps 'dotnet-build' } finally { Remove-Item Env:FAKE_HANG, Env:AGHUB_GATE_STEP_MINUTES }
    Eq $r.Rc 2 'exit'
    True ($r.Out -match 'step dotnet-build DID NOT RUN .*time limit of 0.05 min') "limit named: $($r.Out)"
    Eq @(Get-CimInstance Win32_Process -Filter "Name='PING.EXE'" | Where-Object { $_.CommandLine -like '*-n 61 127.0.0.1*' }).Count 0 'hung child processes left'
    Eq (Get-WorktreeCount) 1 'worktrees after the run'
}
Test 'AGHUB_GATE_STEP_MINUTES that is no number over 0 and up to 30: exit 2, nothing built' {
    foreach ($bad in 'x', '0', '-1', '31', 'NaN') {
        $env:AGHUB_GATE_STEP_MINUTES = $bad
        try { $r = Invoke-Gate } finally { Remove-Item Env:AGHUB_GATE_STEP_MINUTES }
        Eq $r.Rc 2 "exit for '$bad'"
        Eq @(Get-Calls).Count 0 "calls for '$bad'"
    }
}

Test 'a stale gate worktree (over 3 h old) is removed at the start, a fresh one is kept' {
    $stale = Join-Path $temp 'ah-main-gate-stale000-aaaaaa'; $fresh = Join-Path $temp 'ah-main-gate-fresh000-bbbbbb'
    $null = Invoke-Git worktree add -q --detach $stale HEAD; $null = Invoke-Git worktree add -q --detach $fresh HEAD
    (Get-Item -LiteralPath $stale).CreationTime = (Get-Date).AddHours(-4)
    $oldTemp = Join-Path $repo '.git/main-gate-1.ps1'; $newTemp = Join-Path $repo '.git/main-gate-hook-2.sh'
    [IO.File]::WriteAllText($oldTemp, 'x'); [IO.File]::WriteAllText($newTemp, 'x')
    (Get-Item -LiteralPath $oldTemp).LastWriteTime = (Get-Date).AddHours(-4)
    $r = Invoke-Gate
    Eq $r.Rc 0 'exit'
    True (-not (Test-Path -LiteralPath $oldTemp)) 'stale temp script removed'
    True (Test-Path -LiteralPath $newTemp) 'fresh temp script kept'
    Remove-Item -LiteralPath $newTemp
    True (-not (Test-Path -LiteralPath $stale)) 'stale folder removed'
    True (Test-Path -LiteralPath $fresh) 'fresh folder kept'
    Eq (Get-WorktreeCount) 2 'worktrees: the checkout and the fresh one'
    $null = Invoke-Git worktree remove --force $fresh
}

Push-Location $repo
try {
    Test 'hook: a commit on main runs the gate and lands when it passes' {
        $before = Get-Main
        New-Change 'a'; $null = Invoke-Git commit -q -m a
        Eq $LASTEXITCODE 0 'commit exit'
        True ((Get-Main) -ne $before) 'main moved'
        Eq (@(Get-Calls).Count) 4 'gate steps run'
    }
    Test 'hook: a broken build refuses the commit on main and names the step' {
        $before = Get-Main
        $env:FAKE_FAIL = 'dotnet build'
        New-Change 'b'; $out = (Invoke-Git commit -q -m b) -join "`n"
        True ($LASTEXITCODE -ne 0) 'commit refused'
        Eq (Get-Main) $before 'main unchanged'
        True ($out -match 'FAILED at step dotnet-build' -and $out -match 'NOT updated' -and $out -match 'git reset --merge') "message: $out"
        $null = Invoke-Git reset -q --hard
    }
    Test 'hook: pack-refs and a same-value update-ref do not move main and build nothing' {
        $env:FAKE_FAIL = 'dotnet build'
        $logBefore = Get-GateLog
        $null = Invoke-Git pack-refs --all
        Eq $LASTEXITCODE 0 'pack-refs exit'
        $null = Invoke-Git update-ref refs/heads/main main
        Eq $LASTEXITCODE 0 'update-ref exit'
        Eq (@(Get-Calls).Count) 0 'gate not run'
        Eq (Get-GateLog) $logBefore 'no log line: gc and pack-refs are not landings'
    }
    Test 'hook: a landing that touches no build input builds nothing and logs the skip' {
        $before = Get-Main
        $env:FAKE_FAIL = 'dotnet build'
        New-Change 'notes' 'docs/notes.md'; $null = Invoke-Git commit -q -m docs
        Eq $LASTEXITCODE 0 'commit exit'
        True ((Get-Main) -ne $before) 'main moved'
        Eq (@(Get-Calls).Count) 0 'gate not run'
        True ((Get-GateLog) -match 'skipped: only paths outside every build') 'skip logged'
    }
    Test 'hook: a docs/design/ change builds nothing: the web build reads web/design-system' {
        $env:FAKE_FAIL = 'dotnet build'
        $before = Get-Main
        New-Item -ItemType Directory -Force -Path (Join-Path $repo 'docs/design') | Out-Null
        New-Change 'x' 'docs/design/tokens.css'; $null = Invoke-Git commit -q -m design
        Eq $LASTEXITCODE 0 'commit exit'
        True ((Get-Main) -ne $before) 'main moved'
        Eq (@(Get-Calls).Count) 0 'gate not run'
    }
    Test 'hook: a rename out of src/ into docs/*.md, an .editorconfig change and a web/design-system/ change each build' {
        $env:FAKE_FAIL = 'dotnet build'
        $before = Get-Main
        New-Item -ItemType Directory -Force -Path (Join-Path $repo 'spikes'), (Join-Path $repo 'web/design-system') | Out-Null
        $null = Invoke-Git mv src/file.txt docs/file.md; $null = Invoke-Git commit -q -m rename
        True ($LASTEXITCODE -ne 0) 'rename refused'
        $null = Invoke-Git reset -q --hard
        New-Change 'root = true' '.editorconfig'; $null = Invoke-Git commit -q -m editorconfig
        True ($LASTEXITCODE -ne 0) '.editorconfig refused'
        $null = Invoke-Git reset -q --hard
        New-Change 'x' 'web/design-system/tokens.css'; $null = Invoke-Git commit -q -m design
        True ($LASTEXITCODE -ne 0) 'web/design-system refused'
        $null = Invoke-Git reset -q --hard
        Eq (Get-Main) $before 'main unchanged'
        Eq (@(Get-Calls | Where-Object { $_ -like 'dotnet build*' }).Count) 3 'three builds'
    }
    Test 'hook: a landing that carries its own exit-0 gate script is still judged by main''s' {
        $env:FAKE_FAIL = 'dotnet build'
        $before = Get-Main
        New-Change 'exit 0' 'tools/gate-main-build.ps1'; New-Change 'own-gate'
        $null = Invoke-Git commit -q -m own-gate
        True ($LASTEXITCODE -ne 0) 'commit refused'
        Eq (Get-Main) $before 'main unchanged'
        $null = Invoke-Git reset -q --hard
    }
    Test 'hook: a branch that weakens its copy of the hook is judged by main''s copy' {
        $env:FAKE_FAIL = 'dotnet build'
        $before = Get-Main
        $null = Invoke-Git switch -q -c weak
        $hook = Join-Path $repo 'tools/githooks/reference-transaction'
        $weak = [IO.File]::ReadAllText($hook).Replace('fail "the build of $new is broken (exit $rc)"', 'exit 0').Replace('[ $rc -eq 2 ] && fail', '[ $rc -eq 2 ] && exit 0 ||')
        [IO.File]::WriteAllText($hook, $weak); $null = Invoke-Git add -- tools/githooks/reference-transaction
        New-Change 'broken'; $null = Invoke-Git commit -q -m weak
        $null = Invoke-Git switch -q main
        $out = (Invoke-Git merge -q --ff-only weak) -join "`n"
        True ($LASTEXITCODE -ne 0) "landing refused: $out"
        Eq (Get-Main) $before 'main unchanged'
        $null = Invoke-Git reset -q --merge
        $null = Invoke-Git branch -q -D weak
    }
    Test 'hook: the gate runs from main''s committed script, never the working-tree copy' {
        $before = Get-Main
        $env:FAKE_FAIL = 'dotnet build'
        $gateFile = Join-Path $repo 'tools/gate-main-build.ps1'
        $kept = [IO.File]::ReadAllText($gateFile)
        [IO.File]::WriteAllText($gateFile, 'exit 0')
        try { New-Change 'w'; $null = Invoke-Git commit -q -m w -- src/file.txt; True ($LASTEXITCODE -ne 0) 'commit refused' }
        finally { [IO.File]::WriteAllText($gateFile, $kept) }
        Eq (Get-Main) $before 'main unchanged'
        $null = Invoke-Git reset -q --hard
    }
    Test 'hook: the opt-out lands the commit and logs the reason' {
        $env:FAKE_FAIL = 'dotnet build'; $env:AGHUB_SKIP_MAIN_GATE = 'test emergency'
        New-Change 'c'; $null = Invoke-Git commit -q -m c
        Eq $LASTEXITCODE 0 'commit exit'
        Eq (@(Get-Calls).Count) 0 'gate not run'
        True ((Get-GateLog) -match 'skipped: test emergency') 'logged'
    }
    $wt = Join-Path $temp 'wt'
    Test 'hook: a feature-branch commit in a linked worktree is not gated' {
        $null = Invoke-Git worktree add -q -b feat $wt
        $env:FAKE_FAIL = 'dotnet build'
        Push-Location $wt
        try { New-Change 'd'; $null = git commit -q -m d 2>&1; Eq $LASTEXITCODE 0 'commit exit' } finally { Pop-Location }
        Eq (@(Get-Calls).Count) 0 'gate not run'
    }
    Test 'hook: a --ff-only landing of a broken branch onto main is refused, git reset --merge restores' {
        $before = Get-Main
        $env:FAKE_FAIL = 'dotnet build'
        $out = (Invoke-Git merge -q --ff-only feat) -join "`n"
        True ($LASTEXITCODE -ne 0) "merge refused: $out"
        Eq (Get-Main) $before 'main unchanged'
        $null = Invoke-Git reset -q --merge
        Eq $LASTEXITCODE 0 'reset --merge exit'
        Eq ((Invoke-Git status --porcelain --untracked-files=no) -join '') '' 'clean after reset --merge'
        Remove-Item Env:FAKE_FAIL
        $null = Invoke-Git merge -q --ff-only feat
        Eq $LASTEXITCODE 0 'the same landing passes once the build is green'
        Eq (Get-Main) ((Invoke-Git rev-parse feat) -join '') 'main = feat'
    }
    Test 'hook: main moved from a linked worktree is gated too' {
        Push-Location $wt
        try {
            New-Change 'e'; $null = git commit -q -m e 2>&1
            $env:FAKE_FAIL = 'dotnet build'
            $null = git update-ref refs/heads/main HEAD 2>&1
            True ($LASTEXITCODE -ne 0) 'broken: update-ref refused'
            Remove-Item Env:FAKE_FAIL
            $null = git update-ref refs/heads/main HEAD 2>&1
            Eq $LASTEXITCODE 0 'green: update-ref exit'
        }
        finally { Pop-Location }
        Eq (Get-Main) ((Invoke-Git rev-parse feat) -join '') 'main = feat'
        Eq (@(Get-Calls | Where-Object { $_ -like 'dotnet build*' }).Count) 2 'gate ran both times'
    }
    Test 'hook: without the dispatcher a main move warns that it is not installed' {
        New-Change 'warn' 'docs/warn.md'; $out = (Invoke-Git commit -q -m warn) -join "`n"
        Eq $LASTEXITCODE 0 'commit exit'
        True ($out -match 'hook dispatcher is not installed') "warning: $out"
    }
    Test 'hook: without the dispatcher a branch whose hook is only exit 0 lands unbuilt (the gap the dispatcher closes)' {
        $before = Get-Main
        $env:FAKE_FAIL = 'dotnet build'
        $null = Invoke-Git switch -q -c nuke0
        [IO.File]::WriteAllText((Join-Path $repo 'tools/githooks/reference-transaction'), "#!/bin/sh`nexit 0`n")
        $null = Invoke-Git add -- tools/githooks/reference-transaction
        New-Change 'nuke0'; $null = Invoke-Git commit -q -m nuke0
        $null = Invoke-Git switch -q main
        $null = Invoke-Git merge -q --ff-only nuke0
        Eq $LASTEXITCODE 0 'landing exit'
        Eq (Get-Main) ((Invoke-Git rev-parse nuke0) -join '') 'main = nuke0'
        Eq (@(Get-Calls).Count) 0 'gate not run'
        $env:AGHUB_SKIP_MAIN_GATE = 'test restore'
        $null = Invoke-Git reset -q --hard $before
        Eq (Get-Main) $before 'main restored'
        $null = Invoke-Git branch -q -D nuke0
    }
}
finally { Pop-Location }

# The dispatcher (tools/install-hooks.ps1): core.hooksPath points into the git common dir, out of every branch's reach.
$installSrc = Join-Path $tools 'install-hooks.ps1'
$dispatchDir = Join-Path $repo '.git/hooks-dispatch'
$dispatchNames = 'reference-transaction', 'post-checkout', 'post-commit', 'post-merge', 'pre-push'
function Invoke-Install([string]$Repo, [switch]$WhatIf, [switch]$Check) {
    $a = @('-NoProfile', '-File', $installSrc, '-Repo', $Repo); if ($WhatIf) { $a += '-WhatIf' }; if ($Check) { $a += '-Check' }
    $out = pwsh @a 2>&1 | ForEach-Object { "$_" }; @{ Rc = $LASTEXITCODE; Out = ($out -join "`n") }
}
function Get-TempLeft { @(Get-ChildItem -LiteralPath (Join-Path $repo '.git') -File -Filter 'main-gate-*' -ErrorAction SilentlyContinue).Count }
function Remove-Object([string]$Sha) {
    $f = Join-Path $repo ".git/objects/$($Sha.Substring(0, 2))/$($Sha.Substring(2))"
    $bytes = [IO.File]::ReadAllBytes($f); [IO.File]::SetAttributes($f, 'Normal'); [IO.File]::Delete($f); @{ File = $f; Bytes = $bytes }
}
function Restore-Object($Saved) { [IO.File]::WriteAllBytes($Saved.File, $Saved.Bytes) }

Push-Location $repo
try {
    Test 'hook: main made a symbolic ref (git symbolic-ref) is refused' {
        $before = Get-Main
        $out = (Invoke-Git symbolic-ref refs/heads/main refs/heads/feat) -join "`n"
        True ($LASTEXITCODE -ne 0) "symbolic-ref refused: $out"
        True ($out -match 'may only hold a commit id') "message: $out"
        $null = Invoke-Git symbolic-ref -q refs/heads/main
        True ($LASTEXITCODE -ne 0) 'main is not symbolic'
        Eq (Get-Main) $before 'main unchanged'
    }
    Test 'hook: a failed diff refuses the main move instead of reading as a docs-only landing' {
        $before = Get-Main
        $null = Invoke-Git switch -q -c difffail
        New-Change 'difffail unique'; $null = Invoke-Git commit -q -m difffail
        $next = (Invoke-Git rev-parse difffail) -join ''
        $null = Invoke-Git switch -q main
        $saved = Remove-Object ((Invoke-Git rev-parse 'difffail^{tree}') -join '')
        try { $out = (Invoke-Git update-ref refs/heads/main $next) -join "`n"; $rc = $LASTEXITCODE } finally { Restore-Object $saved }
        True ($rc -ne 0) "update-ref refused: $out"
        True ($out -match 'could not be listed') "message: $out"
        Eq (Get-Main) $before 'main unchanged'
        $null = Invoke-Git branch -q -D difffail
    }
}
finally { Pop-Location }

Test 'install: -WhatIf writes nothing and keeps core.hooksPath' {
    $r = Invoke-Install $repo -WhatIf
    Eq $r.Rc 0 "exit: $($r.Out)"
    True (-not (Test-Path -LiteralPath $dispatchDir)) 'no dispatcher folder'
    Eq ((Invoke-Git config --get core.hooksPath) -join '') 'tools/githooks' 'core.hooksPath'
}
Test 'install: writes LF dispatchers with a version line and points core.hooksPath at them, absolute' {
    $r = Invoke-Install $repo
    Eq $r.Rc 0 "exit: $($r.Out)"
    foreach ($n in $dispatchNames) {
        $bytes = [IO.File]::ReadAllBytes((Join-Path $dispatchDir $n))
        True ($bytes -notcontains 13) "$n has no CR"
        True ([Text.Encoding]::UTF8.GetString($bytes) -match '(?m)^# aghub-hook-dispatch-version: \d+$') "$n version line"
    }
    $want = (Resolve-Path -LiteralPath $dispatchDir).Path.Replace('\', '/')
    Eq ((Invoke-Git config --get core.hooksPath) -join '') $want 'core.hooksPath'
    Eq ((git -C $wt config --get core.hooksPath 2>&1) -join '') $want 'core.hooksPath seen from the linked worktree'
}
Test 'install: a re-run changes nothing, a changed dispatcher is rewritten' {
    $r = Invoke-Install $repo
    Eq $r.Rc 0 "exit: $($r.Out)"
    True ($r.Out -match 'up to date') "re-run: $($r.Out)"
    $f = Join-Path $dispatchDir 'reference-transaction'; $good = [IO.File]::ReadAllText($f)
    [IO.File]::WriteAllText($f, "#!/bin/sh`nexit 0`n")
    $r = Invoke-Install $repo
    Eq $r.Rc 0 "exit: $($r.Out)"
    Eq ([IO.File]::ReadAllText($f)) $good 'rewritten'
}
Test 'install: another hooks path is kept unless -Force, exit 1' {
    $kept = (Invoke-Git config --get core.hooksPath) -join ''
    $null = Invoke-Git config core.hooksPath 'C:/elsewhere'
    try { $r = Invoke-Install $repo; Eq $r.Rc 1 "exit: $($r.Out)"; Eq ((Invoke-Git config --get core.hooksPath) -join '') 'C:/elsewhere' 'kept' }
    finally { $null = Invoke-Git config core.hooksPath $kept }
}
Test 'install: the committed hook expects the version the installer writes' {
    $want = [regex]::Match([IO.File]::ReadAllText($hookSrc), '(?m)^dispatch_want=(\d+)$').Groups[1].Value
    True ($want) 'dispatch_want in the hook'
    foreach ($n in $dispatchNames) {
        Eq ([regex]::Match([IO.File]::ReadAllText((Join-Path $dispatchDir $n)), '(?m)^# aghub-hook-dispatch-version: (\d+)$').Groups[1].Value) $want "$n version"
    }
}

Push-Location $repo
try {
    Test 'dispatch: a branch whose hook is only exit 0 is judged by main''s committed hook and refused' {
        $before = Get-Main
        $env:FAKE_FAIL = 'dotnet build'
        $null = Invoke-Git switch -q -c nuke
        [IO.File]::WriteAllText((Join-Path $repo 'tools/githooks/reference-transaction'), "#!/bin/sh`nexit 0`n")
        $null = Invoke-Git add -- tools/githooks/reference-transaction
        New-Change 'nuke'; $null = Invoke-Git commit -q -m nuke
        $null = Invoke-Git switch -q main
        $out = (Invoke-Git merge -q --ff-only nuke) -join "`n"
        True ($LASTEXITCODE -ne 0) "landing refused: $out"
        Eq (Get-Main) $before 'main unchanged'
        True ($out -match 'FAILED at step dotnet-build') "the gate judged it: $out"
        True ($out -notmatch 'not installed') "no install warning: $out"
        Eq (@(Get-Calls | Where-Object { $_ -like 'dotnet build*' }).Count) 1 'the gate ran once'
        Eq (Get-TempLeft) 0 'temp files in the common dir'
        $null = Invoke-Git reset -q --merge
        $null = Invoke-Git branch -q -D nuke
    }
    Test 'dispatch: a good landing passes' {
        $null = Invoke-Git switch -q -c good
        New-Change 'good'; $null = Invoke-Git commit -q -m good
        $null = Invoke-Git switch -q main
        $null = Invoke-Git merge -q --ff-only good
        Eq $LASTEXITCODE 0 'landing exit'
        Eq (Get-Main) ((Invoke-Git rev-parse good) -join '') 'main = good'
        Eq (@(Get-Calls).Count) 4 'gate steps run once'
        Eq (Get-TempLeft) 0 'temp files in the common dir'
        $null = Invoke-Git branch -q -D good
    }
    Test 'dispatch: a broken build refuses a commit on main' {
        $before = Get-Main
        $env:FAKE_FAIL = 'dotnet build'
        New-Change 'broken'; $out = (Invoke-Git commit -q -m broken) -join "`n"
        True ($LASTEXITCODE -ne 0) "commit refused: $out"
        Eq (Get-Main) $before 'main unchanged'
        Eq (Get-TempLeft) 0 'temp files in the common dir'
        $null = Invoke-Git reset -q --hard
    }
    Test 'dispatch: a non-main ref move runs no gate and leaves nothing' {
        $env:FAKE_FAIL = 'dotnet build'
        Push-Location $wt
        try {
            $null = git switch -q feat 2>&1
            New-Change 'side'; $null = git commit -q -m side 2>&1; Eq $LASTEXITCODE 0 'feature commit exit'
            $null = git update-ref refs/heads/other HEAD 2>&1; Eq $LASTEXITCODE 0 'update-ref exit'
        }
        finally { Pop-Location }
        Eq (@(Get-Calls).Count) 0 'gate not run'
        Eq (Get-TempLeft) 0 'temp files in the common dir'
    }
    # The checkout's own hook is exit 0 here, so only the dispatcher's own refusal can stop the move.
    $wtHook = Join-Path $repo 'tools/githooks/reference-transaction'
    Test 'dispatch: main''s hook unreadable (blob missing) refuses the main move' {
        $env:FAKE_FAIL = 'dotnet build'
        $before = Get-Main
        $next = (Invoke-Git rev-parse feat) -join ''
        $kept = [IO.File]::ReadAllText($wtHook); [IO.File]::WriteAllText($wtHook, "#!/bin/sh`nexit 0`n")
        $saved = Remove-Object ((Invoke-Git rev-parse 'main:tools/githooks/reference-transaction') -join '')
        try { $out = (Invoke-Git update-ref refs/heads/main $next) -join "`n"; $rc = $LASTEXITCODE } finally { Restore-Object $saved; [IO.File]::WriteAllText($wtHook, $kept) }
        True ($rc -ne 0) "update-ref refused: $out"
        True ($out -match 'hook dispatcher\): main''s hook is not readable') "message: $out"
        Eq (Get-Main) $before 'main unchanged'
        Eq (Get-TempLeft) 0 'temp files in the common dir'
        Eq (@(Get-Calls).Count) 0 'no gate ran'
    }
    Test 'dispatch: main''s tree unreadable refuses the main move' {
        $before = Get-Main
        $next = (Invoke-Git rev-parse feat) -join ''
        $kept = [IO.File]::ReadAllText($wtHook); [IO.File]::WriteAllText($wtHook, "#!/bin/sh`nexit 0`n")
        $saved = Remove-Object ((Invoke-Git rev-parse 'main:tools/githooks') -join '')
        try { $out = (Invoke-Git update-ref refs/heads/main $next) -join "`n"; $rc = $LASTEXITCODE } finally { Restore-Object $saved; [IO.File]::WriteAllText($wtHook, $kept) }
        True ($rc -ne 0) "update-ref refused: $out"
        True ($out -match 'hook dispatcher\): main''s tree is not readable') "message: $out"
        Eq (Get-Main) $before 'main unchanged'
        Eq (Get-TempLeft) 0 'temp files in the common dir'
        Eq (@(Get-Calls).Count) 0 'no gate ran'
    }
    Test 'dispatch: main made a symbolic ref is refused by the dispatcher itself' {
        $before = Get-Main
        $out = (Invoke-Git symbolic-ref refs/heads/main refs/heads/feat) -join "`n"
        True ($LASTEXITCODE -ne 0) "symbolic-ref refused: $out"
        True ($out -match 'hook dispatcher\): refs/heads/main may only hold a commit id') "message: $out"
        Eq (Get-Main) $before 'main unchanged'
    }
    Test 'dispatch: pack-refs passes; main deleted then re-created is refused unless AGHUB_SKIP_MAIN_GATE, logged' {
        $env:FAKE_FAIL = 'dotnet build'
        $null = Invoke-Git pack-refs --all
        Eq $LASTEXITCODE 0 'pack-refs exit'
        $before = Get-Main
        $null = Invoke-Git update-ref -d refs/heads/main
        Eq $LASTEXITCODE 0 'deletion exit'
        $out = (Invoke-Git update-ref refs/heads/main feat) -join "`n"
        True ($LASTEXITCODE -ne 0) "re-creation refused: $out"
        True ($out -match 'no committed tools/githooks/reference-transaction') "message: $out"
        $env:AGHUB_SKIP_MAIN_GATE = 'test re-create'
        $null = Invoke-Git update-ref refs/heads/main $before
        Eq $LASTEXITCODE 0 'opt-out re-creation exit'
        Eq (Get-Main) $before 'main back'
        True ((Get-GateLog) -match 'skipped \(hook dispatcher, main without its hook\): test re-create') 'logged'
        Eq (@(Get-Calls).Count) 0 'no gate ran'
    }
    Test 'install: the templates come from main''s commit, never the running checkout''s' {
        $tplDir = Join-Path $repo 'tools/githooks-dispatch'
        Copy-Item -LiteralPath (Join-Path $tools 'githooks-dispatch') -Destination (Join-Path $repo 'tools') -Recurse
        $null = Invoke-Git add -- tools/githooks-dispatch; $null = Invoke-Git commit -q -m templates
        Eq $LASTEXITCODE 0 'templates committed on main'
        $localInstaller = Join-Path $repo 'tools/install-hooks.ps1'
        Copy-Item -LiteralPath $installSrc -Destination $localInstaller
        [IO.File]::WriteAllText((Join-Path $tplDir 'reference-transaction'), "#!/bin/sh`n# aghub-hook-dispatch-version: 1`nexit 0`n")
        try {
            $out = (pwsh -NoProfile -File $localInstaller -Repo $repo 2>&1 | ForEach-Object { "$_" }) -join "`n"
            Eq $LASTEXITCODE 0 "install exit: $out"
            $installed = [IO.File]::ReadAllText((Join-Path $dispatchDir 'reference-transaction'))
            $mainCopy = (Invoke-Git show 'main:tools/githooks-dispatch/reference-transaction') -join "`n"
            Eq $installed.TrimEnd("`n") $mainCopy.TrimEnd("`n") 'installed = main''s committed template'
        }
        finally { Remove-Item -LiteralPath $localInstaller; $null = Invoke-Git checkout -- tools/githooks-dispatch }
    }
    Test 'install: -Check reads 0 when current, 1 when the folder is missing or a file is stale' {
        $r = Invoke-Install $repo -Check
        Eq $r.Rc 0 "current: $($r.Out)"
        $moved = "$dispatchDir-moved"
        [IO.Directory]::Move($dispatchDir, $moved)
        try { $r = Invoke-Install $repo -Check; Eq $r.Rc 1 "missing: $($r.Out)"; True ($r.Out -match 'folder missing') "message: $($r.Out)" }
        finally { [IO.Directory]::Move($moved, $dispatchDir) }
        $f = Join-Path $dispatchDir 'post-commit'; $good = [IO.File]::ReadAllText($f)
        $version = [regex]::Match($good, '(?m)^# aghub-hook-dispatch-version: (\d+)$').Groups[1].Value
        True $version 'version line of the installed file'
        [IO.File]::WriteAllText($f, $good.Replace("aghub-hook-dispatch-version: $version", 'aghub-hook-dispatch-version: 0'))
        try { $r = Invoke-Install $repo -Check; Eq $r.Rc 1 "stale: $($r.Out)"; True ($r.Out -match "stale: .*v0, v$version expected") "message: $($r.Out)" }
        finally { [IO.File]::WriteAllText($f, $good) }
        Eq (Invoke-Install $repo -Check).Rc 0 'current again'
    }
    Test 'dispatch: the other hooks forward to the working-tree copy with args, stdin and exit code' {
        $remote = Join-Path $temp 'remote.git'; $null = git init -q --bare $remote 2>&1
        $seen = Join-Path $temp 'prepush.txt'; $marker = Join-Path $temp 'postcommit.txt'
        $env:HOOK_SEEN = $seen.Replace('\', '/'); $env:HOOK_MARKER = $marker.Replace('\', '/')
        $pre = Join-Path $repo 'tools/githooks/pre-push'; $post = Join-Path $repo 'tools/githooks/post-commit'
        [IO.File]::WriteAllText($pre, "#!/bin/sh`necho ""args: `$*"" >""`$HOOK_SEEN""`ncat >>""`$HOOK_SEEN""`n[ -z ""`$PREPUSH_FAIL"" ] || exit 1`nexit 0`n")
        [IO.File]::WriteAllText($post, "#!/bin/sh`necho committed >""`$HOOK_MARKER""`n")
        try {
            New-Change 'pc' 'docs/pc.md'; $null = Invoke-Git commit -q -m pc
            True (Test-Path -LiteralPath $marker) 'post-commit ran'
            $env:PREPUSH_FAIL = '1'
            $null = Invoke-Git push -q $remote main
            True ($LASTEXITCODE -ne 0) 'push refused by pre-push exit 1'
            Remove-Item Env:PREPUSH_FAIL
            $null = Invoke-Git push -q $remote main
            Eq $LASTEXITCODE 0 'push exit'
            $text = [IO.File]::ReadAllText($seen)
            True ($text -match [regex]::Escape("args: $remote $remote")) "args: $text"
            True ($text -match 'refs/heads/main [0-9a-f]{40} refs/heads/main') "stdin: $text"
        }
        finally { Remove-Item -LiteralPath $pre, $post -ErrorAction SilentlyContinue; Remove-Item Env:HOOK_SEEN, Env:HOOK_MARKER, Env:PREPUSH_FAIL -ErrorAction SilentlyContinue }
    }
}
finally { Pop-Location }

Test 'dispatch: bootstrap - while main has no committed hook the working-tree copy runs, a missing one passes' {
    $repo2 = Join-Path $temp 'repo2'; New-Item -ItemType Directory -Path (Join-Path $repo2 'src') | Out-Null
    $null = git -C $repo2 init -q -b main 2>&1
    $null = git -C $repo2 config user.email t@t; $null = git -C $repo2 config user.name t; $null = git -C $repo2 config core.autocrlf false
    $r = Invoke-Install $repo2
    Eq $r.Rc 0 "install exit: $($r.Out)"
    [IO.File]::WriteAllText((Join-Path $repo2 'src/file.txt'), "base`n")
    $null = git -C $repo2 add -A 2>&1; $null = git -C $repo2 commit -q -m base 2>&1
    Eq $LASTEXITCODE 0 'base commit with no hook anywhere'
    New-Item -ItemType Directory -Path (Join-Path $repo2 'tools/githooks'), (Join-Path $repo2 'web') | Out-Null
    Copy-Item -LiteralPath $gateSrc -Destination (Join-Path $repo2 'tools/gate-main-build.ps1')
    [IO.File]::WriteAllText((Join-Path $repo2 'tools/githooks/reference-transaction'), [IO.File]::ReadAllText($hookSrc))
    [IO.File]::WriteAllText((Join-Path $repo2 'AgentsHub.slnx'), "<Solution />`n")
    [IO.File]::WriteAllText((Join-Path $repo2 'web/package.json'), "{}`n")
    [IO.File]::WriteAllText((Join-Path $repo2 'src/file.txt'), "boot`n")
    $null = git -C $repo2 add -A 2>&1
    $before = (git -C $repo2 rev-parse main) -join ''
    $env:FAKE_FAIL = 'dotnet build'
    $out = (git -C $repo2 commit -q -m boot 2>&1 | ForEach-Object { "$_" }) -join "`n"
    True ($LASTEXITCODE -ne 0) "broken bootstrap refused: $out"
    Eq ((git -C $repo2 rev-parse main) -join '') $before 'main unchanged'
    Remove-Item Env:FAKE_FAIL
    $null = git -C $repo2 commit -q -m boot 2>&1
    Eq $LASTEXITCODE 0 'green bootstrap lands'
    Eq (@(Get-Calls | Where-Object { $_ -like 'dotnet build*' }).Count) 2 'the gate ran both times'
}

$null = Invoke-Git worktree remove --force (Join-Path $temp 'wt')
Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
[Console]::Out.WriteLine("$passed passed, $($failed.Count) failed")
exit $(if ($failed.Count) { 1 } else { 0 })
