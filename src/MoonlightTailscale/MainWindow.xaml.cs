using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;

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
        InitBanners();
        InitStreaming();
        OnStatusChanged();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _ = _c.RefreshAsync();
        if (UiLogic.ShouldShowSetupGuide(_c.Config)) RunSetupGuide();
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
        SyncBanners();
    }

    public void SyncSettings()
    {
        StartupToggle.IsChecked = AutoStart.IsEnabled;
        TrayToggle.IsChecked = _c.Config.CloseToTray;
        NotifyToggle.IsChecked = _c.Config.NotifyWhenOnline;
        HideToggle.IsChecked = _c.Config.HideWhileStreaming;
        HotkeyToggle.IsChecked = _c.Config.StreamHotkey;
        HotkeyRow.Description = $"Press {AppController.StreamHotkeyText} to start streaming";
        MoonlightRow.Description = _c.Config.MoonlightPath;
        ConfigRow.Description = ConfigStore.FilePath;
        SyncTaskbar();
        SyncQuality();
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

    private async void TsConnect_Click(object sender, RoutedEventArgs e)
    {
        TsConnect.IsEnabled = false;
        try { await _c.ConnectTailscaleAsync(); }
        finally { TsConnect.IsEnabled = true; }
    }

    // ------------------------------------------------------------------ taskbar (TranslucentTB)

    private void SyncTaskbar()
    {
        var installed = TranslucentTb.IsInstalled;
        GetTtbButton.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        TaskbarToggle.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        if (!installed)
        {
            TaskbarRow.Description = "Needs TranslucentTB (free, from the Microsoft Store)";
            return;
        }
        // While TranslucentTB is starting or stopping, keep showing the requested state.
        if (DateTime.Now < _c.TaskbarSettleUntil) return;
        var running = TranslucentTb.IsRunning;
        TaskbarToggle.IsChecked = running;
        TaskbarRow.Description = running
            ? "On · TranslucentTB is running, controlled by this app"
            : "Off · turn on to start TranslucentTB";
    }

    private void TaskbarToggle_Click(object sender, RoutedEventArgs e)
    {
        var on = TaskbarToggle.IsChecked == true;
        if (_c.SetTaskbarTransparent(on))
            TaskbarRow.Description = on ? "Starting TranslucentTB…" : "Off · normal taskbar";
        else SyncTaskbar();
    }

    private void GetTtb_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(TranslucentTb.StoreUrl) { UseShellExecute = true });

    // ------------------------------------------------------------------ lifetime

    protected override void OnClosed(EventArgs e)
    {
        // Detach from the long-lived controller so this window can be garbage collected.
        ShutdownStreaming();
        _c.StatusChanged -= OnStatusChanged;
        _c.Message -= OnMessage;
        _c.Hosts.CollectionChanged -= Hosts_CollectionChanged;
        HostList.ItemsSource = null;
        base.OnClosed(e);
    }
}
