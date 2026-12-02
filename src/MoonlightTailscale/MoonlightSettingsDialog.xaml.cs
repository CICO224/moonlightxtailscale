using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace MoonlightTailscale;

public partial class MoonlightSettingsDialog : Window
{
    private readonly AppConfig _cfg;
    private readonly MoonlightPrefs _original;
    private readonly bool _yuv444AtOpen;
    private bool _autoBitrate;
    private bool _loading = true;

    private sealed record Res(int Width, int Height, string Name) { public override string ToString() => Name; }
    private sealed record Fps(int Value) { public override string ToString() => $"{Value} FPS"; }

    /// <summary>Number of values written, after Save.</summary>
    public int Saved { get; private set; }

    public MoonlightSettingsDialog(AppConfig cfg, IEnumerable<HostConfig> hosts)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 24;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _cfg = cfg;
        _original = MoonlightSettings.Load();
        var p = _original;
        _yuv444AtOpen = p.Yuv444;
        _autoBitrate = p.AutoAdjustBitrate;

        // Resolution: common sizes, this screen's size, and whatever is saved now.
        var screen = Display.Primary();
        var res = new List<Res> { new(1280, 720, "720p"), new(1920, 1080, "1080p"), new(2560, 1440, "1440p"), new(3840, 2160, "4K") };
        if (screen.Width >= 640 && screen.Height >= 480)
        {
            var match = res.FindIndex(r => r.Width == screen.Width && r.Height == screen.Height);
            var native = new Res(screen.Width, screen.Height, $"This screen ({screen.Width} × {screen.Height})");
            if (match >= 0) res[match] = native; else res.Add(native);
        }
        if (!res.Any(r => r.Width == p.Width && r.Height == p.Height)) res.Add(new(p.Width, p.Height, $"{p.Width} × {p.Height}"));
        foreach (var r in res.OrderBy(r => r.Width * r.Height)) ResolutionBox.Items.Add(r);
        ResolutionBox.SelectedItem = ResolutionBox.Items.Cast<Res>().First(r => r.Width == p.Width && r.Height == p.Height);

        var fps = new SortedSet<int> { 30, 60, 90, 120, 144, 165, 240, p.Fps };
        if (screen.Hz >= 30) fps.Add(screen.Hz);
        foreach (var f in fps) FpsBox.Items.Add(new Fps(f));
        FpsBox.SelectedItem = FpsBox.Items.Cast<Fps>().First(f => f.Value == p.Fps);

        BitrateSlider.Maximum = Math.Max(MoonlightSettings.MaxBitrate, p.BitrateKbps) / 1000.0;
        BitrateSlider.Value = p.BitrateKbps / 1000.0;

        foreach (var s in MoonlightPrefs.WindowModes) WindowModeBox.Items.Add(s);
        WindowModeBox.SelectedIndex = p.WindowMode;
        foreach (var c in MoonlightPrefs.VideoCodecs) CodecBox.Items.Add(c);
        CodecBox.SelectedItem = MoonlightPrefs.VideoCodecs.First(c => c.Value == p.VideoCodec);
        foreach (var s in MoonlightPrefs.VideoDecoders) DecoderBox.Items.Add(s);
        DecoderBox.SelectedIndex = p.VideoDecoder;
        foreach (var s in MoonlightPrefs.AudioConfigs) AudioBox.Items.Add(s);
        AudioBox.SelectedIndex = p.AudioConfig;
        foreach (var s in MoonlightPrefs.CaptureSysKeysModes) SysKeysBox.Items.Add(s);
        SysKeysBox.SelectedIndex = p.CaptureSysKeys;

        VSyncBox.IsChecked = p.VSync;
        FramePacingBox.IsChecked = p.FramePacing;
        HdrBox.IsChecked = p.Hdr;
        Yuv444Box.IsChecked = p.Yuv444;
        HostAudioBox.IsChecked = p.HostAudio;
        MuteBox.IsChecked = p.MuteOnFocusLoss;
        GameOptsBox.IsChecked = p.GameOptimizations;
        QuitAfterBox.IsChecked = p.QuitAppAfter;
        OverlayBox.IsChecked = p.PerfOverlay;
        MultiControllerBox.IsChecked = p.MultiController;
        GamepadMouseBox.IsChecked = p.GamepadMouse;
        BackgroundGamepadBox.IsChecked = p.BackgroundGamepad;

