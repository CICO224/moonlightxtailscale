using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MoonlightTailscale;

/// <summary>View over <see cref="AppController"/>. Created when opened and destroyed when closed.</summary>
public partial class MainWindow : Window
{
    private readonly AppController _c;

    public MainWindow(AppController controller)
    {
        _c = controller;
        InitializeComponent();
        HostList.ItemsSource = _c.Hosts;
        StatusText.Text = _c.LastMessage;

        _c.StatusChanged += OnStatusChanged;
        _c.Message += OnMessage;
        _c.Hosts.CollectionChanged += Hosts_CollectionChanged;

        SyncSettings();
        OnStatusChanged();
        Loaded += (_, _) => _ = _c.RefreshAsync();
    }

    private void OnMessage(string text) => StatusText.Text = text;

    private void Hosts_CollectionChanged(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        UpdateEmptyState();

    private void OnStatusChanged()
    {
        UpdateEmptyState();
        UpdateConnectionCards();
        SyncTaskbar();
        SyncUpdates();
    }

    public void SyncSettings()
    {
        StartupToggle.IsChecked = AutoStart.IsEnabled;
        TrayToggle.IsChecked = _c.Config.CloseToTray;
        NotifyToggle.IsChecked = _c.Config.NotifyWhenOnline;
        MoonlightPathText.Text = _c.Config.MoonlightPath;
        ConfigPathText.Text = ConfigStore.FilePath;
        SyncTaskbar();
    }

    private void UpdateEmptyState() =>
        EmptyState.Visibility = _c.Hosts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    // ------------------------------------------------------------------ connection cards

    private void UpdateConnectionCards()
    {
        var ts = _c.Tailscale;
        if (ts == null) return;
        if (!ts.Installed)
        {
            SetDot(TsDot, "SystemFillColorCriticalBrush");
            TsText.Text = "Not installed";
            TsConnect.Content = "Download";
            TsConnect.Visibility = Visibility.Visible;
        }
        else if (ts.Connected)
        {
            SetDot(TsDot, "SystemFillColorSuccessBrush");
            TsText.Text = $"Connected as {ts.SelfName} · {ts.SelfIp}";
            TsConnect.Visibility = Visibility.Collapsed;
        }
        else
        {
            SetDot(TsDot, "SystemFillColorCriticalBrush");
            TsText.Text = ts.BackendState switch
            {
                "Stopped" => "Disconnected",
                "NeedsLogin" => "Signed out",
                "NotRunning" => "Service not running",
                var s => s,
            };
            TsConnect.Content = "Connect";
            TsConnect.Visibility = Visibility.Visible;
        }

        var relayIp = _c.Hosts.Select(h => h.Config.Wake).Where(w => w.HasRelay).Select(w => w.RelayHost).FirstOrDefault();
        if (relayIp == null)
        {
            SetDot(RelayDot, "SystemFillColorNeutralBrush");
            RelayText.Text = "Not used";
            return;
        }
        var peer = ts.FindPeer(relayIp);
        if (peer == null) { SetDot(RelayDot, "SystemFillColorCautionBrush"); RelayText.Text = $"{relayIp} · not in tailnet"; }
        else if (peer.Online) { SetDot(RelayDot, "SystemFillColorSuccessBrush"); RelayText.Text = $"{peer.HostName} · Online"; }
        else { SetDot(RelayDot, "SystemFillColorCriticalBrush"); RelayText.Text = $"{peer.HostName} · Offline"; }
    }

    private static void SetDot(System.Windows.Shapes.Ellipse dot, string brushKey) =>
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, brushKey);

    // ------------------------------------------------------------------ taskbar (TranslucentTB)

    private void SyncTaskbar()
    {
        var installed = TranslucentTb.IsInstalled;
        GetTtbButton.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        TaskbarToggle.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        if (!installed)
        {
            TaskbarCaption.Text = "Needs TranslucentTB (free, from the Microsoft Store)";
            return;
        }
        // While TranslucentTB is starting or stopping, keep showing the requested state.
        if (DateTime.Now < _c.TaskbarSettleUntil) return;
        var running = TranslucentTb.IsRunning;
        TaskbarToggle.IsChecked = running;
        TaskbarCaption.Text = running
            ? "On · TranslucentTB is running, controlled by this app"
            : "Off · turn on to start TranslucentTB";
    }

