using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MoonlightTailscale;

public sealed record PeerInfo(
    string HostName, string DnsName, bool Online, string Os, string LastSeen,
    string Relay, string CurAddr, IReadOnlyList<string> Ips);

public sealed class TailscaleStatus
{
    public bool Installed { get; init; }
    public string BackendState { get; init; } = "Unknown";
    public bool Connected => BackendState == "Running";
    public string SelfName { get; init; } = "";
    public string SelfIp { get; init; } = "";
    public List<PeerInfo> Peers { get; init; } = new();

    public PeerInfo? FindPeer(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        return Peers.FirstOrDefault(p => p.Ips.Contains(address))
            ?? Peers.FirstOrDefault(p =>
                string.Equals(p.HostName, address, StringComparison.OrdinalIgnoreCase) ||
                p.DnsName.TrimEnd('.').StartsWith(address.TrimEnd('.'), StringComparison.OrdinalIgnoreCase));
    }
}

public sealed record ProcResult(int ExitCode, string StdOut, string StdErr)
{
    public string Output => (StdOut + StdErr).Trim();
}

public static class Proc
{
    /// <summary>Runs a program directly (no shell) with each argument passed as-is, capturing output.</summary>
    public static async Task<ProcResult> RunAsync(string file, IEnumerable<string> args, int timeoutMs = 20000)
    {
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        try { p.Start(); }
        catch (Exception ex) { return new ProcResult(-2, "", ex.Message); }
        p.StandardInput.Close();
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            return new ProcResult(-1, "", "Timed out");
        }
        return new ProcResult(p.ExitCode, await outTask, await errTask);
    }

    /// <summary>Runs a console program in its own visible console window (e.g. so ssh can ask for a password).</summary>
    public static async Task<int> RunInConsoleAsync(string file, IEnumerable<string> args, int timeoutMs = 180000)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        try { p.Start(); }
        catch { return -2; }
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } return -1; }
        return p.ExitCode;
    }
}

public static class Net
{
    public static async Task<bool> TcpOpenAsync(string host, int port, int timeoutMs) =>
        await TcpProbeAsync(host, port, timeoutMs) != null;

    /// <summary>Connects to a TCP port; returns the time it took in ms (about one round trip), or null if it's closed or unreachable.</summary>
    public static async Task<int?> TcpProbeAsync(string host, int port, int timeoutMs)
    {
        if (!Validation.IsHost(host)) return null;
        using var client = new TcpClient();
        using var cts = new CancellationTokenSource(timeoutMs);
        var sw = Stopwatch.StartNew();
        try
        {
            await client.ConnectAsync(host, port, cts.Token);
            return client.Connected ? Math.Max(1, (int)sw.ElapsedMilliseconds) : null;
        }
        catch { return null; }
    }
}

public static class Tailscale
{
    public static string? ExePath
    {
        get
        {
            var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe");
            return File.Exists(p) ? p : null;
        }
    }

    public static async Task<TailscaleStatus> GetStatusAsync()
    {
        var exe = ExePath;
        if (exe == null) return new TailscaleStatus { Installed = false, BackendState = "NotInstalled" };
        var r = await Proc.RunAsync(exe, new[] { "status", "--json" }, 8000);
        return ParseStatus(r.StdOut);
    }

