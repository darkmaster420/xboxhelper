param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$OutputDir = ".\dist\package",
    [switch]$SelfContained = $true
)

$ErrorActionPreference = "Stop"

if (Test-Path $OutputDir) {
    Remove-Item -Path $OutputDir -Recurse -Force
}
New-Item -Path $OutputDir -ItemType Directory -Force | Out-Null

$selfContainedValue = if ($SelfContained) { "true" } else { "false" }

dotnet restore .\src\XboxHelper.Service `
    -r $Runtime `
    -p:SelfContained=$selfContainedValue

if ($LASTEXITCODE -ne 0) {
    throw "dotnet restore failed with exit code $LASTEXITCODE."
}

dotnet publish .\src\XboxHelper.Service `
    -c $Configuration `
    -f net10.0-windows `
    -r $Runtime `
    --self-contained $selfContainedValue `
    --no-restore `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $OutputDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

Copy-Item .\scripts\install-service.ps1 (Join-Path $OutputDir "install-service.ps1") -Force
Copy-Item .\scripts\uninstall-service.ps1 (Join-Path $OutputDir "uninstall-service.ps1") -Force
Copy-Item .\README.md (Join-Path $OutputDir "README.md") -Force

Write-Host "Package ready at '$((Resolve-Path $OutputDir).Path)'"
