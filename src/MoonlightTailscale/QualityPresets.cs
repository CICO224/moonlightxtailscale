using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace MoonlightTailscale;

/// <summary>What one quality preset asks Moonlight for. Each preset starts from <see cref="StreamPresets.DefaultsFor"/>.</summary>
public sealed class PresetSettings
{
    /// <summary>720, 1080, 1440 or 2160, shaped to this screen; 0 = this screen's resolution.</summary>
    public int Height { get; set; } = 1080;
    /// <summary>Frames per second; 0 = this screen's refresh rate.</summary>
    public int Fps { get; set; } = 60;
    public int BitrateKbps { get; set; } = 20000;
    /// <summary>"auto", "H.264", "HEVC" or "AV1".</summary>
    public string Codec { get; set; } = "auto";
    /// <summary>null = Moonlight's own setting.</summary>
    public bool? Hdr { get; set; }
    public bool? VSync { get; set; }
    public bool? FramePacing { get; set; }

    public PresetSettings Clone() => (PresetSettings)MemberwiseClone();

    public bool SameAs(PresetSettings o) =>
        Height == o.Height && Fps == o.Fps && BitrateKbps == o.BitrateKbps && Codec == o.Codec &&
        Hdr == o.Hdr && VSync == o.VSync && FramePacing == o.FramePacing;

    /// <summary>Puts out-of-range values (hand-edited config.json) back in range.</summary>
    public void Normalize()
    {
        if (!StreamPresets.Heights.Contains(Height)) Height = 1080;
        if (Fps != 0) Fps = Math.Clamp(Fps, 10, 240);
        BitrateKbps = Math.Clamp(BitrateKbps, StreamPresets.MinBitrate, StreamPresets.MaxBitrate);
        Codec = StreamPresets.Codecs.FirstOrDefault(c => c.Equals(Codec, StringComparison.OrdinalIgnoreCase)) ?? "auto";
    }
}

public static class StreamPresets
{
    public const string Default = "Default";
    public const string BatterySaver = "Battery saver";
    public const string Balanced = "Balanced";
    public const string MaxQuality = "Max quality";

    public static readonly string[] All = { Default, BatterySaver, Balanced, MaxQuality };
    /// <summary>The presets you can edit (Default is Moonlight's own settings).</summary>
    public static readonly string[] Editable = { BatterySaver, Balanced, MaxQuality };
    public static readonly int[] Heights = { 0, 720, 1080, 1440, 2160 };
    public static readonly int[] FrameRates = { 30, 60, 90, 120, 144, 165, 240 };
    public static readonly string[] Codecs = { "auto", "H.264", "HEVC", "AV1" };
    public const int MinBitrate = 1000, MaxBitrate = 150000;

    /// <summary>Choices for "Stream quality for every PC" (Settings and the tray). Null = each PC's own choice.</summary>
    public static readonly (string? Preset, string Name)[] ForEveryPc =
    {
        (null, "Each PC's own choice"),
        (BatterySaver, BatterySaver),
        (Balanced, Balanced),
        (MaxQuality, MaxQuality),
        (Default, "Moonlight's settings"),
    };

    public static PresetSettings DefaultsFor(string preset) => preset switch
    {
        BatterySaver => new() { Height = 720, Fps = 30, BitrateKbps = 5000 },
        MaxQuality => new() { Height = 0, Fps = 0, BitrateKbps = 80000 },
        _ => new() { Height = 1080, Fps = 60, BitrateKbps = 20000 },
    };

    /// <summary>The preset's values: your own if you changed them, otherwise the defaults. Null for Default.</summary>
    public static PresetSettings? Get(string preset, IReadOnlyDictionary<string, PresetSettings>? custom) =>
        preset == Default ? null : custom != null && custom.TryGetValue(preset, out var s) ? s : DefaultsFor(preset);

    public static string HeightName(int height) => height switch
    {
        0 => "This screen's resolution",
        2160 => "4K",
        _ => $"{height}p",
    };

    public static string Describe(string preset, IReadOnlyDictionary<string, PresetSettings>? custom = null)
    {
        var s = Get(preset, custom);
        if (s == null) return "Uses Moonlight's own settings";
        var parts = new List<string>
        {
            s.Height == 0 && s.Fps == 0 ? "This screen's resolution and refresh rate"
                : s.Height == 0 ? "This screen's resolution" : $"{HeightName(s.Height)}, shaped to this screen",
        };
        if (s.Fps != 0) parts.Add($"{s.Fps} fps");
        else if (s.Height != 0) parts.Add("this screen's refresh rate");
        parts.Add(Mbps(s.BitrateKbps));
        parts.AddRange(Extras(s));
        return string.Join(" · ", parts);
    }

    /// <summary>What a stream will actually be on this screen, e.g. "1920 × 1200 · 60 fps · 20 Mbps".</summary>
    public static string Summary(PresetSettings s, (int Width, int Height, int Hz) screen)
    {
        var (size, fps) = Resolve(s, screen);
        var parts = new List<string>
        {
            size is var (w, h) ? $"{w} × {h}" : "This screen's resolution",
            fps is int f ? $"{f} fps" : "this screen's refresh rate",
            Mbps(s.BitrateKbps),
        };
        parts.AddRange(Extras(s));
        return string.Join(" · ", parts);
    }

