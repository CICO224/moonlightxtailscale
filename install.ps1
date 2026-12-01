# Builds Moonlight x Tailscale from source and installs it on this PC (needs the .NET 10 SDK).
#   powershell -ExecutionPolicy Bypass -File .\install.ps1
param([switch]$NoLaunch)
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'tools\find-dotnet.ps1')
$dotnet = Find-DotnetSdk

$proj = Join-Path $PSScriptRoot 'src\MoonlightTailscale\MoonlightTailscale.csproj'
$out = Join-Path $PSScriptRoot 'artifacts\local'

Get-Process MoonlightTailscale -ErrorAction SilentlyContinue | Stop-Process -Force
& $dotnet publish $proj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $out --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

& (Join-Path $PSScriptRoot 'setup.ps1') -Source $out -NoLaunch:$NoLaunch
