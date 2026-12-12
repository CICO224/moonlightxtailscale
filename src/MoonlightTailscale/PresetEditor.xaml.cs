using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace MoonlightTailscale;

/// <summary>Edits one quality preset: resolution, frame rate, bitrate and a few advanced options.</summary>
public partial class PresetEditor : Window
{
    private readonly string _preset;
    private readonly (int Width, int Height, int Hz) _screen;
    private bool _loading = true;

    private sealed record Choice<T>(T Value, string Name) { public override string ToString() => Name; }

    /// <summary>The edited values, after Save.</summary>
    public PresetSettings? Result { get; private set; }

    public PresetEditor(string preset, PresetSettings current, (int Width, int Height, int Hz)? screen = null)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 24;
        _preset = preset;
        _screen = screen ?? Display.Primary();
        Title = $"Edit {preset}";
        Heading.Text = preset;

        foreach (var c in StreamPresets.Codecs) CodecBox.Items.Add(new Choice<string>(c, c == "auto" ? "Automatic" : c));
        foreach (var box in new[] { HdrBox, VSyncBox, PacingBox })
        {
            box.Items.Add(new Choice<bool?>(null, "Moonlight's setting"));
            box.Items.Add(new Choice<bool?>(true, "On"));
            box.Items.Add(new Choice<bool?>(false, "Off"));
        }
        Load(current);
        _loading = false;
        Update();
    }

    /// <summary>Resolutions this screen can use (bigger ones would only be scaled down), plus the current one.</summary>
    internal static List<int> HeightOptions((int Width, int Height, int Hz) screen, int current)
    {
        var known = screen.Width >= 640 && screen.Height >= 480;
        var list = StreamPresets.Heights.Where(h => h != 0 && (!known || h == 720 || h * 16 / 9 <= screen.Width)).ToList();
        if (current != 0 && !list.Contains(current)) list.Add(current);
        list.Sort();
        list.Add(0);
        return list;
    }

    /// <summary>Frame rates this screen can show (up to its refresh rate), plus the current one.</summary>
    internal static List<int> FpsOptions((int Width, int Height, int Hz) screen, int current)
    {
        var list = StreamPresets.FrameRates.Where(f => screen.Hz < 30 || f <= Math.Max(screen.Hz, 60)).ToList();
        if (current != 0 && !list.Contains(current)) list.Add(current);
        list.Sort();
        list.Add(0);
        return list;
    }

    private void Load(PresetSettings s)
    {
        var loading = _loading;
        _loading = true;
        ResolutionBox.Items.Clear();
        foreach (var h in HeightOptions(_screen, s.Height))
            ResolutionBox.Items.Add(new Choice<int>(h, h == 0 && _screen.Width >= 640 ? $"This screen ({_screen.Width} × {_screen.Height})" : StreamPresets.HeightName(h)));
        FpsBox.Items.Clear();
        foreach (var f in FpsOptions(_screen, s.Fps))
            FpsBox.Items.Add(new Choice<int>(f, f == 0 ? (_screen.Hz >= 30 ? $"This screen ({_screen.Hz} Hz)" : "This screen's refresh rate") : $"{f} fps"));
        Select(ResolutionBox, s.Height);
        Select(FpsBox, s.Fps);
        BitrateSlider.Value = Math.Clamp(s.BitrateKbps / 1000.0, BitrateSlider.Minimum, BitrateSlider.Maximum);
        Select(CodecBox, s.Codec);
        Select(HdrBox, s.Hdr);
        Select(VSyncBox, s.VSync);
        Select(PacingBox, s.FramePacing);
        ScreenNote.Text = _screen.Width >= 640
            ? $"This screen is {_screen.Width} × {_screen.Height}{(_screen.Hz >= 30 ? $" at {_screen.Hz} Hz" : "")}. The stream keeps its shape and is never bigger than it."
            : "The stream keeps this screen's shape and is never bigger than it.";
        _loading = loading;
    }

    private static void Select<T>(ComboBox box, T value) =>
        box.SelectedItem = box.Items.Cast<Choice<T>>().FirstOrDefault(c => Equals(c.Value, value)) ?? box.Items[0];

    private static T Value<T>(ComboBox box, T fallback) => box.SelectedItem is Choice<T> c ? c.Value : fallback;

    private PresetSettings Current() => new()
    {
        Height = Value(ResolutionBox, 1080),
        Fps = Value(FpsBox, 60),
        BitrateKbps = (int)Math.Round(BitrateSlider.Value * 1000),
        Codec = Value(CodecBox, "auto"),
        Hdr = Value<bool?>(HdrBox, null),
        VSync = Value<bool?>(VSyncBox, null),
        FramePacing = Value<bool?>(PacingBox, null),
    };

    private void Changed(object sender, RoutedEventArgs e) { if (!_loading) Update(); }

    private void Update()
    {
        var s = Current();
        SummaryText.Text = StreamPresets.Summary(s, _screen);
        BitrateLabel.Text = $"Bitrate: {StreamPresets.Mbps(s.BitrateKbps)}";
        DataText.Text = StreamPresets.DataPerHour(s.BitrateKbps) + ". Lower it on a phone hotspot or if the stream stutters.";
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        Load(StreamPresets.DefaultsFor(_preset));
        Update();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Result = Current();
        Result.Normalize();
        DialogResult = true;
    }
}