    private void TaskbarToggle_Click(object sender, RoutedEventArgs e)
    {
        var on = TaskbarToggle.IsChecked == true;
        if (_c.SetTaskbarTransparent(on))
            TaskbarCaption.Text = on ? "Starting TranslucentTB…" : "Off · normal taskbar";
        else SyncTaskbar();
    }

    private void GetTtb_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(TranslucentTb.StoreUrl) { UseShellExecute = true });

    // ------------------------------------------------------------------ dialogs

    private async Task TestNetworkAsync(HostViewModel h)
    {
        _c.Log($"Testing the connection to {h.Name}…");
        var ports = new[] { 47984, 47989, 48010 };
        var pingTask = Tailscale.PingAsync(h.Address);
        var portTasks = ports.Select(p => Net.TcpOpenAsync(h.Address, p, 2000)).ToArray();
        var ping = await pingTask;
        var open = await Task.WhenAll(portTasks);
        var sb = new StringBuilder();
        sb.AppendLine($"tailscale ping {h.Address}");
        sb.AppendLine(ping.Output.Trim());
        sb.AppendLine();
        for (int i = 0; i < ports.Length; i++)
            sb.AppendLine($"Sunshine TCP {ports[i]}: {(open[i] ? "open" : "no response")}");
        _c.Log($"Network test for {h.Name} finished");
        if (IsLoaded) InfoDialog.Show(this, $"Network test · {h.Name}", sb.ToString());
    }

    private void ShowDetails(HostViewModel h)
    {
        var peer = h.Peer;
        var w = h.Config.Wake;
        var relay = w.HasRelay ? _c.Tailscale?.FindPeer(w.RelayHost) : null;
        var sb = new StringBuilder();
        sb.AppendLine($"Name            {h.Name}");
        sb.AppendLine($"Address         {h.Address}");
        sb.AppendLine($"Status          {h.StatusText}");
        sb.AppendLine($"Apps            {string.Join(", ", h.Config.Apps)}");
        sb.AppendLine($"Default app     {h.Config.DefaultApp}");
        if (h.Config.HomePreset == null)
            sb.AppendLine($"Stream quality  {h.Config.Preset} ({StreamPresets.Describe(h.Config.Preset)})");
        else
        {
            sb.AppendLine($"Quality home    {h.Config.HomePreset} ({StreamPresets.Describe(h.Config.HomePreset)})");
            sb.AppendLine($"Quality away    {h.Config.Preset} ({StreamPresets.Describe(h.Config.Preset)})");
        }
        sb.AppendLine($"Right now       {(h.AtHome ? "at home" : "away")} · uses {h.CurrentPreset}");
        sb.AppendLine($"Latency         {(h.LatencyMs is int ms ? $"{ms} ms" : "-")}");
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
        sb.AppendLine($"MAC address     {(w.IsConfigured ? w.Mac : "not set")}");
        sb.AppendLine($"Home network    {(string.IsNullOrEmpty(h.Config.LanAddress) ? "not seen yet" : h.Config.LanAddress)}" +
                      (HomeNetwork.IsOnSameLan(h.Config.LanAddress) ? " · you're on it (wakes directly)" : ""));
        sb.AppendLine($"Wake relay      {(w.HasRelay ? w.RelayKey : "none (local wake only)")}");
        if (relay != null) sb.AppendLine($"Relay status    {relay.HostName} · {(relay.Online ? "online" : "offline")}");
        sb.AppendLine($"Wake key        {(WakeClient.HasKey ? "created" : "not created yet")}");
        InfoDialog.Show(this, $"Details · {h.Name}", sb.ToString());
    }

    private void EditHost(HostViewModel? h)
    {
        var template = _c.Hosts.Select(x => x.Config.Wake).FirstOrDefault(x => x.HasRelay);
        var dlg = new HostDialog(h?.Config.Clone(), template) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        if (h == null) _c.AddHost(dlg.Result);
        else _c.ReplaceHost(h, dlg.Result);
    }

    private void RemoveHost(HostViewModel h)
    {
        if (MessageDialog.Show(this, "Remove PC", $"Remove {h.Name} from this app?\n\nIt stays paired in Moonlight.",
                MessageDialogButtons.YesNo, MessageDialogIcon.Question))
            _c.RemoveHost(h);
    }

    // ------------------------------------------------------------------ menus

    private ContextMenu BuildHostMenu(HostViewModel h)
    {
        var m = new ContextMenu();
        var iconFont = (System.Windows.Media.FontFamily)FindResource("IconFont");
        void Item(string header, string glyph, Action click, bool enabled = true)
        {
            var mi = new MenuItem
            {
                Header = header, IsEnabled = enabled,
                Icon = new TextBlock { Text = glyph, FontFamily = iconFont, FontSize = 14 },
            };
            mi.Click += (_, _) => click();
            m.Items.Add(mi);
        }

        var waking = h.Pending != null;
        foreach (var app in h.Config.Apps)
        {
            var a = app;
            if (h.State == HostState.Online) Item($"Stream {a}", "", () => _c.StartStream(h, a));
            else Item($"Wake & stream {a}", "", () => _ = _c.WakeAsync(h, true, a), !waking);
        }
        Item("Wake PC", "", () => _ = _c.WakeAsync(h, false, h.Config.DefaultApp), !waking);
        if (waking) Item("Stop waiting", "", () => _c.CancelWake(h));
        m.Items.Add(new Separator());
        Item("Test network", "", () => _ = TestNetworkAsync(h));
        Item("View details", "", () => ShowDetails(h));
        if (h.Config.Wake.HasRelay)
            Item("Set up passwordless wake…", "\uE8D7", () => _ = _c.SetupPasswordlessAsync(h));
        m.Items.Add(new Separator());
        Item("Edit PC…", "", () => EditHost(h));
        Item("Remove PC", "", () => RemoveHost(h));
        return m;
    }

    private void HostCard_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: HostViewModel h } fe) return;
        var m = BuildHostMenu(h);
        m.PlacementTarget = fe;
        m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        m.IsOpen = true;
        e.Handled = true;
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: HostViewModel h } b) return;
        var m = BuildHostMenu(h);
        m.PlacementTarget = b;
        m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        m.IsOpen = true;
    }

    private void Primary_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: HostViewModel h }) _c.PrimaryAction(h);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _c.Log("Refreshing…");
        await _c.RefreshAsync();
        _c.Log("Up to date");
    }

    private async void TsConnect_Click(object sender, RoutedEventArgs e)
    {
        TsConnect.IsEnabled = false;
        try { await _c.ConnectTailscaleAsync(); }
        finally { TsConnect.IsEnabled = true; }
    }

    private void AddPc_Click(object sender, RoutedEventArgs e) => EditHost(null);

    // ------------------------------------------------------------------ settings

    private void StartupToggle_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AutoStart.Set(StartupToggle.IsChecked == true);
            _c.Log(StartupToggle.IsChecked == true ? "Will start with Windows (in the tray)" : "Won't start with Windows");
        }
        catch (Exception ex) { _c.Log($"Couldn't change startup: {ex.Message}"); }
        SyncSettings();
    }

    private void TrayToggle_Click(object sender, RoutedEventArgs e)
    {
        _c.Config.CloseToTray = TrayToggle.IsChecked == true;
        _c.SaveConfig();
    }

    private void NotifyToggle_Click(object sender, RoutedEventArgs e)
    {
        _c.Config.NotifyWhenOnline = NotifyToggle.IsChecked == true;
        _c.SaveConfig();
    }

    private void MoonlightSettings_Click(object sender, RoutedEventArgs e)
    {
        if (MoonlightSettings.IsPortable(_c.Config.MoonlightPath))
        {
            MessageDialog.Show(this, "Moonlight settings",
                "This is the portable version of Moonlight, which keeps its settings in its own folder. Change them in Moonlight instead.",
                MessageDialogButtons.Ok, MessageDialogIcon.Information);
            return;
        }
        var dlg = new MoonlightSettingsDialog(_c.Config, _c.Hosts.Select(h => h.Config)) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        _c.Log(dlg.Saved == 0 ? "Moonlight settings unchanged" : $"Saved {dlg.Saved} Moonlight setting{(dlg.Saved == 1 ? "" : "s")}");
    }

    private void OpenMoonlight_Click(object sender, RoutedEventArgs e)
    {
        try { Moonlight.Open(_c.Config); } catch (Exception ex) { _c.Log($"Couldn't open Moonlight: {ex.Message}"); }
    }

    private void BrowseMoonlight_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Locate Moonlight.exe",
            Filter = "Moonlight|Moonlight.exe|Programs|*.exe",
            FileName = Path.GetFileName(_c.Config.MoonlightPath),
        };
        try { dlg.InitialDirectory = Path.GetDirectoryName(_c.Config.MoonlightPath); } catch { }
        if (dlg.ShowDialog(this) == true)
        {
            _c.Config.MoonlightPath = dlg.FileName;
            _c.SaveConfig();
            SyncSettings();
        }
    }

    // ------------------------------------------------------------------ updates

    private bool _checkingUpdates;

    private void SyncUpdates()
    {
        AutoUpdateToggle.IsChecked = _c.Config.CheckForUpdates;
        var current = $"v{Updates.Current.ToString(3)}";
        if (_checkingUpdates) { UpdateCaption.Text = $"{current} · checking…"; return; }
        if (_c.AvailableUpdate is { } u)
        {
            UpdateCaption.Text = $"{u.Tag} is available (you have {current})";
            UpdateButton.Content = $"Update to {u.Tag}";
            UpdateButton.SetResourceReference(StyleProperty, "AccentButtonStyle");
            return;
        }
        UpdateButton.Content = "Check now";
        UpdateButton.ClearValue(StyleProperty);
        UpdateCaption.Text = _c.Config.LastUpdateCheck is { } last
            ? $"{current} · up to date (checked {last.ToLocalTime():g}) · checks GitHub once a day when on"
            : $"{current} · checks GitHub for new versions once a day when on";
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_c.AvailableUpdate is { } u)
        {
            await InstallUpdateAsync(u);
            return;
        }
        _checkingUpdates = true;
        UpdateButton.IsEnabled = false;
        SyncUpdates();
        var latest = await _c.CheckForUpdatesAsync(onlyIfDue: false);
        _checkingUpdates = false;
        if (!IsLoaded) return;
        UpdateButton.IsEnabled = true;
        SyncUpdates();
        if (latest == null) _c.Log("Couldn't reach GitHub to check for updates");
        else if (_c.AvailableUpdate == null) _c.Log($"You're on the latest version (v{Updates.Current.ToString(3)})");
    }

    private async Task InstallUpdateAsync(Updates.Release u)
    {
        if (_c.Hosts.Any(h => h.Pending != null))
        {
            MessageDialog.Show(this, "Update", "A PC is still waking up. Update once it's done.", MessageDialogButtons.Ok, MessageDialogIcon.Information);
            return;
        }
        if (!MessageDialog.Show(this, $"Update to {u.Tag}",
                $"Download {u.Tag} from GitHub, check it, and install it?\n\nThe app closes and reopens on the new version. Your PCs and settings are kept.",
                MessageDialogButtons.YesNo, MessageDialogIcon.Question))
            return;

        UpdateButton.IsEnabled = false;
        var progress = new Progress<string>(s => { UpdateCaption.Text = s; _c.Log(s); });
        try
        {
            await Updates.InstallAsync(u, progress);
            // Close cleanly (removes the tray icon); the installer waits for this, then installs and reopens the app.
            App.Current.ExitApp();
        }
        catch (Exception ex)
        {
            UpdateButton.IsEnabled = true;
            SyncUpdates();
            _c.Log($"Update failed: {ex.Message}");
            if (MessageDialog.Show(this, "Update", $"Couldn't update automatically:\n{ex.Message}\n\nOpen the download page instead?",
                    MessageDialogButtons.YesNo, MessageDialogIcon.Warning))
                Process.Start(new ProcessStartInfo(u.Url) { UseShellExecute = true });
        }
    }

    private async void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        DiagnosticsButton.IsEnabled = false;
        try
        {
            var report = await Diagnostics.BuildAsync(_c);
            for (var i = 0; ; i++)
            {
                try { Clipboard.SetText(report); break; }
                catch (System.Runtime.InteropServices.COMException) when (i < 4) { await Task.Delay(100); } // clipboard busy
            }
            _c.Log("Diagnostics copied: paste them to whoever is helping you");
        }
        catch (Exception ex) { _c.Log($"Couldn't copy diagnostics: {ex.Message}"); }
        finally { if (IsLoaded) DiagnosticsButton.IsEnabled = true; }
    }

    private void AutoUpdateToggle_Click(object sender, RoutedEventArgs e)
    {
        _c.Config.CheckForUpdates = AutoUpdateToggle.IsChecked == true;
        _c.SaveConfig();
        SyncUpdates();
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{ConfigStore.FilePath}\"") { UseShellExecute = true });

    // ------------------------------------------------------------------ lifetime

    protected override void OnClosed(EventArgs e)
    {
        // Detach from the long-lived controller so this window can be garbage collected.
        _c.StatusChanged -= OnStatusChanged;
        _c.Message -= OnMessage;
        _c.Hosts.CollectionChanged -= Hosts_CollectionChanged;
        HostList.ItemsSource = null;
        base.OnClosed(e);
    }
}
