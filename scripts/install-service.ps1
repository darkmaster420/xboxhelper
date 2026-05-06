param(
    [string]$ServiceName = "XboxHelperService",
    [string]$PublishDir = ".\publish",
    [string]$ExeName = "XboxHelper.Service.exe"
)

$ErrorActionPreference = "Stop"

$exePath = Join-Path (Resolve-Path $PublishDir) $ExeName
if (-not (Test-Path $exePath)) {
    throw "Executable not found at $exePath. Run 'dotnet publish -c Release -o ./publish src/XboxHelper.Service' first."
}

if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
    Write-Host "Service '$ServiceName' already exists. Restarting it."
    Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
    Set-Service -Name $ServiceName -StartupType Automatic
    Start-Service -Name $ServiceName
    exit 0
}

New-Service -Name $ServiceName -BinaryPathName "`"$exePath`"" -DisplayName $ServiceName -StartupType Automatic
Start-Service -Name $ServiceName

Write-Host "Installed and started service '$ServiceName'."
