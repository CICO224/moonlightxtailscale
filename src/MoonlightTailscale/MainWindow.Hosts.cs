using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MoonlightTailscale;

// PC cards, their menus and dialogs, and the streaming state shown on them.
public partial class MainWindow
{
    private readonly DispatcherTimer _streamTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    private void InitStreaming()
    {
        _streamTimer.Tick += (_, _) => RefreshStreamingText();
        _streamTimer.Start();
        _c.StreamingChanged += OnStreamingChanged;
    }

    private void ShutdownStreaming()
    {
        _streamTimer.Stop();
        _c.StreamingChanged -= OnStreamingChanged;
    }

    private void OnStreamingChanged() => Dispatcher.BeginInvoke(RefreshStreamingText);

    /// <summary>Re-reads "Streaming · N min" on the PC cards (the minutes change without a property notification).</summary>
    private void RefreshStreamingText()
    {
        foreach (var h in _c.Hosts.Where(x => x.IsStreaming))
        {
            if (HostList.ItemContainerGenerator.ContainerFromItem(h) is not ContentPresenter cp) continue;
            if (cp.ContentTemplate?.FindName("StreamText", cp) is TextBlock tb)
                tb.GetBindingExpression(TextBlock.TextProperty)?.UpdateTarget();
        }
    }

    private void BringFront_Click(object sender, RoutedEventArgs e) => _c.BringMoonlightToFront();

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
            sb.AppendLine($"Stream quality  {h.Config.Preset} ({StreamPresets.Describe(h.Config.Preset, _c.Config.CustomPresets)})");
        else
        {
            sb.AppendLine($"Quality home    {h.Config.HomePreset} ({StreamPresets.Describe(h.Config.HomePreset, _c.Config.CustomPresets)})");
            sb.AppendLine($"Quality away    {h.Config.Preset} ({StreamPresets.Describe(h.Config.Preset, _c.Config.CustomPresets)})");
        }
        var q = h.Quality;
        sb.AppendLine($"Right now       {(h.AtHome ? "at home" : "away")} · uses {q.Preset}{(q.Reason is QualityChoice.FromTray or QualityChoice.OnBattery ? $" ({q.Reason})" : "")}");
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

    private void EditHost(HostViewModel? h, HostConfig? prefill = null)
    {
        var template = _c.Hosts.Select(x => x.Config.Wake).FirstOrDefault(x => x.HasRelay);
        var dlg = new HostDialog(h?.Config.Clone(), template, prefill, _c.Config.CustomPresets) { Owner = this };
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
        var iconFont = (FontFamily)FindResource("IconFont");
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
            if (h.CanStream) Item($"Stream {a}", "\uE768", () => _c.StartStream(h, a));
            else Item($"Wake & stream {a}", "\uE768", () => _ = _c.WakeAsync(h, true, a), !waking);
        }
        Item("Wake PC", "\uE7E8", () => _ = _c.WakeAsync(h, false, h.Config.DefaultApp), !waking);
        if (waking) Item("Stop waiting", "\uE711", () => _c.CancelWake(h));
        m.Items.Add(new Separator());
        Item("Test network", "\uE839", () => _ = TestNetworkAsync(h));
        Item("View details", "\uE946", () => ShowDetails(h));
        if (h.Config.Wake.HasRelay)
            Item("Set up passwordless wake…", "\uE8D7", () => _ = _c.SetupPasswordlessAsync(h));
        m.Items.Add(new Separator());
        Item("Edit PC…", "\uE70F", () => EditHost(h));
        Item("Remove PC", "\uE74D", () => RemoveHost(h));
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

    private void AddPc_Click(object sender, RoutedEventArgs e) => EditHost(null);
}
