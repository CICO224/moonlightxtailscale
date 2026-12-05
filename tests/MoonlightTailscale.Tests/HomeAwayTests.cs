using System;
using Xunit;

namespace MoonlightTailscale.Tests;

public class HomeAwayTests
{
    private static HostConfig Pc(string away, string? home) =>
        new() { Name = "HOME-PC", Address = "100.64.0.10", Preset = away, HomePreset = home };

    [Fact]
    public void Uses_the_home_preset_only_at_home()
    {
        var pc = Pc(StreamPresets.Balanced, StreamPresets.BatterySaver);
        Assert.Equal(StreamPresets.BatterySaver, pc.PresetFor(true));
        Assert.Equal(StreamPresets.Balanced, pc.PresetFor(false));
        Assert.Contains("--720", Moonlight.StreamArgs(pc, "Desktop", (1920, 1080, 60), atHome: true));
        Assert.Contains("--1080", Moonlight.StreamArgs(pc, "Desktop", (1920, 1080, 60), atHome: false));
    }

    [Fact]
    public void No_home_preset_means_same_everywhere()
    {
        var pc = Pc(StreamPresets.Balanced, null);
        Assert.Equal(StreamPresets.Balanced, pc.PresetFor(true));
        Assert.Equal(StreamPresets.Balanced, pc.PresetFor(false));
    }

    [Fact]
    public void Old_configs_keep_working_and_bad_home_presets_are_dropped()
    {
        var cfg = ConfigStore.Parse("""
            { "Hosts": [
              { "Name": "A", "Address": "100.64.0.10", "Apps": ["Desktop"], "Preset": "Balanced" },
              { "Name": "B", "Address": "100.64.0.11", "Apps": ["Desktop"], "Preset": "Balanced", "HomePreset": "Ultra 8K" },
              { "Name": "C", "Address": "100.64.0.12", "Apps": ["Desktop"], "Preset": "Default", "HomePreset": "Max quality" }
            ] }
            """, out _)!;
        Assert.Null(cfg.Hosts[0].HomePreset);
        Assert.Null(cfg.Hosts[1].HomePreset);
        Assert.Equal(StreamPresets.MaxQuality, cfg.Hosts[2].HomePreset);
        Assert.True(cfg.NotifyWhenOnline);
    }

    [Fact]
    public void Clone_keeps_the_home_preset() =>
        Assert.Equal(StreamPresets.MaxQuality, Pc(StreamPresets.Default, StreamPresets.MaxQuality).Clone().HomePreset);

    private static PeerInfo Peer(string curAddr, string relay, bool online = true) =>
        new("pc", "pc.tail.ts.net.", online, "windows", "", relay, curAddr, Array.Empty<string>());

    [Theory]
    [InlineData("192.168.1.20:41641", "sin", 3, true, "Home network · 3 ms")]
    [InlineData("103.84.5.232:41641", "sin", 24, false, "Direct · 24 ms")]
    [InlineData("103.84.5.232:41641", "sin", 120, false, "Direct · 120 ms · may stutter")]
    [InlineData("", "sin", 85, false, "Relayed via SIN · 85 ms · may stutter")]
    [InlineData("", "sin", null, false, "Relayed via SIN")]
    public void Connection_text(string curAddr, string relay, int? ms, bool atHome, string expected) =>
        Assert.Equal(expected, HostViewModel.ConnectionText(Peer(curAddr, relay), ms, atHome));

    [Fact]
    public void Connection_text_for_missing_or_offline_pc()
    {
        Assert.Equal("Not in your tailnet", HostViewModel.ConnectionText(null, null, false));
        Assert.Equal("Tailscale offline", HostViewModel.ConnectionText(Peer("", "sin", online: false), null, false));
    }

    [Fact]
    public void Direct_lan_connection_counts_as_home()
    {
        var pc = Pc(StreamPresets.Default, StreamPresets.MaxQuality);
        Assert.True(HomeNetwork.IsAtHome(pc, Peer("192.168.1.20:41641", "sin")));
        Assert.False(HomeNetwork.IsAtHome(pc, Peer("192.168.1.20:41641", "sin", online: false)));
    }

    [Fact]
    public async System.Threading.Tasks.Task Probe_measures_an_open_port_and_rejects_bad_hosts()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            var ms = await Net.TcpProbeAsync("127.0.0.1", port, 2000);
            Assert.NotNull(ms);
            Assert.InRange(ms!.Value, 1, 2000);
        }
        finally { listener.Stop(); }
        Assert.Null(await Net.TcpProbeAsync("-oProxyCommand=calc", 47989, 500));
    }
}

public class AwakeButtonTests
{
    private static TailscaleStatus Status(bool pcOnline) => new()
    {
        Installed = true, BackendState = "Running",
        Peers = { new PeerInfo("pc", "pc.tail.ts.net.", pcOnline, "windows", "", "sin", "", new[] { "100.64.0.10" }) },
    };

    private static HostViewModel Pc() =>
        new(new HostConfig { Name = "HOME-PC", Address = "100.64.0.10" });

    [Fact]
    public void Awake_pc_offers_stream_not_wake()
    {
        var h = Pc();
        h.Update(Status(pcOnline: true), sunshineUp: false);   // on Tailscale, Sunshine silent
        Assert.Equal(HostState.Awake, h.State);
        Assert.True(h.CanStream);
        Assert.StartsWith("Stream", h.PrimaryText);
    }

    [Fact]
    public void Offline_pc_offers_wake()
    {
        var h = Pc();
        h.Update(Status(pcOnline: false), sunshineUp: false);
        Assert.Equal(HostState.Offline, h.State);
        Assert.False(h.CanStream);
        Assert.Equal("Wake & stream", h.PrimaryText);
    }
}
