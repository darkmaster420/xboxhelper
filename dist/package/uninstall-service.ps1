param(
    [string]$ServiceName = "XboxHelperService",
    [string]$InstallRoot = "$env:ProgramFiles\XboxHelper",
    [switch]$RemoveFiles
)

$ErrorActionPreference = "Stop"

function Assert-Admin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "This uninstaller must be run as Administrator."
    }
}

Assert-Admin

$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if (-not $service) {
    Write-Host "Service '$ServiceName' is not installed."
    exit 0
}

if ($service.Status -ne "Stopped") {
    Stop-Service -Name $ServiceName -Force
}

sc.exe delete $ServiceName | Out-Null
Write-Host "Uninstalled service '$ServiceName'."

if ($RemoveFiles -and (Test-Path $InstallRoot)) {
    Remove-Item -Path $InstallRoot -Recurse -Force
    Write-Host "Removed installed files at '$InstallRoot'."
}
