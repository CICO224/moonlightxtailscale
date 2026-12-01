using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace MoonlightTailscale;

public partial class MainWindow : Window
{
    private AppConfig _cfg;
    private TailscaleStatus? _ts;
    private bool _refreshing;
    private DateTime _lastRefresh = DateTime.MinValue;
    private bool _toldAboutTray;
    private readonly DispatcherTimer _timer;

    public ObservableCollection<HostViewModel> Hosts { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        _cfg = ConfigStore.Load();
        foreach (var h in _cfg.Hosts) Hosts.Add(new HostViewModel(h));
        HostList.ItemsSource = Hosts;
        UpdateEmptyState();
        try { TranslucentTb.ApplyPreference(_cfg.TransparentTaskbar); } catch { }
        if (_cfg.TransparentTaskbar != null) _taskbarSettleUntil = DateTime.Now.AddSeconds(6);
        SyncSettings();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += async (_, _) =>
        {
            foreach (var h in Hosts) h.Tick();
            var every = Hosts.Any(h => h.Pending != null) ? 3 : _cfg.RefreshSeconds;
            if ((DateTime.Now - _lastRefresh).TotalSeconds >= every) await RefreshAsync();
        };
        _timer.Start();
        _ = RefreshAsync();
    }

    public void StartBackground() => _ = RefreshAsync();

    public void SyncSettings()
    {
        StartupToggle.IsChecked = AutoStart.IsEnabled;
        TrayToggle.IsChecked = _cfg.CloseToTray;
        MoonlightPathText.Text = _cfg.MoonlightPath;
        ConfigPathText.Text = ConfigStore.FilePath;
        SyncTaskbar();
    }

    // ------------------------------------------------------------------ taskbar (TranslucentTB)

    private DateTime _taskbarSettleUntil = DateTime.MinValue;

    public bool TaskbarTransparent => TranslucentTb.IsRunning;

    public void SyncTaskbar()
    {
        var installed = TranslucentTb.IsInstalled;
        GetTtbButton.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        TaskbarToggle.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        if (!installed)
        {
            TaskbarCaption.Text = "Needs TranslucentTB (free, from the Microsoft Store)";
            return;
        }
        // While TranslucentTB is starting or stopping, show the requested state.
        if (DateTime.Now < _taskbarSettleUntil) return;
        var running = TranslucentTb.IsRunning;
        TaskbarToggle.IsChecked = running;
        TaskbarCaption.Text = running
            ? "On · TranslucentTB is running, controlled by this app"
            : "Off · turn on to start TranslucentTB";
    }

    public void SetTaskbarTransparent(bool on)
    {
        try
        {
            if (on && !TranslucentTb.Start()) { Log("TranslucentTB isn't installed"); SyncTaskbar(); return; }
            if (!on) TranslucentTb.Stop();
            _cfg.TransparentTaskbar = on;
            SaveConfig();
            _taskbarSettleUntil = DateTime.Now.AddSeconds(6);
            TaskbarToggle.IsChecked = on;
            TaskbarCaption.Text = on ? "Starting TranslucentTB…" : "Off · normal taskbar";
            Log(on ? "Transparent taskbar on" : "Transparent taskbar off");
        }
        catch (Exception ex) { Log($"Couldn't change the taskbar: {ex.Message}"); }
    }

    private void TaskbarToggle_Click(object sender, RoutedEventArgs e) =>
        SetTaskbarTransparent(TaskbarToggle.IsChecked == true);

