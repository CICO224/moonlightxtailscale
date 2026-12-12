using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MoonlightTailscale;

/// <summary>How a PC is woken: always a local Wake-on-LAN broadcast, plus an optional ssh relay when away.</summary>
public sealed class WakeConfig
{
    /// <summary>The PC's network card MAC address, e.g. AA-BB-CC-DD-EE-FF.</summary>
    public string Mac { get; set; } = "";
    /// <summary>Always-on device on the PC's network (e.g. a phone with Termux). Empty = local wake only.</summary>
    public string RelayHost { get; set; } = "";
    public int RelayPort { get; set; } = 22;
    public string RelayUser { get; set; } = "";

    [JsonIgnore] public bool HasRelay => !string.IsNullOrWhiteSpace(RelayHost);
    [JsonIgnore] public bool IsConfigured => Validation.IsMac(Mac);
    [JsonIgnore] public string RelayKey => $"{RelayUser}@{RelayHost}:{RelayPort}";

    public WakeConfig Clone() => new() { Mac = Mac, RelayHost = RelayHost, RelayPort = RelayPort, RelayUser = RelayUser };
}

public sealed class HostConfig
{
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public List<string> Apps { get; set; } = new() { "Desktop" };
    public string DefaultApp { get; set; } = "Desktop";
    public WakeConfig Wake { get; set; } = new();
    /// <summary>Stream quality away from home (and at home too when <see cref="HomePreset"/> is null).</summary>
    public string Preset { get; set; } = StreamPresets.Default;
    /// <summary>Stream quality on the PC's home network; null = same as <see cref="Preset"/>.</summary>
    public string? HomePreset { get; set; }

    public string PresetFor(bool atHome) => atHome && HomePreset != null ? HomePreset : Preset;

    /// <summary>The PC's LAN address, learned from Tailscale when it's online. Used to tell when you're at home.</summary>
    public string LanAddress { get; set; } = "";

    /// <summary>Old free-text wake command (v1.0). Converted to <see cref="Wake"/> on load and then removed.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WakeCommand { get; set; }

    public HostConfig Clone() => new()
    {
        Name = Name, Address = Address, Apps = new List<string>(Apps), DefaultApp = DefaultApp,
        Wake = Wake.Clone(), Preset = Preset, HomePreset = HomePreset, LanAddress = LanAddress,
    };
}

public sealed class AppConfig
{
    public string MoonlightPath { get; set; } = @"C:\Program Files\Moonlight Game Streaming\Moonlight.exe";
    public int RefreshSeconds { get; set; } = 5;
    public int WakeTimeoutSeconds { get; set; } = 180;
    public bool CloseToTray { get; set; } = true;
    /// <summary>null = leave TranslucentTB alone; true/false = keep it running / stopped.</summary>
    public bool? TransparentTaskbar { get; set; }
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Show a notification when a PC comes online (also when it was turned on some other way).</summary>
    public bool NotifyWhenOnline { get; set; } = true;
    /// <summary>Hide the window to the tray while Moonlight runs and bring it back when Moonlight closes.</summary>
    public bool HideWhileStreaming { get; set; } = true;
    /// <summary>Ctrl+Alt+M streams the default PC from anywhere.</summary>
    public bool StreamHotkey { get; set; } = true;
    /// <summary>The first-run setup guide was finished or skipped.</summary>
    public bool SetupDone { get; set; }
    /// <summary>Use Battery saver for every PC while this device is unplugged.</summary>
    public bool BatterySaverOnBattery { get; set; }
    /// <summary>One preset for every PC (picked in the tray or Settings); null = each PC's own choice.</summary>
    public string? QualityForAll { get; set; }
    /// <summary>Your own values for Battery saver, Balanced and Max quality. Missing = the defaults.</summary>
    public Dictionary<string, PresetSettings> CustomPresets { get; set; } = new();
    public DateTime? LastUpdateCheck { get; set; }
    public List<HostConfig> Hosts { get; set; } = new();
}

public static partial class ConfigStore
{
    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MoonlightTailscale");

    public static string FilePath { get; } = Path.Combine(Folder, "config.json");

