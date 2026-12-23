param(
    [string]$DataDir = (Join-Path $env:ProgramData 'Cafe'),
    [string]$Account = 'CafeSvc'
)
. (Join-Path $PSScriptRoot '_common.ps1')
$repo = Split-Path $PSScriptRoot -Parent
$service = 'Cafe'
$serviceKey = "HKLM:\SYSTEM\CurrentControlSet\Services\$service"
$identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
$ownerSid = $identity.User.Value
New-LocalUser -Name $Account -Password $password -PasswordNeverExpires -AccountNeverExpires -Description 'Runs the cafe' | Out-Null
$accountSid = (Get-LocalUser -Name $Account).SID.Value
$credential = [pscredential]::new(".\$Account", $password)
New-Item -ItemType Directory -Force -Path $DataDir | Out-Null
& icacls.exe $DataDir /inheritance:r /grant:r "*${accountSid}:(OI)(CI)M" "*${ownerSid}:(OI)(CI)F" /Q | Out-Null
$logs = Join-Path $DataDir 'logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null
& icacls.exe $logs /grant:r "*${accountSid}:(OI)(CI)R" /Q | Out-Null
$bin = Get-Stage (Join-Path $DataDir 'bin')
New-Bin $bin
$exe = Join-Path $bin 'Cafe.Core.exe'
New-Service -Name $service -BinaryPathName "`"$exe`"" -DisplayName 'Cafe' -StartupType Automatic -Credential $credential | Out-Null
& sc.exe failure $service reset= 86400 actions= restart/5000 | Out-Null
$settings = @(
    "Cafe__PipeName=cafe"
    "Cafe__DataPath=$DataDir\cafe.db"
    "Cafe__Token=$Secret"
    "Cafe__ApiKey=$DataDir\api.key"
)
New-ItemProperty -Path $serviceKey -Name Environment -PropertyType MultiString -Value $settings -Force | Out-Null
New-Item -ItemType Directory -Force -Path $Spool | Out-Null