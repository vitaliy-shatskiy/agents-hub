#requires -Version 7
<#
.SYNOPSIS
Every decision of the spec has a row in the decision map: a hub task, a built marker or n/a.

  pwsh -File tools\decision-map\check-decision-map.ps1 [-Spec <spec.md>] [-Map <map.md>] [-Root <repo root>] [-List] [-Strict]

A decision = a numbered line `<n>. ` under the spec's `## ... Decisions` heading (up to the next `## `); key `D<n>`.
Map rows: a markdown table whose header starts `| Key | Value |`; one row per key; Value is one of
  `<KEY>-<n>` (a hub task) · `built: <file>[:<line>[-<line>]]` (path relative to -Root, default the repo root; the file must
  exist and, with a line or range, have that many lines, else `stale built`) · `n/a: <reason>` (`n/a: unknown - owner` = not placed
  yet; with -Strict each is a problem; the summary always prints how many there are).
-List prints every decision (key, where, text) and checks nothing.

Exit: 0 every decision mapped and every row names a decision · 1 problems, one per line (unmapped, orphan, duplicate, bad value) ·
2 did not run (a bad parameter, a file missing, no decision heading or no decision under it, another heading holding
"Decisions", an indented numbered item in the section, no map table) - never a pass.
#>
# Parameters are read from $args, not a param() block: a mistyped parameter fails binding before any code and exits 1, not 2.
$ErrorActionPreference = 'Stop'
$Spec = $null; $Map = $null; $RootArg = $null; $List = $false; $Strict = $false
try {
    for ($a = 0; $a -lt $args.Count; $a++) {
        $name = "$($args[$a])"
        switch -Regex ($name) {
            '^-(Spec|Map|Root)$' {
                if ($a + 1 -ge $args.Count) { throw "parameter $name has no value" }
                Set-Variable -Name ($Matches[1] -replace '^Root$', 'RootArg') -Value "$($args[++$a])"
            }
            '^-List$' { $List = $true }
            '^-Strict$' { $Strict = $true }
            default { throw "unknown parameter or argument: $name" }
        }
    }
}
catch { Write-Output "decision-map: did not run: $($_.Exception.Message)"; exit 2 }

$ValuePatterns = [ordered]@{
    task    = '^[A-Z][A-Z0-9]{1,9}-\d+$'
    unknown = '^n/a: unknown - owner$'
    na      = '^n/a: \S'
    built   = '^built: \S'
}

function Get-Excerpt([string]$Text) { $t = ($Text.Trim() -replace '\s+', ' '); if ($t.Length -gt 90) { $t.Substring(0, 90) + '...' } else { $t } }

