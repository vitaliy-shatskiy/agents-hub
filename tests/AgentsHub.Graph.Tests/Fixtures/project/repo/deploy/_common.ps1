# Where a build goes: the directory itself when it is free, else a sibling next to it.
function Get-Stage([string]$Dir) {
    if (-not (Test-Path -LiteralPath $Dir)) { return $Dir }
    "$Dir.next"
}

function New-Bin([string]$Target) {
    New-Item -ItemType Directory -Path $Target | Out-Null
    & dotnet publish (Join-Path $Repo 'src\Cafe.Core\Cafe.Core.csproj') -c Release -o $Target --nologo
}