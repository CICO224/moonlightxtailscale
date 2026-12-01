using System;
using System.Linq;
using System.Net;
using Xunit;

namespace MoonlightTailscale.Tests;

public class WakeTests
{
    private static readonly WakeConfig Relay = new() { Mac = "10-FF-E0-00-00-01", RelayHost = "100.64.0.20", RelayPort = 8022, RelayUser = "u0_a123" };

    [Fact]
    public void Silent_args_are_hardened_and_send_only_wakeonlan()
    {
        var args = WakeClient.BuildArgs(Relay, WakeClient.RemoteWakeCommand(Relay.Mac), false, "key", "kh", true);
        Assert.Equal(new[] { "-F", "none" }, args.Take(2));
        Assert.Contains("BatchMode=yes", args);
        Assert.Contains("PasswordAuthentication=no", args);
        Assert.Contains("IdentitiesOnly=yes", args);
        Assert.Contains("ClearAllForwardings=yes", args);
        Assert.Equal("key", args[args.IndexOf("-i") + 1]);
        Assert.Equal("8022", args[args.IndexOf("-p") + 1]);
        Assert.Equal("u0_a123", args[args.IndexOf("-l") + 1]);
        Assert.Equal("100.64.0.20", args[args.IndexOf("--") + 1]);
        Assert.Equal("wakeonlan 10-FF-E0-00-00-01", args[^1]);
    }

    [Fact]
    public void Interactive_args_allow_a_password_but_stay_hardened()
    {
        var args = WakeClient.BuildArgs(Relay, "x", true, "key", "kh", false);
        Assert.Contains("BatchMode=no", args);
        Assert.Contains("PasswordAuthentication=yes", args);
        Assert.DoesNotContain("-i", args);
        Assert.Contains("-F", args);
        Assert.Contains("ClearAllForwardings=yes", args);
    }

    [Theory]
    [InlineData("-oProxyCommand=calc", 22, "u", "10-FF-E0-00-00-01")]
    [InlineData("relay", 22, "-oProxyCommand=calc", "10-FF-E0-00-00-01")]
    [InlineData("relay", 22, "u", "10-FF-E0-00-00-01;id")]
    [InlineData("", 22, "u", "10-FF-E0-00-00-01")]
    public void Invalid_relay_settings_are_rejected(string host, int port, string user, string mac)
    {
        var w = new WakeConfig { RelayHost = host, RelayPort = port, RelayUser = user, Mac = mac };
        Assert.Throws<ArgumentException>(() => WakeClient.BuildArgs(w, "x", false, "k", "kh", true));
    }

    [Fact]
    public void Access_line_pins_the_key_to_one_pc()
    {
        var line = WakeClient.AccessLine(new[] { "10-ff-e0-00-00-01" }, "ssh-ed25519 AAAAKEY mxt-wake me@LAPTOP");
        Assert.Equal("restrict,command=\"wakeonlan 10-FF-E0-00-00-01\" ssh-ed25519 AAAAKEY mxt-wake me@LAPTOP", line);
    }

    [Fact]
    public void Access_line_with_several_pcs_is_restricted_but_not_pinned()
    {
        var line = WakeClient.AccessLine(new[] { "10-FF-E0-00-00-01", "10-FF-E0-00-00-02" }, "ssh-ed25519 AAAAKEY c");
        Assert.Equal("restrict ssh-ed25519 AAAAKEY c", line);
    }

    [Fact]
    public void Access_line_refuses_odd_key_text() =>
        Assert.Throws<ArgumentException>(() => WakeClient.AccessLine(new[] { "10-FF-E0-00-00-01" }, "ssh-ed25519 AAAA'; rm -rf ~ '"));

    [Theory]
    [InlineData(0, "", WakeOutcome.Sent)]
    [InlineData(255, "u0_a123@100.64.0.20: Permission denied (publickey,password).", WakeOutcome.NeedsPassword)]
    [InlineData(255, "Host key verification failed.", WakeOutcome.AuthFailed)]
    [InlineData(255, "connect to host 100.64.0.20 port 8022: Connection timed out", WakeOutcome.Unreachable)]
    [InlineData(127, "wakeonlan: command not found", WakeOutcome.Error)]
    public void Classifies_ssh_results(int code, string stderr, WakeOutcome expected) =>
        Assert.Equal(expected, WakeClient.Classify(new ProcResult(code, "", stderr)).Outcome);

    [Fact]
    public void Magic_packet_is_six_ff_then_mac_sixteen_times()
    {
        var p = MagicPacket.Build("aa:bb:cc:dd:ee:ff");
        Assert.Equal(102, p.Length);
        Assert.All(p.Take(6), b => Assert.Equal(0xFF, b));
        var mac = new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF };
        for (int i = 0; i < 16; i++) Assert.Equal(mac, p.Skip(6 + i * 6).Take(6));
    }

    [Theory]
    [InlineData("AA-BB-CC-DD-EE-FF", true)]
    [InlineData("aa:bb:cc:dd:ee:ff", true)]
    [InlineData("aabbccddeeff", true)]
    [InlineData("AA-BB:CC-DD-EE-FF", false)]
    [InlineData("AA-BB-CC-DD-EE", false)]
    [InlineData("zz-BB-CC-DD-EE-FF", false)]
    public void IsMac(string mac, bool ok) => Assert.Equal(ok, Validation.IsMac(mac));
}

public class HomeNetworkTests
{
    [Theory]
    [InlineData("192.168.1.20:41641", "192.168.1.20")]
    [InlineData("10.0.0.5:41641", "10.0.0.5")]
    [InlineData("172.20.1.2:1234", "172.20.1.2")]
    [InlineData("103.84.5.232:41641", null)]   // public IP: not a LAN
    [InlineData("100.81.0.1:41641", null)]     // Tailscale range
    [InlineData("[fd7a::1]:41641", null)]
    [InlineData("", null)]
    public void Learns_only_private_lan_addresses(string curAddr, string? expected) =>
        Assert.Equal(expected, HomeNetwork.LanIpFromCurAddr(curAddr));

    [Fact]
    public void Subnet_math()
    {
        var mask = IPAddress.Parse("255.255.255.0");
        Assert.True(HomeNetwork.SameSubnet(IPAddress.Parse("192.168.1.10"), IPAddress.Parse("192.168.1.200"), mask));
        Assert.False(HomeNetwork.SameSubnet(IPAddress.Parse("192.168.1.10"), IPAddress.Parse("192.168.2.10"), mask));
        Assert.Equal(IPAddress.Parse("192.168.1.255"), HomeNetwork.Broadcast(IPAddress.Parse("192.168.1.10"), mask));
        Assert.True(HomeNetwork.IsCgnat(IPAddress.Parse("100.100.1.1")));
        Assert.False(HomeNetwork.IsCgnat(IPAddress.Parse("100.200.0.1")));
    }
}