# Returns null when the cited file and lines exist, else the reason.
function Test-Built([string]$Value, [string]$Root) {
    $m = [regex]::Match($Value, '^built: (.+?)(?::(\d+)(?:-(\d+))?)?$')
    if (-not $m.Success) { return 'not file[:line[-line]]' }
    $rel = $m.Groups[1].Value.Trim()
    $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    if ([IO.Path]::IsPathRooted($rel)) { return 'path is not relative to the repo root' }
    $full = [IO.Path]::GetFullPath((Join-Path $rootFull $rel))
    if (-not $full.StartsWith($rootFull + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { return 'path leaves the repo root' }
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { return 'file not found' }
    if (-not $m.Groups[2].Success) { return $null }
    $from = [int]$m.Groups[2].Value
    $to = if ($m.Groups[3].Success) { [int]$m.Groups[3].Value } else { $from }
    if ($from -lt 1 -or $to -lt $from) { return 'line range invalid' }
    $count = [IO.File]::ReadAllLines($full).Count
    if ($to -gt $count) { return "file has $count lines" }
    return $null
}

try {
    $root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
    if ($RootArg) { $root = $RootArg }
    if (-not (Test-Path -LiteralPath $root -PathType Container)) { Write-Output "decision-map: did not run: root not found: $root"; exit 2 }
    if (-not $Spec) { $Spec = Join-Path $root 'docs\spec.md' }
    if (-not $Map) { $Map = Join-Path $root 'docs\decision-map.md' }
    if (-not (Test-Path -LiteralPath $Spec -PathType Leaf)) { Write-Output "decision-map: did not run: spec not found: $Spec"; exit 2 }
    if (-not $List -and -not (Test-Path -LiteralPath $Map -PathType Leaf)) { Write-Output "decision-map: did not run: map not found: $Map"; exit 2 }

    $problems = [Collections.Generic.List[string]]::new()
    $items = [ordered]@{}

    $specName = Split-Path $Spec -Leaf
    $lines = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $Spec).Path)
    $on = $false; $seenHeading = $false
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $ln = $lines[$i]
        if ($ln -match '^(#{1,6})\s') {
            $level = $Matches[1].Length
            if ($ln -match '^##\s+(\d+\.\s+)?Decisions\s*$') { $on = $true; $seenHeading = $true; continue }
            # A decisions section under another heading would be skipped silently: refuse to run instead.
            if ($ln -cmatch '\bDecisions\b' -and -not ($on -and $level -ge 3)) { Write-Output "decision-map: did not run: a heading other than '## [n.] Decisions' holds 'Decisions': '$($ln.Trim())' ($specName`:$($i + 1)); rename it or teach the checker to read it"; exit 2 }
            if ($level -le 2) { $on = $false }
            continue
        }
        if (-not $on) { continue }
        if ($ln -match '^\s+\d+[.)]\s') { Write-Output "decision-map: did not run: an indented numbered item inside the Decisions section is not read: '$(Get-Excerpt $ln)' ($specName`:$($i + 1)); flatten it or teach the checker to read it"; exit 2 }
        $m = [regex]::Match($ln, '^(\d+)\.\s+(.*)$')
        if (-not $m.Success) { continue }
        $key = "D$($m.Groups[1].Value)"
        if ($items.Contains($key)) { $problems.Add("duplicate decision: $key ($specName lines $($items[$key].Line) and $($i + 1))"); continue }
        $items[$key] = [pscustomobject]@{ Key = $key; Where = "${specName}:$($i + 1)"; Line = $i + 1; Text = $m.Groups[2].Value }
    }
    if (-not $seenHeading) { Write-Output "decision-map: did not run: no '## Decisions' heading in $Spec"; exit 2 }
    $decisionCount = $items.Count
    if ($decisionCount -eq 0) { Write-Output "decision-map: did not run: no numbered decision under the Decisions heading of $Spec"; exit 2 }

    if ($List) {
        foreach ($it in $items.Values) { Write-Output "$($it.Key)`t$($it.Where)`t$(Get-Excerpt $it.Text)" }
        Write-Output "decision-map: $decisionCount decisions"
        exit 0
    }

    $rows = [ordered]@{}
    $counts = [ordered]@{ task = 0; built = 0; na = 0; unknown = 0 }
    $mapLines = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $Map).Path)
    $inTable = $false
    for ($i = 0; $i -lt $mapLines.Count; $i++) {
        $ln = $mapLines[$i].Trim()
        if (-not $inTable) { if ($ln -match '^\|\s*Key\s*\|\s*Value\s*\|') { $inTable = $true }; continue }
        if (-not $ln.StartsWith('|')) { continue }
        if ($ln -match '^\|[\s:|-]+\|$') { continue }
        $cells = $ln.Trim('|').Split('|')
        $key = $cells[0].Trim()
        $value = if ($cells.Count -gt 1) { $cells[1].Trim() } else { '' }
        $at = "map line $($i + 1)"
        if ($rows.Contains($key)) { $problems.Add("duplicate: $key ($at and map line $($rows[$key].Line))"); continue }
        $rows[$key] = [pscustomobject]@{ Value = $value; Line = $i + 1 }
        $kind = $null
        foreach ($k in $ValuePatterns.Keys) { if ($value -cmatch $ValuePatterns[$k]) { $kind = $k; break } }
        if (-not $kind) { $problems.Add("bad value: $key '$value' ($at)") } else { $counts[$kind]++ }
        if ($kind -eq 'built') {
            $stale = Test-Built $value $root
            if ($stale) { $problems.Add("stale built: $key $value ($stale)") }
        }
        if ($kind -eq 'unknown' -and $Strict) { $problems.Add("unknown (strict): $key ($at)") }
        if (-not $items.Contains($key)) { $problems.Add("orphan: $key ($at)") }
    }
    if (-not $inTable) { Write-Output "decision-map: did not run: no '| Key | Value |' table in $Map"; exit 2 }
    foreach ($it in $items.Values) {
        if (-not $rows.Contains($it.Key)) { $problems.Add("unmapped: $($it.Key) $($it.Where) $(Get-Excerpt $it.Text)") }
    }

    $problems | ForEach-Object { Write-Output $_ }
    $unmapped = @($problems | Where-Object { $_.StartsWith('unmapped:') }).Count
    $orphan = @($problems | Where-Object { $_.StartsWith('orphan:') }).Count
    Write-Output ("decision-map: $decisionCount decisions; $($rows.Count) rows: task $($counts.task), built $($counts.built), " +
        "n/a $($counts.na), unknown $($counts.unknown); unmapped $unmapped, orphan $orphan, other $($problems.Count - $unmapped - $orphan)")
    if ($problems.Count -gt 0) { exit 1 }
    exit 0
}
catch {
    Write-Output "decision-map: did not run: $($_.Exception.Message)"
    exit 2
}
