using System.Collections.Generic;
using Xunit;

namespace MoonlightTailscale.Tests;

public class CustomPresetTests
{
    private static readonly (int, int, int) Laptop1610 = (1920, 1200, 60);
    private static HostConfig Pc(string preset, string? home = null) =>
        new() { Name = "HOME-PC", Address = "100.64.0.10", Preset = preset, HomePreset = home };

    [Fact]
    public void Edited_preset_changes_the_stream_arguments()
    {
        var custom = new Dictionary<string, PresetSettings>
        {
            [StreamPresets.Balanced] = new() { Height = 1440, Fps = 120, BitrateKbps = 35000 },
        };
        Assert.Equal(new[] { "--1440", "--fps", "120", "--bitrate", "35000", "stream", "HOME-PC", "Desktop" },
            Moonlight.StreamArgs(Pc(StreamPresets.Balanced), "Desktop", StreamPresets.Balanced, custom, (3840, 2160, 144)));
    }

    [Fact]
    public void Four_k_uses_its_own_flag_and_still_fits_a_16_10_screen()
    {
        var s = new PresetSettings { Height = 2160, Fps = 60, BitrateKbps = 80000 };
        Assert.Equal("--4K", StreamPresets.Args(s, (3840, 2160, 60))[0]);
        Assert.Equal(new[] { "--resolution", "1920x1200" }, StreamPresets.Args(s, Laptop1610)[..2]);
    }

    [Fact]
    public void Advanced_options_are_passed_only_when_set()
    {
        var s = new PresetSettings { Height = 1080, Fps = 60, BitrateKbps = 20000, Codec = "HEVC", Hdr = true, VSync = false };
        var args = StreamPresets.Args(s, (1920, 1080, 60));
        Assert.Equal(new[] { "--1080", "--fps", "60", "--bitrate", "20000", "--video-codec", "HEVC", "--hdr", "--no-vsync" }, args);
        Assert.DoesNotContain(args, a => a.Contains("frame-pacing"));
    }

    [Fact]
    public void Screen_refresh_rate_follows_this_screen()
    {
        var s = new PresetSettings { Height = 720, Fps = 0, BitrateKbps = 5000 };
        Assert.Equal(new[] { "--720", "--fps", "144", "--bitrate", "5000" }, StreamPresets.Args(s, (2560, 1440, 144)));
        Assert.Equal(new[] { "--720", "--bitrate", "5000" }, StreamPresets.Args(s, (0, 0, 0)));
    }

    [Fact]
    public void Unedited_presets_keep_the_original_values()
    {
        foreach (var p in StreamPresets.Editable)
            Assert.True(StreamPresets.Get(p, new Dictionary<string, PresetSettings>())!.SameAs(StreamPresets.DefaultsFor(p)));
        Assert.Null(StreamPresets.Get(StreamPresets.Default, null));
    }

    [Fact]
    public void Descriptions_show_your_values()
    {
        Assert.Equal("720p, shaped to this screen · 30 fps · 5 Mbps", StreamPresets.Describe(StreamPresets.BatterySaver));
        Assert.Equal("This screen's resolution and refresh rate · 80 Mbps", StreamPresets.Describe(StreamPresets.MaxQuality));
        var custom = new Dictionary<string, PresetSettings> { [StreamPresets.BatterySaver] = new() { Height = 1080, Fps = 30, BitrateKbps = 8500, Codec = "AV1" } };
        Assert.Equal("1080p, shaped to this screen · 30 fps · 8.5 Mbps · AV1", StreamPresets.Describe(StreamPresets.BatterySaver, custom));
    }

    [Fact]
    public void Summary_shows_the_real_stream_size() =>
        Assert.Equal("1920 × 1200 · 60 fps · 20 Mbps", StreamPresets.Summary(StreamPresets.DefaultsFor(StreamPresets.Balanced), Laptop1610));

    [Theory]
    [InlineData(20000, "Uses up to about 9 GB of data per hour")]
    [InlineData(5000, "Uses up to about 2.3 GB of data per hour")]
    [InlineData(80000, "Uses up to about 36 GB of data per hour")]
    public void Data_use_estimate(int kbps, string text) => Assert.Equal(text, StreamPresets.DataPerHour(kbps));

    [Fact]
    public void Bad_values_in_config_are_fixed_on_load()
    {
        var cfg = ConfigStore.Parse("""
            { "qualityForAll": "Ultra", "customPresets": {
                "Balanced": { "height": 999, "fps": 1000, "bitrateKbps": 1, "codec": "hevc" },
                "Nope": { "height": 720 } } }
            """, out _)!;
        Assert.Null(cfg.QualityForAll);
        var b = Assert.Single(cfg.CustomPresets).Value;
        Assert.Equal((1080, 240, StreamPresets.MinBitrate, "HEVC"), (b.Height, b.Fps, b.BitrateKbps, b.Codec));
    }

    [Fact]
    public void Quality_for_every_pc_wins_then_battery_then_home_and_away()
    {
        var pc = Pc(StreamPresets.Balanced, home: StreamPresets.MaxQuality);
        var cfg = new AppConfig { BatterySaverOnBattery = true };
        Assert.Equal(new QualityChoice(StreamPresets.MaxQuality, QualityChoice.Home), QualityChoice.Resolve(cfg, pc, atHome: true, onBattery: false));
        Assert.Equal(new QualityChoice(StreamPresets.BatterySaver, QualityChoice.OnBattery), QualityChoice.Resolve(cfg, pc, atHome: true, onBattery: true));
        cfg.QualityForAll = StreamPresets.Default;
        Assert.Equal(new QualityChoice(StreamPresets.Default, QualityChoice.FromTray), QualityChoice.Resolve(cfg, pc, atHome: true, onBattery: true));
        Assert.Equal(" · Moonlight settings (for every PC)", QualityChoice.Resolve(cfg, pc, true, true).Suffix);
    }

    [Fact]
    public void Battery_rule_off_ignores_the_charger() =>
        Assert.Equal(StreamPresets.Balanced, QualityChoice.Resolve(new AppConfig(), Pc(StreamPresets.Balanced), false, onBattery: true).Preset);

    [Fact]
    public void Editor_offers_only_what_this_screen_can_show()
    {
        Assert.Equal(new[] { 720, 1080, 0 }, PresetEditor.HeightOptions((1920, 1200, 60), 1080));
        Assert.Equal(new[] { 720, 1080, 2160, 0 }, PresetEditor.HeightOptions((1920, 1080, 60), 2160)); // keeps a saved value
        Assert.Equal(new[] { 30, 60, 0 }, PresetEditor.FpsOptions((1920, 1080, 60), 60));
        Assert.Equal(new[] { 30, 60, 90, 120, 144, 0 }, PresetEditor.FpsOptions((2560, 1440, 144), 0));
    }
}
