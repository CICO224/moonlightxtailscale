using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MoonlightTailscale;

public enum HostState { Checking, Online, Awake, Offline, Waking }

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class PendingWake
{
    public required bool StreamWhenReady { get; init; }
    public required string App { get; init; }
    public DateTime Started { get; } = DateTime.Now;
}

public sealed class HostViewModel : Observable
{
    /// <param name="app">App settings, for the quality rules that apply to every PC (tray choice, on battery).</param>
    public HostViewModel(HostConfig config, AppConfig? app = null) { Config = config; _app = app; }

    private readonly AppConfig? _app;
    private bool _onBattery;

    public HostConfig Config { get; private set; }
    public string Name => Config.Name;
    public string Address => Config.Address;

    public PendingWake? Pending { get; set; }

    /// <summary>When "PC is online" was last announced.</summary>
    public DateTime LastOnlineNotice { get; set; } = DateTime.MinValue;

    private HostState _state = HostState.Checking;
    public HostState State { get => _state; private set { if (Set(ref _state, value)) RaiseAll(); } }

    private bool _sunshine;
    public bool SunshineUp => _sunshine;

    /// <summary>Round trip to the PC's Sunshine port in ms, while it's online.</summary>
    public int? LatencyMs { get; private set; }

    /// <summary>This device is on the PC's home network (the home stream quality applies).</summary>
    public bool AtHome { get; private set; }

    /// <summary>The preset one click uses right now, and why.</summary>
    public QualityChoice Quality => QualityChoice.Resolve(_app, Config, AtHome, _onBattery);

    public string CurrentPreset => Quality.Preset;

    /// <summary>Re-reads the quality rules (after Settings or the tray menu change them).</summary>
    public void RefreshQuality() { _onBattery = _app != null && Power.OnBattery(); RaiseAll(); }

    private PeerInfo? _peer;
    public PeerInfo? Peer => _peer;

    public void Replace(HostConfig config)
    {
        Config = config;
        Raise(nameof(Name)); Raise(nameof(Address)); RaiseAll();
    }

    public void Update(TailscaleStatus? ts, bool sunshineUp, int? latencyMs = null)
    {
        _sunshine = sunshineUp;
        LatencyMs = sunshineUp ? latencyMs ?? LatencyMs : null;
        _peer = ts?.FindPeer(Config.Address);
        AtHome = HomeNetwork.IsAtHome(Config, _peer);
        _onBattery = _app != null && Power.OnBattery();
        HostState s;
        if (ts == null) s = HostState.Checking;
        else if (sunshineUp) s = HostState.Online;
        else if (Pending != null) s = HostState.Waking;
        else if (_peer?.Online == true) s = HostState.Awake;
        else s = HostState.Offline;
        Set(ref _state, s, nameof(State));
        RaiseAll();
    }

    public void Tick()
    {
        if (State == HostState.Waking) Raise(nameof(StatusText));
        if (IsStreaming) Raise(nameof(StreamingText));
    }

    private void RaiseAll()
    {
        Raise(nameof(StatusText)); Raise(nameof(Detail)); Raise(nameof(PrimaryText));
        Raise(nameof(PrimaryGlyph)); Raise(nameof(BadgeGlyph)); Raise(nameof(IsBusy));
    }

    public bool IsBusy => State == HostState.Waking;

    /// <summary>The PC is on (Sunshine answering, or at least reachable on Tailscale), so one click streams instead of waking.</summary>
    public bool CanStream => State is HostState.Online or HostState.Awake;

    // ---- streaming (set by AppController while Moonlight streams this PC)
    public bool IsStreaming { get; private set; }
    public DateTime? StreamStartedAt { get; private set; }

    /// <summary>"Streaming · 12 min" while streaming, else empty.</summary>
    public string StreamingText => IsStreaming && StreamStartedAt is { } t
        ? FormatStreamingText(t, DateTime.Now) : "";

    internal static string FormatStreamingText(DateTime startedAt, DateTime now) =>
        $"Streaming · {Math.Max(0, (int)(now - startedAt).TotalMinutes)} min";

    public void SetStreaming(bool on, DateTime? startedAt = null)
    {
        if (on == IsStreaming) return;
        IsStreaming = on;
        StreamStartedAt = on ? startedAt ?? DateTime.Now : null;
        Raise(nameof(IsStreaming)); Raise(nameof(StreamStartedAt)); Raise(nameof(StreamingText));
    }

    public string StatusText => State switch
    {
        HostState.Online => "Online · ready to stream" + PresetSuffix,
        HostState.Awake => "Awake · Sunshine isn't answering yet",
        HostState.Offline => "Offline",
        HostState.Waking => $"Waking… {(int)(DateTime.Now - (Pending?.Started ?? DateTime.Now)).TotalSeconds}s",
        _ => "Checking…",
    };

    public string Detail
    {
        get
        {
            if (State == HostState.Waking && Pending is { StreamWhenReady: true } p)
                return $"Will stream {p.App} as soon as it's ready";
            return $"{Config.Address}  ·  {ConnectionText(_peer, LatencyMs, AtHome)}";
        }
    }

    /// <summary>" · Max quality (home)" — which stream quality one click uses right now. Empty for Moonlight's own settings with no reason to mention.</summary>
    public string PresetSuffix => Quality.Suffix;

    /// <summary>How Tailscale reaches the PC and how fast, e.g. "Direct · 24 ms" or "Relayed via SIN · 85 ms · may stutter".</summary>
    public static string ConnectionText(PeerInfo? peer, int? latencyMs, bool atHome)
    {
        if (peer == null) return "Not in your tailnet";
        if (!peer.Online) return "Tailscale offline";
        var relayed = string.IsNullOrEmpty(peer.CurAddr) && !string.IsNullOrEmpty(peer.Relay);
        var path = !string.IsNullOrEmpty(peer.CurAddr) ? (atHome ? "Home network" : "Direct")
            : relayed ? $"Relayed via {peer.Relay.ToUpperInvariant()}"
            : "Tailscale";
        if (latencyMs is not int ms) return path;
        var text = $"{path} · {ms} ms";
        if (relayed || ms >= 80) text += " · may stutter";
        return text;
    }

    public string PrimaryText => State switch
    {
        HostState.Online or HostState.Awake => $"Stream {Config.DefaultApp}",
        HostState.Waking => "Waking…",
        _ => "Wake & stream",
    };

    // Segoe Fluent Icons
    public string PrimaryGlyph => CanStream ? "" : "";

    public string BadgeGlyph => State switch
    {
        HostState.Online => "",   // check
        HostState.Awake => "",    // warning
        HostState.Waking => "",   // sync
        HostState.Offline => "",  // x
        _ => "",                  // unknown
    };
}
