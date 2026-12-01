# Builds Moonlight x Tailscale and installs it for the current user (no admin needed).
#   powershell -ExecutionPolicy Bypass -File .\install.ps1
param([switch]$NoLaunch)
$ErrorActionPreference = 'Stop'

$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet-sdk\dotnet.exe'
if (-not (Test-Path $dotnet)) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd -and (& $cmd.Source --list-sdks)) { $dotnet = $cmd.Source }
    else { throw '.NET SDK not found. Install it from https://dot.net or run dotnet-install.ps1 -Channel 10.0.' }
}

$proj = Join-Path $PSScriptRoot 'src\MoonlightTailscale\MoonlightTailscale.csproj'
$dest = Join-Path $env:LOCALAPPDATA 'Programs\MoonlightTailscale'
$exe = Join-Path $dest 'MoonlightTailscale.exe'

# Stop a running copy so files can be replaced.
Get-Process MoonlightTailscale -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

& $dotnet publish $proj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $dest --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

# Shortcuts (Start Menu + Desktop), replacing the old PowerShell-script ones.
$shell = New-Object -ComObject WScript.Shell
foreach ($dir in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) {
    $lnk = $shell.CreateShortcut((Join-Path $dir 'Moonlight x Tailscale.lnk'))
    $lnk.TargetPath = $exe
    $lnk.Arguments = ''
    $lnk.WorkingDirectory = $dest
    $lnk.IconLocation = "$exe,0"
    $lnk.WindowStyle = 1
    $lnk.Description = 'Wake your PC and stream with Moonlight over Tailscale'
    $lnk.Save()
}

# Keep an existing "Start with Windows" entry pointing at the installed exe.
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (Get-ItemProperty $run -Name MoonlightTailscale -ErrorAction SilentlyContinue) {
    Set-ItemProperty $run -Name MoonlightTailscale -Value "`"$exe`" --tray"
}

Write-Host "Installed to $dest" -ForegroundColor Green
if (-not $NoLaunch) { Start-Process $exe }
