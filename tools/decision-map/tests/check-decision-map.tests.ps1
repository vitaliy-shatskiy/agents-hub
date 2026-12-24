#requires -Version 7
<#
.SYNOPSIS
Tests of tools\decision-map\check-decision-map.ps1 on the fixture spec and map (tests\fixtures): each case copies them
into a temp directory, changes one thing and runs the script as a child process. Touches nothing outside that directory.

  pwsh -File tools\decision-map\tests\check-decision-map.tests.ps1 [-Script <a copy of check-decision-map.ps1, for a mutant>]

Exit: 0 every test passed, 1 a test failed, 2 the tests could not run.
#>
[CmdletBinding()]
param([string]$Script)
$ErrorActionPreference = 'Stop'
try {
    $fixtures = Join-Path $PSScriptRoot 'fixtures'
    $checker = if ($Script) { (Resolve-Path -LiteralPath $Script).Path } else { Join-Path (Split-Path $PSScriptRoot -Parent) 'check-decision-map.ps1' }
    if (-not (Test-Path -LiteralPath $checker -PathType Leaf)) { throw "checker not found: $checker" }
    if (-not (Test-Path -LiteralPath (Join-Path $fixtures 'spec.md'))) { throw "fixtures not found: $fixtures" }
    $temp = Join-Path ([IO.Path]::GetTempPath()) "aghub-decision-map-tests-$([Guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $temp | Out-Null
}
catch {
    Write-Host "could not run: $($_.Exception.Message)"
    exit 2
}

$failed = [Collections.Generic.List[string]]::new()
$passed = 0
function Test([string]$Name, [scriptblock]$Body) {
    try { & $Body; $script:passed++ }
    catch {
        $failed.Add($Name)
        $why = "$($_.Exception.Message)"
        Write-Host "FAIL $Name`n     $($why.Substring(0, [Math]::Min(600, $why.Length))) (line $($_.InvocationInfo.ScriptLineNumber))"
    }
}
function Eq($Actual, $Expected, [string]$What) {
    if ("$Actual" -cne "$Expected") { throw "$What`: expected '$Expected', got '$Actual'" }
}
function True($Condition, [string]$What) { if (-not $Condition) { throw "not true: $What" } }

function New-Case {
    $dir = Join-Path $temp ([Guid]::NewGuid().ToString('N'))
    Copy-Item -LiteralPath $fixtures -Destination $dir -Recurse
    return $dir
}
function Invoke-Check([string]$Dir, [string]$Spec = 'spec.md', [string]$Map = 'decision-map.md', [string[]]$Extra = @()) {
    $out = & pwsh -NoProfile -File $checker -Spec (Join-Path $Dir $Spec) -Map (Join-Path $Dir $Map) -Root $Dir @Extra 2>&1
    return [pscustomobject]@{ Exit = $LASTEXITCODE; Lines = @($out | ForEach-Object { "$_" }) }
}
function Edit-File([string]$Path, [scriptblock]$Change) {
    $text = [IO.File]::ReadAllText($Path)
    [IO.File]::WriteAllText($Path, (& $Change $text))
}