    /// <summary>Parses <c>tailscale status --json</c>. Never throws.</summary>
    public static TailscaleStatus ParseStatus(string json)
    {
        try
        {
            var start = json.IndexOf('{');
            if (start < 0) return new TailscaleStatus { Installed = true, BackendState = "NotRunning" };
            using var doc = JsonDocument.Parse(json[start..]);
            var root = doc.RootElement;
            static string Str(JsonElement e, string name) =>
                e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            static List<string> Ips(JsonElement e) =>
                e.TryGetProperty("TailscaleIPs", out var v) && v.ValueKind == JsonValueKind.Array
                    ? v.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : new();

            string selfName = "", selfIp = "";
            if (root.TryGetProperty("Self", out var self) && self.ValueKind == JsonValueKind.Object)
            {
                selfName = Str(self, "HostName");
                selfIp = Ips(self).FirstOrDefault() ?? "";
            }
            var peers = new List<PeerInfo>();
            if (root.TryGetProperty("Peer", out var peerObj) && peerObj.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in peerObj.EnumerateObject())
                {
                    var p = prop.Value;
                    peers.Add(new PeerInfo(
                        Str(p, "HostName"), Str(p, "DNSName"),
                        p.TryGetProperty("Online", out var on) && on.ValueKind == JsonValueKind.True,
                        Str(p, "OS"), Str(p, "LastSeen"), Str(p, "Relay"), Str(p, "CurAddr"), Ips(p)));
                }
            }
            return new TailscaleStatus
            {
                Installed = true, BackendState = Str(root, "BackendState"),
                SelfName = selfName, SelfIp = selfIp, Peers = peers,
            };
        }
        catch
        {
            return new TailscaleStatus { Installed = true, BackendState = "Error" };
        }
    }

    public static Task<ProcResult> UpAsync() =>
        ExePath is { } exe ? Proc.RunAsync(exe, new[] { "up" }, 30000) : Task.FromResult(new ProcResult(-1, "", "Not installed"));

    public static Task<ProcResult> PingAsync(string address) =>
        ExePath is { } exe && Validation.IsHost(address)
            ? Proc.RunAsync(exe, new[] { "ping", "-c", "3", "--timeout", "3s", address }, 25000)
            : Task.FromResult(new ProcResult(-1, "", "Tailscale not installed or invalid address"));

    public static void OpenGui()
    {
        var gui = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale-ipn.exe");
        if (File.Exists(gui)) Process.Start(new ProcessStartInfo(gui) { UseShellExecute = true });
    }
}

public static class Moonlight
{
    public const int SunshinePort = 47989;

    /// <summary>Command-line options for a quality preset (Moonlight 5+). Default adds nothing.</summary>
    /// <remarks>
    /// Battery saver and Balanced keep this screen's shape (a 16:10 laptop gets 1920x1200, not 1920x1080), so a
    /// host streaming from a virtual display is asked for a mode that matches the client.
    /// </remarks>
    public static List<string> PresetArgs(string preset, (int Width, int Height, int Hz)? screen = null) => preset switch
    {
        StreamPresets.BatterySaver => FittedArgs(screen ?? Display.Primary(), 1280, 720, "--720", "30", "5000"),
        StreamPresets.Balanced => FittedArgs(screen ?? Display.Primary(), 1920, 1080, "--1080", "60", "20000"),
        StreamPresets.MaxQuality => MaxQualityArgs(screen ?? Display.Primary()),
        _ => new(),
    };

    /// <summary>
    /// Scales the screen down to <paramref name="width"/> keeping its shape (never up). Uses the fixed flag when the
    /// result is plain 16:9 or the screen size is unknown.
    /// </summary>
    private static List<string> FittedArgs((int Width, int Height, int Hz) s, int width, int height16x9, string flag, string fps, string bitrate)
    {
        List<string> Fixed() => new() { flag, "--fps", fps, "--bitrate", bitrate };
        if (s.Width < 640 || s.Height < 480) return Fixed();
        var (w, h) = s.Width <= width ? (s.Width, s.Height) : (width, (int)Math.Round((double)s.Height * width / s.Width));
        h -= h % 2;
        if (w == width && h == height16x9) return Fixed();
        return new() { "--resolution", $"{w}x{h}", "--fps", fps, "--bitrate", bitrate };
    }

    private static List<string> MaxQualityArgs((int Width, int Height, int Hz) s)
    {
        var args = new List<string> { "--bitrate", "80000" };
        if (s.Width >= 640 && s.Height >= 480) args.InsertRange(0, new[] { "--resolution", $"{s.Width}x{s.Height}" });
        if (s.Hz >= 30) args.InsertRange(args.Count - 2, new[] { "--fps", Math.Min(s.Hz, 240).ToString() });
        return args;
    }

