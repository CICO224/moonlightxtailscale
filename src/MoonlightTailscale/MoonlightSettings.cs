using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace MoonlightTailscale;

/// <summary>
/// Moonlight's own stream settings (the ones on its Settings page), stored by Moonlight in
/// HKCU\Software\Moonlight Game Streaming Project\Moonlight. Only the values listed here are
/// ever read or written; pairing keys and certificates in the same place are never touched.
/// </summary>
public sealed record MoonlightPrefs
{
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1080;
    public int Fps { get; init; } = 60;
    public int BitrateKbps { get; init; } = 20000;
    public bool AutoAdjustBitrate { get; init; } = true;
    public int WindowMode { get; init; }          // 0 fullscreen, 1 borderless windowed, 2 windowed
    public bool VSync { get; init; } = true;
    public bool FramePacing { get; init; }
    public int AudioConfig { get; init; }         // 0 stereo, 1 5.1, 2 7.1
    public bool HostAudio { get; init; }
    public bool MuteOnFocusLoss { get; init; }
    public int VideoCodec { get; init; }          // 0 auto, 1 H.264, 2 HEVC, 4 AV1
    public int VideoDecoder { get; init; }        // 0 auto, 1 hardware, 2 software
    public bool Hdr { get; init; }
    public bool Yuv444 { get; init; }
    public bool GameOptimizations { get; init; } = true;
    public bool QuitAppAfter { get; init; }
    public bool PerfOverlay { get; init; }
    public int CaptureSysKeys { get; init; }      // 0 never, 1 fullscreen only, 2 always
    public bool GamepadMouse { get; init; } = true;
    public bool MultiController { get; init; } = true;
    public bool BackgroundGamepad { get; init; }

    public static readonly string[] WindowModes = { "Fullscreen", "Borderless windowed", "Windowed" };
    public static readonly string[] AudioConfigs = { "Stereo", "5.1 surround", "7.1 surround" };
    public static readonly Choice[] VideoCodecs = { new(0, "Automatic (recommended)"), new(1, "H.264"), new(2, "HEVC (H.265)"), new(4, "AV1") };
    public static readonly string[] VideoDecoders = { "Automatic (recommended)", "Force hardware decoding", "Force software decoding" };
    public static readonly string[] CaptureSysKeysModes = { "Never", "In fullscreen only", "Always" };
}

/// <summary>A dropdown entry whose stored number isn't its position in the list.</summary>
public sealed record Choice(int Value, string Name) { public override string ToString() => Name; }

public static class MoonlightSettings
{
    public const string KeyPath = @"Software\Moonlight Game Streaming Project\Moonlight";
    public const int MinBitrate = 500, MaxBitrate = 150000, MaxUnlockedBitrate = 500000;

    /// <summary>Registry names, in Moonlight's spelling. Nothing outside this list is read or written.</summary>
    private static readonly (string Name, Func<MoonlightPrefs, object> Get, Func<MoonlightPrefs, object?, MoonlightPrefs> Set)[] Fields =
    {
        ("width", p => p.Width, (p, v) => p with { Width = Int(v, p.Width) }),
        ("height", p => p.Height, (p, v) => p with { Height = Int(v, p.Height) }),
        ("fps", p => p.Fps, (p, v) => p with { Fps = Int(v, p.Fps) }),
        ("bitrate", p => p.BitrateKbps, (p, v) => p with { BitrateKbps = Int(v, p.BitrateKbps) }),
        ("autoadjustbitrate", p => p.AutoAdjustBitrate, (p, v) => p with { AutoAdjustBitrate = Bool(v, p.AutoAdjustBitrate) }),
        ("windowmode", p => p.WindowMode, (p, v) => p with { WindowMode = Int(v, p.WindowMode) }),
        ("vsync", p => p.VSync, (p, v) => p with { VSync = Bool(v, p.VSync) }),
        ("framepacing", p => p.FramePacing, (p, v) => p with { FramePacing = Bool(v, p.FramePacing) }),
        ("audiocfg", p => p.AudioConfig, (p, v) => p with { AudioConfig = Int(v, p.AudioConfig) }),
        ("hostaudio", p => p.HostAudio, (p, v) => p with { HostAudio = Bool(v, p.HostAudio) }),
        ("muteonfocusloss", p => p.MuteOnFocusLoss, (p, v) => p with { MuteOnFocusLoss = Bool(v, p.MuteOnFocusLoss) }),
        ("videocfg", p => p.VideoCodec, (p, v) => p with { VideoCodec = Int(v, p.VideoCodec) }),
        ("videodec", p => p.VideoDecoder, (p, v) => p with { VideoDecoder = Int(v, p.VideoDecoder) }),
        ("hdr", p => p.Hdr, (p, v) => p with { Hdr = Bool(v, p.Hdr) }),
        ("yuv444", p => p.Yuv444, (p, v) => p with { Yuv444 = Bool(v, p.Yuv444) }),
        ("gameopts", p => p.GameOptimizations, (p, v) => p with { GameOptimizations = Bool(v, p.GameOptimizations) }),
        ("quitAppAfter", p => p.QuitAppAfter, (p, v) => p with { QuitAppAfter = Bool(v, p.QuitAppAfter) }),
        ("showperfoverlay", p => p.PerfOverlay, (p, v) => p with { PerfOverlay = Bool(v, p.PerfOverlay) }),
        ("capturesyskeys", p => p.CaptureSysKeys, (p, v) => p with { CaptureSysKeys = Int(v, p.CaptureSysKeys) }),
        ("gamepadmouse", p => p.GamepadMouse, (p, v) => p with { GamepadMouse = Bool(v, p.GamepadMouse) }),
        ("multicontroller", p => p.MultiController, (p, v) => p with { MultiController = Bool(v, p.MultiController) }),
        ("backgroundgamepad", p => p.BackgroundGamepad, (p, v) => p with { BackgroundGamepad = Bool(v, p.BackgroundGamepad) }),
    };

