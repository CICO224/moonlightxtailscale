#requires -Version 5.1
# Moonlight x Tailscale - one-click Wake + Stream dashboard.
# Run with: powershell -STA -ExecutionPolicy Bypass -File MoonlightTailscale.ps1

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$ErrorActionPreference = 'Continue'

$global:App = @{
    Root         = $PSScriptRoot
    ConfigPath   = Join-Path $PSScriptRoot 'config.json'
    Config       = $null
    Status       = $null
    Cards        = @{}
    Pending      = @{}
    Jobs         = New-Object System.Collections.ArrayList
    Checking     = $false
    TailscaleExe = $null
    Window       = $null
}

# ---------------------------------------------------------------- helpers

function New-Brush([string]$hex) {
    return (New-Object System.Windows.Media.BrushConverter).ConvertFromString($hex)
}

$global:Colors = @{
    Green  = '#4CAF50'
    Red    = '#EF5350'
    Amber  = '#FFB300'
    Gray   = '#9E9E9E'
    Blue   = '#64B5F6'
}

function Write-Log([string]$msg) {
    $line = '{0}  {1}' -f (Get-Date -Format 'HH:mm:ss'), $msg
    if ($global:App.LogText) { $global:App.LogText.Text = $line }
}

function Load-Config {
    if (-not (Test-Path $global:App.ConfigPath)) {
        [System.Windows.MessageBox]::Show("config.json not found next to the script:`n$($global:App.ConfigPath)", 'Moonlight x Tailscale') | Out-Null
        exit 1
    }
    $cfg = Get-Content -Raw -Path $global:App.ConfigPath | ConvertFrom-Json
    if (-not $cfg.refreshSeconds) { $cfg | Add-Member -NotePropertyName refreshSeconds -NotePropertyValue 5 -Force }
    if (-not $cfg.wakeTimeoutSeconds) { $cfg | Add-Member -NotePropertyName wakeTimeoutSeconds -NotePropertyValue 180 -Force }
    foreach ($h in @($cfg.hosts)) {
        if (-not $h.apps) { $h | Add-Member -NotePropertyName apps -NotePropertyValue @('Desktop') -Force }
        if (-not $h.defaultApp) { $h | Add-Member -NotePropertyName defaultApp -NotePropertyValue (@($h.apps)[0]) -Force }
    }
    $global:App.Config = $cfg
}

function Get-HostCfg([string]$name) {
    foreach ($h in @($global:App.Config.hosts)) { if ($h.name -eq $name) { return $h } }
    return $null
}

function Find-TailscaleExe {
    $c = Get-Command tailscale.exe -ErrorAction SilentlyContinue
    if ($c) { return $c.Source }
    $p = Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe'
    if (Test-Path $p) { return $p }
    return $null
}

# Prefix "ssh [opts] user@host" taken from a wake command, or $null.
function Get-SshTarget([string]$cmd) {
    if ($cmd -match '^\s*(ssh\s+(?:.*?\s)?[^\s@]+@[^\s]+)') { return $Matches[1] }
    return $null
}

function Get-RelayIp([string]$cmd) {
    if ($cmd -match '@(\d{1,3}(?:\.\d{1,3}){3})') { return $Matches[1] }
    return $null
}

# Run $Work in a background runspace; $OnDone($result, $State) runs on the UI thread.
function Start-Bg([scriptblock]$Work, [object[]]$ArgList, [scriptblock]$OnDone, $State) {
    $ps = [powershell]::Create()
    [void]$ps.AddScript($Work.ToString())
    foreach ($a in $ArgList) { [void]$ps.AddArgument($a) }
    $handle = $ps.BeginInvoke()
    [void]$global:App.Jobs.Add(@{ PS = $ps; Handle = $handle; OnDone = $OnDone; State = $State })
}

# Open a visible PowerShell window that runs $Body.
function Start-VisiblePs([string]$Title, [string]$Body) {
    $script = "`$Host.UI.RawUI.WindowTitle = '" + $Title.Replace("'", "''") + "'`r`n" + $Body
    $enc = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script))
    Start-Process powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -EncodedCommand $enc"
}

# ---------------------------------------------------------------- background work

