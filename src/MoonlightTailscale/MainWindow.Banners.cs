using System;
using System.Collections.Generic;
using System.Windows;

namespace MoonlightTailscale;

// InfoBar banners: Tailscale off, update available, Sunshine not answering.
public partial class MainWindow
{
    private bool _tsBarDismissed;
    private string? _updateBarDismissedTag;
    private readonly HashSet<string> _sunshineDismissed = new(StringComparer.OrdinalIgnoreCase);
    private HostViewModel? _sunshineHost;

    private void InitBanners()
    {
        TsBar.ActionClick += async (_, _) =>
        {
            TsBar.IsEnabled = false;
            try { await _c.ConnectTailscaleAsync(); }
            finally { TsBar.IsEnabled = true; }
        };
        TsBar.Closed += (_, _) => _tsBarDismissed = true;

        UpdateBar.ActionClick += (_, _) => Update_Click(UpdateBar, new RoutedEventArgs());
        UpdateBar.Closed += (_, _) => _updateBarDismissedTag = _c.AvailableUpdate?.Tag;

        SunshineBar.ActionClick += (_, _) =>
        {
            if (_sunshineHost is { } h) _c.StartStream(h, h.Config.DefaultApp);
        };
        SunshineBar.Closed += (_, _) =>
        {
            if (_sunshineHost is { } h) _sunshineDismissed.Add(h.Name);
        };
    }

    private void SyncBanners()
    {
        var ts = _c.Tailscale;
        var tsOff = UiLogic.TailscaleIsOff(ts);
        if (!tsOff) _tsBarDismissed = false; // show again the next time it goes off
        TsBar.Visibility = tsOff && !_tsBarDismissed ? Visibility.Visible : Visibility.Collapsed;

        if (_c.AvailableUpdate is { } u && u.Tag != _updateBarDismissedTag)
        {
            UpdateBar.Message = $"{u.Tag} is ready (you have v{Updates.Current.ToString(3)}). Your PCs and settings are kept.";
            UpdateBar.Visibility = Visibility.Visible;
        }
        else UpdateBar.Visibility = Visibility.Collapsed;

        // Forget dismissals of PCs that are fine again, so the banner returns if the problem comes back.
        _sunshineDismissed.RemoveWhere(n => _c.FindHost(n) is { State: not HostState.Awake });
        _sunshineHost = UiLogic.SunshineProblemHost(_c.Hosts, _sunshineDismissed);
        if (_sunshineHost is { } h)
        {
            SunshineBar.Title = UiLogic.SunshineBannerTitle;
            SunshineBar.Message = UiLogic.SunshineBannerMessage(h.Name);
            SunshineBar.Visibility = Visibility.Visible;
        }
        else SunshineBar.Visibility = Visibility.Collapsed;
    }
}