    public static List<string> StreamArgs(HostConfig host, string app, (int, int, int)? screen = null, bool atHome = false)
    {
        if (!Validation.IsDisplayName(host.Name) || !Validation.IsDisplayName(app, 100))
            throw new ArgumentException("Invalid PC or app name");
        var args = PresetArgs(host.PresetFor(atHome), screen);
        args.Add("stream");
        args.Add(host.Name);
        args.Add(app);
        return args;
    }

    public static void Stream(AppConfig cfg, HostConfig host, string app, bool atHome)
    {
        var psi = new ProcessStartInfo(cfg.MoonlightPath) { UseShellExecute = false };
        foreach (var a in StreamArgs(host, app, null, atHome)) psi.ArgumentList.Add(a);
        Process.Start(psi);
    }

    public static void Open(AppConfig cfg) =>
        Process.Start(new ProcessStartInfo(cfg.MoonlightPath) { UseShellExecute = true });

    /// <summary>Hosts paired in Moonlight (name, address), read from its registry settings. Only names and addresses are read.</summary>
    public static List<(string Name, string Address)> PairedHosts()
    {
        var list = new List<(string, string)>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Moonlight Game Streaming Project\Moonlight\hosts");
            if (key == null) return list;
            foreach (var sub in key.GetSubKeyNames())
            {
                using var h = key.OpenSubKey(sub);
                var name = h?.GetValue("hostname") as string;
                if (string.IsNullOrWhiteSpace(name)) continue;
                var addr = h!.GetValue("manualaddress") as string;
                if (string.IsNullOrWhiteSpace(addr)) addr = h.GetValue("localaddress") as string;
                list.Add((name!, addr ?? ""));
            }
        }
        catch { }
        return list;
    }

    public static List<string> AppsFor(string hostName)
    {
        var apps = new List<string>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Moonlight Game Streaming Project\Moonlight\hosts");
            if (key == null) return apps;
            foreach (var sub in key.GetSubKeyNames())
            {
                using var h = key.OpenSubKey(sub);
                if (!string.Equals(h?.GetValue("hostname") as string, hostName, StringComparison.OrdinalIgnoreCase)) continue;
                using var appsKey = h!.OpenSubKey("apps");
                if (appsKey == null) break;
                foreach (var a in appsKey.GetSubKeyNames())
                {
                    using var ak = appsKey.OpenSubKey(a);
                    if (ak?.GetValue("name") is string n && Validation.IsDisplayName(n, 100)) apps.Add(n);
                }
                break;
            }
        }
        catch { }
        return apps;
    }
}

/// <summary>Primary screen resolution and refresh rate (for the Max quality preset).</summary>
public static class Display
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DEVMODE devMode);

    public static (int Width, int Height, int Hz) Primary()
    {
        var dm = new DEVMODE { dmDeviceName = "", dmFormName = "" };
        dm.dmSize = (short)Marshal.SizeOf<DEVMODE>();
        return EnumDisplaySettings(null, -1, ref dm) ? (dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency) : (0, 0, 0);
    }
}

/// <summary>Wake-on-LAN magic packets sent straight from this PC (works when you're on the same network).</summary>
public static class MagicPacket
{
    /// <summary>6 × 0xFF followed by the MAC 16 times (102 bytes).</summary>
    public static byte[] Build(string mac)
    {
        var m = Validation.MacBytes(mac);
        var packet = new byte[6 + 16 * 6];
        for (int i = 0; i < 6; i++) packet[i] = 0xFF;
        for (int i = 0; i < 16; i++) Buffer.BlockCopy(m, 0, packet, 6 + i * 6, 6);
        return packet;
    }

    /// <summary>Broadcasts on every active IPv4 LAN (skipping Tailscale), ports 9 and 7. Returns how many sends succeeded.</summary>
    public static async Task<int> SendAsync(string mac)
    {
        if (!Validation.IsMac(mac)) return 0;
        var packet = Build(mac);
        var targets = new HashSet<IPAddress> { IPAddress.Broadcast };
        foreach (var (_, broadcast) in HomeNetwork.LocalSubnets()) targets.Add(broadcast);

        var sent = 0;
        using var udp = new UdpClient { EnableBroadcast = true };
        foreach (var t in targets)
            foreach (var port in new[] { 9, 7 })
            {
                try { await udp.SendAsync(packet, packet.Length, new IPEndPoint(t, port)); sent++; } catch { }
            }
        return sent;
    }
}