    public static IEnumerable<string> ManagedNames => Fields.Select(f => f.Name);

    /// <summary>Moonlight's suggested bitrate (Kbps), the same formula Moonlight uses for its default.</summary>
    public static int RecommendedBitrate(int width, int height, int fps, bool yuv444)
    {
        (int Pixels, double Factor)[] table = { (640 * 360, 1), (854 * 480, 2), (1280 * 720, 5), (1920 * 1080, 10), (2560 * 1440, 20), (3840 * 2160, 40) };
        double fpsFactor = (fps <= 60 ? fps : Math.Sqrt(fps / 60.0) * 60.0) / 30.0;
        long pixels = (long)width * height;
        double res = table[^1].Factor;
        for (int i = 0; i < table.Length; i++)
        {
            if (pixels > table[i].Pixels) continue;
            res = i == 0 || pixels == table[i].Pixels
                ? table[i].Factor
                : (double)(pixels - table[i - 1].Pixels) / (table[i].Pixels - table[i - 1].Pixels) * (table[i].Factor - table[i - 1].Factor) + table[i - 1].Factor;
            break;
        }
        if (yuv444) res *= 2;
        return (int)Math.Round(res * fpsFactor, MidpointRounding.AwayFromZero) * 1000;
    }

    private static int Int(object? v, int fallback) => v switch
    {
        int i => i,
        long l when l is >= int.MinValue and <= int.MaxValue => (int)l,
        string s when int.TryParse(s, out var i) => i,
        _ => fallback,
    };

    private static bool Bool(object? v, bool fallback) => v switch
    {
        bool b => b,
        int i => i != 0,
        string s when bool.TryParse(s, out var b) => b,
        string s when int.TryParse(s, out var i) => i != 0,
        _ => fallback,
    };

    /// <summary>Builds settings from raw values (registry or test data). Unknown or missing values keep Moonlight's defaults.</summary>
    public static MoonlightPrefs FromValues(Func<string, object?> get)
    {
        var p = new MoonlightPrefs();
        foreach (var f in Fields) p = f.Set(p, get(f.Name));
        if (p.VideoCodec == 3) p = p with { VideoCodec = 2 }; // old "HEVC HDR" value: Moonlight treats it as HEVC
        return Normalize(p);
    }

    /// <summary>Keeps every value inside the range Moonlight accepts.</summary>
    public static MoonlightPrefs Normalize(MoonlightPrefs p) => p with
    {
        Width = Math.Clamp(p.Width, 256, 8192),
        Height = Math.Clamp(p.Height, 256, 8192),
        Fps = Math.Clamp(p.Fps, 10, 500),
        BitrateKbps = Math.Clamp(p.BitrateKbps, MinBitrate, MaxUnlockedBitrate),
        WindowMode = InRange(p.WindowMode, 0, 2),
        AudioConfig = InRange(p.AudioConfig, 0, 2),
        VideoCodec = p.VideoCodec is 0 or 1 or 2 or 4 ? p.VideoCodec : 0,
        VideoDecoder = InRange(p.VideoDecoder, 0, 2),
        CaptureSysKeys = InRange(p.CaptureSysKeys, 0, 2),
    };

    private static int InRange(int v, int min, int max) => v < min || v > max ? 0 : v;

    /// <summary>The values that differ between two settings, in Moonlight's registry format (numbers as DWORD, switches as "true"/"false").</summary>
    public static List<(string Name, object Value, RegistryValueKind Kind)> Changes(MoonlightPrefs before, MoonlightPrefs after)
    {
        after = Normalize(after);
        var list = new List<(string, object, RegistryValueKind)>();
        foreach (var f in Fields)
        {
            var a = f.Get(after);
            if (Equals(f.Get(before), a)) continue;
            list.Add(a is bool b ? (f.Name, b ? "true" : "false", RegistryValueKind.String) : (f.Name, a, RegistryValueKind.DWord));
        }
        return list;
    }

    /// <summary>Moonlight's portable build keeps settings in an .ini file next to it, which this app doesn't edit.</summary>
    public static bool IsPortable(string moonlightPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(moonlightPath);
            return dir != null && File.Exists(Path.Combine(dir, "portable.dat"));
        }
        catch { return false; }
    }

    public static bool IsMoonlightRunning()
    {
        var procs = Process.GetProcessesByName("Moonlight");
        foreach (var p in procs) p.Dispose();
        return procs.Length > 0;
    }

    public static MoonlightPrefs Load()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        return FromValues(name => key?.GetValue(name));
    }

    /// <summary>Writes only what changed, so anything Moonlight saved meanwhile is left alone.</summary>
    public static int Save(MoonlightPrefs before, MoonlightPrefs after)
    {
        var changes = Changes(before, after);
        if (changes.Count == 0) return 0;
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, true);
        foreach (var (name, value, kind) in changes) key.SetValue(name, value, kind);
        return changes.Count;
    }
}
