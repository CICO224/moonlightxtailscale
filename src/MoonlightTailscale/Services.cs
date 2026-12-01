using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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
                p.DnsName.TrimEnd('.').StartsWith(address, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed record ProcResult(int ExitCode, string Output);

public static class Proc
{
    public static async Task<ProcResult> RunAsync(string file, string args, int timeoutMs = 20000)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        using var p = new Process { StartInfo = psi };
        p.Start();
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            return new ProcResult(-1, "Timed out");
        }
        return new ProcResult(p.ExitCode, (await outTask) + (await errTask));
    }
}

public static class Net
{
    public static async Task<bool> TcpOpenAsync(string host, int port, int timeoutMs)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        using var client = new TcpClient();
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            await client.ConnectAsync(host, port, cts.Token);
            return client.Connected;
        }
        catch { return false; }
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
        try
        {
            var r = await Proc.RunAsync(exe, "status --json", 8000);
            var start = r.Output.IndexOf('{');
            if (start < 0) return new TailscaleStatus { Installed = true, BackendState = "NotRunning" };
            using var doc = JsonDocument.Parse(r.Output[start..]);
            var root = doc.RootElement;
            string Str(JsonElement e, string name) =>
                e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            List<string> Ips(JsonElement e) =>
                e.TryGetProperty("TailscaleIPs", out var v) && v.ValueKind == JsonValueKind.Array
                    ? v.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : new();

            var status = new TailscaleStatus
            {
                Installed = true,
                BackendState = Str(root, "BackendState"),
            };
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
                Installed = true, BackendState = status.BackendState,
                SelfName = selfName, SelfIp = selfIp, Peers = peers,
            };
        }
        catch
        {
            return new TailscaleStatus { Installed = true, BackendState = "Error" };
        }
    }

    public static Task<ProcResult> UpAsync() =>
        ExePath is { } exe ? Proc.RunAsync(exe, "up", 30000) : Task.FromResult(new ProcResult(-1, "Not installed"));

    public static Task<ProcResult> PingAsync(string address) =>
        ExePath is { } exe ? Proc.RunAsync(exe, $"ping -c 3 --timeout 3s {address}", 25000)
                           : Task.FromResult(new ProcResult(-1, "Tailscale not installed"));

    public static void OpenGui()
    {
        var gui = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale-ipn.exe");
        if (File.Exists(gui)) Process.Start(new ProcessStartInfo(gui) { UseShellExecute = true });
    }
}

public static class Moonlight
{
    public const int SunshinePort = 47989;

    public static void Stream(AppConfig cfg, HostConfig host, string app)
    {
        var psi = new ProcessStartInfo(cfg.MoonlightPath) { UseShellExecute = false };
        psi.ArgumentList.Add("stream");
        psi.ArgumentList.Add(host.Name);
        psi.ArgumentList.Add(app);
        Process.Start(psi);
    }

    public static void Open(AppConfig cfg) =>
        Process.Start(new ProcessStartInfo(cfg.MoonlightPath) { UseShellExecute = true });

    /// <summary>Hosts already paired in Moonlight (name, address) read from its registry settings.</summary>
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
                var addr = (h!.GetValue("manualaddress") as string);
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
                    if (ak?.GetValue("name") is string n && !string.IsNullOrWhiteSpace(n)) apps.Add(n);
                }
                break;
            }
        }
        catch { }
        return apps;
    }
}

public static class Wake
{
    /// <summary>"ssh [opts] user@host" prefix of an ssh wake command, or null.</summary>
    public static string? SshTarget(string? cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd)) return null;
        var m = Regex.Match(cmd, @"^\s*(ssh\s+(?:.*?\s)?[^\s@]+@\S+)");
        return m.Success ? m.Groups[1].Value : null;
    }

    public static string? RelayIp(string? cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd)) return null;
        var m = Regex.Match(cmd, @"@(\d{1,3}(?:\.\d{1,3}){3})");
        return m.Success ? m.Groups[1].Value : null;
    }

    public static bool IsSsh(string? cmd) => cmd != null && Regex.IsMatch(cmd, @"^\s*ssh\s");

    /// <summary>Runs an ssh wake command silently using key auth. Returns false if it needs a password or fails.</summary>
    public static async Task<ProcResult> TrySilentAsync(string cmd)
    {
        var rest = Regex.Replace(cmd, @"^\s*ssh\s+", "");
        return await Proc.RunAsync("ssh.exe",
            "-o BatchMode=yes -o ConnectTimeout=8 -o StrictHostKeyChecking=accept-new " + rest, 20000);
    }

    /// <summary>Opens a Windows PowerShell window running the wake command (so a password can be typed).</summary>
    public static void RunVisible(HostConfig host)
    {
        var shown = host.WakeCommand.Replace("'", "''");
        var script = $@"$Host.UI.RawUI.WindowTitle = 'Wake {host.Name.Replace("'", "''")}'
Write-Host 'Waking {host.Name.Replace("'", "''")} through the Wake-on-LAN relay...' -ForegroundColor Cyan
Write-Host '> {shown}' -ForegroundColor DarkGray
Write-Host ''
{host.WakeCommand}
if ($LASTEXITCODE -eq 0) {{
    Write-Host ''
    Write-Host 'Magic packet sent. Moonlight x Tailscale will connect when the PC is up. Closing in 4s...' -ForegroundColor Green
    Start-Sleep 4
}} else {{
    Write-Host ''
    Write-Host ""Wake command failed (exit code $LASTEXITCODE)."" -ForegroundColor Red
    Read-Host 'Press Enter to close'
}}";
        StartPowerShell(script);
    }

    public static void SetupSshKey(HostConfig host)
    {
        var target = SshTarget(host.WakeCommand) ?? throw new InvalidOperationException("Not an ssh command");
        var script = $@"$Host.UI.RawUI.WindowTitle = 'Set up passwordless wake'
$key = Join-Path $env:USERPROFILE '.ssh\id_ed25519'
if (-not (Test-Path $key)) {{
    New-Item -ItemType Directory -Force (Split-Path $key) | Out-Null
    Write-Host 'Creating SSH key...' -ForegroundColor Cyan
    ssh-keygen -t ed25519 -N '""""' -f $key
}}
Write-Host 'Copying your public key to the relay. Enter the relay password once:' -ForegroundColor Cyan
Get-Content ""$key.pub"" | {target} ""mkdir -p ~/.ssh && chmod 700 ~/.ssh && cat >> ~/.ssh/authorized_keys && chmod 600 ~/.ssh/authorized_keys""
if ($LASTEXITCODE -eq 0) {{
    Write-Host ''
    Write-Host 'Done. Wake PC will now run silently without a password.' -ForegroundColor Green
}} else {{
    Write-Host 'Failed to copy the key.' -ForegroundColor Red
}}
Read-Host 'Press Enter to close'";
        StartPowerShell(script);
    }

    private static void StartPowerShell(string script)
    {
        var enc = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {enc}") { UseShellExecute = true });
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