/// <summary>Works out whether this PC is on the same LAN as a target, so the relay can be skipped at home.</summary>
public static class HomeNetwork
{
    /// <summary>(address, directed broadcast) of each active IPv4 LAN interface, excluding Tailscale (100.64.0.0/10).</summary>
    public static List<(UnicastIPAddressInformation Addr, IPAddress Broadcast)> LocalSubnets()
    {
        var list = new List<(UnicastIPAddressInformation, IPAddress)>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (nic.Description.Contains("Tailscale", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var a in nic.GetIPProperties().UnicastAddresses)
                {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork || IsCgnat(a.Address)) continue;
                    if (a.IPv4Mask == null || a.IPv4Mask.Equals(IPAddress.Any)) continue;
                    list.Add((a, Broadcast(a.Address, a.IPv4Mask)));
                }
            }
        }
        catch { }
        return list;
    }

    public static bool IsCgnat(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b[0] == 100 && (b[1] & 0xC0) == 64;
    }

    public static bool IsPrivate(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return ip.AddressFamily == AddressFamily.InterNetwork &&
               (b[0] == 10 || (b[0] == 172 && (b[1] & 0xF0) == 16) || (b[0] == 192 && b[1] == 168));
    }

    public static IPAddress Broadcast(IPAddress addr, IPAddress mask)
    {
        var a = addr.GetAddressBytes();
        var m = mask.GetAddressBytes();
        var b = new byte[4];
        for (int i = 0; i < 4; i++) b[i] = (byte)(a[i] | ~m[i]);
        return new IPAddress(b);
    }

    public static bool SameSubnet(IPAddress a, IPAddress b, IPAddress mask)
    {
        var x = a.GetAddressBytes(); var y = b.GetAddressBytes(); var m = mask.GetAddressBytes();
        for (int i = 0; i < 4; i++) if ((x[i] & m[i]) != (y[i] & m[i])) return false;
        return true;
    }

    /// <summary>"192.168.1.20:41641" → 192.168.1.20 if it's a private LAN address, else null.</summary>
    public static string? LanIpFromCurAddr(string? curAddr)
    {
        if (string.IsNullOrWhiteSpace(curAddr)) return null;
        var host = curAddr.StartsWith('[') ? null : curAddr.Split(':')[0];
        return host != null && IPAddress.TryParse(host, out var ip) && IsPrivate(ip) ? ip.ToString() : null;
    }

    /// <summary>True when one of this PC's LAN interfaces is on the same subnet as <paramref name="lanAddress"/>.</summary>
    /// <summary>
    /// True when this device is on the PC's home network: Tailscale reaches the PC directly over a
    /// private LAN address, or this device has an address in the subnet where the PC was last seen.
    /// </summary>
    public static bool IsAtHome(HostConfig host, PeerInfo? peer) =>
        (peer?.Online == true && LanIpFromCurAddr(peer.CurAddr) != null) || IsOnSameLan(host.LanAddress);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(uint destIp, uint srcIp, byte[] macAddr, ref int physAddrLen);

    /// <summary>Asks the local network for the network card address (MAC) of a device on it. Null if it doesn't answer or isn't on this network.</summary>
    public static string? MacFor(string? lanIp)
    {
        if (!IPAddress.TryParse(lanIp, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || !IsOnSameLan(lanIp)) return null;
        var mac = new byte[6];
        var len = mac.Length;
        try
        {
            if (SendARP(BitConverter.ToUInt32(ip.GetAddressBytes(), 0), 0, mac, ref len) != 0 || len != 6) return null;
        }
        catch { return null; }
        return FormatMac(mac);
    }

    /// <summary>"AA-BB-CC-DD-EE-FF", or null for empty / broadcast addresses.</summary>
    public static string? FormatMac(byte[] mac) =>
        mac.Length != 6 || mac.All(b => b == 0) || mac.All(b => b == 0xFF) ? null : string.Join('-', mac.Select(b => b.ToString("X2")));

    /// <summary>
    /// Finds the PC's MAC address. Works when the PC is on and this device is on the same home network.
    /// Returns the MAC, the PC's LAN address, and a message to show when it fails.
    /// </summary>
    public static async Task<(string? Mac, string? Lan, string Error)> DetectMacAsync(string tailscaleAddress, string? knownLan)
    {
        var lan = IsOnSameLan(knownLan) ? knownLan : null;
        if (lan == null)
        {
            if (!Validation.IsHost(tailscaleAddress)) return (null, null, "Enter the PC's Tailscale address first.");
            // A little traffic makes Tailscale pick the direct (LAN) path, which reveals the PC's LAN address.
            await Net.TcpProbeAsync(tailscaleAddress, Moonlight.SunshinePort, 1500);
            var ts = await Tailscale.GetStatusAsync();
            var peer = ts.FindPeer(tailscaleAddress);
            if (peer == null) return (null, null, "That PC isn't in your tailnet. Check the Tailscale address.");
            if (!peer.Online) return (null, null, "The PC is off. Turn it on, then try again.");
            lan = LanIpFromCurAddr(peer.CurAddr);
            if (lan == null || !IsOnSameLan(lan))
                return (null, null, "This only works on the PC's home network. Connect this device to the same network (Wi-Fi or cable) and try again.");
        }
        var mac = await Task.Run(() => MacFor(lan));
        return mac == null
            ? (null, lan, $"The PC ({lan}) didn't answer. Make sure it's on, then try again.")
            : (mac, lan, "");
    }

    public static bool IsOnSameLan(string? lanAddress) =>
        IPAddress.TryParse(lanAddress, out var target) &&
        LocalSubnets().Any(s => SameSubnet(s.Addr.Address, target, s.Addr.IPv4Mask));
}

