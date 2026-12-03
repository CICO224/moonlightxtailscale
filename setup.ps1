# Installs Moonlight x Tailscale for the current user from a folder that contains MoonlightTailscale.exe.
# Used by install.ps1 (build from source) and by the packaged zip (Install.cmd). No admin rights needed.
param(
    [string]$Source = $PSScriptRoot,
    [switch]$NoLaunch
)
$ErrorActionPreference = 'Stop'

$srcExe = Join-Path $Source 'MoonlightTailscale.exe'
if (-not (Test-Path $srcExe)) { throw "MoonlightTailscale.exe not found in $Source" }

$dest = Join-Path $env:LOCALAPPDATA 'Programs\MoonlightTailscale'
$exe = Join-Path $dest 'MoonlightTailscale.exe'

# Stop a running copy so the files can be replaced.
# Windows keeps the .exe locked for a moment after the process ends, so wait for it to exit fully.
Get-Process MoonlightTailscale -ErrorAction SilentlyContinue | ForEach-Object {
    try { $_.Kill() } catch { }
    [void]$_.WaitForExit(10000)
}

New-Item -ItemType Directory -Force $dest | Out-Null
if ((Resolve-Path $Source).Path -ne (Resolve-Path $dest).Path) {
    $files = Get-ChildItem $Source -File | Where-Object { $_.Extension -in '.exe', '.dll', '.json', '.pdb' }
    for ($try = 1; ; $try++) {
        try { $files | Copy-Item -Destination $dest -Force -ErrorAction Stop; break }
        catch {
            if ($try -ge 20) { throw }   # still locked after ~10 seconds
            Start-Sleep -Milliseconds 500
        }
    }
}

# Start Menu + Desktop shortcuts.
$shell = New-Object -ComObject WScript.Shell
foreach ($dir in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) {
    $lnk = $shell.CreateShortcut((Join-Path $dir 'Moonlight x Tailscale.lnk'))
    $lnk.TargetPath = $exe
    $lnk.Arguments = ''
    $lnk.WorkingDirectory = $dest
    $lnk.IconLocation = "$exe,0"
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
