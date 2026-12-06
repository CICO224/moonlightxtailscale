using System;
using System.Collections.Generic;
using Xunit;

namespace MoonlightTailscale.Tests;

public class StreamWatcherTests
{
    [Fact]
    public void Hides_and_reopens_when_window_was_open()
    {
        var w = new StreamWatcher();

        var start = w.Update(running: true, windowOpen: true, hideWhileStreaming: true);
        Assert.Equal(new StreamTransition(Changed: true, HideWindow: true, ReopenWindow: false), start);
        Assert.True(w.IsRunning && w.ReopenOnExit);

        Assert.Equal(default, w.Update(running: true, windowOpen: false, hideWhileStreaming: true));

        var stop = w.Update(running: false, windowOpen: false, hideWhileStreaming: true);
        Assert.Equal(new StreamTransition(Changed: true, HideWindow: false, ReopenWindow: true), stop);
        Assert.False(w.IsRunning || w.ReopenOnExit);
    }

    [Fact]
    public void Does_not_reopen_when_window_was_not_open()
    {
        var w = new StreamWatcher();
        Assert.Equal(new StreamTransition(true, false, false), w.Update(true, windowOpen: false, hideWhileStreaming: true));
        Assert.False(w.ReopenOnExit);
        Assert.Equal(new StreamTransition(true, false, false), w.Update(false, windowOpen: false, hideWhileStreaming: true));
    }

    [Fact]
    public void Does_not_hide_or_reopen_when_setting_is_off()
    {
        var w = new StreamWatcher();
        Assert.Equal(new StreamTransition(true, false, false), w.Update(true, windowOpen: true, hideWhileStreaming: false));
        Assert.False(w.ReopenOnExit);
        Assert.Equal(new StreamTransition(true, false, false), w.Update(false, windowOpen: true, hideWhileStreaming: false));
    }

    [Fact]
    public void Repeated_false_polls_report_no_change()
    {
        var w = new StreamWatcher();
        Assert.Equal(default, w.Update(false, windowOpen: true, hideWhileStreaming: true));
    }
}

public class HostStreamingTests
{
    private static HostViewModel MakeHost(string name = "Gaming PC") =>
        new(new HostConfig { Name = name, Address = "100.64.0.10" });

    [Fact]
    public void SetStreaming_is_idempotent_and_raises_only_on_change()
    {
        var h = MakeHost();
        var raised = new List<string?>();
        h.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        // Already false -> no change
        h.SetStreaming(false);
        Assert.Empty(raised);
        Assert.False(h.IsStreaming);
        Assert.Null(h.StreamStartedAt);
        Assert.Equal("", h.StreamingText);

        // False -> true
        h.SetStreaming(true);
        Assert.True(h.IsStreaming);
        var started = h.StreamStartedAt;
        Assert.NotNull(started);
        Assert.Contains(nameof(HostViewModel.IsStreaming), raised);
        Assert.Contains(nameof(HostViewModel.StreamStartedAt), raised);
        Assert.Contains(nameof(HostViewModel.StreamingText), raised);

        // True -> true (idempotent: no events, timestamp unchanged)
        raised.Clear();
        h.SetStreaming(true);
        Assert.Empty(raised);
        Assert.Equal(started, h.StreamStartedAt);

        // True -> false
        h.SetStreaming(false);
        Assert.False(h.IsStreaming);
        Assert.Null(h.StreamStartedAt);
        Assert.Equal("", h.StreamingText);
        Assert.Contains(nameof(HostViewModel.IsStreaming), raised);

        // False -> false (idempotent)
        raised.Clear();
        h.SetStreaming(false);
        Assert.Empty(raised);
    }

    [Theory]
    [InlineData(0, "Streaming · 0 min")]
    [InlineData(1, "Streaming · 1 min")]
    [InlineData(12, "Streaming · 12 min")]
    [InlineData(-5, "Streaming · 0 min")]
    public void Formats_streaming_elapsed_minutes(int minutes, string expected)
    {
        var start = new DateTime(2026, 1, 1, 12, 0, 0);
        var now = start.AddMinutes(minutes);
        Assert.Equal(expected, HostViewModel.FormatStreamingText(start, now));
    }

    [Fact]
    public void StreamingText_shows_zero_min_immediately_when_started()
    {
        var h = MakeHost();
        h.SetStreaming(true);
        Assert.Equal("Streaming · 0 min", h.StreamingText);
    }
}

public class GlobalHotkeyTests
{
    private sealed class FakeHotkeyBackend : IHotkeyBackend
    {
        public bool RegisterResult { get; set; } = true;
        public int RegisterCalls { get; private set; }
        public int UnregisterCalls { get; private set; }
        public bool Disposed { get; private set; }
        public uint LastModifiers { get; private set; }
        public uint LastVk { get; private set; }