public enum WakeOutcome { Sent, NeedsPassword, AuthFailed, Unreachable, Error }

public sealed record WakeResult(WakeOutcome Outcome, string Detail)
{
    public bool Ok => Outcome == WakeOutcome.Sent;
}

/// <summary>
/// Sends <c>wakeonlan &lt;MAC&gt;</c> to the relay over ssh with a dedicated key and hardened options.
/// The command is built from validated fields; nothing from config is run as text.
/// </summary>
public static class WakeClient
{
    public static string KeyPath => Path.Combine(ConfigStore.LocalFolder, "keys", "wake_ed25519");
    public static string PublicKeyPath => KeyPath + ".pub";
    public static string KnownHostsPath => Path.Combine(ConfigStore.LocalFolder, "known_hosts");
    public static bool HasKey => File.Exists(KeyPath) && File.Exists(PublicKeyPath);

    public static string SshPath => Exe("ssh.exe");

    private static string Exe(string name) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH", name) is var p && File.Exists(p) ? p : name;

    public static string RemoteWakeCommand(string mac) => "wakeonlan " + Validation.NormalizeMac(mac);

    /// <summary>ssh arguments. <paramref name="interactive"/> allows a password prompt (used until the key is set up).</summary>
    public static List<string> BuildArgs(WakeConfig w, string remoteCommand, bool interactive, string keyPath, string knownHostsPath, bool useKey)
    {
        var errors = Validation.ValidateWake(w);
        if (!w.HasRelay) errors.Add("no relay configured");
        if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors));

        var args = new List<string> { "-F", "none" };                 // ignore ~/.ssh/config (no ProxyCommand etc.)
        if (useKey) args.AddRange(new[] { "-i", keyPath });
        args.AddRange(new[]
        {
            "-o", "IdentitiesOnly=yes",                                // never offer other keys (e.g. a work key)
            "-o", "IdentityAgent=none",
            "-o", "BatchMode=" + (interactive ? "no" : "yes"),
            "-o", "PasswordAuthentication=" + (interactive ? "yes" : "no"),
            "-o", "KbdInteractiveAuthentication=" + (interactive ? "yes" : "no"),
            "-o", "ConnectTimeout=8",
            "-o", "UserKnownHostsFile=" + knownHostsPath,
            "-o", "GlobalKnownHostsFile=none",
            "-o", "StrictHostKeyChecking=accept-new",
            "-o", "ClearAllForwardings=yes",
            "-o", "RequestTTY=no",
            "-p", w.RelayPort.ToString(),
            "-l", w.RelayUser,
            "--", w.RelayHost,
            remoteCommand,
        });
        return args;
    }

    /// <summary>Silent wake with the dedicated key. Fails with NeedsPassword when the key isn't on the relay yet.</summary>
    public static async Task<WakeResult> TrySilentAsync(WakeConfig w)
    {
        if (!HasKey) return new WakeResult(WakeOutcome.NeedsPassword, "no wake key yet");
        Directory.CreateDirectory(ConfigStore.LocalFolder);
        var r = await Proc.RunAsync(Exe("ssh.exe"), BuildArgs(w, RemoteWakeCommand(w.Mac), false, KeyPath, KnownHostsPath, true), 25000);
        return Classify(r);
    }

    public static WakeResult Classify(ProcResult r)
    {
        var text = r.Output;
        if (r.ExitCode == 0) return new WakeResult(WakeOutcome.Sent, text);
        if (r.ExitCode == 255 && text.Contains("Permission denied", StringComparison.OrdinalIgnoreCase))
            return new WakeResult(WakeOutcome.NeedsPassword, text);
        if (r.ExitCode == 255 && (text.Contains("Host key verification failed", StringComparison.OrdinalIgnoreCase)
                                  || text.Contains("IDENTIFICATION HAS CHANGED", StringComparison.OrdinalIgnoreCase)))
            return new WakeResult(WakeOutcome.AuthFailed, text);
        if (r.ExitCode is 255 or -1) return new WakeResult(WakeOutcome.Unreachable, text);
        return new WakeResult(WakeOutcome.Error, string.IsNullOrEmpty(text) ? $"exit code {r.ExitCode}" : text);
    }

    /// <summary>Wake in a visible ssh window so the relay password can be typed (the old behaviour, without PowerShell).</summary>
    public static async Task<bool> RunWithPasswordAsync(WakeConfig w)
    {
        Directory.CreateDirectory(ConfigStore.LocalFolder);
        var code = await Proc.RunInConsoleAsync(Exe("ssh.exe"), BuildArgs(w, RemoteWakeCommand(w.Mac), true, KeyPath, KnownHostsPath, HasKey));
        return code == 0;
    }

    public static async Task<ProcResult> CreateKeyAsync()
    {
        if (HasKey) return new ProcResult(0, "exists", "");
        Directory.CreateDirectory(Path.GetDirectoryName(KeyPath)!);
        var comment = $"mxt-wake {Sanitize(Environment.UserName)}@{Sanitize(Environment.MachineName)}";
        return await Proc.RunAsync(Exe("ssh-keygen.exe"), new[] { "-q", "-t", "ed25519", "-N", "", "-C", comment, "-f", KeyPath }, 15000);
    }

    private static string Sanitize(string s) => new(s.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').ToArray());

    /// <summary>
    /// authorized_keys line for the relay. With one PC the key is pinned to <c>wakeonlan &lt;MAC&gt;</c>;
    /// with several PCs on the same relay it is restricted (no shell PTY, no forwarding) but not pinned.
    /// </summary>
    public static string AccessLine(IReadOnlyCollection<string> macs, string publicKey)
    {
        var key = publicKey.Trim();
        if (key.Contains('\'') || key.Contains('"') || key.Contains('\n')) throw new ArgumentException("unexpected public key format");
        var distinct = macs.Where(Validation.IsMac).Select(Validation.NormalizeMac).Distinct().ToList();
        return distinct.Count == 1
            ? $"restrict,command=\"{RemoteWakeCommand(distinct[0])}\" {key}"
            : $"restrict {key}";
    }

    /// <summary>Creates the key if needed, then adds it to the relay (asks for the relay password once, in a console window).</summary>
    public static async Task<bool> InstallKeyOnRelayAsync(WakeConfig relay, IReadOnlyCollection<string> macs)
    {
        if (!HasKey && (await CreateKeyAsync()).ExitCode != 0) return false;
        var line = AccessLine(macs, File.ReadAllText(PublicKeyPath));
        // Runs on the relay. 'line' only contains base64, a sanitised comment and validated MACs, so it is safe inside '...'.
        var remote = "umask 077; mkdir -p ~/.ssh && touch ~/.ssh/authorized_keys && " +
                     $"(grep -qxF '{line}' ~/.ssh/authorized_keys || printf '%s\\n' '{line}' >> ~/.ssh/authorized_keys) && echo 'Wake key added.'";
        Directory.CreateDirectory(ConfigStore.LocalFolder);
        var code = await Proc.RunInConsoleAsync(Exe("ssh.exe"), BuildArgs(relay, remote, true, KeyPath, KnownHostsPath, false));
        return code == 0;
    }
}

