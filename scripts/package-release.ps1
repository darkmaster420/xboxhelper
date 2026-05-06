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

dotnet publish .\src\XboxHelper.Service `
    -c $Configuration `
    -r $Runtime `
    --self-contained $selfContainedValue `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $OutputDir

Copy-Item .\scripts\install-service.ps1 (Join-Path $OutputDir "install-service.ps1") -Force
Copy-Item .\scripts\uninstall-service.ps1 (Join-Path $OutputDir "uninstall-service.ps1") -Force
Copy-Item .\README.md (Join-Path $OutputDir "README.md") -Force

Write-Host "Package ready at '$((Resolve-Path $OutputDir).Path)'"
