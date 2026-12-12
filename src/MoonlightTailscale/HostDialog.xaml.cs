using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace MoonlightTailscale;

public partial class HostDialog : Window
{
    private readonly List<(string Name, string Address)> _paired;

    public HostConfig? Result { get; private set; }

    /// <param name="existing">PC to edit, or null to add one.</param>
    /// <param name="relayTemplate">Relay of another PC, pre-filled when adding (most people have one relay).</param>
    /// <param name="prefill">Name and address to start a new PC from (e.g. a picked Tailscale device).</param>
    /// <param name="custom">Your own preset values, so the quality hint shows what each preset really does.</param>
    public HostDialog(HostConfig? existing, WakeConfig? relayTemplate = null, HostConfig? prefill = null,
        IReadOnlyDictionary<string, PresetSettings>? custom = null)
    {
        _custom = custom;
        InitializeComponent();
        // Never taller than the screen: the form scrolls instead.
        MaxHeight = SystemParameters.WorkArea.Height - 24;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _paired = Moonlight.PairedHosts();
        foreach (var p in _paired) NameBox.Items.Add(p.Name);
        foreach (var p in StreamPresets.All) PresetBox.Items.Add(p);
        HomePresetBox.Items.Add(SameAsAway);
        foreach (var p in StreamPresets.All) HomePresetBox.Items.Add(p);

        var w = existing?.Wake ?? new WakeConfig();
        if (existing != null)
        {
            Title = Heading.Text = "Edit PC";
            NameBox.Text = existing.Name;
            AddressBox.Text = existing.Address;
            var apps = existing.Apps.ToList();
            apps.Remove(existing.DefaultApp);
            apps.Insert(0, existing.DefaultApp);
            AppsBox.Text = string.Join(", ", apps);
            PresetBox.SelectedItem = existing.Preset;
            HomePresetBox.SelectedItem = existing.HomePreset ?? SameAsAway;
        }
        else
        {
            AppsBox.Text = "Desktop";
            if (prefill != null) { NameBox.Text = prefill.Name; AddressBox.Text = prefill.Address; }
            PresetBox.SelectedItem = StreamPresets.Default;
            HomePresetBox.SelectedItem = StreamPresets.MaxQuality; // fast home network: use it
            if (relayTemplate is { HasRelay: true }) w = new WakeConfig { RelayHost = relayTemplate.RelayHost, RelayPort = relayTemplate.RelayPort, RelayUser = relayTemplate.RelayUser };
        }

        MacBox.Text = w.Mac;
        _lanAddress = existing?.LanAddress;
        UseRelayBox.IsChecked = w.HasRelay;
        RelayHostBox.Text = w.RelayHost;
        RelayPortBox.Text = w.HasRelay ? w.RelayPort.ToString() : "22";
        RelayUserBox.Text = w.RelayUser;
        UpdateRelayPanel();
        Loaded += (_, _) => NameBox.Focus();
    }

    private void UpdateRelayPanel()
    {
        var on = UseRelayBox.IsChecked == true;
        RelayPanel.IsEnabled = on;
        RelayPanel.Opacity = RelayHint.Opacity = on ? 1 : 0.5;
    }

    private void UseRelay_Changed(object sender, RoutedEventArgs e) => UpdateRelayPanel();

    private readonly IReadOnlyDictionary<string, PresetSettings>? _custom;

    private const string SameAsAway = "Same as away";

    private string? SelectedHomePreset =>
        HomePresetBox.SelectedItem is string s && s != SameAsAway ? s : null;

    private void PresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var away = PresetBox.SelectedItem as string ?? StreamPresets.Default;
        var home = SelectedHomePreset ?? away;
        PresetHint.Text = home == away
            ? StreamPresets.Describe(away, _custom) + "."
            : $"At home: {StreamPresets.Describe(home, _custom)}.\nAway: {StreamPresets.Describe(away, _custom)}.\n" +
              "\"At home\" means this device is on the same network as the PC.";
    }

    private void NameBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NameBox.SelectedItem is not string name) return;
        var paired = _paired.FirstOrDefault(x => x.Name == name);
        if (string.IsNullOrWhiteSpace(AddressBox.Text) || _paired.Any(x => x.Address == AddressBox.Text))
            AddressBox.Text = paired.Address;
        var apps = Moonlight.AppsFor(name);
        if (apps.Count > 0)
        {
            var desktop = apps.FirstOrDefault(a => a == "Desktop");
            if (desktop != null) { apps.Remove(desktop); apps.Insert(0, desktop); }
            AppsBox.Text = string.Join(", ", apps);
        }
    }

    private string? _lanAddress;

    private async void DetectMac_Click(object sender, RoutedEventArgs e)
    {
        DetectMacButton.IsEnabled = false;
        var oldHint = MacHint.Text;
        MacHint.ClearValue(TextBlock.ForegroundProperty);
        MacHint.Text = "Looking for the PC on your network…";
        try
        {
            var (mac, lan, error) = await HomeNetwork.DetectMacAsync(AddressBox.Text.Trim(), _lanAddress);
            if (mac != null)
            {
                MacBox.Text = mac;
                _lanAddress = lan;
                MacHint.Text = $"Found it: {mac} (the PC is at {lan} on your home network).";
            }
            else
            {
                MacHint.Text = error;
                MacHint.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
            }
        }
        catch (Exception ex) { MacHint.Text = $"Couldn't detect it: {ex.Message}"; }
        finally { DetectMacButton.IsEnabled = true; if (MacHint.Text.Length == 0) MacHint.Text = oldHint; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var apps = AppsBox.Text.Split(',').Select(a => a.Trim()).Where(a => a.Length > 0).Distinct().ToList();
        var useRelay = UseRelayBox.IsChecked == true;
        var mac = MacBox.Text.Trim();
        var wake = new WakeConfig
        {
            Mac = Validation.IsMac(mac) ? Validation.NormalizeMac(mac) : mac,
            RelayHost = useRelay ? RelayHostBox.Text.Trim() : "",
            RelayPort = useRelay && int.TryParse(RelayPortBox.Text.Trim(), out var port) ? port : (useRelay ? 0 : 22),
            RelayUser = useRelay ? RelayUserBox.Text.Trim() : "",
        };
        var cfg = new HostConfig
        {
            Name = NameBox.Text.Trim(),
            Address = AddressBox.Text.Trim(),
            Apps = apps,
            DefaultApp = apps.FirstOrDefault() ?? "",
            Preset = PresetBox.SelectedItem as string ?? StreamPresets.Default,
            HomePreset = SelectedHomePreset,
            Wake = wake,
            LanAddress = _lanAddress ?? "",
        };

        var errors = Validation.ValidateHost(cfg);
        if (useRelay && string.IsNullOrWhiteSpace(wake.RelayHost)) errors.Add("enter the relay address, or untick the relay option");
        if (errors.Count > 0)
        {
            ErrorText.Text = string.Join("\n", errors.Distinct().Select(x => "• " + char.ToUpper(x[0]) + x[1..]));
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        Result = cfg;
        DialogResult = true;
    }
}