/// <summary>Checks GitHub for a newer release of this app.</summary>
public static class Updates
{
    public const string Repo = "CICO224/moonlightxtailscale";
    public static string ReleasesUrl => $"https://github.com/{Repo}/releases/latest";

    public static Version Current => typeof(Updates).Assembly.GetName().Version ?? new Version(1, 0, 0);

    /// <param name="Assets">Downloadable files by name (e.g. MoonlightTailscale-x64.zip → download URL).</param>
    public sealed record Release(Version Version, string Tag, string Url, IReadOnlyDictionary<string, string>? Assets = null);

    public static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var t = tag.Trim().TrimStart('v', 'V');
        var dash = t.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) t = t[..dash];
        return Version.TryParse(t, out var v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : null;
    }

    public static bool IsNewer(Version latest, Version current) =>
        latest > new Version(current.Major, current.Minor, Math.Max(current.Build, 0));

    /// <summary>Latest release, or null on any error (offline, rate-limited, no releases).</summary>
    public static async Task<Release?> GetLatestAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("MoonlightTailscale-update-check");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return ParseRelease(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
        }
        catch { return null; }
    }

    /// <summary>Parses GitHub's release JSON. Only assets served from this repo's release downloads are kept.</summary>
    public static Release? ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString();
        var url = root.TryGetProperty("html_url", out var u) ? u.GetString() : null;
        var v = ParseTag(tag);
        if (v == null) return null;
        var assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var prefix = $"https://github.com/{Repo}/releases/download/";
        if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var a in list.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                var dl = a.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                if (name != null && dl != null && dl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) assets[name] = dl;
            }
        return new Release(v, tag!, url ?? ReleasesUrl, assets);
    }

    /// <summary>The zip for this PC's processor.</summary>
    public static string ZipName => $"MoonlightTailscale-{(RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64")}.zip";

    /// <summary>Finds a file's hash in a SHA256SUMS.txt ("&lt;hex&gt;  &lt;name&gt;" per line, as made by sha256sum).</summary>
    public static string? HashFor(string sums, string fileName)
    {
        foreach (var line in sums.Split('\n'))
        {
            var parts = line.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[1].TrimStart('*').Trim().Equals(fileName, StringComparison.OrdinalIgnoreCase) &&
                parts[0].Length == 64 && parts[0].All(Uri.IsHexDigit))
                return parts[0].ToLowerInvariant();
        }
        return null;
    }

    /// <summary>
    /// Downloads the release zip, checks it against the release's SHA256SUMS.txt, unpacks it and starts its
    /// installer (which closes this app, installs, and opens the new version). Throws with a readable message on failure.
    /// </summary>
    public static async Task InstallAsync(Release r, IProgress<string>? progress = null)
    {
        var dir = await DownloadAndVerifyAsync(r, progress);
        progress?.Report("Installing…");
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = dir,
        };
        foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(dir, "setup.ps1"), "-Source", dir }) psi.ArgumentList.Add(a);
        Process.Start(psi); // the installer stops this app, copies the new files and starts the new version
    }

    /// <summary>Downloads and checks the release; returns the folder with the unpacked files. Installs nothing.</summary>
    public static async Task<string> DownloadAndVerifyAsync(Release r, IProgress<string>? progress = null)
    {
        var zipName = ZipName;
        if (r.Assets == null || !r.Assets.TryGetValue(zipName, out var zipUrl) || !r.Assets.TryGetValue("SHA256SUMS.txt", out var sumsUrl))
            throw new InvalidOperationException($"{r.Tag} has no {zipName} to install automatically.");

        var work = Path.Combine(Path.GetTempPath(), "MoonlightTailscale-update", r.Tag);
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MoonlightTailscale-updater");
        progress?.Report("Checking the download…");
        var expected = HashFor(await http.GetStringAsync(sumsUrl), zipName)
            ?? throw new InvalidOperationException("The release's checksum list doesn't include this download.");

        progress?.Report($"Downloading {r.Tag}…");
        var zipPath = Path.Combine(work, zipName);
        await using (var src = await http.GetStreamAsync(zipUrl))
        await using (var dst = File.Create(zipPath))
            await src.CopyToAsync(dst);

        string actual;
        await using (var f = File.OpenRead(zipPath))
            actual = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(f)).ToLowerInvariant();
        if (actual != expected)
            throw new InvalidOperationException("The download doesn't match its checksum, so it wasn't installed. Try again later.");

        var dir = Path.Combine(work, "files");
        System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, dir);
        if (!File.Exists(Path.Combine(dir, "setup.ps1")) || !File.Exists(Path.Combine(dir, "MoonlightTailscale.exe")))
            throw new InvalidOperationException("The download is missing its installer.");
        return dir;
    }
}