        if (MoonlightSettings.IsMoonlightRunning()) RunningBanner.Visibility = Visibility.Visible;
        var overridden = hosts.Where(h => h.Preset != StreamPresets.Default || h.PresetFor(true) != StreamPresets.Default).Select(h => h.Name).ToList();
        if (overridden.Count > 0)
        {
            PresetNote.Text = $"Note: {string.Join(", ", overridden)} {(overridden.Count == 1 ? "uses" : "use")} a stream quality preset (at home or away), which overrides resolution, frame rate and bitrate here. Choose Default for it (right-click the PC › Edit) to use these.";
            PresetNote.Visibility = Visibility.Visible;
        }
        _loading = false;
        UpdateBitrateLabel();
    }

    private int SelectedBitrate => (int)Math.Round(BitrateSlider.Value * 1000);

    private int Recommended()
    {
        var r = (Res)ResolutionBox.SelectedItem;
        return MoonlightSettings.RecommendedBitrate(r.Width, r.Height, ((Fps)FpsBox.SelectedItem).Value, Yuv444Box.IsChecked == true);
    }

    private void UpdateBitrateLabel()
    {
        if (ResolutionBox.SelectedItem == null || FpsBox.SelectedItem == null) return;
        BitrateLabel.Text = $"Bitrate: {BitrateSlider.Value:0.#} Mbps" + (_autoBitrate ? " (recommended)" : "");
        RecommendedButton.IsEnabled = !_autoBitrate || SelectedBitrate != Recommended();
    }

    private void SetBitrate(int kbps)
    {
        _loading = true;
        BitrateSlider.Maximum = Math.Max(BitrateSlider.Maximum, kbps / 1000.0);
        BitrateSlider.Value = kbps / 1000.0;
        _loading = false;
    }

    // Like Moonlight: while the bitrate is on "recommended", it follows resolution and frame rate.
    private void Video_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (_autoBitrate) SetBitrate(Recommended());
        UpdateBitrateLabel();
    }

    private void Bitrate_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _autoBitrate = false;
        UpdateBitrateLabel();
    }

    private void Recommended_Click(object sender, RoutedEventArgs e)
    {
        _autoBitrate = true;
        SetBitrate(Recommended());
        UpdateBitrateLabel();
    }

    private void OpenMoonlight_Click(object sender, RoutedEventArgs e)
    {
        try { Moonlight.Open(_cfg); }
        catch (Exception ex) { MessageDialog.Show(this, "Moonlight", $"Couldn't open Moonlight: {ex.Message}", MessageDialogButtons.Ok, MessageDialogIcon.Error); }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var r = (Res)ResolutionBox.SelectedItem;
        var yuv = Yuv444Box.IsChecked == true;
        // Turning on 4:4:4 doubles the recommended bitrate; keep "recommended" in step.
        if (_autoBitrate && yuv != _yuv444AtOpen) SetBitrate(Recommended());
        var updated = _original with
        {
            Width = r.Width,
            Height = r.Height,
            Fps = ((Fps)FpsBox.SelectedItem).Value,
            BitrateKbps = SelectedBitrate,
            AutoAdjustBitrate = _autoBitrate,
            WindowMode = WindowModeBox.SelectedIndex,
            VideoCodec = ((Choice)CodecBox.SelectedItem).Value,
            VideoDecoder = DecoderBox.SelectedIndex,
            AudioConfig = AudioBox.SelectedIndex,
            CaptureSysKeys = SysKeysBox.SelectedIndex,
            VSync = VSyncBox.IsChecked == true,
            FramePacing = FramePacingBox.IsChecked == true,
            Hdr = HdrBox.IsChecked == true,
            Yuv444 = yuv,
            HostAudio = HostAudioBox.IsChecked == true,
            MuteOnFocusLoss = MuteBox.IsChecked == true,
            GameOptimizations = GameOptsBox.IsChecked == true,
            QuitAppAfter = QuitAfterBox.IsChecked == true,
            PerfOverlay = OverlayBox.IsChecked == true,
            MultiController = MultiControllerBox.IsChecked == true,
            GamepadMouse = GamepadMouseBox.IsChecked == true,
            BackgroundGamepad = BackgroundGamepadBox.IsChecked == true,
        };
        try
        {
            Saved = MoonlightSettings.Save(_original, updated);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"Couldn't save Moonlight's settings: {ex.Message}";
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