$global:StatusWork = {
    param($tsExe, $hostList)
    function Test-Port($ip, $port, $ms) {
        $c = New-Object System.Net.Sockets.TcpClient
        try { $t = $c.ConnectAsync($ip, $port); if ($t.Wait($ms)) { return $c.Connected }; return $false }
        catch { return $false }
        finally { $c.Close() }
    }
    $out = @{ TsOk = $false; TsState = 'NotInstalled'; TsSelf = $null; TsIp = $null; Peers = @{}; Hosts = @{}; Error = $null }
    if ($tsExe) {
        try {
            $raw = & $tsExe status --json 2>$null | Out-String
            $ts = $raw | ConvertFrom-Json
            $out.TsState = [string]$ts.BackendState
            $out.TsOk = ($ts.BackendState -eq 'Running')
            if ($ts.Self) { $out.TsSelf = $ts.Self.HostName; $out.TsIp = @($ts.Self.TailscaleIPs)[0] }
            if ($ts.Peer) {
                foreach ($p in $ts.Peer.PSObject.Properties.Value) {
                    $info = [pscustomobject]@{
                        HostName = $p.HostName; DNSName = $p.DNSName; Online = [bool]$p.Online
                        OS = $p.OS; LastSeen = $p.LastSeen; Relay = $p.Relay; CurAddr = $p.CurAddr
                        IPs = @($p.TailscaleIPs)
                    }
                    foreach ($ip in @($p.TailscaleIPs)) { $out.Peers[$ip] = $info }
                }
            }
        } catch { $out.Error = $_.Exception.Message; $out.TsState = 'Error' }
    }
    foreach ($h in $hostList) {
        $out.Hosts[$h.name] = [pscustomobject]@{ Sunshine = (Test-Port $h.address 47989 1500) }
    }
    [pscustomobject]$out
}

$global:NetTestWork = {
    param($tsExe, $addr)
    function Test-Port($ip, $port, $ms) {
        $c = New-Object System.Net.Sockets.TcpClient
        try { $t = $c.ConnectAsync($ip, $port); if ($t.Wait($ms)) { return $c.Connected }; return $false }
        catch { return $false }
        finally { $c.Close() }
    }
    $sb = New-Object System.Text.StringBuilder
    if ($tsExe) {
        [void]$sb.AppendLine("tailscale ping $addr")
        [void]$sb.AppendLine(((& $tsExe ping -c 3 --timeout 3s $addr 2>&1) | Out-String).Trim())
        [void]$sb.AppendLine('')
    }
    foreach ($port in 47984, 47989, 48010) {
        $state = 'closed / no response'
        if (Test-Port $addr $port 2000) { $state = 'OPEN' }
        [void]$sb.AppendLine(('Moonlight/Sunshine TCP {0}: {1}' -f $port, $state))
    }
    $sb.ToString()
}

$global:SshBatchWork = {
    param($cmdLine)
    $o = & cmd.exe /c "$cmdLine 2>&1"
    [pscustomobject]@{ Code = $LASTEXITCODE; Out = ($o | Out-String) }
}

# ---------------------------------------------------------------- state

function Find-Peer($s, [string]$addr) {
    if (-not $s -or -not $addr) { return $null }
    if ($s.Peers.ContainsKey($addr)) { return $s.Peers[$addr] }
    foreach ($p in $s.Peers.Values) {
        if ($p.HostName -eq $addr -or ($p.DNSName -and $p.DNSName.TrimEnd('.') -like "$addr*")) { return $p }
    }
    return $null
}

function Get-HostState($h) {
    $s = $global:App.Status
    if (-not $s) { return 'Checking' }
    $hs = $s.Hosts[$h.name]
    if ($hs -and $hs.Sunshine) { return 'Online' }
    $peer = Find-Peer $s $h.address
    if ($peer -and $peer.Online) { return 'Awake' }
    return 'Offline'
}

function Start-StatusCheck {
    if ($global:App.Checking) { return }
    $global:App.Checking = $true
    Start-Bg -Work $global:StatusWork -ArgList @($global:App.TailscaleExe, @($global:App.Config.hosts)) -OnDone {
        param($res, $state)
        $global:App.Checking = $false
        if ($res) { $global:App.Status = $res }
        Process-Pending
        Update-UI
    }
}

