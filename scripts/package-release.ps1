#Requires -Version 5.1
$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path $PSScriptRoot -Parent
if (-not (Test-Path (Join-Path $RepoRoot 'XboxHelper.sln'))) {
    throw "Run from repo scripts folder (XboxHelper.sln not found under $RepoRoot)."
}

$Project = Join-Path $RepoRoot 'src\XboxDonglePower\XboxDonglePower.csproj'
$OutDir = Join-Path $RepoRoot 'dist\release\win-x64'

Write-Host "Publishing self-contained single-file -> $OutDir"

dotnet publish $Project -c Release -r win-x64 -o $OutDir `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=embedded `
    -p:StripSymbols=true

$exe = Join-Path $OutDir 'XboxDonglePower.exe'
if (-not (Test-Path $exe)) {
    throw "Publish failed: $exe missing"
}

Write-Host ""
Write-Host "Built: $exe"
$len = (Get-Item $exe).Length / 1MB
Write-Host ("Size: {0:N1} MB" -f $len)
Write-Host ""
Write-Host "Ship this one file. User (elevated):"
Write-Host "  .\XboxDonglePower.exe --install-service"
Write-Host "Remove:"
Write-Host "  .\XboxDonglePower.exe --uninstall-service --purge"
