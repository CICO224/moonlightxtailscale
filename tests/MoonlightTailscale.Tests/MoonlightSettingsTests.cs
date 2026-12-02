using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using Xunit;

namespace MoonlightTailscale.Tests;

public class MoonlightSettingsTests
{
    // Same shapes Moonlight writes: numbers as DWORD (int), switches as "true"/"false" strings.
    private static readonly Dictionary<string, object> Stored = new()
    {
        ["width"] = 1920, ["height"] = 1200, ["fps"] = 60, ["bitrate"] = 23000, ["autoadjustbitrate"] = "true",
        ["vsync"] = "true", ["windowmode"] = 0, ["videocfg"] = 0, ["audiocfg"] = 0, ["hdr"] = "false",
        ["gameopts"] = "true", ["quitAppAfter"] = "false", ["capturesyskeys"] = 0,
        ["certificate"] = "secret", ["key"] = "secret",
    };

    [Fact]
    public void Reads_moonlight_values()
    {
        var p = MoonlightSettings.FromValues(n => Stored.GetValueOrDefault(n));
        Assert.Equal((1920, 1200, 60, 23000), (p.Width, p.Height, p.Fps, p.BitrateKbps));
        Assert.True(p.VSync);
        Assert.True(p.AutoAdjustBitrate);
        Assert.False(p.Hdr);
        Assert.True(p.MultiController); // missing: Moonlight's default
    }

    [Fact]
    public void Never_touches_pairing_keys()
    {
        Assert.DoesNotContain("certificate", MoonlightSettings.ManagedNames);
        Assert.DoesNotContain("key", MoonlightSettings.ManagedNames);
        Assert.DoesNotContain("uniqueid", MoonlightSettings.ManagedNames);
        Assert.DoesNotContain(MoonlightSettings.ManagedNames, n => n.StartsWith("hosts"));
    }

    [Fact]
    public void Writes_only_what_changed_in_moonlights_format()
    {
        var before = MoonlightSettings.FromValues(n => Stored.GetValueOrDefault(n));
        var after = before with { Fps = 120, Hdr = true };
        var changes = MoonlightSettings.Changes(before, after);
        Assert.Equal(2, changes.Count);
        Assert.Contains(("fps", (object)120, RegistryValueKind.DWord), changes);
        Assert.Contains(("hdr", (object)"true", RegistryValueKind.String), changes);
        Assert.Empty(MoonlightSettings.Changes(before, before));
    }

    [Fact]
    public void Bad_values_are_kept_in_range()
    {
        var p = MoonlightSettings.FromValues(n => n switch
        {
            "width" => 99999, "fps" => 0, "bitrate" => -5, "windowmode" => 7, "videocfg" => 3, "hdr" => "garbage",
            _ => null,
        });
        Assert.Equal(8192, p.Width);
        Assert.Equal(10, p.Fps);
        Assert.Equal(MoonlightSettings.MinBitrate, p.BitrateKbps);
        Assert.Equal(0, p.WindowMode);
        Assert.Equal(2, p.VideoCodec); // old "HEVC HDR" becomes HEVC
        Assert.False(p.Hdr);
    }

    [Theory]
    [InlineData(1280, 720, 60, false, 10000)]
    [InlineData(1920, 1080, 60, false, 20000)]
    [InlineData(1920, 1080, 30, false, 10000)]
    [InlineData(2560, 1440, 60, false, 40000)]
    [InlineData(3840, 2160, 60, false, 80000)]
    [InlineData(1920, 1080, 60, true, 40000)]
    [InlineData(1920, 1080, 120, false, 28000)]
    public void Recommended_bitrate_matches_moonlight(int w, int h, int fps, bool yuv444, int kbps) =>
        Assert.Equal(kbps, MoonlightSettings.RecommendedBitrate(w, h, fps, yuv444));

    [Fact]
    public void Recommended_bitrate_interpolates_between_sizes()
    {
        var between = MoonlightSettings.RecommendedBitrate(1920, 1200, 60, false);
        Assert.InRange(between, 20000, 40000);
    }
}
