using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace MoonlightTailscale.Tests;

public class UiLogicTests
{
    private static PeerInfo Peer(string name, string os, bool online, params string[] ips) =>
        new(name, name + ".tailnet.ts.net.", online, os, "", "", "", ips);

    [Fact]
    public void Peers_list_windows_first_then_online_then_name()
    {
        var ordered = UiLogic.OrderPeers(new[]
        {
            Peer("zeta", "linux", true, "100.64.0.1"),
            Peer("beta", "windows", false, "100.64.0.2"),
            Peer("alpha", "Windows", true, "100.64.0.3"),
            Peer("gamma", "windows", true, "100.64.0.4"),
        });
        Assert.Equal(new[] { "alpha", "gamma", "beta", "zeta" }, ordered.Select(p => p.HostName));
    }

    [Fact]
    public void Peer_address_prefers_ipv4()
    {
        Assert.Equal("100.64.0.9", UiLogic.PeerAddress(Peer("pc", "windows", true, "fd7a::1", "100.64.0.9")));
        Assert.Equal("pc.tailnet.ts.net", UiLogic.PeerAddress(Peer("pc", "windows", true)));
    }

    [Fact]
    public void Host_from_peer_uses_the_paired_moonlight_name_when_it_matches()
    {
        var cfg = UiLogic.HostFromPeer(Peer("desktop-1", "windows", true, "100.64.0.5"), new[] { "DESKTOP-1", "Other" });
        Assert.Equal("DESKTOP-1", cfg.Name);
        Assert.Equal("100.64.0.5", cfg.Address);
        Assert.Equal("desktop-1", UiLogic.HostFromPeer(Peer("desktop-1", "windows", true, "100.64.0.5"), new List<string>()).Name);
    }

    [Fact]
    public void Setup_guide_shows_only_on_a_fresh_install()
    {
        Assert.True(UiLogic.ShouldShowSetupGuide(new AppConfig()));
        Assert.False(UiLogic.ShouldShowSetupGuide(new AppConfig { SetupDone = true }));
        Assert.False(UiLogic.ShouldShowSetupGuide(new AppConfig { Hosts = { new HostConfig { Name = "pc" } } }));
    }

    [Fact]
    public void Tailscale_banner_needs_an_installed_but_disconnected_client()
    {
        Assert.False(UiLogic.TailscaleIsOff(null));
        Assert.False(UiLogic.TailscaleIsOff(new TailscaleStatus { Installed = false }));
        Assert.False(UiLogic.TailscaleIsOff(new TailscaleStatus { Installed = true, BackendState = "Running" }));
        Assert.True(UiLogic.TailscaleIsOff(new TailscaleStatus { Installed = true, BackendState = "Stopped" }));
    }

    [Fact]
    public void Sunshine_banner_names_the_pc_and_the_steps()
    {
        var text = UiLogic.SunshineBannerMessage("My PC");
        Assert.Contains("My PC", text);
        Assert.Contains("Sunshine Service", text);
        Assert.Contains("firewall", text);
        Assert.Null(UiLogic.SunshineProblemHost(new[] { new HostViewModel(new HostConfig { Name = "My PC" }) }, new HashSet<string>()));
    }
}