    /// <summary>"Uses up to about 9 GB per hour" for a bitrate (Mbps × 3600 s ÷ 8 bits ÷ 1000).</summary>
    public static string DataPerHour(int kbps)
    {
        var gb = kbps / 1000.0 * 0.45;
        var text = gb < 10 ? gb.ToString("0.#", CultureInfo.InvariantCulture) : Math.Round(gb).ToString(CultureInfo.InvariantCulture);
        return $"Uses up to about {text} GB of data per hour";
    }

    public static string Mbps(int kbps) => $"{(kbps / 1000.0).ToString("0.#", CultureInfo.InvariantCulture)} Mbps";

    private static IEnumerable<string> Extras(PresetSettings s)
    {
        if (s.Codec != "auto") yield return s.Codec;
        if (s.Hdr != null) yield return s.Hdr == true ? "HDR" : "no HDR";
        if (s.VSync != null) yield return s.VSync == true ? "V-Sync" : "no V-Sync";
        if (s.FramePacing != null) yield return s.FramePacing == true ? "frame pacing" : "no frame pacing";
    }

    private static bool Known((int Width, int Height, int Hz) s) => s.Width >= 640 && s.Height >= 480;

    /// <summary>
    /// Stream size and frame rate on this screen. A fixed height keeps this screen's shape (a 16:10 laptop gets
    /// 1920x1200, not 1920x1080) and never scales up. Null = unknown screen, so Moonlight decides.
    /// </summary>
    public static ((int W, int H)? Size, int? Fps) Resolve(PresetSettings p, (int Width, int Height, int Hz) s)
    {
        int? fps = p.Fps != 0 ? p.Fps : s.Hz >= 30 ? Math.Min(s.Hz, 240) : null;
        if (p.Height == 0) return (Known(s) ? (s.Width, s.Height) : null, fps);
        var width = p.Height * 16 / 9;
        if (!Known(s)) return ((width, p.Height), fps);
        var (w, h) = s.Width <= width ? (s.Width, s.Height) : (width, (int)Math.Round((double)s.Height * width / s.Width));
        return ((w, h - h % 2), fps);
    }

    /// <summary>Moonlight (5+) command-line options for these settings.</summary>
    public static List<string> Args(PresetSettings p, (int Width, int Height, int Hz) screen)
    {
        var args = new List<string>();
        var (size, fps) = Resolve(p, screen);
        if (size is var (w, h))
        {
            // Plain 16:9 sizes use Moonlight's own flags (--720, --1080, …).
            if (p.Height != 0 && h == p.Height && w == p.Height * 16 / 9) args.Add(p.Height == 2160 ? "--4K" : $"--{p.Height}");
            else args.AddRange(new[] { "--resolution", $"{w}x{h}" });
        }
        if (fps is int f) args.AddRange(new[] { "--fps", f.ToString(CultureInfo.InvariantCulture) });
        args.AddRange(new[] { "--bitrate", p.BitrateKbps.ToString(CultureInfo.InvariantCulture) });
        if (p.Codec != "auto") args.AddRange(new[] { "--video-codec", p.Codec });
        Toggle(args, "hdr", p.Hdr);
        Toggle(args, "vsync", p.VSync);
        Toggle(args, "frame-pacing", p.FramePacing);
        return args;
    }

    private static void Toggle(List<string> args, string name, bool? on)
    {
        if (on != null) args.Add(on == true ? $"--{name}" : $"--no-{name}");
    }
}

/// <summary>The preset one click uses right now, and why.</summary>
public readonly record struct QualityChoice(string Preset, string Reason)
{
    public const string FromTray = "for every PC", OnBattery = "on battery", Home = "home", Away = "away";

    /// <summary>
    /// "For every PC" (picked in the tray or Settings) wins, then Battery saver when unplugged, then the PC's own
    /// home/away choice.
    /// </summary>
    public static QualityChoice Resolve(AppConfig? cfg, HostConfig host, bool atHome, bool onBattery)
    {
        if (cfg?.QualityForAll is string all) return new(all, FromTray);
        if (cfg?.BatterySaverOnBattery == true && onBattery) return new(StreamPresets.BatterySaver, OnBattery);
        var split = host.HomePreset != null && host.HomePreset != host.Preset;
        return new(host.PresetFor(atHome), split ? atHome ? Home : Away : "");
    }

    /// <summary>" · Balanced (on battery)" for status lines; empty for Moonlight's own settings with no reason.</summary>
    public string Suffix
    {
        get
        {
            var name = Preset == StreamPresets.Default ? "Moonlight settings" : Preset;
            if (Reason == "") return Preset == StreamPresets.Default ? "" : $" · {name}";
            return $" · {name} ({Reason})";
        }
    }
}

/// <summary>Whether this device is running on battery.</summary>
public static class Power
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    public static bool OnBattery() => GetSystemPowerStatus(out var s) && s.ACLineStatus == 0;
}
