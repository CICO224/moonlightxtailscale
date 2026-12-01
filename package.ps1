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

Remove-Item -Recurse -Force $stage, $zip, "$zip.sha256" -ErrorAction SilentlyContinue
# Native runtime DLLs ship next to the exe instead of being unpacked into %TEMP% at runtime.
& $dotnet publish $proj -c Release -r "win-$Arch" --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:Version=$Version -o $stage --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

Copy-Item (Join-Path $PSScriptRoot 'setup.ps1') $stage
Set-Content -Path (Join-Path $stage 'Install.cmd') -Encoding ascii -Value @'
@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup.ps1"
if errorlevel 1 pause
'@

Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path "$zip.sha256" -Encoding ascii -Value "$hash  $(Split-Path $zip -Leaf)"
$mb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Created $zip ($mb MB)" -ForegroundColor Green
Write-Host "SHA-256 $hash"
