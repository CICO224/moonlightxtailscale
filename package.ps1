# Builds a portable zip you can copy to any Windows 10/11 PC. The exe is self-contained, so the
# other PC needs no .NET install. Output: artifacts\MoonlightTailscale-<arch>.zip
#   powershell -ExecutionPolicy Bypass -File .\package.ps1                 # x64 (most PCs)
#   powershell -ExecutionPolicy Bypass -File .\package.ps1 -Arch arm64     # Snapdragon / ARM laptops
param(
    [ValidateSet('x64', 'arm64')][string]$Arch = 'x64',
    [string]$Version = '1.0.0'
)
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'tools\find-dotnet.ps1')
$dotnet = Find-DotnetSdk

$proj = Join-Path $PSScriptRoot 'src\MoonlightTailscale\MoonlightTailscale.csproj'
$artifacts = Join-Path $PSScriptRoot 'artifacts'
$stage = Join-Path $artifacts "MoonlightTailscale-$Arch"
$zip = "$stage.zip"

Remove-Item -Recurse -Force $stage, $zip -ErrorAction SilentlyContinue
& $dotnet publish $proj -c Release -r "win-$Arch" --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:Version=$Version -o $stage --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

Copy-Item (Join-Path $PSScriptRoot 'setup.ps1') $stage
Set-Content -Path (Join-Path $stage 'Install.cmd') -Encoding ascii -Value @'
@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup.ps1"
if errorlevel 1 pause
'@

Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
$mb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Created $zip ($mb MB)" -ForegroundColor Green