Test 'the fixture as is: every item mapped, exit 0, counts by kind' {
    $r = Invoke-Check (New-Case)
    Eq $r.Exit 0 'exit'
    Eq $r.Lines[-1] 'decision-map: 3 decisions; 3 rows: task 1, built 1, n/a 1, unknown 0; unmapped 0, orphan 0, other 0' 'summary'
    Eq $r.Lines.Count 1 'only the summary line'
}
Test 'a new decision with no row is unmapped: exit 1, one line naming it' {
    $d = New-Case
    Edit-File (Join-Path $d 'spec.md') { param($t) $t.Replace("3. Third decision, built.`n", "3. Third decision, built.`n4. Fourth decision, new.`n") }
    $r = Invoke-Check $d
    Eq $r.Exit 1 'exit'
    Eq (@($r.Lines | Where-Object { $_ -like 'unmapped:*' }) -join ' | ') 'unmapped: D4 spec.md:16 Fourth decision, new.' 'unmapped line'
}
Test 'a row whose key names no item is an orphan: exit 1' {
    $d = New-Case
    Edit-File (Join-Path $d 'decision-map.md') { param($t) $t + "| D9 | n/a: removed from the spec | gone |`n" }
    $r = Invoke-Check $d
    Eq $r.Exit 1 'exit'
    Eq (@($r.Lines | Where-Object { $_ -like 'orphan:*' }) -join ' | ') 'orphan: D9 (map line 8)' 'orphan line'
    Eq (@($r.Lines | Where-Object { $_ -like 'unmapped:*' }).Count) 0 'nothing unmapped'
}
Test 'a row whose key is no decision key is an orphan: exit 1' {
    $d = New-Case
    Edit-File (Join-Path $d 'decision-map.md') { param($t) $t + "| notes.md#36fe03c3a51b | n/a: not a decision | |`n" }
    $r = Invoke-Check $d
    Eq $r.Exit 1 'exit'
    True ($r.Lines -contains 'orphan: notes.md#36fe03c3a51b (map line 8)') 'orphan line'
}
Test 'a removed decision leaves its row an orphan' {
    $d = New-Case
    Edit-File (Join-Path $d 'spec.md') { param($t) $t.Replace("3. Third decision, built.`n", '') }
    $r = Invoke-Check $d
    Eq $r.Exit 1 'exit'
    Eq (@($r.Lines | Where-Object { $_ -like 'orphan:*' }) -join ' | ') 'orphan: D3 (map line 7)' 'orphan line'
}
Test 'a row with a value outside the grammar is reported: exit 1' {
    $d = New-Case
    Edit-File (Join-Path $d 'decision-map.md') { param($t) $t.Replace('| D1 | DM-1 |', '| D1 | maybe later |') }
    $r = Invoke-Check $d
    Eq $r.Exit 1 'exit'
    True ($r.Lines -contains "bad value: D1 'maybe later' (map line 5)") 'bad value line'
}
Test 'a key written twice in the map is reported: exit 1' {
    $d = New-Case
    Edit-File (Join-Path $d 'decision-map.md') { param($t) $t + "| D1 | DM-3 | again |`n" }
    $r = Invoke-Check $d
    Eq $r.Exit 1 'exit'
    True ($r.Lines -contains 'duplicate: D1 (map line 8 and map line 5)') 'duplicate line'
}
Test 'a missing spec or map: exit 2, never a pass' {
    $d = New-Case
    Eq (Invoke-Check $d -Spec 'nope.md').Exit 2 'spec missing'
    Eq (Invoke-Check $d -Map 'nope.md').Exit 2 'map missing'
    True ((Invoke-Check $d -Map 'nope.md').Lines[-1] -like 'decision-map: did not run: map not found:*') 'the reason named'
}
Test 'a spec with no Decisions heading, or none under it, and a map with no table: exit 2' {
    $d = New-Case
    Edit-File (Join-Path $d 'spec.md') { param($t) $t.Replace('## 8. Decisions', '## 8. Choices') }
    Eq (Invoke-Check $d).Exit 2 'no heading'
    $d = New-Case
    Edit-File (Join-Path $d 'spec.md') { param($t) $t -replace '(?m)^\d+\. (First|Second|Third) decision.*\n', '' }
    Eq (Invoke-Check $d).Exit 2 'heading with no decision'
    $d = New-Case
    Edit-File (Join-Path $d 'decision-map.md') { param($t) $t.Replace('| Key | Value | Note |', '| Id | What | Note |') }
    Eq (Invoke-Check $d).Exit 2 'no map table'
}
Test 'a built value names a file that exists and, with a line or a range, has that many lines: else stale, exit 1' {
    $d = New-Case
    $mapPath = Join-Path $d 'decision-map.md'
    foreach ($ok in 'src/Thing.txt:3', 'src/Thing.txt:2-3', 'src/Thing.txt') {
        $d2 = New-Case
        Edit-File (Join-Path $d2 'decision-map.md') { param($t) $t.Replace('src/Thing.txt:1', $ok) }
        Eq (Invoke-Check $d2).Exit 0 "exit for $ok"
    }
    foreach ($bad in 'src/Thing.txt:4', 'src/Thing.txt:2-9', 'src/Thing.txt:0', 'src/Missing.txt:1', '../Thing.txt:1') {
        $d2 = New-Case
        Edit-File (Join-Path $d2 'decision-map.md') { param($t) $t.Replace('src/Thing.txt:1', $bad) }
        $r = Invoke-Check $d2
        Eq $r.Exit 1 "exit for $bad"
        True ($r.Lines -like "stale built: D3 built: $bad (*") "stale line for $bad"
    }
}
Test '-Strict makes the unknown rows problems; without it they pass, and the summary counts them either way' {
    $d = New-Case
    Edit-File (Join-Path $d 'decision-map.md') { param($t) $t.Replace('| n/a: superseded by D3 |', '| n/a: unknown - owner |') }
    $r = Invoke-Check $d
    Eq $r.Exit 0 'default exit'
    True ($r.Lines[-1] -like '*unknown 1;*') 'unknown counted'
    $r = Invoke-Check $d -Extra '-Strict'
    Eq $r.Exit 1 'strict exit'
    True ($r.Lines -contains 'unknown (strict): D2 (map line 6)') 'the unknown row named'
    True ($r.Lines[-1] -like '*unknown 1;*') 'unknown counted in strict too'
    Edit-File (Join-Path $d 'decision-map.md') { param($t) $t.Replace('| n/a: unknown - owner |', '| n/a: owner decided, nothing to build |') }
    Eq (Invoke-Check $d -Extra '-Strict').Exit 0 'strict with no unknown row'
}
Test 'a mistyped parameter, a parameter with no value, a stray argument: exit 2, never 1' {
    $d = New-Case
    $r = Invoke-Check $d -Extra '-Strikt'
    Eq $r.Exit 2 'unknown switch'
    True ($r.Lines[-1] -like 'decision-map: did not run: *-Strikt*') 'the parameter named'
    $out = & pwsh -NoProfile -File $checker -Specc (Join-Path $d 'spec.md') 2>&1
    Eq $LASTEXITCODE 2 'mistyped -Spec'
    $out = & pwsh -NoProfile -File $checker -Spec 2>&1
    Eq $LASTEXITCODE 2 '-Spec with no value'
    $out = & pwsh -NoProfile -File $checker stray 2>&1
    Eq $LASTEXITCODE 2 'positional argument'
}
Test '-List prints every decision with its key and line, and needs no map' {
    $d = New-Case
    $r = Invoke-Check $d -Map 'nope.md' -Extra '-List'
    Eq $r.Exit 0 'exit'
    Eq $r.Lines[0] "D1`tspec.md:13`tFirst decision, tracked by a task." 'first item'
    Eq $r.Lines[-1] 'decision-map: 3 decisions' 'summary'
}
Test 'a second heading holding "Decisions" is not skipped: a different one exits 2 naming it, an exact one is read' {
    $d = New-Case
    Edit-File (Join-Path $d 'spec.md') { param($t) $t + "`n## 10. Decisions, slice 4`n`n4. Fourth, in the new section.`n" }
    $r = Invoke-Check $d
    Eq $r.Exit 2 'exit'
    True ($r.Lines[-1] -like '*did not run*## 10. Decisions, slice 4*spec.md:21*') 'the heading and its line named'
    $d = New-Case
    Edit-File (Join-Path $d 'spec.md') { param($t) $t + "`n## 10. Decisions`n`n4. Fourth, in the second section.`n" }
    $r = Invoke-Check $d
    Eq $r.Exit 1 'exact second heading: read'
    True ($r.Lines -like 'unmapped: D4 spec.md:23 *') 'its decision unmapped'
}
Test 'a numbered item indented inside the Decisions section exits 2 naming its line' {
    $d = New-Case
    Edit-File (Join-Path $d 'spec.md') { param($t) $t.Replace("3. Third decision, built.`n", "3. Third decision, built.`n   4. Indented fourth.`n") }
    $r = Invoke-Check $d
    Eq $r.Exit 2 'exit'
    True ($r.Lines[-1] -like '*did not run*indented*spec.md:16*') 'its line named'
}

Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "decision-map tests: $passed passed, $($failed.Count) failed"
if ($failed.Count -gt 0) { exit 1 }
exit 0
