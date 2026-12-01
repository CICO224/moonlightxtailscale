using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoonlightTailscale;

public sealed class HostConfig
{
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public List<string> Apps { get; set; } = new() { "Desktop" };
    public string DefaultApp { get; set; } = "Desktop";
    public string WakeCommand { get; set; } = "";

    public HostConfig Clone() => new()
    {
        Name = Name, Address = Address, Apps = new List<string>(Apps),
        DefaultApp = DefaultApp, WakeCommand = WakeCommand,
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
    public List<HostConfig> Hosts { get; set; } = new();
}

public static class ConfigStore
{
    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MoonlightTailscale");

    public static string FilePath { get; } = Path.Combine(Folder, "config.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), Options);
                if (cfg != null) return Normalize(cfg);
            }
        }
        catch
        {
            // Corrupt config: keep a backup and start fresh.
            try { File.Copy(FilePath, FilePath + ".bak", true); } catch { }
        }

        var fresh = CreateDefault();
        Save(fresh);
        return fresh;
    }

    public static void Save(AppConfig cfg)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(cfg, Options));
    }

    private static AppConfig Normalize(AppConfig cfg)
    {
        if (cfg.RefreshSeconds < 2) cfg.RefreshSeconds = 5;
        if (cfg.WakeTimeoutSeconds < 20) cfg.WakeTimeoutSeconds = 180;
        foreach (var h in cfg.Hosts)
        {
            if (h.Apps == null || h.Apps.Count == 0) h.Apps = new() { "Desktop" };
            if (string.IsNullOrWhiteSpace(h.DefaultApp)) h.DefaultApp = h.Apps[0];
        }
        return cfg;
    }

    private static AppConfig CreateDefault() => new()
    {
        Hosts = new()
        {
            new HostConfig
            {
                Name = "MY-PC",
                Address = "100.64.0.10",
                Apps = new() { "Desktop", "Steam Big Picture" },
                DefaultApp = "Desktop",
                WakeCommand = "ssh -p 8022 user@100.64.0.20 wakeonlan AA-BB-CC-DD-EE-FF",
            },
        },
    };
}
