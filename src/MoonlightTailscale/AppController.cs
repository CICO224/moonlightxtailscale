using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Runtime.InteropServices;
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
    private const int StreamPollSeconds = 2;

    private readonly DispatcherTimer _timer;
    private readonly StreamWatcher _streamWatcher = new();
    private bool _refreshing;
    private DateTime _lastRefresh = DateTime.MinValue;
    private DateTime _lastStreamPoll = DateTime.MinValue;
    private HostViewModel? _streamingHost;
    private DateTime _streamStartedByApp = DateTime.MinValue;

    public AppConfig Config { get; }
    public TailscaleStatus? Tailscale { get; private set; }
    public ObservableCollection<HostViewModel> Hosts { get; } = new();
    public string LastMessage { get; private set; } = "Ready";
    public DateTime TaskbarSettleUntil { get; private set; } = DateTime.MinValue;
    public Updates.Release? AvailableUpdate { get; private set; }

    /// <summary>True while the main window is open: poll at the normal rate.</summary>
    public bool WindowOpen { get; set; }

    public event Action? StatusChanged;
    public event Action<string>? Message;
    public event Action? HostsChanged;

    // ---- streaming state (filled in by StreamWatcher)
    /// <summary>True while a Moonlight process is running.</summary>
    public bool MoonlightRunning { get; private set; }
    /// <summary>Raised on the UI thread when Moonlight starts or stops.</summary>
    public event Action? StreamingChanged;
    /// <summary>Brings the running Moonlight window to the front.</summary>
    public void BringMoonlightToFront() => StreamWatcher.BringMoonlightToFront();
    public const string StreamHotkeyText = "Ctrl+Alt+M";

    /// <summary>Made-up data for README pictures (<see cref="DemoShots"/>): no polling, no saving, no network.</summary>
    public bool IsDemo { get; }

    public AppController() : this(ConfigStore.Load(), demo: false) { }

    internal AppController(AppConfig config, bool demo)
    {
        Config = config;
        IsDemo = demo;
        foreach (var h in Config.Hosts) Hosts.Add(new HostViewModel(h, Config));
        _timer = new DispatcherTimer();
        if (demo) return;

        try { TranslucentTb.ApplyPreference(Config.TransparentTaskbar); } catch { }
        if (Config.TransparentTaskbar != null) TaskbarSettleUntil = DateTime.Now.AddSeconds(6);

        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += async (_, _) =>
        {
            var waking = Hosts.Any(h => h.Pending != null);
            if (WindowOpen) foreach (var h in Hosts) h.Tick();
            if ((DateTime.Now - _lastStreamPoll).TotalSeconds >= StreamPollSeconds) PollStreaming();
            var every = waking ? WakingRefreshSeconds
                : (WindowOpen && !MoonlightRunning) ? Config.RefreshSeconds
                : TrayRefreshSeconds;
            if ((DateTime.Now - _lastRefresh).TotalSeconds >= every) await RefreshAsync();
        };
        _timer.Start();
        _ = CheckForUpdatesAsync(onlyIfDue: true);
    }

    public void Stop() => _timer.Stop();

    /// <summary>The last messages shown in the status bar (for Copy diagnostics). Kept in memory only.</summary>
    public System.Collections.Generic.List<string> RecentLog { get; } = new();

    public void Log(string message)
    {
        LastMessage = $"{DateTime.Now:HH:mm:ss}  {message}";
        RecentLog.Add(LastMessage);
        if (RecentLog.Count > 30) RecentLog.RemoveAt(0);
        Message?.Invoke(LastMessage);
    }

    public void SaveConfig()
    {
        if (IsDemo) return;
        Config.Hosts = Hosts.Select(h => h.Config).ToList();
        ConfigStore.Save(Config);
    }

    /// <summary>Uses one preset for every PC (null = each PC's own choice), from the tray or Settings.</summary>
    public void SetQualityForAll(string? preset)
    {
        if (Config.QualityForAll == preset) return;
        Config.QualityForAll = preset;
        SaveConfig();
        Log(preset == null ? "Stream quality: each PC's own choice" : $"Stream quality: {preset} for every PC");
        RefreshQuality();
    }

    /// <summary>Shows the new quality choice on every PC after a rule or preset changes.</summary>
    public void RefreshQuality()
    {
        foreach (var h in Hosts) h.RefreshQuality();
        StatusChanged?.Invoke();
    }

    private static Window? Owner => App.Current.MainWindowIfOpen;

    public HostViewModel? FindHost(string name) =>
        Hosts.FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ status

    /// <summary>Demo only: show this Tailscale status and PC state instead of checking the network.</summary>
    internal void SetDemoStatus(TailscaleStatus ts, Func<HostViewModel, (bool SunshineUp, int? Ms)> pcs)
    {
        Tailscale = ts;
        foreach (var h in Hosts) { var (up, ms) = pcs(h); h.Update(ts, up, ms); }
        StatusChanged?.Invoke();
    }

    public async Task RefreshAsync()
    {
        if (IsDemo || _refreshing) return;
        _refreshing = true;
        _lastRefresh = DateTime.Now;
        try
        {
            var tsTask = MoonlightTailscale.Tailscale.GetStatusAsync();
            var hosts = Hosts.ToList();
            // One TCP connect per PC: tells whether Sunshine is up and, from how long it took, the latency.
            var portTasks = hosts.Select(h => Net.TcpProbeAsync(h.Address, Moonlight.SunshinePort, 1500)).ToList();
            Tailscale = await tsTask;
            var ports = await Task.WhenAll(portTasks);
            var learned = false;
            for (int i = 0; i < hosts.Count; i++)
            {
                var h = hosts[i];
                if (!Hosts.Contains(h)) continue;
                var before = h.State;
                h.Update(Tailscale, ports[i] != null, ports[i]);
                learned |= LearnLanAddress(h);
                _ = LearnMacAsync(h);
                // Came online by itself (turned on by hand, another device woke it, back from sleep).
                // Wakes started here are announced by ProcessPending instead.
                if (Config.NotifyWhenOnline && h.State == HostState.Online && h.Pending == null &&
                    before is HostState.Offline or HostState.Awake &&
                    DateTime.Now - h.LastOnlineNotice > TimeSpan.FromMinutes(10)) // no repeats if the connection flickers
                {
                    h.LastOnlineNotice = DateTime.Now;
                    Log($"{h.Name} is online");
                    App.Current.Notify(h.Name, "Your PC is online and ready to stream.", h);
                }
            }
            if (learned) SaveConfig();
            ProcessPending();
            UpdateTrayTooltip();
            StatusChanged?.Invoke();
        }
        finally { _refreshing = false; }
    }

    /// <summary>When Tailscale connects to the PC directly over a LAN, remember that address (used to detect "at home").</summary>
    private static bool LearnLanAddress(HostViewModel h)
    {
        var lan = HomeNetwork.LanIpFromCurAddr(h.Peer?.CurAddr);
        if (lan == null || lan == h.Config.LanAddress) return false;
        h.Config.LanAddress = lan;
        return true;
    }

    private readonly System.Collections.Generic.HashSet<HostViewModel> _macTried = new();

    /// <summary>No MAC yet, PC on and we're at home: read it from the network once per session so Wake just works.</summary>
    private async Task LearnMacAsync(HostViewModel h)
    {
        if (!string.IsNullOrWhiteSpace(h.Config.Wake.Mac) || h.State != HostState.Online ||
            !HomeNetwork.IsOnSameLan(h.Config.LanAddress) || !_macTried.Add(h)) return;
        var mac = await Task.Run(() => HomeNetwork.MacFor(h.Config.LanAddress));
        if (mac == null || !Hosts.Contains(h) || !string.IsNullOrWhiteSpace(h.Config.Wake.Mac)) return;
        h.Config.Wake.Mac = mac;
        SaveConfig();
        h.Replace(h.Config);
        Log($"Found {h.Name}'s network card ({mac}): Wake is set up");
        HostsChanged?.Invoke();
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
                    App.Current.Notify(h.Name, "Your PC is awake and ready to stream.", h);
                }
            }
            else if (elapsed > Config.WakeTimeoutSeconds)
            {
                h.Pending = null;
                h.Update(Tailscale, false);
                Log($"{h.Name} didn't come online within {Config.WakeTimeoutSeconds}s");
                App.Current.Notify(h.Name, "The PC didn't wake up. Check Wake-on-LAN and the relay.");
            }
        }
    }

    // ------------------------------------------------------------------ actions

    /// <summary>Handles "--wake &lt;PC&gt;" from the jump list / command line.</summary>
    public void HandleCommand(string[] args)
    {
        var i = Array.FindIndex(args, a => a.Equals("--wake", StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= args.Length) return;
        var h = FindHost(args[i + 1]);
        if (h == null) { Log($"No PC named {args[i + 1]}"); return; }
        PrimaryAction(h);
    }

    public void PrimaryAction(HostViewModel h) => _ = PrimaryActionAsync(h);

    private async Task PrimaryActionAsync(HostViewModel h)
    {
        // Tailscale off on this device: switch it on and carry on, instead of asking first.
        if (Tailscale != null && !Tailscale.Connected)
        {
            if (!await ConnectTailscaleAsync()) return;
            await RefreshAsync(); // is the PC already on?
        }
        if (h.Pending != null) return;
        if (h.State == HostState.Awake)
            Log($"{h.Name} is awake but Sunshine isn't answering. Opening Moonlight anyway…");
        if (h.CanStream) StartStream(h, h.Config.DefaultApp);
        else _ = WakeAsync(h, true, h.Config.DefaultApp);
    }

    public void StartStream(HostViewModel h, string app)
    {
        if (!File.Exists(Config.MoonlightPath))
        {
            Ask($"Moonlight wasn't found at:\n{Config.MoonlightPath}\n\nUse Settings › Moonlight › Browse to locate it.",
                MessageDialogButtons.Ok, MessageDialogIcon.Error);
            return;
        }
        try
        {
            var atHome = HomeNetwork.IsAtHome(h.Config, h.Peer);
            var quality = QualityChoice.Resolve(Config, h.Config, atHome, Power.OnBattery());
            Moonlight.Stream(Config, h.Config, app, quality.Preset);
            if (_streamingHost != null && _streamingHost != h) _streamingHost.SetStreaming(false);
            _streamingHost = h;
            _streamStartedByApp = DateTime.Now;
            h.SetStreaming(true);
            var name = quality.Preset == StreamPresets.Default ? "Moonlight settings" : quality.Preset;
            var reason = quality.Reason == QualityChoice.Home ? "at home" : quality.Reason;
            var preset = quality.Reason != "" ? $" ({name}, {reason})" : quality.Preset != StreamPresets.Default ? $" ({name})" : "";
            Log($"Streaming {app} from {h.Name}{preset}");
        }
        catch (Exception ex) { Log($"Couldn't start Moonlight: {ex.Message}"); }
    }

    /// <summary>
    /// Sends a local Wake-on-LAN broadcast, then (unless we're on the PC's LAN) asks the relay over ssh.
    /// Falls back to a password prompt if this device's wake key isn't on the relay yet.
    /// </summary>
    public async Task WakeAsync(HostViewModel h, bool stream, string app)
    {
        if (Tailscale != null && !Tailscale.Connected && !await ConnectTailscaleAsync()) return;
        var w = h.Config.Wake;
        if (!w.IsConfigured)
        {
            Ask($"Wake isn't set up for {h.Name} yet.\n\nRight-click it › Edit PC and add its MAC address (and the relay, to wake it from away).",
                MessageDialogButtons.Ok, MessageDialogIcon.Information);
            return;
        }
        h.Pending = new PendingWake { StreamWhenReady = stream, App = app };
        h.Update(Tailscale, h.SunshineUp);
        StatusChanged?.Invoke();

        var local = await MagicPacket.SendAsync(w.Mac);
        var atHome = HomeNetwork.IsOnSameLan(h.Config.LanAddress);
        if (atHome || !w.HasRelay)
        {
            Log(local > 0
                ? $"Wake signal sent to {h.Name} on your local network. Waiting for it…"
                : $"Couldn't send a wake signal on this network.");
            if (local == 0) CancelPending(h);
            return;
        }

        Log($"Waking {h.Name} through {w.RelayHost}…");
        var r = await WakeClient.TrySilentAsync(w);
        switch (r.Outcome)
        {
            case WakeOutcome.Sent:
                Log($"Wake signal sent to {h.Name}. Waiting for it to come online…");
                return;
            case WakeOutcome.NeedsPassword:
                Log("Enter the relay password in the window. (Set up passwordless wake to stop this.)");
                if (await WakeClient.RunWithPasswordAsync(w))
                {
                    Log($"Wake signal sent to {h.Name}. Waiting for it to come online…");
                    return;
                }
                Fail(h, "The relay didn't accept the password, or the wake command failed.");
                return;
            case WakeOutcome.AuthFailed:
                Fail(h, "The relay's identity changed since last time, so the app refused to connect.\n\n" +
                        "If you reinstalled Termux or replaced the relay, delete the known_hosts file in " +
                        $"{ConfigStore.LocalFolder} and try again.");
                return;
            case WakeOutcome.Unreachable:
                Fail(h, $"Couldn't reach the relay ({w.RelayHost}). Is it on and connected to Tailscale?");
                return;
            default:
                Fail(h, "Wake failed: " + r.Detail);
                return;
        }
    }

    private void Fail(HostViewModel h, string message)
    {
        CancelPending(h);
        Log($"Couldn't wake {h.Name}");
        Ask($"Couldn't wake {h.Name}.\n\n{message}", MessageDialogButtons.Ok, MessageDialogIcon.Warning);
    }

    private void CancelPending(HostViewModel h)
    {
        h.Pending = null;
        h.Update(Tailscale, h.SunshineUp);
        StatusChanged?.Invoke();
    }

    public void CancelWake(HostViewModel h)
    {
        CancelPending(h);
        Log($"Stopped waiting for {h.Name}");
    }

    /// <summary>Adds this device's wake key to the PC's relay (one password prompt), pinned to that PC's MAC where possible.</summary>
    public async Task SetupPasswordlessAsync(HostViewModel h)
    {
        var w = h.Config.Wake;
        if (!w.HasRelay || !w.IsConfigured)
        {
            Ask("Add the relay and MAC address first (Edit PC).", MessageDialogButtons.Ok, MessageDialogIcon.Information);
            return;
        }
        var macs = Hosts.Where(x => x.Config.Wake.HasRelay && x.Config.Wake.RelayKey == w.RelayKey && x.Config.Wake.IsConfigured)
                        .Select(x => x.Config.Wake.Mac).ToList();
        Log("Enter the relay password in the window to add this device's wake key…");
        var ok = await WakeClient.InstallKeyOnRelayAsync(w, macs);
        Log(ok ? "Passwordless wake is set up" : "Couldn't add the wake key to the relay");
        Ask(ok
            ? (macs.Distinct().Count() == 1
                ? "Done. Waking now works without a password, and this key can only send the wake signal for this PC."
                : "Done. Waking now works without a password. (Several PCs share this relay, so the key is restricted but not pinned to one PC.)")
            : "The key wasn't added. Check the relay password and that the relay is online, then try again.",
            MessageDialogButtons.Ok, ok ? MessageDialogIcon.Information : MessageDialogIcon.Warning);
    }

    private Task<bool>? _connecting;

    /// <summary>Turns Tailscale on (on this device) and waits until it's connected. True when connected.</summary>
    public async Task<bool> ConnectTailscaleAsync()
    {
        if (_connecting != null) return await _connecting; // a second click joins the first attempt
        _connecting = ConnectCoreAsync();
        try { return await _connecting; }
        finally { _connecting = null; }
    }

    private async Task<bool> ConnectCoreAsync()
    {
        var before = await MoonlightTailscale.Tailscale.GetStatusAsync();
        if (!before.Installed)
        {
            Process.Start(new ProcessStartInfo("https://tailscale.com/download/windows") { UseShellExecute = true });
            return false;
        }
        if (before.Connected) return true;
        if (!TailscaleCanConnectAlone(before.BackendState))
        {
            Log("Tailscale needs you to sign in. Opening it…");
            MoonlightTailscale.Tailscale.OpenGui();
            return false;
        }

        Log("Connecting Tailscale…");
        var r = await MoonlightTailscale.Tailscale.UpAsync();
        for (var i = 0; i < 15; i++) // "up" returns before the tunnel is ready
        {
            var s = await MoonlightTailscale.Tailscale.GetStatusAsync();
            if (s.Connected)
            {
                Tailscale = s;
                Log("Tailscale connected");
                _ = RefreshAsync();
                return true;
            }
            if (r.ExitCode != 0) break;
            await Task.Delay(1000);
        }
        Log("Couldn't connect Tailscale from here. Opening the Tailscale app");
        MoonlightTailscale.Tailscale.OpenGui();
        return false;
    }

    /// <summary>"Stopped" (switched off) can be turned on here; "NeedsLogin" and the like need the person.</summary>
    public static bool TailscaleCanConnectAlone(string backendState) => backendState is "Stopped" or "Starting";

    public void AddHost(HostConfig cfg)
    {
        Hosts.Add(new HostViewModel(cfg, Config));
        SaveConfig();
        Log($"Added {cfg.Name}");
        HostsChanged?.Invoke();
        _ = RefreshAsync();
    }

    public void ReplaceHost(HostViewModel h, HostConfig cfg)
    {
        cfg.LanAddress = string.IsNullOrEmpty(cfg.LanAddress) ? h.Config.LanAddress : cfg.LanAddress;
        h.Replace(cfg);
        SaveConfig();
        Log($"Saved {cfg.Name}");
        HostsChanged?.Invoke();
        _ = RefreshAsync();
    }

    public void RemoveHost(HostViewModel h)
    {
        if (_streamingHost == h) _streamingHost = null;
        Hosts.Remove(h);
        SaveConfig();
        Log($"Removed {h.Name}");
        HostsChanged?.Invoke();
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

    // ------------------------------------------------------------------ streaming + hotkey

    private void PollStreaming()
    {
        _lastStreamPoll = DateTime.Now;
        var running = StreamWatcher.IsMoonlightRunning();
        var transition = _streamWatcher.Update(running, WindowOpen, Config.HideWhileStreaming);
        if (!transition.Changed)
        {
            if (!running && _streamingHost != null && DateTime.Now - _streamStartedByApp > TimeSpan.FromSeconds(10))
            {
                _streamingHost.SetStreaming(false);
                _streamingHost = null;
            }
            return;
        }

        MoonlightRunning = running;
        if (running)
        {
            StreamingChanged?.Invoke();
            if (transition.HideWindow) App.Current.HideMainToTray();
        }
        else
        {
            if (_streamingHost != null)
            {
                _streamingHost.SetStreaming(false);
                _streamingHost = null;
            }
            StreamingChanged?.Invoke();
            if (transition.ReopenWindow) App.Current.ShowMain();
        }
    }

    /// <summary>Picks the host Ctrl+Alt+M should act on: the first online PC, else the first PC.</summary>
    public static HostViewModel? PickHotkeyHost(System.Collections.Generic.IReadOnlyList<HostViewModel> hosts) =>
        hosts.Count == 0 ? null : hosts.FirstOrDefault(h => h.State == HostState.Online) ?? hosts[0];

    /// <summary>Runs the primary action on the hotkey target PC.</summary>
    public void TriggerStreamHotkey()
    {
        var h = PickHotkeyHost(Hosts);
        if (h != null) PrimaryAction(h);
    }

    /// <summary>Applies the current StreamHotkey setting to the system hotkey registration.</summary>
    public void ApplyHotkey() => App.Current?.ApplyHotkey();

    // ------------------------------------------------------------------ updates

    /// <summary>Checks GitHub for a newer release (at most once a day unless asked).</summary>
    public async Task<Updates.Release?> CheckForUpdatesAsync(bool onlyIfDue)
    {
        if (onlyIfDue && (!Config.CheckForUpdates ||
                          (Config.LastUpdateCheck is { } last && DateTime.UtcNow - last < TimeSpan.FromHours(24))))
            return AvailableUpdate;
        var latest = await Updates.GetLatestAsync();
        Config.LastUpdateCheck = DateTime.UtcNow;
        SaveConfig();
        var newer = latest != null && Updates.IsNewer(latest.Version, Updates.Current) ? latest : null;
        if (newer != null && AvailableUpdate?.Tag != newer.Tag)
            App.Current.Notify("Update available", $"Moonlight x Tailscale {newer.Tag} is available.");
        AvailableUpdate = newer;
        StatusChanged?.Invoke();
        return latest;
    }

    private static bool Ask(string text, MessageDialogButtons buttons, MessageDialogIcon icon) =>
        MessageDialog.Show(Owner, "Moonlight x Tailscale", text, buttons, icon);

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
