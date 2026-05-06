param(
    [string]$ServiceName = "XboxHelperService",
    [string]$SourceDir = ".\dist\package",
    [string]$InstallRoot = "$env:ProgramFiles\XboxHelper",
    [string]$ExeName = "XboxHelper.Service.exe",
    [switch]$StartAfterInstall = $true
)

$ErrorActionPreference = "Stop"

function Assert-Admin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "This installer must be run as Administrator."
    }
}

Assert-Admin

$resolvedSourceDir = (Resolve-Path $SourceDir).Path
$exePath = Join-Path $resolvedSourceDir $ExeName
if (-not (Test-Path $exePath)) {
    throw "Executable not found at $exePath. Run package script first."
}

$targetDir = Join-Path $InstallRoot "current"
if (-not (Test-Path $targetDir)) {
    New-Item -Path $targetDir -ItemType Directory -Force | Out-Null
}

$existingService = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existingService -and $existingService.Status -ne "Stopped") {
    Stop-Service -Name $ServiceName -Force
}

Copy-Item -Path (Join-Path $resolvedSourceDir "*") -Destination $targetDir -Recurse -Force

$targetExePath = Join-Path $targetDir $ExeName
$binaryPath = "`"$targetExePath`""

if (-not $existingService) {
    New-Service -Name $ServiceName -BinaryPathName $binaryPath -DisplayName "XboxHelper Service" -StartupType Automatic
}
else {
    sc.exe config $ServiceName binPath= $binaryPath start= auto | Out-Null
}

sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null

if ($StartAfterInstall) {
    Start-Service -Name $ServiceName
}

Write-Host "Installed service '$ServiceName' to '$targetDir'."