    private void GetTtb_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(TranslucentTb.StoreUrl) { UseShellExecute = true });

    private void UpdateEmptyState() =>
        EmptyState.Visibility = Hosts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void Log(string message) => StatusText.Text = $"{DateTime.Now:HH:mm:ss}  {message}";

    private void SaveConfig()
    {
        _cfg.Hosts = Hosts.Select(h => h.Config).ToList();
        ConfigStore.Save(_cfg);
    }

    // ------------------------------------------------------------------ status

    private async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        _lastRefresh = DateTime.Now;
        try
        {
            var tsTask = Tailscale.GetStatusAsync();
            var hosts = Hosts.ToList();
            var portTasks = hosts.Select(h => Net.TcpOpenAsync(h.Address, Moonlight.SunshinePort, 1500)).ToList();
            _ts = await tsTask;
            var ports = await Task.WhenAll(portTasks);
            for (int i = 0; i < hosts.Count; i++)
            {
                if (!Hosts.Contains(hosts[i])) continue;
                hosts[i].Update(_ts, ports[i]);
            }
            UpdateConnectionCards();
            ProcessPending();
            SyncTaskbar();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void UpdateConnectionCards()
    {
        if (_ts == null) return;
        if (!_ts.Installed)
        {
            SetDot(TsDot, "SystemFillColorCriticalBrush");
            TsText.Text = "Not installed";
            TsConnect.Content = "Download";
            TsConnect.Visibility = Visibility.Visible;
        }
        else if (_ts.Connected)
        {
            SetDot(TsDot, "SystemFillColorSuccessBrush");
            TsText.Text = $"Connected as {_ts.SelfName} · {_ts.SelfIp}";
            TsConnect.Visibility = Visibility.Collapsed;
        }
        else
        {
            SetDot(TsDot, "SystemFillColorCriticalBrush");
            TsText.Text = _ts.BackendState switch
            {
                "Stopped" => "Disconnected",
                "NeedsLogin" => "Signed out",
                "NotRunning" => "Service not running",
                var s => s,
            };
            TsConnect.Content = "Connect";
            TsConnect.Visibility = Visibility.Visible;
        }

        var relayIp = Hosts.Select(h => Wake.RelayIp(h.Config.WakeCommand)).FirstOrDefault(ip => ip != null);
        if (relayIp == null)
        {
            SetDot(RelayDot, "SystemFillColorNeutralBrush");
            RelayText.Text = "Not used";
        }
        else
        {
            var peer = _ts.FindPeer(relayIp);
            if (peer == null) { SetDot(RelayDot, "SystemFillColorCautionBrush"); RelayText.Text = $"{relayIp} · not in tailnet"; }
            else if (peer.Online) { SetDot(RelayDot, "SystemFillColorSuccessBrush"); RelayText.Text = $"{peer.HostName} · Online"; }
            else { SetDot(RelayDot, "SystemFillColorCriticalBrush"); RelayText.Text = $"{peer.HostName} · Offline"; }
        }

        var tip = _ts.Connected ? "Tailscale connected" : "Tailscale disconnected";
        var online = Hosts.Count(h => h.State == HostState.Online);
        App.Current.SetTrayTooltip($"Moonlight x Tailscale\n{tip} · {online}/{Hosts.Count} PCs online");
    }

    private void SetDot(System.Windows.Shapes.Ellipse dot, string brushKey) =>
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, brushKey);

    private void ProcessPending()
    {
        foreach (var h in Hosts.Where(h => h.Pending != null).ToList())
        {
            var p = h.Pending!;
            var elapsed = (int)(DateTime.Now - p.Started).TotalSeconds;
            if (h.SunshineUp)
            {
                h.Pending = null;
                h.Update(_ts, true);
                if (p.StreamWhenReady)
                {
                    Log($"{h.Name} is online after {elapsed}s — starting {p.App}");
                    App.Current.Notify(h.Name, $"Your PC is awake. Starting {p.App}…");
                    StartStream(h, p.App);
                }
                else
                {
                    Log($"{h.Name} is online after {elapsed}s");
                    App.Current.Notify(h.Name, "Your PC is awake and ready to stream.");
                }
            }
            else if (elapsed > _cfg.WakeTimeoutSeconds)
            {
                h.Pending = null;
                h.Update(_ts, false);
                Log($"{h.Name} didn't come online within {_cfg.WakeTimeoutSeconds}s");
                App.Current.Notify(h.Name, "The PC didn't wake up. Check Wake-on-LAN and the relay phone.");
            }
        }
    }

    // ------------------------------------------------------------------ actions

    public void PrimaryAction(HostViewModel h)
    {
        if (_ts != null && !_ts.Connected)
        {
            var r = MessageBox.Show(this, "Tailscale isn't connected, so your PC can't be reached.\n\nConnect Tailscale now?",
                "Moonlight x Tailscale", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r == MessageBoxResult.Yes) _ = ConnectTailscaleAsync();
            return;
        }
        if (h.Pending != null) return;
        if (h.State == HostState.Online) StartStream(h, h.Config.DefaultApp);
        else _ = WakeAsync(h, true, h.Config.DefaultApp);
    }

    private void StartStream(HostViewModel h, string app)
    {
        if (!File.Exists(_cfg.MoonlightPath))
        {
            MessageBox.Show(this, $"Moonlight wasn't found at:\n{_cfg.MoonlightPath}\n\nUse Settings › Moonlight › Browse to locate it.",
                "Moonlight x Tailscale", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        try
        {
            Moonlight.Stream(_cfg, h.Config, app);
            Log($"Streaming {app} from {h.Name}");
        }
        catch (Exception ex) { Log($"Couldn't start Moonlight: {ex.Message}"); }
    }

    private async Task WakeAsync(HostViewModel h, bool stream, string app)
    {
        var cmd = h.Config.WakeCommand;
        if (string.IsNullOrWhiteSpace(cmd))
        {
            MessageBox.Show(this, $"{h.Name} has no wake command. Edit the PC to add one.", "Moonlight x Tailscale",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        h.Pending = new PendingWake { StreamWhenReady = stream, App = app };
        h.Update(_ts, h.SunshineUp);
        Log($"Waking {h.Name}…");

        if (Wake.IsSsh(cmd))
        {
            var r = await Wake.TrySilentAsync(cmd);
            if (r.ExitCode == 0)
            {
                Log($"Wake signal sent to {h.Name}. Waiting for it to come online…");
                return;
            }
            Log($"Opening PowerShell to send the wake signal for {h.Name} (password needed)");
        }
        try { Wake.RunVisible(h.Config); }
        catch (Exception ex)
        {
            h.Pending = null; h.Update(_ts, h.SunshineUp);
            Log($"Wake failed: {ex.Message}");
        }
    }

    private async Task ConnectTailscaleAsync()
    {
        if (_ts is { Installed: false })
        {
            Process.Start(new ProcessStartInfo("https://tailscale.com/download/windows") { UseShellExecute = true });
            return;
        }
        Log("Connecting Tailscale…");
        TsConnect.IsEnabled = false;
        var r = await Tailscale.UpAsync();
        TsConnect.IsEnabled = true;
        if (r.ExitCode != 0)
        {
            Log("Couldn't connect from here — opening the Tailscale app");
            Tailscale.OpenGui();
        }
        else Log("Tailscale connected");
        await RefreshAsync();
    }

    private async Task TestNetworkAsync(HostViewModel h)
    {
        Log($"Testing the connection to {h.Name}…");
        var sb = new StringBuilder();
        var pingTask = Tailscale.PingAsync(h.Address);
        var ports = new[] { 47984, 47989, 48010 };
        var portTasks = ports.Select(p => Net.TcpOpenAsync(h.Address, p, 2000)).ToArray();
        var ping = await pingTask;
        var open = await Task.WhenAll(portTasks);
        sb.AppendLine($"tailscale ping {h.Address}");
        sb.AppendLine(ping.Output.Trim());
        sb.AppendLine();
        for (int i = 0; i < ports.Length; i++)
            sb.AppendLine($"Sunshine TCP {ports[i]}: {(open[i] ? "open" : "no response")}");
        Log($"Network test for {h.Name} finished");
        InfoDialog.Show(this, $"Network test · {h.Name}", sb.ToString());
    }

    private void ShowDetails(HostViewModel h)
    {
        var peer = h.Peer;
        var relayIp = Wake.RelayIp(h.Config.WakeCommand);
        var relay = _ts?.FindPeer(relayIp);
        var sb = new StringBuilder();
        sb.AppendLine($"Name            {h.Name}");
        sb.AppendLine($"Address         {h.Address}");
        sb.AppendLine($"Status          {h.StatusText}");
        sb.AppendLine($"Apps            {string.Join(", ", h.Config.Apps)}");
        sb.AppendLine($"Default app     {h.Config.DefaultApp}");
        sb.AppendLine();
        if (peer != null)
        {
            sb.AppendLine($"Tailscale name  {peer.HostName} ({peer.DnsName.TrimEnd('.')})");
            sb.AppendLine($"Tailscale       {(peer.Online ? "online" : "offline")}");
            sb.AppendLine($"OS              {peer.Os}");
            if (DateTime.TryParse(peer.LastSeen, out var seen) && seen.Year > 2000)
                sb.AppendLine($"Last seen       {seen.ToLocalTime():g}");
            sb.AppendLine($"Connection      {(!string.IsNullOrEmpty(peer.CurAddr) ? $"direct ({peer.CurAddr})" : !string.IsNullOrEmpty(peer.Relay) ? $"relay ({peer.Relay})" : "-")}");
        }
        else sb.AppendLine("Tailscale       not found in your tailnet");
        sb.AppendLine();
        sb.AppendLine($"Wake command    {h.Config.WakeCommand}");
        if (relay != null) sb.AppendLine($"Wake relay      {relay.HostName} · {(relay.Online ? "online" : "offline")}");
        InfoDialog.Show(this, $"Details · {h.Name}", sb.ToString());
    }

    private void EditHost(HostViewModel? h)
    {
        var dlg = new HostDialog(h?.Config.Clone()) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        if (h == null)
        {
            var vm = new HostViewModel(dlg.Result);
            Hosts.Add(vm);
            Log($"Added {vm.Name}");
        }
        else
        {
            h.Replace(dlg.Result);
            Log($"Saved {h.Name}");
        }
        SaveConfig();
        UpdateEmptyState();
        _ = RefreshAsync();
    }

    private void RemoveHost(HostViewModel h)
    {
        var r = MessageBox.Show(this, $"Remove {h.Name} from this app?\n\nIt stays paired in Moonlight.", "Remove PC",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;
        Hosts.Remove(h);
        SaveConfig();
        UpdateEmptyState();
        UpdateConnectionCards();
        Log($"Removed {h.Name}");
    }

    // ------------------------------------------------------------------ menus

    private ContextMenu BuildHostMenu(HostViewModel h)
    {
        var m = new ContextMenu();
        MenuItem Item(string header, string glyph, Action click, bool enabled = true)
        {
            var mi = new MenuItem
            {
                Header = header, IsEnabled = enabled,
                Icon = new TextBlock { Text = glyph, FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"), FontSize = 14 },
            };
            mi.Click += (_, _) => click();
            m.Items.Add(mi);
            return mi;
        }

        var waking = h.Pending != null;
        foreach (var app in h.Config.Apps)
        {
            var a = app;
            if (h.State == HostState.Online) Item($"Stream {a}", "", () => StartStream(h, a));
            else Item($"Wake & stream {a}", "", () => _ = WakeAsync(h, true, a), !waking);
        }
        Item("Wake PC", "", () => _ = WakeAsync(h, false, h.Config.DefaultApp), !waking);
        if (waking) Item("Stop waiting", "", () => { h.Pending = null; h.Update(_ts, h.SunshineUp); Log($"Stopped waiting for {h.Name}"); });
        m.Items.Add(new Separator());
        Item("Test network", "", () => _ = TestNetworkAsync(h));
        Item("View details", "", () => ShowDetails(h));
        if (Wake.SshTarget(h.Config.WakeCommand) != null)
            Item("Set up passwordless wake…", "", () => Wake.SetupSshKey(h.Config));
        m.Items.Add(new Separator());
        Item("Edit PC…", "", () => EditHost(h));
        Item("Remove PC", "", () => RemoveHost(h));
        return m;
    }

    private void HostCard_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: HostViewModel h } fe)
        {
            var m = BuildHostMenu(h);
            m.PlacementTarget = fe;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
            e.Handled = true;
        }
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: HostViewModel h } b)
        {
            var m = BuildHostMenu(h);
            m.PlacementTarget = b;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            m.IsOpen = true;
        }
    }

    private void Primary_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: HostViewModel h }) PrimaryAction(h);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        Log("Refreshing…");
        await RefreshAsync();
        Log("Up to date");
    }

    private void TsConnect_Click(object sender, RoutedEventArgs e) => _ = ConnectTailscaleAsync();

    private void AddPc_Click(object sender, RoutedEventArgs e) => EditHost(null);

    private void StartupToggle_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AutoStart.Set(StartupToggle.IsChecked == true);
            Log(StartupToggle.IsChecked == true ? "Will start with Windows (in the tray)" : "Won't start with Windows");
        }
        catch (Exception ex) { Log($"Couldn't change startup: {ex.Message}"); }
        SyncSettings();
    }

    private void TrayToggle_Click(object sender, RoutedEventArgs e)
    {
        _cfg.CloseToTray = TrayToggle.IsChecked == true;
        SaveConfig();
    }

    private void OpenMoonlight_Click(object sender, RoutedEventArgs e)
    {
        try { Moonlight.Open(_cfg); } catch (Exception ex) { Log($"Couldn't open Moonlight: {ex.Message}"); }
    }

    private void BrowseMoonlight_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Locate Moonlight.exe",
            Filter = "Moonlight|Moonlight.exe|Programs|*.exe",
            FileName = Path.GetFileName(_cfg.MoonlightPath),
        };
        try { dlg.InitialDirectory = Path.GetDirectoryName(_cfg.MoonlightPath); } catch { }
        if (dlg.ShowDialog(this) == true)
        {
            _cfg.MoonlightPath = dlg.FileName;
            SaveConfig();
            SyncSettings();
        }
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{ConfigStore.FilePath}\"") { UseShellExecute = true });

    // ------------------------------------------------------------------ window

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!App.Current.IsExiting && _cfg.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            if (!_toldAboutTray)
            {
                _toldAboutTray = true;
                App.Current.Notify("Still running", "Moonlight x Tailscale is in the system tray. Right-click the icon to exit.");
            }
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
        if (!App.Current.IsExiting) App.Current.ExitApp();
    }
}
