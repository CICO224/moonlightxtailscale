using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace MoonlightTailscale;

/// <summary>
/// Everything that keeps running while the app sits in the tray: config, status polling,
/// waking and streaming. The main window is only a view over this and is destroyed when hidden.
/// </summary>
public sealed class AppController
{
    private const int TrayRefreshSeconds = 30;
    private const int WakingRefreshSeconds = 3;

    private readonly DispatcherTimer _timer;
    private bool _refreshing;
    private DateTime _lastRefresh = DateTime.MinValue;

    public AppConfig Config { get; }
    public TailscaleStatus? Tailscale { get; private set; }
    public ObservableCollection<HostViewModel> Hosts { get; } = new();
    public string LastMessage { get; private set; } = "Ready";
    public DateTime TaskbarSettleUntil { get; private set; } = DateTime.MinValue;

    /// <summary>True while the main window is open: poll at the normal rate.</summary>
    public bool WindowOpen { get; set; }

    public event Action? StatusChanged;
    public event Action<string>? Message;

    public AppController()
    {
        Config = ConfigStore.Load();
        foreach (var h in Config.Hosts) Hosts.Add(new HostViewModel(h));

        try { TranslucentTb.ApplyPreference(Config.TransparentTaskbar); } catch { }
        if (Config.TransparentTaskbar != null) TaskbarSettleUntil = DateTime.Now.AddSeconds(6);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += async (_, _) =>
        {
            var waking = Hosts.Any(h => h.Pending != null);
            if (WindowOpen) foreach (var h in Hosts) h.Tick();
            var every = waking ? WakingRefreshSeconds : WindowOpen ? Config.RefreshSeconds : TrayRefreshSeconds;
            if ((DateTime.Now - _lastRefresh).TotalSeconds >= every) await RefreshAsync();
        };
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    public void Log(string message)
    {
        LastMessage = $"{DateTime.Now:HH:mm:ss}  {message}";
        Message?.Invoke(LastMessage);
    }

    public void SaveConfig()
    {
        Config.Hosts = Hosts.Select(h => h.Config).ToList();
        ConfigStore.Save(Config);
    }

    private static Window? Owner => App.Current.MainWindowIfOpen;

    // ------------------------------------------------------------------ status

    public async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        _lastRefresh = DateTime.Now;
        try
        {
            var tsTask = MoonlightTailscale.Tailscale.GetStatusAsync();
            var hosts = Hosts.ToList();
            var portTasks = hosts.Select(h => Net.TcpOpenAsync(h.Address, Moonlight.SunshinePort, 1500)).ToList();
            Tailscale = await tsTask;
            var ports = await Task.WhenAll(portTasks);
            for (int i = 0; i < hosts.Count; i++)
                if (Hosts.Contains(hosts[i])) hosts[i].Update(Tailscale, ports[i]);
            ProcessPending();
            UpdateTrayTooltip();
            StatusChanged?.Invoke();
        }
        finally { _refreshing = false; }
    }

    private void UpdateTrayTooltip()
    {
        if (Tailscale == null) return;
        var tip = Tailscale.Connected ? "Tailscale connected" : "Tailscale disconnected";
        var online = Hosts.Count(h => h.State == HostState.Online);
        App.Current.SetTrayTooltip($"Moonlight x Tailscale\n{tip} · {online}/{Hosts.Count} PCs online");
    }

    private void ProcessPending()
    {
        foreach (var h in Hosts.Where(h => h.Pending != null).ToList())
        {
            var p = h.Pending!;
            var elapsed = (int)(DateTime.Now - p.Started).TotalSeconds;
            if (h.SunshineUp)
            {
                h.Pending = null;
                h.Update(Tailscale, true);
                if (p.StreamWhenReady)
                {
                    Log($"{h.Name} is online after {elapsed}s — starting {p.App}");
                    App.Current.Notify(h.Name, $"Your PC is awake. Starting {p.App}…");
                    StartStream(h, p.App);
                }
                else
                {
                    Log($"{h.Name} is online after {elapsed}s");
                    App.Current.Notify(h.Name, "Your PC is awake and ready to stream.");
                }
            }
            else if (elapsed > Config.WakeTimeoutSeconds)
            {
                h.Pending = null;
                h.Update(Tailscale, false);
                Log($"{h.Name} didn't come online within {Config.WakeTimeoutSeconds}s");
                App.Current.Notify(h.Name, "The PC didn't wake up. Check Wake-on-LAN and the relay phone.");
            }
        }
    }

    // ------------------------------------------------------------------ actions

