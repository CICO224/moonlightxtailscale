using System;
using System.Collections.Generic;
using System.Linq;

namespace MoonlightTailscale;

/// <summary>Pure decisions behind the main window's banners and the setup guide (kept free of WPF so they can be tested).</summary>
public static class UiLogic
{
    public const string SunshineBannerTitle = "Sunshine isn't answering";

    public static string SunshineBannerMessage(string pcName) =>
        $"{pcName} is on, but Sunshine (the streaming server) isn't responding.\n" +
        "1. On the PC, restart the Sunshine Service (Services › Sunshine Service › Restart).\n" +
        "2. Check that it starts automatically with Windows.\n" +
        "3. Check that the firewall allows Sunshine.";

    /// <summary>True when Tailscale is installed but this device isn't connected to the tailnet.</summary>
    public static bool TailscaleIsOff(TailscaleStatus? ts) => ts is { Installed: true, Connected: false };

    /// <summary>The first PC that is awake while Sunshine doesn't answer, skipping those already dismissed.</summary>
    public static HostViewModel? SunshineProblemHost(IEnumerable<HostViewModel> hosts, ISet<string> dismissed) =>
        hosts.FirstOrDefault(h => h.State == HostState.Awake && !dismissed.Contains(h.Name));

    /// <summary>Windows peers first, then online before offline, then by name.</summary>
    public static List<PeerInfo> OrderPeers(IEnumerable<PeerInfo> peers) => peers
        .OrderByDescending(p => string.Equals(p.Os, "windows", StringComparison.OrdinalIgnoreCase))
        .ThenByDescending(p => p.Online)
        .ThenBy(p => p.HostName, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Preferred address of a peer: its IPv4 Tailscale address, else the first one, else the DNS name.</summary>
    public static string PeerAddress(PeerInfo p) =>
        p.Ips.FirstOrDefault(ip => !ip.Contains(':')) ?? p.Ips.FirstOrDefault() ?? p.DnsName.TrimEnd('.');

    /// <summary>A PC with defaults for a Tailscale peer. <paramref name="pairedNames"/> are Moonlight's paired PC names.</summary>
    public static HostConfig HostFromPeer(PeerInfo p, IEnumerable<string> pairedNames)
    {
        var name = pairedNames.FirstOrDefault(n => string.Equals(n, p.HostName, StringComparison.OrdinalIgnoreCase)) ?? p.HostName;
        return new HostConfig { Name = name, Address = PeerAddress(p) };
    }

    public static string PeerStatus(PeerInfo p) => $"{(p.Online ? "Online" : "Offline")} · {(string.IsNullOrWhiteSpace(p.Os) ? "unknown OS" : p.Os)}";

    public static bool ShouldShowSetupGuide(AppConfig cfg) => cfg.Hosts.Count == 0 && !cfg.SetupDone;
}
