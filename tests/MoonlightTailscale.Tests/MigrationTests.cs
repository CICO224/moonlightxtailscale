using System.Linq;
using Xunit;

namespace MoonlightTailscale.Tests;

/// <summary>v1.0 configs stored a free-text wake command; v1.1 converts it into structured fields.</summary>
public class MigrationTests
{
    [Theory]
    [InlineData("ssh -p 8022 u0_a123@100.64.0.20 wakeonlan 10-FF-E0-00-00-01", "100.64.0.20", 8022, "u0_a123", "10-FF-E0-00-00-01")]
    [InlineData("ssh pi@relay.tail1234.ts.net wakeonlan aa:bb:cc:dd:ee:ff", "relay.tail1234.ts.net", 22, "pi", "AA-BB-CC-DD-EE-FF")]
    [InlineData("  ssh user@10.0.0.2 -p 2222 wakeonlan AABBCCDDEEFF ", "10.0.0.2", 2222, "user", "AA-BB-CC-DD-EE-FF")]
    public void Converts_ssh_wakeonlan_commands(string cmd, string host, int port, string user, string mac)
    {
        Assert.True(LegacyWake.TryParse(cmd, out var w));
        Assert.Equal(host, w.RelayHost);
        Assert.Equal(port, w.RelayPort);
        Assert.Equal(user, w.RelayUser);
        Assert.Equal(mac, w.Mac);
    }

    [Theory]
    [InlineData("ssh -p 8022 user@relay wakeonlan 10-FF-E0-00-00-01; rm -rf ~")]
    [InlineData("ssh -o ProxyCommand=calc user@relay wakeonlan 10-FF-E0-00-00-01")]
    [InlineData("powershell -c something")]
    [InlineData("ssh user@relay etherwake 10-FF-E0-00-00-01")]
    [InlineData("")]
    public void Refuses_anything_else(string cmd) => Assert.False(LegacyWake.TryParse(cmd, out _));

    [Fact]
    public void Old_config_is_migrated_and_the_command_text_is_dropped()
    {
        const string v1 = """
        {
          "moonlightPath": "C:\\Program Files\\Moonlight Game Streaming\\Moonlight.exe",
          "hosts": [
            { "name": "HOME-PC", "address": "100.64.0.10", "apps": ["Desktop", "Steam Big Picture"], "defaultApp": "Desktop",
              "wakeCommand": "ssh -p 8022 u0_a123@100.64.0.20 wakeonlan 10-FF-E0-00-00-01" },
            { "name": "OTHER", "address": "100.64.0.11", "wakeCommand": "calc.exe" }
          ]
        }
        """;
        var cfg = ConfigStore.Parse(v1, out var migrated)!;
        Assert.True(migrated);
        Assert.Equal(2, cfg.Hosts.Count);

        var home = cfg.Hosts[0];
        Assert.Null(home.WakeCommand);
        Assert.Equal("10-FF-E0-00-00-01", home.Wake.Mac);
        Assert.Equal("100.64.0.20", home.Wake.RelayHost);
        Assert.Equal(8022, home.Wake.RelayPort);
        Assert.Equal(StreamPresets.Default, home.Preset);

        // An unrecognised command is never run: the PC keeps working, wake just needs setting up again.
        var other = cfg.Hosts[1];
        Assert.Null(other.WakeCommand);
        Assert.False(other.Wake.IsConfigured);
    }

    [Fact]
    public void New_config_is_not_flagged_as_migrated()
    {
        const string v11 = """
        { "hosts": [ { "name": "PC", "address": "100.64.0.10", "preset": "Balanced",
                       "wake": { "mac": "10-FF-E0-00-00-01", "relayHost": "", "relayPort": 22, "relayUser": "" } } ] }
        """;
        var cfg = ConfigStore.Parse(v11, out var migrated)!;
        Assert.False(migrated);
        Assert.Equal("Balanced", cfg.Hosts.Single().Preset);
    }

    [Fact]
    public void Invalid_hosts_are_dropped_on_load()
    {
        const string bad = """{ "hosts": [ { "name": "-evil", "address": "100.64.0.10" }, { "name": "ok", "address": "x; calc" } ] }""";
        Assert.Empty(ConfigStore.Parse(bad, out _)!.Hosts);
    }
}
