using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace MoonlightTailscale;

/// <summary>First-run guide: find Moonlight, check Tailscale, pick the gaming PC. Closing it counts as done.</summary>
public partial class SetupGuide : Window
{
    private sealed record PeerItem(PeerInfo Peer, string Name, string Status, bool Online);

    private const int LastStep = 4;
    private readonly AppController _c;
    private int _step = 1;

    public SetupGuide(AppController controller)
    {
        _c = controller;
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 24;
        ShowStep();
    }

    protected override void OnClosed(EventArgs e)
    {
        // Finished or skipped: don't show the guide on its own again.
        _c.Config.SetupDone = true;
        _c.SaveConfig();
        base.OnClosed(e);
    }

    // ------------------------------------------------------------------ navigation

    private void ShowStep()
    {
        Step1.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step2.Visibility = _step == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step3.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;
        Step4.Visibility = _step == 4 ? Visibility.Visible : Visibility.Collapsed;
        StepCaption.Text = $"Step {_step} of {LastStep}";
        StepTitle.Text = _step switch
        {
            1 => "Find Moonlight",
            2 => "Connect Tailscale",
            3 => "Choose your gaming PC",
            _ => "You're all set",
        };
        BackButton.Visibility = _step == 1 ? Visibility.Collapsed : Visibility.Visible;
        SkipButton.Visibility = _step == LastStep ? Visibility.Collapsed : Visibility.Visible;
        NextButton.Content = _step == LastStep ? "Finish" : "Next";
        switch (_step)
        {
            case 1: RefreshMoonlight(); break;
            case 2: RefreshTailscale(); break;
            case 3: RefreshPeers(); break;
            case 4: RefreshDone(); break;
        }
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_step == LastStep) { Close(); return; }
        _step++;
        ShowStep();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_step > 1) { _step--; ShowStep(); }
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>Jumps to a step (README pictures).</summary>
    internal void GoToStep(int step) { _step = Math.Clamp(step, 1, LastStep); ShowStep(); }

    // ------------------------------------------------------------------ 1: Moonlight

    private void RefreshMoonlight()
    {
        var found = File.Exists(_c.Config.MoonlightPath);
        MoonlightCheck.Description = found ? $"Found · {_c.Config.MoonlightPath}" : $"Not found at {_c.Config.MoonlightPath}. Install Moonlight or browse to Moonlight.exe.";
        MoonlightCheck.Glyph = found ? "\uE73E" : "\uE7FC";
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (BrowseMoonlight(this, _c.Config)) _c.SaveConfig();
        RefreshMoonlight();
    }

    /// <summary>Asks for Moonlight.exe and stores the choice in <paramref name="cfg"/> (the caller saves). True if one was picked.</summary>
    public static bool BrowseMoonlight(Window owner, AppConfig cfg)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Locate Moonlight.exe",
            Filter = "Moonlight|Moonlight.exe|Programs|*.exe",
            FileName = Path.GetFileName(cfg.MoonlightPath),
        };
        try { dlg.InitialDirectory = Path.GetDirectoryName(cfg.MoonlightPath); } catch { }
        if (dlg.ShowDialog(owner) != true) return false;
        cfg.MoonlightPath = dlg.FileName;
        return true;
    }

    // ------------------------------------------------------------------ 2: Tailscale

    private void RefreshTailscale()
    {
        var ts = _c.Tailscale;
        string text, button;
        if (ts == null) { text = "Checking…"; button = "Connect"; }
        else if (!ts.Installed) { text = "Not installed. Download it from tailscale.com, then sign in."; button = "Download"; }
        else if (ts.Connected) { text = $"Connected as {ts.SelfName}"; button = ""; }
        else { text = "Installed but not connected."; button = "Connect"; }
        TailscaleCheck.Description = text;
        TailscaleCheck.Glyph = ts is { Connected: true } ? "\uE73E" : "\uE774";
        TsActionButton.Content = button;
        TsActionButton.Visibility = button == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void TsAction_Click(object sender, RoutedEventArgs e)
    {
        TsActionButton.IsEnabled = false;
        try
        {
            if (_c.Tailscale is { Installed: false })
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://tailscale.com/download") { UseShellExecute = true });
            else await _c.ConnectTailscaleAsync();
        }
        finally { TsActionButton.IsEnabled = true; }
        if (IsLoaded) RefreshTailscale();
    }

    private async void TsRecheck_Click(object sender, RoutedEventArgs e)
    {
        await _c.RefreshAsync();
        if (IsLoaded) RefreshTailscale();
    }

    // ------------------------------------------------------------------ 3: the PC

    private PeerItem? Selected => PeerList.SelectedItem as PeerItem;

    private void RefreshPeers()
    {
        var peers = _c.Tailscale?.Peers ?? new();
        PeerList.ItemsSource = UiLogic.OrderPeers(peers).Select(p => new PeerItem(p, p.HostName, UiLogic.PeerStatus(p), p.Online)).ToList();
        PcIntro.Text = peers.Count == 0
            ? "No other devices found. Connect Tailscale on your gaming PC too, or add it by hand."
            : "Pick your gaming PC from your Tailscale devices. Windows PCs are listed first.";
        PcResult.Text = _c.Hosts.Count == 0 ? "" : $"Added: {string.Join(", ", _c.Hosts.Select(h => h.Name))}";
    }

    private void PeerList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        AddDefaultsButton.IsEnabled = ReviewButton.IsEnabled = Selected != null;

    private HostConfig? SelectedConfig() =>
        Selected is { } s ? UiLogic.HostFromPeer(s.Peer, Moonlight.PairedHosts().Select(p => p.Name)) : null;

    private void AddDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedConfig() is not { } cfg) return;
        if (_c.Hosts.Any(h => string.Equals(h.Address, cfg.Address, StringComparison.OrdinalIgnoreCase)))
        {
            PcResult.Text = $"{cfg.Name} is already added.";
            return;
        }
        _c.AddHost(cfg);
        PcResult.Text = $"Added {cfg.Name}. You can review its details later with Edit PC.";
    }

    private void Review_Click(object sender, RoutedEventArgs e) => OpenHostDialog(SelectedConfig());

    private void AddManual_Click(object sender, RoutedEventArgs e) => OpenHostDialog(null);

    private void OpenHostDialog(HostConfig? prefill)
    {
        var template = _c.Hosts.Select(x => x.Config.Wake).FirstOrDefault(x => x.HasRelay);
        var dlg = new HostDialog(null, template, prefill, _c.Config.CustomPresets) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        _c.AddHost(dlg.Result);
        PcResult.Text = $"Added {dlg.Result.Name}.";
    }

    // ------------------------------------------------------------------ 4: done

    private void RefreshDone() =>
        DoneText.Text = _c.Hosts.Count == 0
            ? "No PC added yet. Use Add PC on the main window when you're ready."
            : $"{string.Join(", ", _c.Hosts.Select(h => h.Name))} {(_c.Hosts.Count == 1 ? "is" : "are")} ready. Press its button on the main window to wake it and start streaming.";
}
