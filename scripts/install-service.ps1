#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Installs XboxDonglePower as a Windows Service (LocalSystem).

.EXAMPLE
  dotnet publish src/XboxDonglePower -c Release -r win-x64 -o dist/service --self-contained false
  .\install-service.ps1 -PublishedExe ".\dist\service\XboxDonglePower.exe"
#>
param(
    [Parameter(Mandatory = $true)]
    [string] $PublishedExe
)

$PublishedExe = (Resolve-Path -LiteralPath $PublishedExe).Path
if (-not (Test-Path -LiteralPath $PublishedExe)) {
    Write-Error "Executable not found: $PublishedExe"
    exit 1
}

$exeDir = Split-Path -Parent $PublishedExe
$appSettings = Join-Path $exeDir "appsettings.json"

if (-not (Test-Path -LiteralPath $appSettings)) {
    Write-Warning "No appsettings.json beside the exe. Copy src/XboxDonglePower/appsettings.json to: $exeDir"
}

$serviceName = "XboxDonglePower"
$binaryPath = "`"$PublishedExe`" --service"

$existing = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($existing) {
    Write-Host "Stopping and removing existing service $serviceName..."
    if ($existing.Status -ne 'Stopped') { Stop-Service -Name $serviceName -Force }
    sc.exe delete $serviceName | Out-Null
    Start-Sleep -Seconds 2
}

if (-not [System.Diagnostics.EventLog]::SourceExists("XboxDonglePower")) {
    New-EventLog -LogName Application -Source "XboxDonglePower"
}

Write-Host "Creating service..."
New-Service -Name $serviceName `
    -BinaryPathName $binaryPath `
    -DisplayName "Xbox Dongle Power Helper" `
    -StartupType Automatic | Out-Null

sc.exe description $serviceName "Applies USB power tweaks for the Xbox Wireless Adapter and restarts it after system resume. Configure ApplyOnServiceStart / RestartOnResume in appsettings.json beside the exe." | Out-Null

Write-Host "Starting service..."
Start-Service -Name $serviceName
Write-Host "Done. Event Viewer -> Application -> Source XboxDonglePower for logs."