        public bool Register(int id, uint modifiers, uint virtualKey)
        {
            RegisterCalls++;
            LastModifiers = modifiers;
            LastVk = virtualKey;
            return RegisterResult;
        }

        public void Unregister(int id) => UnregisterCalls++;
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void Setting_off_does_not_register()
    {
        var backend = new FakeHotkeyBackend();
        using var hotkey = new GlobalHotkey(backend);

        Assert.True(hotkey.Apply(false));
        Assert.Equal(0, backend.RegisterCalls);
        Assert.Equal(0, backend.UnregisterCalls);
        Assert.False(hotkey.IsRegistered);
    }

    [Fact]
    public void Setting_on_registers_ctrl_alt_m_once_and_off_unregisters()
    {
        var backend = new FakeHotkeyBackend();
        using var hotkey = new GlobalHotkey(backend);

        Assert.True(hotkey.Apply(true));
        Assert.Equal(1, backend.RegisterCalls);
        Assert.Equal(GlobalHotkey.ModControl | GlobalHotkey.ModAlt | GlobalHotkey.ModNoRepeat, backend.LastModifiers);
        Assert.Equal(GlobalHotkey.VkM, backend.LastVk);
        Assert.True(hotkey.IsRegistered);

        // Calling Apply(true) again is a no-op
        Assert.True(hotkey.Apply(true));
        Assert.Equal(1, backend.RegisterCalls);

        // Turning off unregisters
        Assert.True(hotkey.Apply(false));
        Assert.Equal(1, backend.UnregisterCalls);
        Assert.False(hotkey.IsRegistered);
    }

    [Fact]
    public void Failed_registration_returns_false_without_throwing()
    {
        var backend = new FakeHotkeyBackend { RegisterResult = false };
        using var hotkey = new GlobalHotkey(backend);

        Assert.False(hotkey.Apply(true));
        Assert.Equal(1, backend.RegisterCalls);
        Assert.False(hotkey.IsRegistered);
    }

    [Fact]
    public void Dispose_unregisters_active_hotkey_and_disposes_backend()
    {
        var backend = new FakeHotkeyBackend();
        var hotkey = new GlobalHotkey(backend);
        hotkey.Apply(true);

        hotkey.Dispose();
        Assert.Equal(1, backend.UnregisterCalls);
        Assert.True(backend.Disposed);
        Assert.False(hotkey.IsRegistered);
    }
}

public class HotkeyTargetAndTrayTests
{
    [Fact]
    public void PickHotkeyHost_prefers_online_host_else_first()
    {
        Assert.Null(AppController.PickHotkeyHost(Array.Empty<HostViewModel>()));

        var ts = new TailscaleStatus { Installed = true, BackendState = "Running" };
        var first = new HostViewModel(new HostConfig { Name = "PC-A", Address = "100.64.0.1" });
        var second = new HostViewModel(new HostConfig { Name = "PC-B", Address = "100.64.0.2" });
        first.Update(ts, sunshineUp: false);
        second.Update(ts, sunshineUp: false);

        Assert.Same(first, AppController.PickHotkeyHost(new[] { first, second }));

        second.Update(ts, sunshineUp: true);
        Assert.Same(second, AppController.PickHotkeyHost(new[] { first, second }));
    }

    [Theory]
    [InlineData(false, false, TrayBadge.None)]
    [InlineData(false, true, TrayBadge.Online)]
    [InlineData(true, false, TrayBadge.Streaming)]
    [InlineData(true, true, TrayBadge.Streaming)]
    public void TrayBadge_prioritizes_streaming_over_online(bool streaming, bool online, TrayBadge expected) =>
        Assert.Equal(expected, App.ComputeTrayBadge(streaming, online));

    [Fact]
    public void Parses_stream_toast_arguments()
    {
        var encoded = new Microsoft.Toolkit.Uwp.Notifications.ToastArguments
        {
            { Notifications.ActionKey, Notifications.StreamAction },
            { Notifications.HostKey, "Gaming PC" },
        }.ToString();
        Assert.True(Notifications.TryParseStreamHost(encoded, out var host));
        Assert.Equal("Gaming PC", host);

        Assert.False(Notifications.TryParseStreamHost("action=open;host=Gaming PC", out _));
        Assert.False(Notifications.TryParseStreamHost("action=stream", out _));
        Assert.False(Notifications.TryParseStreamHost("", out _));
        Assert.False(Notifications.TryParseStreamHost(null, out _));
    }
}
