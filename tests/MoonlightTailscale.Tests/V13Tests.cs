using Xunit;

namespace MoonlightTailscale.Tests;

public class UpdaterTests
{
    private const string Json = """
        { "tag_name": "v1.3.0", "html_url": "https://github.com/CICO224/moonlightxtailscale/releases/tag/v1.3.0",
          "assets": [
            { "name": "MoonlightTailscale-x64.zip", "browser_download_url": "https://github.com/CICO224/moonlightxtailscale/releases/download/v1.3.0/MoonlightTailscale-x64.zip" },
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/CICO224/moonlightxtailscale/releases/download/v1.3.0/SHA256SUMS.txt" },
            { "name": "evil.zip", "browser_download_url": "https://example.com/evil.zip" }
          ] }
        """;

    [Fact]
    public void Reads_release_and_keeps_only_this_repos_downloads()
    {
        var r = Updates.ParseRelease(Json)!;
        Assert.Equal("v1.3.0", r.Tag);
        Assert.Equal(new System.Version(1, 3, 0), r.Version);
        Assert.True(r.Assets!.ContainsKey("MoonlightTailscale-x64.zip"));
        Assert.True(r.Assets.ContainsKey("SHA256SUMS.txt"));
        Assert.False(r.Assets.ContainsKey("evil.zip"));
    }

    [Fact]
    public void Finds_the_hash_for_a_file()
    {
        var sums = "d2d1d166e9c8a377facdf61469d23da5cdbb47bf6b099220758ced2695e481d9  MoonlightTailscale-arm64.zip\r\n" +
                   "E779C415DD82D43194DC868F4ED139EFB58B5624EEFE8A5E4027AD0A2B772B2D *MoonlightTailscale-x64.zip\r\n";
        Assert.Equal("e779c415dd82d43194dc868f4ed139efb58b5624eefe8a5e4027ad0a2b772b2d", Updates.HashFor(sums, "MoonlightTailscale-x64.zip"));
        Assert.Null(Updates.HashFor(sums, "Other.zip"));
        Assert.Null(Updates.HashFor("nothex  MoonlightTailscale-x64.zip", "MoonlightTailscale-x64.zip"));
    }

    [Fact]
    public void Zip_name_matches_a_release_file() =>
        Assert.Matches(@"^MoonlightTailscale-(x64|arm64)\.zip$", Updates.ZipName);
}

public class MacDetectTests
{
    [Fact]
    public void Formats_mac_and_rejects_empty_ones()
    {
        Assert.Equal("10-FF-E0-00-00-01", HomeNetwork.FormatMac(new byte[] { 0x10, 0xFF, 0xE0, 0, 0, 1 }));
        Assert.Null(HomeNetwork.FormatMac(new byte[6]));
        Assert.Null(HomeNetwork.FormatMac(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-an-ip")]
    [InlineData("8.8.8.8")]        // not on this network
    [InlineData("100.100.1.1")]    // Tailscale address, never on the LAN
    public void Only_asks_devices_on_this_network(string? ip) => Assert.Null(HomeNetwork.MacFor(ip));
}

public class DiagnosticsTests
{
    [Fact]
    public void Hides_addresses_tailnet_and_user_name()
    {
        var s = Diagnostics.Redact(
            @"Waking PC through 100.64.12.8 (192.168.1.20), MAC AA-BB-CC-12-34-56, pc.tail1a2b3c.ts.net, C:\Users\alice\app.exe",
            "alice");
        Assert.Contains("100.x.x.8", s);
        Assert.Contains("192.x.x.20", s);
        Assert.Contains("AA-BB-CC-xx-xx-xx", s);
        Assert.Contains("<tailnet>.ts.net", s);
        Assert.Contains(@"C:\Users\<user>\app.exe", s);
        Assert.DoesNotContain("64.12", s);
        Assert.DoesNotContain("12-34-56", s);
        Assert.DoesNotContain("alice", s);
    }

    [Fact]
    public void Leaves_normal_text_alone() =>
        Assert.Equal("Moonlight 6.1.0 · 4 ms", Diagnostics.Redact("Moonlight 6.1.0 · 4 ms", "bob"));
}

public class AutoConnectTests
{
    [Theory]
    [InlineData("Stopped", true)]      // switched off: the app can turn it on
    [InlineData("Starting", true)]
    [InlineData("NeedsLogin", false)]  // signed out: only the person can sign in
    [InlineData("NeedsMachineAuth", false)]
    [InlineData("NotRunning", false)]
    [InlineData("Running", false)]
    public void Only_turns_on_tailscale_when_it_can(string state, bool expected) =>
        Assert.Equal(expected, AppController.TailscaleCanConnectAlone(state));
}