public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MoonlightTailscale";

    public static string Command => $"\"{Environment.ProcessPath}\" --tray";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) k.SetValue(ValueName, Command);
        else k.DeleteValue(ValueName, false);
    }

    /// <summary>Keeps the Run entry pointing at the current exe if the app was moved.</summary>
    public static void Refresh()
    {
        if (IsEnabled) Set(true);
    }
}

/// <summary>Controls TranslucentTB (Store or classic install) for the transparent taskbar.</summary>
public static class TranslucentTb
{
    private const string ProcessName = "TranslucentTB";
    private const string StorePrefix = "28017CharlesMilette.TranslucentTB_";
    public const string StoreUrl = "ms-windows-store://pdp/?ProductId=9PF4KZ2VN4W9";

    /// <summary>AUMID of the Store package, or null when it isn't installed.</summary>
    private static string? StoreAumid()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            var full = k?.GetSubKeyNames().FirstOrDefault(n => n.StartsWith(StorePrefix, StringComparison.OrdinalIgnoreCase));
            if (full == null) return null;
            // Full name: Name_Version_Arch__PublisherId  ->  family: Name_PublisherId
            var publisherId = full[(full.LastIndexOf('_') + 1)..];
            return $"28017CharlesMilette.TranslucentTB_{publisherId}!TranslucentTB";
        }
        catch { return null; }
    }

    private static string? ClassicExe()
    {
        foreach (var root in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\Programs",
        })
        {
            var p = Path.Combine(root, "TranslucentTB", "TranslucentTB.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static bool IsInstalled => StoreAumid() != null || ClassicExe() != null;

    public static bool IsRunning
    {
        get
        {
            var ps = Process.GetProcessesByName(ProcessName);
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }
    }

    public static bool Start()
    {
        if (IsRunning) return true;
        if (StoreAumid() is { } aumid)
        {
            Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + aumid) { UseShellExecute = true });
            return true;
        }
        if (ClassicExe() is { } exe)
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            return true;
        }
        return false;
    }

    /// <summary>Stops TranslucentTB; Explorer then redraws the normal taskbar.</summary>
    public static void Stop()
    {
        foreach (var p in Process.GetProcessesByName(ProcessName))
        {
            try { p.Kill(); p.WaitForExit(3000); } catch { }
            p.Dispose();
        }
    }

    /// <summary>Applies the saved preference (called at app start).</summary>
    public static void ApplyPreference(bool? wanted)
    {
        if (wanted == true) Start();
        else if (wanted == false) Stop();
    }
}
