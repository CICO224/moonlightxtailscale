# Creates Desktop and Start Menu shortcuts that open the dashboard without a console window.
$app = Join-Path $PSScriptRoot 'MoonlightTailscale.ps1'
$icon = 'C:\Program Files\Moonlight Game Streaming\Moonlight.exe'
$targets = @(
    (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Moonlight x Tailscale.lnk'),
    (Join-Path ([Environment]::GetFolderPath('Programs')) 'Moonlight x Tailscale.lnk')
)
$shell = New-Object -ComObject WScript.Shell
foreach ($lnkPath in $targets) {
    $lnk = $shell.CreateShortcut($lnkPath)
    $lnk.TargetPath = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
    $lnk.Arguments = "-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$app`""
    $lnk.WorkingDirectory = $PSScriptRoot
    $lnk.WindowStyle = 7
    if (Test-Path $icon) { $lnk.IconLocation = "$icon,0" }
    $lnk.Description = 'Wake your PC and stream with Moonlight over Tailscale'
    $lnk.Save()
    Write-Host "Created $lnkPath"
}