function Process-Pending {
    foreach ($name in @($global:App.Pending.Keys)) {
        $p = $global:App.Pending[$name]
        $h = Get-HostCfg $name
        if (-not $h) { $global:App.Pending.Remove($name); continue }
        $state = Get-HostState $h
        $elapsed = ((Get-Date) - $p.Started).TotalSeconds
        if ($state -eq 'Online') {
            $global:App.Pending.Remove($name)
            if ($p.Mode -eq 'WakeStream') {
                Write-Log "$name is online after $([int]$elapsed)s - launching Moonlight ($($p.AppName))"
                Start-Stream $h $p.AppName
            } else {
                Write-Log "$name is online after $([int]$elapsed)s"
            }
        } elseif ($elapsed -gt $global:App.Config.wakeTimeoutSeconds) {
            $global:App.Pending.Remove($name)
            Write-Log "$name did not come online within $($global:App.Config.wakeTimeoutSeconds)s"
            [System.Windows.MessageBox]::Show($global:App.Window,
                "$name did not come online within $($global:App.Config.wakeTimeoutSeconds) seconds.`n`nCheck that the PC supports Wake-on-LAN and that the relay phone is on the same LAN.",
                'Wake timed out', 'OK', 'Warning') | Out-Null
        }
    }
}

# ---------------------------------------------------------------- actions

function Start-Stream($h, [string]$appName) {
    $exe = $global:App.Config.moonlightPath
    if (-not (Test-Path $exe)) {
        [System.Windows.MessageBox]::Show($global:App.Window, "Moonlight not found at:`n$exe`n`nFix moonlightPath in config.json.", 'Moonlight x Tailscale', 'OK', 'Error') | Out-Null
        return
    }
    if (-not $appName) { $appName = $h.defaultApp }
    Write-Log "Streaming '$appName' from $($h.name)"
    Start-Process -FilePath $exe -ArgumentList ('stream "{0}" "{1}"' -f $h.name, $appName)
}

function Open-Moonlight {
    $exe = $global:App.Config.moonlightPath
    if (Test-Path $exe) { Start-Process -FilePath $exe } else { Write-Log "Moonlight not found at $exe" }
}

function Start-WakeVisible($h) {
    $cmd = $h.wakeCommand
    $shown = $cmd.Replace("'", "''")
    $body = @"
Write-Host 'Waking $($h.name) through the Wake-on-LAN relay...' -ForegroundColor Cyan
Write-Host '> $shown' -ForegroundColor DarkGray
Write-Host ''
$cmd
if (`$LASTEXITCODE -eq 0) {
    Write-Host ''
    Write-Host 'Magic packet sent. The dashboard will connect when the PC is up. Closing in 4s...' -ForegroundColor Green
    Start-Sleep 4
} else {
    Write-Host ''
    Write-Host "Wake command failed (exit code `$LASTEXITCODE)." -ForegroundColor Red
    Read-Host 'Press Enter to close'
}
"@
    Start-VisiblePs "Wake $($h.name)" $body
}

function Invoke-Wake($h, [string]$mode, [string]$appName) {
    if (-not $h.wakeCommand) {
        [System.Windows.MessageBox]::Show($global:App.Window, "No wakeCommand set for $($h.name) in config.json.", 'Moonlight x Tailscale') | Out-Null
        return
    }
    $global:App.Pending[$h.name] = @{ Mode = $mode; AppName = $appName; Started = (Get-Date) }
    Update-UI

    $cmd = $h.wakeCommand
    if ($cmd -match '^\s*ssh\s') {
        # Try silently with key auth first; fall back to a visible window (password prompt).
        Write-Log "Sending wake to $($h.name)..."
        $batch = $cmd -replace '^\s*ssh\s', 'ssh -o BatchMode=yes -o ConnectTimeout=8 -o StrictHostKeyChecking=accept-new '
        Start-Bg -Work $global:SshBatchWork -ArgList @($batch) -State $h -OnDone {
            param($res, $h)
            if ($res -and $res.Code -eq 0) {
                Write-Log "Magic packet sent to $($h.name). Waiting for it to come online..."
            } else {
                Write-Log "Opening PowerShell to run the wake command for $($h.name) (password needed)"
                Start-WakeVisible $h
            }
        }
    } else {
        Write-Log "Running wake command for $($h.name) in PowerShell"
        Start-WakeVisible $h
    }
}

function Invoke-Primary($h) {
    $s = $global:App.Status
    if ($s -and -not $s.TsOk) {
        $r = [System.Windows.MessageBox]::Show($global:App.Window, "Tailscale is not connected ($($s.TsState)).`n`nConnect Tailscale now?", 'Moonlight x Tailscale', 'YesNo', 'Question')
        if ($r -eq 'Yes') { Connect-Tailscale }
        return
    }
    if ($global:App.Pending.ContainsKey($h.name)) { Write-Log "$($h.name) is already waking..."; return }
    $state = Get-HostState $h
    if ($state -eq 'Online') { Start-Stream $h $h.defaultApp }
    else { Invoke-Wake $h 'WakeStream' $h.defaultApp }
}

