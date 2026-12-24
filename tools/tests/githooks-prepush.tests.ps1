#requires -Version 7
<#
.SYNOPSIS
Tests of tools\githooks\pre-push in a temporary repository with its own global git config: which check runs (the configured
script, else the global core.hooksPath pre-push), what reaches it, and when the push is refused or the check skipped.

  pwsh -NoProfile -File tools\tests\githooks-prepush.tests.ps1

Exit: 0 every test passed, 1 a test failed, 2 the tests could not run.
#>
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
function Write-Text([string]$Path, [string]$Text) {
    $null = New-Item -ItemType Directory -Force -Path (Split-Path $Path -Parent)
    [IO.File]::WriteAllText($Path, $Text)
    if (-not $IsWindows) { & chmod +x $Path }
}
function ConvertTo-GitPath([string]$Path) { $Path.Replace('\', '/') }
try {
    $hookSrc = Join-Path (Split-Path $PSScriptRoot -Parent) 'githooks/pre-push'
    $forwardSrc = Join-Path (Split-Path $PSScriptRoot -Parent) 'githooks-dispatch/forward'
    foreach ($file in $hookSrc, $forwardSrc) { if (-not (Test-Path -LiteralPath $file)) { throw "not found: $file" } }
    $temp = Join-Path ([IO.Path]::GetTempPath()) "aghub-prepush-tests-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
    $repo = Join-Path $temp 'repo'; $remote = Join-Path $temp 'remote.git'; $userHome = Join-Path $temp 'home'
    $globalConfig = Join-Path $temp 'global.gitconfig'; $refsFile = Join-Path $temp 'refs.txt'
    $null = New-Item -ItemType Directory -Path $repo, $userHome
    $env:HOME = $userHome; $env:GIT_CONFIG_NOSYSTEM = '1'; $env:GIT_CONFIG_GLOBAL = $globalConfig
    $env:HOOK_SEEN = ConvertTo-GitPath (Join-Path $temp 'seen.txt')
    Write-Text $globalConfig ''
    Write-Text (Join-Path $repo 'tools/githooks/pre-push') ([IO.File]::ReadAllText($hookSrc))
    $null = git init -q --bare $remote 2>&1
    $null = git -C $repo init -q -b main 2>&1
    $null = git -C $repo -c user.email=t@t -c user.name=t commit -q --allow-empty -m base 2>&1
    if ($LASTEXITCODE -ne 0) { throw 'base commit failed' }
    $null = git -C $repo config core.hooksPath tools/githooks
    $refs = "refs/heads/main $(git -C $repo rev-parse main) refs/heads/main $('0' * 40)`n"
    # Records its name, arguments and stdin; exits HOOK_RC.
    $recorder = "#!/bin/sh`n{ echo `"NAME: `$*`"; cat; } >>`"`$HOOK_SEEN`"`nexit `${HOOK_RC:-0}`n"
    $globalHooks = Join-Path $temp 'global hooks'
    Write-Text (Join-Path $globalHooks 'pre-push') $recorder.Replace('NAME', 'global')
    $script = Join-Path $temp 'my checks/check.sh'
    Write-Text $script $recorder.Replace('NAME', 'script')
}
catch { [Console]::Out.WriteLine("could not run: $($_.Exception.Message)"); exit 2 }

$failed = [Collections.Generic.List[string]]::new(); $passed = 0
function Test([string]$Name, [scriptblock]$Body) {
    Remove-Item -LiteralPath $env:HOOK_SEEN -ErrorAction SilentlyContinue
    Remove-Item Env:HOOK_RC, Env:AGHUB_PRE_PUSH_RUN -ErrorAction SilentlyContinue
    [IO.File]::WriteAllText($globalConfig, '')
    try { & $Body; $script:passed++ }
    catch { $failed.Add($Name); [Console]::Out.WriteLine("FAIL $Name`n     $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))") }
}
function Eq($Actual, $Expected, [string]$What) { if ("$Actual" -cne "$Expected") { throw "$What`: expected '$Expected', got '$Actual'" } }
function True($Condition, [string]$What) { if (-not $Condition) { throw "not true: $What" } }
function Set-GlobalHooksPath([string]$Path) { [IO.File]::WriteAllText($globalConfig, "[core]`n`thooksPath = `"$(ConvertTo-GitPath $Path)`"`n") }
# Written to the file: PowerShell expands a leading ~ in the arguments of a native command.
function Set-Script([string]$Path) { [IO.File]::AppendAllText($globalConfig, "[aghub]`n`tprePushScript = `"$($Path.Replace('\', '\\'))`"`n") }
# Runs the hook as git does and keeps its own exit code (git push turns every refusal into 1).
function Invoke-Hook([string]$Stdin = $refs) {
    [IO.File]::WriteAllText($refsFile, $Stdin)
    $out = @(git -C $repo hook run --to-stdin=$refsFile pre-push -- origin 'https://example.invalid/a b.git' 2>&1 | ForEach-Object { "$_" })
    @{ Rc = $LASTEXITCODE; Lines = $out; Out = $out -join "`n" }
}
function Get-Seen { if (Test-Path -LiteralPath $env:HOOK_SEEN) { [IO.File]::ReadAllText($env:HOOK_SEEN) } else { '' } }
$call = 'origin https://example.invalid/a b.git'

Test 'pre-push without configured script runs the global hooksPath pre-push or skips with one line when none' {
    Set-GlobalHooksPath $globalHooks
    $r = Invoke-Hook
    Eq $r.Rc 0 "exit: $($r.Out)"
    Eq (Get-Seen) "global: $call`n$refs" 'arguments and stdin'
    Eq $r.Out '' 'no skip line'
    [IO.File]::Delete($env:HOOK_SEEN)
    foreach ($none in '', "[core]`n`thooksPath = `"$(ConvertTo-GitPath $userHome)`"`n") {
        [IO.File]::WriteAllText($globalConfig, $none)
        $r = Invoke-Hook
        Eq $r.Rc 0 "exit with none: $($r.Out)"
        Eq $r.Lines.Count 1 "one line: $($r.Out)"
        True ($r.Out -match 'skipped') "skip line: $($r.Out)"
    }
    Eq (Get-Seen) '' 'nothing ran'
}
Test 'a user with no global git config file: skipped with one line' {
    Remove-Item Env:GIT_CONFIG_GLOBAL
    try { $r = Invoke-Hook } finally { $env:GIT_CONFIG_GLOBAL = $globalConfig }
    Eq $r.Rc 0 "exit: $($r.Out)"
    Eq $r.Lines.Count 1 "one line: $($r.Out)"
}
Test 'the configured script runs instead of the global hook, with the arguments and stdin' {
    Set-GlobalHooksPath $globalHooks
    Write-Text (Join-Path $userHome 'checks/check.sh') $recorder.Replace('NAME', 'script')
    Write-Text (Join-Path $repo 'local-check.sh') $recorder.Replace('NAME', 'script')
    foreach ($path in (ConvertTo-GitPath $script), $script, '~/checks/check.sh', 'local-check.sh') {
        [IO.File]::Delete($env:HOOK_SEEN)
        Set-Script $path
        $r = Invoke-Hook
        Eq $r.Rc 0 "exit for $path`: $($r.Out)"
        Eq (Get-Seen) "script: $call`n$refs" "run of $path"
        Eq $r.Out '' "no skip line for $path"
    }
}
Test 'empty stdin and a last line without a newline reach the check unchanged' {
    Set-Script (ConvertTo-GitPath $script)
    foreach ($text in '', 'a b c d', "a b c d`n`n") {
        [IO.File]::Delete($env:HOOK_SEEN)
        Eq (Invoke-Hook $text).Rc 0 'exit'
        Eq (Get-Seen) "script: $call`n$text" 'stdin'
    }
}
Test 'a failing check refuses the push with its own exit code' {
    $env:HOOK_RC = '7'
    Set-GlobalHooksPath $globalHooks
    Eq (Invoke-Hook).Rc 7 'global hook'
    Set-Script (ConvertTo-GitPath $script)
    Eq (Invoke-Hook).Rc 7 'configured script'
}
Test 'git push: a failing check stops it, a passing one lets it through' {
    Set-GlobalHooksPath $globalHooks
    $env:HOOK_RC = '7'
    $null = git -C $repo push -q $remote main 2>&1
    True ($LASTEXITCODE -ne 0) 'push refused'
    Eq (git -C $remote for-each-ref | Out-String) '' 'nothing pushed'
    Remove-Item Env:HOOK_RC
    $null = git -C $repo push -q $remote main 2>&1
    Eq $LASTEXITCODE 0 'push exit'
}
Test 'a configured script that is missing or cannot start refuses the push and is named, the global hook never stands in' {
    Set-GlobalHooksPath $globalHooks
    Write-Text (Join-Path $temp 'empty.sh') ''
    Write-Text (Join-Path $temp 'bad.sh') "#!/no/such/interpreter`nexit 0`n"
    foreach ($name in 'missing.sh', 'empty.sh', 'bad.sh', 'home') {
        Set-Script (ConvertTo-GitPath (Join-Path $temp $name))
        $r = Invoke-Hook
        True ($r.Rc -ne 0) "$name refused: $($r.Out)"
        Eq (@($r.Lines | Where-Object { $_ -like "pre-push: *$name*" }).Count) 1 "$name named: $($r.Out)"
        True ($r.Out -notmatch 'skipped') "$name not skipped"
    }
    foreach ($value in '', '~no-such-user/check.sh') {
        Set-Script $value
        $r = Invoke-Hook
        True ($r.Rc -ne 0) "value '$value' refused: $($r.Out)"
        True ($r.Out -match 'aghub\.prePushScript') "key named: $($r.Out)"
    }
    Eq (Get-Seen) '' 'the global hook did not run'
}
Test 'a global core.hooksPath that is this hook folder is no global hook: one skip line, no recursion' {
    Set-GlobalHooksPath (Join-Path $repo 'tools/githooks')
    $r = Invoke-Hook
    Eq $r.Rc 0 "exit: $($r.Out)"
    Eq $r.Lines.Count 1 "one line: $($r.Out)"
    True ($r.Out -match 'skipped') "skip line: $($r.Out)"
}
Test 'a global hook that chains back to the repository hook runs once, and its exit code still counts' {
    $chain = Join-Path $temp 'chain'
    Write-Text (Join-Path $chain 'pre-push') "#!/bin/sh`necho chain >>`"`$HOOK_SEEN`"`nsh tools/githooks/pre-push `"`$@`" || exit 9`nexit `${HOOK_RC:-0}`n"
    Set-GlobalHooksPath $chain
    $r = Invoke-Hook
    Eq $r.Rc 0 "exit: $($r.Out)"
    Eq (Get-Seen) "chain`n" 'one run'
    Eq $r.Out '' 'no skip line'
    $env:HOOK_RC = '7'
    Eq (Invoke-Hook).Rc 7 'failing chain'
}
Test 'a different push started inside a check is checked too' {
    $env:AGHUB_PRE_PUSH_RUN = 'another-push'
    Set-GlobalHooksPath $globalHooks
    Eq (Invoke-Hook).Rc 0 'exit'
    Eq (Get-Seen) "global: $call`n$refs" 'the check ran'
}
Test 'the global core.hooksPath is resolved as git does: ~, relative to the working tree, from an included file' {
    Write-Text (Join-Path $userHome 'my hooks/pre-push') $recorder.Replace('NAME', 'tilde')
    Write-Text (Join-Path $repo 'rel hooks/pre-push') $recorder.Replace('NAME', 'relative')
    Set-GlobalHooksPath '~/my hooks'
    Eq (Invoke-Hook).Rc 0 'tilde exit'
    Set-GlobalHooksPath 'rel hooks'
    Eq (Invoke-Hook).Rc 0 'relative exit'
    $extra = Join-Path $temp 'extra.gitconfig'
    Write-Text $extra "[core]`n`thooksPath = `"$(ConvertTo-GitPath $globalHooks)`"`n"
    [IO.File]::WriteAllText($globalConfig, "[include]`n`tpath = `"$(ConvertTo-GitPath $extra)`"`n")
    Eq (Invoke-Hook).Rc 0 'include exit'
    Eq (Get-Seen) "tilde: $call`n${refs}relative: $call`n${refs}global: $call`n$refs" 'each ran once'
}
# Runs the body with no GIT_CONFIG_GLOBAL and a new home that holds only these files (path under the home = text).
function Invoke-InHome([hashtable]$Files, [scriptblock]$Body) {
    $newHome = Join-Path $temp "home-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
    foreach ($name in $Files.Keys) { Write-Text (Join-Path $newHome $name) $Files[$name] }
    $savedXdg = $env:XDG_CONFIG_HOME
    Remove-Item Env:GIT_CONFIG_GLOBAL, Env:XDG_CONFIG_HOME -ErrorAction SilentlyContinue
    $env:HOME = $newHome
    try { & $Body } finally { $env:HOME = $userHome; $env:GIT_CONFIG_GLOBAL = $globalConfig; $env:XDG_CONFIG_HOME = $savedXdg }
}
function Get-HooksPathText([string]$Path) { "[core]`n`thooksPath = `"$(ConvertTo-GitPath $Path)`"`n" }
function Assert-CheckRan([string]$What, [string]$Name = 'global') {
    [IO.File]::Delete($env:HOOK_SEEN)
    $env:HOOK_RC = '7'
    try { $r = Invoke-Hook } finally { Remove-Item Env:HOOK_RC }
    Eq $r.Rc 7 "$What exit: $($r.Out)"
    Eq (Get-Seen) "$Name`: $call`n$refs" "$What arguments and stdin"
}
function Assert-Refused([string]$What, [string]$Pattern) {
    $r = Invoke-Hook
    True ($r.Rc -ne 0) "$What refused: $($r.Out)"
    True ($r.Out -match $Pattern) "$What message: $($r.Out)"
}
# Every way git finds a global hook.
function Test-GlobalLookup([string]$Via) {
    Test "$Via`: a hooks path only in the XDG file, with and without a home .gitconfig" {
        $xdg = Get-HooksPathText $globalHooks
        Invoke-InHome @{ '.config/git/config' = $xdg; '.gitconfig' = "[user]`n`tname = t`n" } { Assert-CheckRan 'both files' }
        Invoke-InHome @{ '.config/git/config' = $xdg } { Assert-CheckRan 'XDG file alone' }
        Invoke-InHome @{ 'xdg/git/config' = $xdg; '.gitconfig' = '' } {
            $env:XDG_CONFIG_HOME = Join-Path $env:HOME 'xdg'
            Assert-CheckRan 'XDG_CONFIG_HOME'
        }
    }
    Test "$Via`: a hooks path behind an include conditional on the remote" {
        $extra = Join-Path $temp 'conditional.gitconfig'
        Write-Text $extra (Get-HooksPathText $globalHooks)
        $null = git -C $repo config remote.origin.url 'https://example.invalid/remote.git'
        try {
            [IO.File]::WriteAllText($globalConfig, "[includeIf `"hasconfig:remote.*.url:https://example.invalid/**`"]`n`tpath = `"$(ConvertTo-GitPath $extra)`"`n")
            Assert-CheckRan 'hasconfig'
        }
        finally { $null = git -C $repo config --unset remote.origin.url }
    }
    Test "$Via`: a hooks path in the system file, and the user's own value wins over it" {
        $system = Join-Path $temp 'system.gitconfig'
        Write-Text $system (Get-HooksPathText $globalHooks)
        $env:GIT_CONFIG_SYSTEM = $system; Remove-Item Env:GIT_CONFIG_NOSYSTEM
        try {
            Assert-CheckRan 'system'
            $own = Join-Path $temp 'own hooks'
            Write-Text (Join-Path $own 'pre-push') $recorder.Replace('NAME', 'own')
            Set-GlobalHooksPath $own
            Assert-CheckRan 'global over system' 'own'
        }
        finally { Remove-Item Env:GIT_CONFIG_SYSTEM; $env:GIT_CONFIG_NOSYSTEM = '1' }
    }
    Test "$Via`: a hooks path of the command or worktree scope does not hide the global one" {
        Set-GlobalHooksPath $globalHooks
        $local = git -C $repo config --local --get core.hooksPath
        $env:GIT_CONFIG_COUNT = '1'; $env:GIT_CONFIG_KEY_0 = 'core.hooksPath'; $env:GIT_CONFIG_VALUE_0 = $local
        try { Assert-CheckRan 'command scope' } finally { Remove-Item Env:GIT_CONFIG_COUNT, Env:GIT_CONFIG_KEY_0, Env:GIT_CONFIG_VALUE_0 }
        $worktreeFile = Join-Path $repo '.git/config.worktree'
        $null = git -C $repo config extensions.worktreeConfig true
        Write-Text $worktreeFile (Get-HooksPathText $local)
        try { Assert-CheckRan 'worktree scope' }
        finally { Remove-Item -LiteralPath $worktreeFile; $null = git -C $repo config --unset extensions.worktreeConfig }
    }
    Test "$Via`: blanks inside a hooks path are kept" {
        # Windows file names cannot hold a tab.
        foreach ($name in @(' two  blanks') + @(if (-not $IsWindows) { "a`ttab" })) {
            Write-Text (Join-Path $repo "rel/$name/pre-push") $recorder.Replace('NAME', 'blanks')
            Set-GlobalHooksPath "rel/$name"
            Assert-CheckRan $name 'blanks'
        }
    }
    Test "$Via`: a hooks path git cannot read refuses the push" {
        foreach ($text in "[core]`n`thooksPath = ~no-such-user/hooks`n", "[core]`n`thooksPath`n", "[broken`n") {
            [IO.File]::WriteAllText($globalConfig, $text)
            Assert-Refused $text 'refused|fatal|error'
        }
    }
    Test "$Via`: a global hook that is empty or cannot start refuses the push" {
        foreach ($text in '', "#!/no/such/interpreter`nexit 0`n") {
            $dir = Join-Path $temp "broken-$($text.Length)"
            Write-Text (Join-Path $dir 'pre-push') $text
            Set-GlobalHooksPath $dir
            Assert-Refused 'broken hook' 'pre-push'
        }
    }
    Test "$Via`: a global hooks path that leads to a copy of this hook or to a dispatcher is no check, one skip line" {
        foreach ($source in $hookSrc, $forwardSrc) {
            $dir = Join-Path $temp "other checkout/$(Split-Path $source -Leaf)"
            Write-Text (Join-Path $dir 'pre-push') ([IO.File]::ReadAllText($source))
            Set-GlobalHooksPath $dir
            $r = Invoke-Hook
            Eq $r.Rc 0 "exit for $source`: $($r.Out)"
            Eq $r.Lines.Count 1 "one line for $source`: $($r.Out)"
            True ($r.Out -match 'skipped') "skip line: $($r.Out)"
        }
    }
}
Test-GlobalLookup 'hook'
Test 'a configured script that is this hook, a copy of it or a dispatcher refuses the push' {
    Set-GlobalHooksPath $globalHooks
    $copy = Join-Path $temp 'copy/pre-push'; $dispatcher = Join-Path $temp 'copy/dispatcher/pre-push'
    Write-Text $copy ([IO.File]::ReadAllText($hookSrc))
    Write-Text $dispatcher ([IO.File]::ReadAllText($forwardSrc))
    foreach ($path in 'tools/githooks/pre-push', $copy, $dispatcher) {
        Set-Script (ConvertTo-GitPath $path)
        Assert-Refused $path 'aghub\.prePushScript.*refused'
    }
    Eq (Get-Seen) '' 'nothing ran'
}

Test 'the hooks hold no absolute path of a machine' {
    foreach ($file in $hookSrc, $forwardSrc) { True ([IO.File]::ReadAllText($file) -notmatch '(?i)\b[a-z]:[\\/]|/users/|/home/') "no user path in $file" }
}

# From here on the dispatcher is installed; after its first test the checkout has no tools/githooks/pre-push.
$dispatchDir = Join-Path $repo '.git/hooks-dispatch'
foreach ($name in 'pre-push', 'post-commit') { Write-Text (Join-Path $dispatchDir $name) ([IO.File]::ReadAllText($forwardSrc)) }
$null = git -C $repo config core.hooksPath (ConvertTo-GitPath $dispatchDir)
Test 'dispatcher: a checkout with the hook runs it' {
    Set-GlobalHooksPath $globalHooks
    Set-Script (ConvertTo-GitPath $script)
    Assert-CheckRan 'configured script' 'script'
}
Remove-Item -LiteralPath (Join-Path $repo 'tools/githooks/pre-push')
Test-GlobalLookup 'dispatcher, no hook in the checkout'
Test 'dispatcher, no hook in the checkout: one skip line without a global hook, silence for the other hook names' {
    $r = Invoke-Hook
    Eq $r.Rc 0 "exit: $($r.Out)"
    Eq $r.Lines.Count 1 "one line: $($r.Out)"
    True ($r.Out -match 'skipped') "skip line: $($r.Out)"
    Set-GlobalHooksPath $globalHooks
    $out = @(git -C $repo hook run post-commit 2>&1)
    Eq $LASTEXITCODE 0 'post-commit exit'
    Eq $out.Count 0 "post-commit output: $out"
}
Test 'dispatcher, no hook in the checkout: a configured script, readable or not, refuses the push with one line' {
    $message = 'aghub\.prePushScript.*no tools/githooks/pre-push.*push from a branch that has it'
    foreach ($value in (ConvertTo-GitPath $script), '') {
        Set-GlobalHooksPath $globalHooks
        Set-Script $value
        $r = Invoke-Hook
        True ($r.Rc -ne 0) "refused for '$value': $($r.Out)"
        Eq $r.Lines.Count 1 "one line for '$value': $($r.Out)"
        True ($r.Out -match $message) "message: $($r.Out)"
    }
    # git runs no hook when it cannot read its configuration: the alias starts the dispatcher, which alone sees the broken file.
    $broken = Join-Path $temp 'broken.gitconfig'
    Write-Text $broken "[broken`n"
    $out = @(git -C $repo -c "alias.dispatch=!GIT_CONFIG_GLOBAL='$(ConvertTo-GitPath $broken)' .git/hooks-dispatch/pre-push" dispatch origin url 2>&1 | ForEach-Object { "$_" })
    True ($LASTEXITCODE -ne 0) "unreadable refused: $out"
    True (($out -join "`n") -match $message) "unreadable message: $out"
    Eq (Get-Seen) '' 'nothing ran'
}
Test 'dispatcher, no hook in the checkout: stdin reaches the global hook unchanged' {
    Set-GlobalHooksPath $globalHooks
    foreach ($text in '', 'a b c d', "a b c d`n`n") {
        [IO.File]::Delete($env:HOOK_SEEN)
        Eq (Invoke-Hook $text).Rc 0 'exit'
        Eq (Get-Seen) "global: $call`n$text" 'stdin'
    }
}
Test 'dispatcher, no hook in the checkout: a push from a linked worktree or from inside .git is checked' {
    Set-GlobalHooksPath $globalHooks
    $env:HOOK_RC = '7'
    $worktree = Join-Path $temp 'linked'
    $null = git -C $repo worktree add -q --detach $worktree 2>&1
    foreach ($dir in $worktree, (Join-Path $repo '.git')) {
        [IO.File]::Delete($env:HOOK_SEEN)
        $null = git -C $dir push -q $remote main:refs/heads/other 2>&1
        True ($LASTEXITCODE -ne 0) "push refused in $dir"
        True ((Get-Seen) -like 'global: *refs/heads/main * refs/heads/other *') "the global hook ran in ${dir}: $(Get-Seen)"
    }
}
Test 'dispatcher, no hook in the checkout: a global hook that chains back runs once, and its exit code still counts' {
    $chain = Join-Path $temp 'chain back'
    # The line count ends an endless loop.
    Write-Text (Join-Path $chain 'pre-push') "#!/bin/sh`necho chain >>`"`$HOOK_SEEN`"`n[ `$(wc -l <`"`$HOOK_SEEN`") -lt 5 ] || exit 8`n.git/hooks-dispatch/pre-push `"`$@`" || exit 9`nexit `${HOOK_RC:-0}`n"
    Set-GlobalHooksPath $chain
    $r = Invoke-Hook
    Eq $r.Rc 0 "exit: $($r.Out)"
    Eq (Get-Seen) "chain`n" 'one run'
    Eq $r.Out '' 'no skip line'
    $env:HOOK_RC = '7'
    Eq (Invoke-Hook).Rc 7 'failing chain'
}

Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
[Console]::Out.WriteLine("$passed passed, $($failed.Count) failed")
exit $(if ($failed.Count) { 1 } else { 0 })