    public void PrimaryAction(HostViewModel h)
    {
        if (Tailscale != null && !Tailscale.Connected)
        {
            var r = Ask("Tailscale isn't connected, so your PC can't be reached.\n\nConnect Tailscale now?",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r == MessageBoxResult.Yes) _ = ConnectTailscaleAsync();
            return;
        }
        if (h.Pending != null) return;
        if (h.State == HostState.Online) StartStream(h, h.Config.DefaultApp);
        else _ = WakeAsync(h, true, h.Config.DefaultApp);
    }

    public void StartStream(HostViewModel h, string app)
    {
        if (!File.Exists(Config.MoonlightPath))
        {
            Ask($"Moonlight wasn't found at:\n{Config.MoonlightPath}\n\nUse Settings › Moonlight › Browse to locate it.",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        try
        {
            Moonlight.Stream(Config, h.Config, app);
            Log($"Streaming {app} from {h.Name}");
        }
        catch (Exception ex) { Log($"Couldn't start Moonlight: {ex.Message}"); }
    }

    public async Task WakeAsync(HostViewModel h, bool stream, string app)
    {
        var cmd = h.Config.WakeCommand;
        if (string.IsNullOrWhiteSpace(cmd))
        {
            Ask($"{h.Name} has no wake command. Edit the PC to add one.", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        h.Pending = new PendingWake { StreamWhenReady = stream, App = app };
        h.Update(Tailscale, h.SunshineUp);
        Log($"Waking {h.Name}…");
        StatusChanged?.Invoke();

        if (Wake.IsSsh(cmd))
        {
            var r = await Wake.TrySilentAsync(cmd);
            if (r.ExitCode == 0)
            {
                Log($"Wake signal sent to {h.Name}. Waiting for it to come online…");
                return;
            }
            Log($"Opening PowerShell to send the wake signal for {h.Name} (password needed)");
        }
        try { Wake.RunVisible(h.Config); }
        catch (Exception ex)
        {
            h.Pending = null;
            h.Update(Tailscale, h.SunshineUp);
            Log($"Wake failed: {ex.Message}");
        }
    }

    public void CancelWake(HostViewModel h)
    {
        h.Pending = null;
        h.Update(Tailscale, h.SunshineUp);
        Log($"Stopped waiting for {h.Name}");
    }

    public async Task ConnectTailscaleAsync()
    {
        if (Tailscale is { Installed: false })
        {
            Process.Start(new ProcessStartInfo("https://tailscale.com/download/windows") { UseShellExecute = true });
            return;
        }
        Log("Connecting Tailscale…");
        var r = await MoonlightTailscale.Tailscale.UpAsync();
        if (r.ExitCode != 0)
        {
            Log("Couldn't connect from here — opening the Tailscale app");
            MoonlightTailscale.Tailscale.OpenGui();
        }
        else Log("Tailscale connected");
        await RefreshAsync();
    }

    public void AddHost(HostConfig cfg)
    {
        Hosts.Add(new HostViewModel(cfg));
        SaveConfig();
        Log($"Added {cfg.Name}");
        _ = RefreshAsync();
    }

    public void ReplaceHost(HostViewModel h, HostConfig cfg)
    {
        h.Replace(cfg);
        SaveConfig();
        Log($"Saved {cfg.Name}");
        _ = RefreshAsync();
    }

    public void RemoveHost(HostViewModel h)
    {
        Hosts.Remove(h);
        SaveConfig();
        Log($"Removed {h.Name}");
        StatusChanged?.Invoke();
    }

    public bool SetTaskbarTransparent(bool on)
    {
        try
        {
            if (on && !TranslucentTb.Start()) { Log("TranslucentTB isn't installed"); return false; }
            if (!on) TranslucentTb.Stop();
            Config.TransparentTaskbar = on;
            SaveConfig();
            TaskbarSettleUntil = DateTime.Now.AddSeconds(6);
            Log(on ? "Transparent taskbar on" : "Transparent taskbar off");
            return true;
        }
        catch (Exception ex)
        {
            Log($"Couldn't change the taskbar: {ex.Message}");
            return false;
        }
    }

    private static MessageBoxResult Ask(string text, MessageBoxButton buttons, MessageBoxImage image) =>
        Owner is { } w
            ? MessageBox.Show(w, text, "Moonlight x Tailscale", buttons, image)
            : MessageBox.Show(text, "Moonlight x Tailscale", buttons, image);

    // ------------------------------------------------------------------ memory

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    /// <summary>Frees the memory the closed window used and hands it back to Windows.</summary>
    public static void TrimMemory()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
        try { SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1); } catch { }
    }
}