function Connect-Tailscale {
    $ts = $global:App.TailscaleExe
    if (-not $ts) { Start-Process 'https://tailscale.com/download/windows'; return }
    Write-Log 'Connecting Tailscale...'
    Start-Bg -Work { param($ts) $o = & $ts up 2>&1 | Out-String; [pscustomobject]@{ Code = $LASTEXITCODE; Out = $o } } -ArgList @($ts) -OnDone {
        param($res, $st)
        if ($res -and $res.Code -eq 0) { Write-Log 'Tailscale connected' }
        else {
            Write-Log 'tailscale up failed - opening the Tailscale app'
            $gui = Join-Path $env:ProgramFiles 'Tailscale\tailscale-ipn.exe'
            if (Test-Path $gui) { Start-Process $gui }
        }
        Start-StatusCheck
    }
}

function Test-HostNetwork($h) {
    Write-Log "Testing network to $($h.name) ($($h.address))..."
    Start-Bg -Work $global:NetTestWork -ArgList @($global:App.TailscaleExe, $h.address) -State $h -OnDone {
        param($res, $h)
        Write-Log "Network test for $($h.name) finished"
        [System.Windows.MessageBox]::Show($global:App.Window, [string]$res, "Network test - $($h.name)") | Out-Null
    }
}

function Show-Details($h) {
    $s = $global:App.Status
    $peer = Find-Peer $s $h.address
    $relayIp = Get-RelayIp $h.wakeCommand
    $relay = Find-Peer $s $relayIp
    $lines = @(
        "Name:            $($h.name)"
        "Address:         $($h.address)"
        "Status:          $(Get-HostState $h)"
        "Apps:            $(@($h.apps) -join ', ')"
        "Default app:     $($h.defaultApp)"
        ''
    )
    if ($peer) {
        $lines += "Tailscale peer:  $($peer.HostName) ($($peer.DNSName))"
        $lines += "Tailscale state: $(if ($peer.Online) { 'online' } else { 'offline' })"
        $lines += "OS:              $($peer.OS)"
        $lines += "Last seen:       $($peer.LastSeen)"
        if ($peer.CurAddr) { $lines += "Connection:      direct ($($peer.CurAddr))" }
        elseif ($peer.Relay) { $lines += "Connection:      DERP relay ($($peer.Relay))" }
    } else {
        $lines += 'Tailscale peer:  not found in tailnet'
    }
    $lines += ''
    $lines += "Wake command:    $($h.wakeCommand)"
    if ($relay) { $lines += "Wake relay:      $($relay.HostName) - $(if ($relay.Online) { 'online' } else { 'offline' })" }
    [System.Windows.MessageBox]::Show($global:App.Window, ($lines -join "`n"), "Details - $($h.name)") | Out-Null
}

