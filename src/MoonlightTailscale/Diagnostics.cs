using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MoonlightTailscale;

/// <summary>
/// A plain-text report for troubleshooting ("Copy diagnostics"). Addresses are partly hidden so it can be
/// pasted to someone else: IPs keep their first and last number, MACs keep the maker part, the tailnet name
/// and the Windows user name are removed, and no keys, relay user names or passwords are ever included.
/// </summary>
public static partial class Diagnostics
{
    [GeneratedRegex(@"\b(\d{1,3})\.\d{1,3}\.\d{1,3}\.(\d{1,3})\b")]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"\b([0-9A-Fa-f]{2})([:-])([0-9A-Fa-f]{2})\2([0-9A-Fa-f]{2})\2[0-9A-Fa-f]{2}\2[0-9A-Fa-f]{2}\2[0-9A-Fa-f]{2}\b")]
    private static partial Regex Mac();

    [GeneratedRegex(@"\btail[0-9a-z]+\.ts\.net\b", RegexOptions.IgnoreCase)]
    private static partial Regex Tailnet();

    public static string Redact(string? text, string? userName = null)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var s = Mac().Replace(text, m => $"{m.Groups[1]}{m.Groups[2]}{m.Groups[3]}{m.Groups[2]}{m.Groups[4]}{m.Groups[2]}xx{m.Groups[2]}xx{m.Groups[2]}xx");
        s = Ipv4().Replace(s, m => $"{m.Groups[1]}.x.x.{m.Groups[2]}");
        s = Tailnet().Replace(s, "<tailnet>.ts.net");
        userName ??= Environment.UserName;
        if (userName.Length >= 2) s = Regex.Replace(s, Regex.Escape(userName), "<user>", RegexOptions.IgnoreCase);
        return s;
    }

    private static string Yes(bool b) => b ? "yes" : "no";

    public static async Task<string> BuildAsync(AppController c)
    {
        await c.RefreshAsync();
        var sb = new StringBuilder();
        void Line(string label, string value) => sb.AppendLine($"{label,-16}{value}");

        sb.AppendLine($"Moonlight x Tailscale diagnostics · {DateTime.Now:yyyy-MM-dd HH:mm}");
        Line("App", $"v{Updates.Current.ToString(3)} ({RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}) · {Redact(Environment.ProcessPath)}");
        Line("Windows", Environment.OSVersion.Version.ToString());

        var ml = c.Config.MoonlightPath;
        var mlVersion = File.Exists(ml) ? FileVersionInfo.GetVersionInfo(ml).ProductVersion ?? "?" : null;
        Line("Moonlight", mlVersion == null ? $"NOT FOUND at {Redact(ml)}" : $"{mlVersion} · {Redact(ml)}{(MoonlightSettings.IsPortable(ml) ? " (portable)" : "")}");
        Line("Moonlight on", Yes(MoonlightSettings.IsMoonlightRunning()));

        var ts = c.Tailscale;
        string tsVersion = "?";
        if (Tailscale.ExePath is { } tsExe)
        {
            var v = await Proc.RunAsync(tsExe, new[] { "version" }, 5000);
            tsVersion = v.StdOut.Split('\n').FirstOrDefault()?.Trim() is { Length: > 0 } first ? first : "?";
        }
        Line("Tailscale", ts == null ? "not checked" : !ts.Installed ? "NOT INSTALLED"
            : $"{ts.BackendState} · v{tsVersion} · this device {Redact(ts.SelfIp)}");

        var ssh = WakeClient.SshPath;
        var sshFound = File.Exists(ssh) || (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Any(d => { try { return d.Length > 0 && File.Exists(Path.Combine(d, ssh)); } catch { return false; } });
        Line("ssh", sshFound ? "found" : "NOT FOUND (needed to wake from away: Settings › Optional features › OpenSSH Client)");
        Line("Wake key", WakeClient.HasKey ? "created" : "not created");
        Line("Tray / start", $"keep in tray {Yes(c.Config.CloseToTray)} · start with Windows {Yes(AutoStart.IsEnabled)}");
        Line("Notifications", $"PC ready {Yes(c.Config.NotifyWhenOnline)} · update check {Yes(c.Config.CheckForUpdates)}");

        if (c.Hosts.Count == 0) sb.AppendLine().AppendLine("No PCs added.");
        foreach (var h in c.Hosts)
        {
            var cfg = h.Config;
            var w = cfg.Wake;
            sb.AppendLine().AppendLine($"PC \"{h.Name}\"");
            Line("  State", h.StatusText);
            Line("  Address", Redact(cfg.Address));
            Line("  Connection", HostViewModel.ConnectionText(h.Peer, h.LatencyMs, h.AtHome));
            Line("  Sunshine", h.SunshineUp ? $"port {Moonlight.SunshinePort} open" : $"port {Moonlight.SunshinePort} not answering");
            Line("  Home network", string.IsNullOrEmpty(cfg.LanAddress) ? "not seen yet"
                : $"{Redact(cfg.LanAddress)} · you're {(h.AtHome ? "on it" : "away")}");
            Line("  Quality", (cfg.HomePreset == null ? cfg.Preset : $"home {cfg.HomePreset} · away {cfg.Preset}") +
                $" · now {h.Quality.Preset}{(h.Quality.Reason == "" ? "" : $" ({h.Quality.Reason})")}");
            Line("  Apps", $"{string.Join(", ", cfg.Apps)} (one click: {cfg.DefaultApp})");
            Line("  MAC", w.IsConfigured ? Redact(w.Mac) : "not set (Wake won't work)");
            if (w.HasRelay)
            {
                var relay = ts?.FindPeer(w.RelayHost);
                Line("  Relay", $"{Redact(w.RelayHost)} port {w.RelayPort} · " +
                    (relay == null ? "not in your tailnet" : relay.Online ? "online" : "OFFLINE"));
            }
            else Line("  Relay", "none (wakes only at home)");
            if (h.Pending != null) Line("  Waking", $"for {(int)(DateTime.Now - h.Pending.Started).TotalSeconds}s");
        }

        sb.AppendLine().AppendLine("Recent activity");
        if (c.RecentLog.Count == 0) sb.AppendLine("  (nothing yet)");
        foreach (var l in c.RecentLog) sb.AppendLine("  " + Redact(l));
        return sb.ToString();
    }
}