    /// <summary>Per-machine data: wake key and the relay's known host key.</summary>
    public static string LocalFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MoonlightTailscale");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var cfg = Parse(File.ReadAllText(FilePath), out var migrated);
                if (cfg != null)
                {
                    if (migrated)
                    {
                        try { File.Copy(FilePath, FilePath + ".v1.bak", true); } catch { }
                        Save(cfg);
                    }
                    return cfg;
                }
            }
        }
        catch
        {
            try { File.Copy(FilePath, FilePath + ".bak", true); } catch { }
        }
        var fresh = new AppConfig();
        Save(fresh);
        return fresh;
    }

    public static void Save(AppConfig cfg)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(cfg, Options));
    }

    /// <summary>Parses config.json, converts v1.0 wake commands and drops entries that fail validation.</summary>
    public static AppConfig? Parse(string json, out bool migrated)
    {
        migrated = false;
        var cfg = JsonSerializer.Deserialize<AppConfig>(json, Options);
        if (cfg == null) return null;
        cfg.Hosts ??= new();
        if (cfg.RefreshSeconds < 2) cfg.RefreshSeconds = 5;
        if (cfg.WakeTimeoutSeconds < 20) cfg.WakeTimeoutSeconds = 180;
        if (cfg.QualityForAll != null && !StreamPresets.All.Contains(cfg.QualityForAll)) cfg.QualityForAll = null;
        cfg.CustomPresets = (cfg.CustomPresets ?? new())
            .Where(kv => StreamPresets.Editable.Contains(kv.Key) && kv.Value != null)
            .ToDictionary(kv => kv.Key, kv => { kv.Value.Normalize(); return kv.Value; });

        foreach (var h in cfg.Hosts)
        {
            h.Wake ??= new WakeConfig();
            if (h.WakeCommand != null)
            {
                if (LegacyWake.TryParse(h.WakeCommand, out var w)) h.Wake = w;
                h.WakeCommand = null; // never kept: free-text commands are no longer run
                migrated = true;
            }
            if (h.Apps == null || h.Apps.Count == 0) h.Apps = new() { "Desktop" };
            if (string.IsNullOrWhiteSpace(h.DefaultApp) || !h.Apps.Contains(h.DefaultApp)) h.DefaultApp = h.Apps[0];
            if (!StreamPresets.All.Contains(h.Preset)) h.Preset = StreamPresets.Default;
            if (h.HomePreset != null && !StreamPresets.All.Contains(h.HomePreset)) h.HomePreset = null;
            if (!string.IsNullOrEmpty(h.Wake.Mac) && Validation.IsMac(h.Wake.Mac)) h.Wake.Mac = Validation.NormalizeMac(h.Wake.Mac);
        }
        var before = cfg.Hosts.Count;
        cfg.Hosts = cfg.Hosts.Where(h => Validation.ValidateHost(h).Count == 0).ToList();
        if (cfg.Hosts.Count != before) migrated = true;
        return cfg;
    }
}

/// <summary>Converts the v1.0 free-text command (<c>ssh -p 8022 user@host wakeonlan AA-BB-…</c>) into structured fields.</summary>
public static partial class LegacyWake
{
    [GeneratedRegex(@"^\s*ssh\s+(?:-p\s*(?<port>\d{1,5})\s+)?(?<user>[A-Za-z_][A-Za-z0-9_.-]{0,31})@(?<host>[A-Za-z0-9.:-]+)\s+(?:-p\s*(?<port2>\d{1,5})\s+)?wakeonlan\s+(?<mac>[0-9A-Fa-f]{2}(?:[:-]?[0-9A-Fa-f]{2}){5})\s*$")]
    private static partial Regex Pattern();

    public static bool TryParse(string? command, out WakeConfig wake)
    {
        wake = new WakeConfig();
        if (string.IsNullOrWhiteSpace(command)) return false;
        var m = Pattern().Match(command);
        if (!m.Success) return false;
        var portText = m.Groups["port"].Success ? m.Groups["port"].Value : m.Groups["port2"].Success ? m.Groups["port2"].Value : "22";
        var w = new WakeConfig
        {
            Mac = Validation.NormalizeMac(m.Groups["mac"].Value),
            RelayHost = m.Groups["host"].Value,
            RelayPort = int.Parse(portText),
            RelayUser = m.Groups["user"].Value,
        };
        if (Validation.ValidateWake(w).Count > 0) return false;
        wake = w;
        return true;
    }
}