function Setup-SshKey($h) {
    $target = Get-SshTarget $h.wakeCommand
    if (-not $target) {
        [System.Windows.MessageBox]::Show($global:App.Window, 'The wake command is not an ssh command, so there is no key to set up.', 'Moonlight x Tailscale') | Out-Null
        return
    }
    $body = @"
`$key = Join-Path `$env:USERPROFILE '.ssh\id_ed25519'
if (-not (Test-Path `$key)) {
    New-Item -ItemType Directory -Force (Split-Path `$key) | Out-Null
    Write-Host 'Creating SSH key...' -ForegroundColor Cyan
    ssh-keygen -t ed25519 -N '""' -f `$key
}
Write-Host 'Copying public key to the relay. Enter the relay password once:' -ForegroundColor Cyan
Get-Content "`$key.pub" | $target "mkdir -p ~/.ssh && chmod 700 ~/.ssh && cat >> ~/.ssh/authorized_keys && chmod 600 ~/.ssh/authorized_keys"
if (`$LASTEXITCODE -eq 0) {
    Write-Host ''
    Write-Host 'Done. Wake PC will now run silently without a password.' -ForegroundColor Green
} else {
    Write-Host 'Failed to copy the key.' -ForegroundColor Red
}
Read-Host 'Press Enter to close'
"@
    Start-VisiblePs 'Set up passwordless wake' $body
}

# ---------------------------------------------------------------- UI

[xml]$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Moonlight x Tailscale" Width="960" Height="620" MinWidth="560" MinHeight="400"
        Background="#303030" WindowStartupLocation="CenterScreen" FontFamily="Segoe UI">
  <Window.Resources>
    <Style TargetType="ContextMenu">
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="ContextMenu">
            <Border Background="#2D2D2D" BorderBrush="#3C3C3C" BorderThickness="1" CornerRadius="4" Padding="0,6">
              <StackPanel IsItemsHost="True"/>
            </Border>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType="MenuItem">
      <Setter Property="Foreground" Value="White"/>
      <Setter Property="FontSize" Value="15"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="MenuItem">
            <Border x:Name="Bd" Background="Transparent" Padding="22,10" MinWidth="280">
              <ContentPresenter ContentSource="Header" RecognizesAccessKey="False"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsHighlighted" Value="True">
                <Setter TargetName="Bd" Property="Background" Value="#5A5A5A"/>
              </Trigger>
              <Trigger Property="IsEnabled" Value="False">
                <Setter Property="Foreground" Value="#8A8A8A"/>
                <Setter Property="FontWeight" Value="Bold"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType="Separator">
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Separator">
            <Border Height="1" Background="#444" Margin="0,4"/>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key="HdrBtn" TargetType="Button">
      <Setter Property="Foreground" Value="White"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="Bd" Background="Transparent" CornerRadius="4" Padding="10,6" Margin="4,0,0,0">
              <ContentPresenter VerticalAlignment="Center" HorizontalAlignment="Center"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True">
                <Setter TargetName="Bd" Property="Background" Value="#33FFFFFF"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </Window.Resources>
  <DockPanel>
    <Border DockPanel.Dock="Top" Background="#3F51B5" Height="64" Padding="18,0">
      <DockPanel>
        <StackPanel DockPanel.Dock="Right" Orientation="Horizontal" VerticalAlignment="Center">
          <Border x:Name="RelayPill" Background="#33000000" CornerRadius="13" Padding="12,5" Margin="0,0,8,0" ToolTip="Phone that sends the Wake-on-LAN packet">
            <StackPanel Orientation="Horizontal">
              <Ellipse x:Name="RelayDot" Width="9" Height="9" Fill="#9E9E9E" VerticalAlignment="Center" Margin="0,0,7,0"/>
              <TextBlock x:Name="RelayText" Foreground="White" FontSize="13" Text="Wake relay"/>
            </StackPanel>
          </Border>
          <Border x:Name="TsPill" Background="#33000000" CornerRadius="13" Padding="12,5" Cursor="Hand" ToolTip="Click to connect Tailscale">
            <StackPanel Orientation="Horizontal">
              <Ellipse x:Name="TsDot" Width="9" Height="9" Fill="#9E9E9E" VerticalAlignment="Center" Margin="0,0,7,0"/>
              <TextBlock x:Name="TsText" Foreground="White" FontSize="13" Text="Tailscale: checking..."/>
            </StackPanel>
          </Border>
          <Button x:Name="BtnRefresh" Style="{StaticResource HdrBtn}" ToolTip="Refresh" Margin="8,0,0,0">
            <TextBlock FontFamily="Segoe MDL2 Assets" FontSize="16" Text="&#xE72C;"/>
          </Button>
          <Button x:Name="BtnMoonlight" Style="{StaticResource HdrBtn}" ToolTip="Open Moonlight">
            <TextBlock FontFamily="Segoe MDL2 Assets" FontSize="16" Text="&#xE8A7;"/>
          </Button>
          <Button x:Name="BtnConfig" Style="{StaticResource HdrBtn}" ToolTip="Edit config.json (restart the app after saving)">
            <TextBlock FontFamily="Segoe MDL2 Assets" FontSize="16" Text="&#xE713;"/>
          </Button>
        </StackPanel>
        <TextBlock Text="Moonlight x Tailscale" Foreground="White" FontSize="20" FontWeight="SemiBold" VerticalAlignment="Center"/>
      </DockPanel>
    </Border>
    <Border DockPanel.Dock="Bottom" Background="#262626" Padding="18,8">
      <DockPanel>
        <TextBlock DockPanel.Dock="Right" Foreground="#757575" FontSize="12" Text="Click: wake + stream    Right-click: more"/>
        <TextBlock x:Name="LogText" Foreground="#BDBDBD" FontSize="12" TextTrimming="CharacterEllipsis" Text="Ready"/>
      </DockPanel>
    </Border>
    <ScrollViewer VerticalScrollBarVisibility="Auto">
      <WrapPanel x:Name="HostPanel" Margin="40,30"/>
    </ScrollViewer>
  </DockPanel>
</Window>
'@

$cardXaml = @'
<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Width="240" Margin="10" Padding="10,16" CornerRadius="10" Background="Transparent" Cursor="Hand">
  <StackPanel>
    <Grid Width="160" Height="136" HorizontalAlignment="Center">
      <Border Width="160" Height="108" VerticalAlignment="Top" BorderBrush="White" BorderThickness="13" CornerRadius="16"/>
      <Rectangle Width="28" Height="16" Fill="White" VerticalAlignment="Top" Margin="0,106,0,0"/>
      <Rectangle Width="78" Height="13" Fill="White" VerticalAlignment="Top" Margin="0,120,0,0"/>
      <TextBlock x:Name="Glyph" FontFamily="Segoe MDL2 Assets" FontSize="40" Foreground="White"
                 HorizontalAlignment="Center" VerticalAlignment="Top" Margin="0,33,0,0"/>
    </Grid>
    <TextBlock x:Name="NameText" Foreground="White" FontSize="28" HorizontalAlignment="Center"
               TextTrimming="CharacterEllipsis" Margin="0,12,0,0"/>
    <StackPanel Orientation="Horizontal" HorizontalAlignment="Center" Margin="0,4,0,0">
      <Ellipse x:Name="Dot" Width="9" Height="9" Fill="#9E9E9E" VerticalAlignment="Center" Margin="0,0,7,0"/>
      <TextBlock x:Name="StatusText" Foreground="#BDBDBD" FontSize="14" Text="Checking..."/>
    </StackPanel>
    <TextBlock x:Name="SubText" Foreground="#9FA8DA" FontSize="12" HorizontalAlignment="Center"
               TextAlignment="Center" TextWrapping="Wrap" Margin="0,4,0,0"/>
  </StackPanel>
</Border>
'@

function New-HostCard($h) {
    $card = [Windows.Markup.XamlReader]::Parse($cardXaml)
    $c = @{
        Border     = $card
        Glyph      = $card.FindName('Glyph')
        NameText   = $card.FindName('NameText')
        Dot        = $card.FindName('Dot')
        StatusText = $card.FindName('StatusText')
        SubText    = $card.FindName('SubText')
    }
    $c.NameText.Text = $h.name
    $card.Tag = $h.name
    $card.ToolTip = "$($h.name) ($($h.address))"
    $card.add_MouseEnter({ param($s, $e) $s.Background = New-Brush '#3D3D3D' })
    $card.add_MouseLeave({ param($s, $e) $s.Background = [System.Windows.Media.Brushes]::Transparent; $global:App.PressedCard = $null })
    # Only a full press + release on the same card counts as a click.
    $card.add_MouseLeftButtonDown({ param($s, $e) $global:App.PressedCard = $s.Tag })
    $card.add_MouseLeftButtonUp({
        param($s, $e)
        if ($global:App.PressedCard -ne $s.Tag) { return }
        $global:App.PressedCard = $null
        $h = Get-HostCfg $s.Tag
        if ($h) { Invoke-Primary $h }
    })
    $card.add_MouseRightButtonUp({ param($s, $e) Show-HostMenu $s; $e.Handled = $true })
    $global:App.Cards[$h.name] = $c
    return $card
}

function New-MenuItem([string]$header, [string]$action, [string]$hostName, [string]$appName, [bool]$enabled = $true) {
    $mi = New-Object System.Windows.Controls.MenuItem
    $mi.Header = $header
    $mi.IsEnabled = $enabled
    $mi.Tag = @{ Action = $action; Host = $hostName; App = $appName }
    $mi.add_Click({
        param($s, $e)
        $t = $s.Tag
        $h = Get-HostCfg $t.Host
        if (-not $h) { return }
        switch ($t.Action) {
            'Stream'     { Start-Stream $h $t.App }
            'WakeStream' { Invoke-Wake $h 'WakeStream' $t.App }
            'Wake'       { Invoke-Wake $h 'Wake' $null }
            'Cancel'     { $global:App.Pending.Remove($h.name); Write-Log "Stopped waiting for $($h.name)"; Update-UI }
            'Test'       { Test-HostNetwork $h }
            'Moonlight'  { Open-Moonlight }
            'Details'    { Show-Details $h }
            'SshKey'     { Setup-SshKey $h }
        }
    })
    return $mi
}

function Show-HostMenu($card) {
    $h = Get-HostCfg $card.Tag
    if (-not $h) { return }
    $state = Get-HostState $h
    $pending = $global:App.Pending.ContainsKey($h.name)
    $label = $state
    if ($state -eq 'Awake') { $label = 'Awake (Sunshine not responding)' }
    if ($pending) { $label = 'Waking...' }

    $m = New-Object System.Windows.Controls.ContextMenu
    [void]$m.Items.Add((New-MenuItem "PC Status: $label" '' $h.name '' $false))
    foreach ($a in @($h.apps)) {
        if ($state -eq 'Online') { [void]$m.Items.Add((New-MenuItem "Stream $a" 'Stream' $h.name $a)) }
        else { [void]$m.Items.Add((New-MenuItem "Wake + Stream $a" 'WakeStream' $h.name $a (-not $pending))) }
    }
    [void]$m.Items.Add((New-MenuItem 'Wake PC' 'Wake' $h.name ''))
    if ($pending) { [void]$m.Items.Add((New-MenuItem 'Stop waiting' 'Cancel' $h.name '')) }
    [void]$m.Items.Add((New-Object System.Windows.Controls.Separator))
    [void]$m.Items.Add((New-MenuItem 'Test Network' 'Test' $h.name ''))
    [void]$m.Items.Add((New-MenuItem 'Open Moonlight' 'Moonlight' $h.name ''))
    [void]$m.Items.Add((New-MenuItem 'View Details' 'Details' $h.name ''))
    if (Get-SshTarget $h.wakeCommand) {
        [void]$m.Items.Add((New-MenuItem 'Set up passwordless wake (SSH key)' 'SshKey' $h.name ''))
    }
    $m.PlacementTarget = $card
    $m.Placement = 'MousePoint'
    $m.IsOpen = $true
}

function Set-Pill($dot, $text, [string]$color, [string]$msg) {
    $dot.Fill = New-Brush $color
    $text.Text = $msg
}

function Update-UI {
    $s = $global:App.Status
    $ui = $global:App

    if (-not $ui.TailscaleExe) {
        Set-Pill $ui.TsDot $ui.TsText $Colors.Red 'Tailscale not installed'
    } elseif (-not $s) {
        Set-Pill $ui.TsDot $ui.TsText $Colors.Gray 'Tailscale: checking...'
    } elseif ($s.TsOk) {
        Set-Pill $ui.TsDot $ui.TsText $Colors.Green "Tailscale connected  $($s.TsIp)"
        $ui.TsPill.ToolTip = "Tailscale is running as $($s.TsSelf)"
    } else {
        Set-Pill $ui.TsDot $ui.TsText $Colors.Red "Tailscale: $($s.TsState) - click to connect"
        $ui.TsPill.ToolTip = 'Click to connect Tailscale'
    }

    # Wake relay (phone) status: first host whose wake command targets a tailnet IP.
    $relayShown = $false
    foreach ($h in @($ui.Config.hosts)) {
        $ip = Get-RelayIp $h.wakeCommand
        if (-not $ip) { continue }
        $relayShown = $true
        $peer = Find-Peer $s $ip
        if (-not $s) { Set-Pill $ui.RelayDot $ui.RelayText $Colors.Gray 'Wake relay' }
        elseif ($peer -and $peer.Online) { Set-Pill $ui.RelayDot $ui.RelayText $Colors.Green "Relay: $($peer.HostName)" }
        elseif ($peer) { Set-Pill $ui.RelayDot $ui.RelayText $Colors.Red "Relay offline: $($peer.HostName)" }
        else { Set-Pill $ui.RelayDot $ui.RelayText $Colors.Amber "Relay $ip (not in tailnet)" }
        break
    }
    if ($relayShown) { $ui.RelayPill.Visibility = 'Visible' } else { $ui.RelayPill.Visibility = 'Collapsed' }

    foreach ($h in @($ui.Config.hosts)) {
        $c = $ui.Cards[$h.name]
        if (-not $c) { continue }
        $state = Get-HostState $h
        $sub = ''
        if ($ui.Pending.ContainsKey($h.name) -and $state -ne 'Online') {
            $p = $ui.Pending[$h.name]
            $secs = [int]((Get-Date) - $p.Started).TotalSeconds
            $c.Glyph.Text = [char]0xE895
            $c.Dot.Fill = New-Brush $Colors.Amber
            $c.StatusText.Text = "Waking... ${secs}s"
            if ($p.Mode -eq 'WakeStream') { $sub = "Will stream $($p.AppName) when ready" }
        } else {
            switch ($state) {
                'Online'   { $c.Glyph.Text = [char]0xE768; $c.Dot.Fill = New-Brush $Colors.Green; $c.StatusText.Text = 'Online'; $sub = "Click to stream $($h.defaultApp)" }
                'Awake'    { $c.Glyph.Text = [char]0xE7BA; $c.Dot.Fill = New-Brush $Colors.Amber; $c.StatusText.Text = 'On tailnet, Sunshine not ready'; $sub = 'Click to wake + stream' }
                'Offline'  { $c.Glyph.Text = [char]0xE7E8; $c.Dot.Fill = New-Brush $Colors.Red; $c.StatusText.Text = 'Offline'; $sub = 'Click to wake + stream' }
                default    { $c.Glyph.Text = [char]0xE721; $c.Dot.Fill = New-Brush $Colors.Gray; $c.StatusText.Text = 'Checking...' }
            }
        }
        $c.SubText.Text = $sub
    }
}

# ---------------------------------------------------------------- startup

Load-Config
$global:App.TailscaleExe = Find-TailscaleExe

$reader = New-Object System.Xml.XmlNodeReader $xaml
$window = [Windows.Markup.XamlReader]::Load($reader)
$global:App.Window = $window
foreach ($n in 'HostPanel', 'LogText', 'TsPill', 'TsDot', 'TsText', 'RelayPill', 'RelayDot', 'RelayText', 'BtnRefresh', 'BtnMoonlight', 'BtnConfig') {
    $global:App[$n] = $window.FindName($n)
}

$moonIcon = $global:App.Config.moonlightPath
if (Test-Path $moonIcon) {
    $ico = $null
    try { Add-Type -AssemblyName System.Drawing; $ico = [System.Drawing.Icon]::ExtractAssociatedIcon($moonIcon) } catch {}
    if ($ico) {
        $window.Icon = [System.Windows.Interop.Imaging]::CreateBitmapSourceFromHIcon($ico.Handle, [System.Windows.Int32Rect]::Empty, [System.Windows.Media.Imaging.BitmapSizeOptions]::FromEmptyOptions())
    }
}

foreach ($h in @($global:App.Config.hosts)) { [void]$global:App.HostPanel.Children.Add((New-HostCard $h)) }

$global:App.BtnRefresh.add_Click({ Write-Log 'Refreshing...'; Start-StatusCheck })
$global:App.BtnMoonlight.add_Click({ Open-Moonlight })
$global:App.BtnConfig.add_Click({ Start-Process notepad.exe -ArgumentList ('"{0}"' -f $global:App.ConfigPath) })
$global:App.TsPill.add_MouseLeftButtonUp({
    if ($global:App.Status -and -not $global:App.Status.TsOk) { Connect-Tailscale } else { Start-StatusCheck }
})

# Pump finished background jobs on the UI thread.
$pump = New-Object System.Windows.Threading.DispatcherTimer
$pump.Interval = [TimeSpan]::FromMilliseconds(150)
$pump.add_Tick({
    for ($i = $global:App.Jobs.Count - 1; $i -ge 0; $i--) {
        $j = $global:App.Jobs[$i]
        if (-not $j.Handle.IsCompleted) { continue }
        $global:App.Jobs.RemoveAt($i)
        $val = $null
        try {
            $res = $j.PS.EndInvoke($j.Handle)
            if ($res -and $res.Count -gt 0) { $val = $res[0] }
        } catch { Write-Log "Background task failed: $($_.Exception.Message)" }
        $j.PS.Dispose()
        try { & $j.OnDone $val $j.State } catch { Write-Log "Error: $($_.Exception.Message)" }
    }
})
$pump.Start()

# Periodic status refresh (faster while a PC is waking).
$refresh = New-Object System.Windows.Threading.DispatcherTimer
$refresh.Interval = [TimeSpan]::FromSeconds(1)
$global:App.LastCheck = [datetime]::MinValue
$refresh.add_Tick({
    $every = $global:App.Config.refreshSeconds
    if ($global:App.Pending.Count -gt 0) { $every = 3; Update-UI }
    if (((Get-Date) - $global:App.LastCheck).TotalSeconds -ge $every) {
        $global:App.LastCheck = Get-Date
        Start-StatusCheck
    }
})
$refresh.Start()

$window.add_Closed({
    $pump.Stop(); $refresh.Stop()
    foreach ($j in $global:App.Jobs) { try { $j.PS.Stop(); $j.PS.Dispose() } catch {} }
})

Update-UI
Start-StatusCheck
[void]$window.ShowDialog()
