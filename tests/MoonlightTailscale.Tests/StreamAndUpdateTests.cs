using System;
using Xunit;

namespace MoonlightTailscale.Tests;

public class StreamPresetTests
{
    private static HostConfig Pc(string preset) => new() { Name = "HOME-PC", Address = "100.64.0.10", Preset = preset };

    [Fact]
    public void Default_preset_passes_only_the_stream_command() =>
        Assert.Equal(new[] { "stream", "HOME-PC", "Desktop" }, Moonlight.StreamArgs(Pc(StreamPresets.Default), "Desktop"));

    [Fact]
    public void Battery_saver_and_balanced_use_fixed_settings()
    {
        Assert.Equal(new[] { "--720", "--fps", "30", "--bitrate", "5000", "stream", "HOME-PC", "Desktop" },
            Moonlight.StreamArgs(Pc(StreamPresets.BatterySaver), "Desktop"));
        Assert.Equal(new[] { "--1080", "--fps", "60", "--bitrate", "20000", "stream", "HOME-PC", "Desktop" },
            Moonlight.StreamArgs(Pc(StreamPresets.Balanced), "Desktop"));
    }

    [Fact]
    public void Max_quality_matches_this_screen()
    {
        Assert.Equal(new[] { "--resolution", "2560x1600", "--fps", "165", "--bitrate", "80000", "stream", "HOME-PC", "Steam Big Picture" },
            Moonlight.StreamArgs(Pc(StreamPresets.MaxQuality), "Steam Big Picture", (2560, 1600, 165)));
    }

    [Fact]
    public void Max_quality_without_screen_info_still_works() =>
        Assert.Equal(new[] { "--bitrate", "80000", "stream", "HOME-PC", "Desktop" },
            Moonlight.StreamArgs(Pc(StreamPresets.MaxQuality), "Desktop", (0, 0, 0)));

    [Theory]
    [InlineData("--help")]
    [InlineData("")]
    public void Refuses_option_like_or_empty_app_names(string app) =>
        Assert.Throws<ArgumentException>(() => Moonlight.StreamArgs(Pc(StreamPresets.Default), app));
}

public class UpdateTests
{
    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2", "1.2.0")]
    [InlineData("v2.0.0-beta.1", "2.0.0")]
    public void Parses_release_tags(string tag, string expected) => Assert.Equal(Version.Parse(expected), Updates.ParseTag(tag));

    [Theory]
    [InlineData("nightly")]
    [InlineData("")]
    public void Ignores_odd_tags(string tag) => Assert.Null(Updates.ParseTag(tag));

    [Theory]
    [InlineData("1.1.1", "1.1.0.0", true)]
    [InlineData("1.1.0", "1.1.0.0", false)]
    [InlineData("1.0.9", "1.1.0.0", false)]
    [InlineData("2.0.0", "1.9.9.0", true)]
    public void Compares_versions(string latest, string current, bool newer) =>
        Assert.Equal(newer, Updates.IsNewer(Version.Parse(latest), Version.Parse(current)));
}

public class TailscaleParseTests
{
    [Fact]
    public void Parses_status_and_finds_peers()
    {
        const string json = """
        { "BackendState": "Running",
          "Self": { "HostName": "LAPTOP", "TailscaleIPs": ["100.64.0.5"] },
          "Peer": { "a": { "HostName": "HOME-PC", "DNSName": "home-pc.tail1234.ts.net.", "Online": true,
                           "TailscaleIPs": ["100.64.0.10"], "CurAddr": "192.168.1.20:41641" } } }
        """;
        var s = Tailscale.ParseStatus(json);
        Assert.True(s.Connected);
        Assert.Equal("HOME-PC", s.FindPeer("100.64.0.10")?.HostName);
        Assert.Equal("HOME-PC", s.FindPeer("home-pc")?.HostName);
        Assert.Equal("192.168.1.20:41641", s.FindPeer("100.64.0.10")?.CurAddr);
        Assert.Equal("Error", Tailscale.ParseStatus("{ nope").BackendState);
    }
}
