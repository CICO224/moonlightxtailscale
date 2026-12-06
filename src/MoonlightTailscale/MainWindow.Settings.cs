using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace MoonlightTailscale;

// Settings rows, Moonlight, updates and diagnostics.
public partial class MainWindow
{
    private bool _checkingUpdates;

    private void StartupToggle_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AutoStart.Set(StartupToggle.IsChecked == true);
            _c.Log(StartupToggle.IsChecked == true ? "Will start with Windows (in the tray)" : "Won't start with Windows");
        }
        catch (Exception ex) { _c.Log($"Couldn't change startup: {ex.Message}"); }
        SyncSettings();
    }

    private void TrayToggle_Click(object sender, RoutedEventArgs e)
    {
        _c.Config.CloseToTray = TrayToggle.IsChecked == true;
        _c.SaveConfig();
    }

    private void NotifyToggle_Click(object sender, RoutedEventArgs e)
    {
        _c.Config.NotifyWhenOnline = NotifyToggle.IsChecked == true;
        _c.SaveConfig();
    }

    private void HideToggle_Click(object sender, RoutedEventArgs e)
    {
        _c.Config.HideWhileStreaming = HideToggle.IsChecked == true;
        _c.SaveConfig();
    }

    private void HotkeyToggle_Click(object sender, RoutedEventArgs e)
    {
        _c.Config.StreamHotkey = HotkeyToggle.IsChecked == true;
        _c.SaveConfig();
        // TODO(merge): App.Current.ApplyHotkey();
    }

    private void RunSetup_Click(object sender, RoutedEventArgs e) => RunSetupGuide();

    private void RunSetupGuide()
    {
        var guide = new SetupGuide(_c) { Owner = this };
        guide.ShowDialog();
        SyncSettings();
        OnStatusChanged();
    }

    // ------------------------------------------------------------------ Moonlight

    private void MoonlightSettings_Click(object sender, RoutedEventArgs e)
    {
        if (MoonlightSettings.IsPortable(_c.Config.MoonlightPath))
        {
            MessageDialog.Show(this, "Moonlight settings",
                "This is the portable version of Moonlight, which keeps its settings in its own folder. Change them in Moonlight instead.",
                MessageDialogButtons.Ok, MessageDialogIcon.Information);
            return;
        }
        var dlg = new MoonlightSettingsDialog(_c.Config, _c.Hosts.Select(h => h.Config)) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        _c.Log(dlg.Saved == 0 ? "Moonlight settings unchanged" : $"Saved {dlg.Saved} Moonlight setting{(dlg.Saved == 1 ? "" : "s")}");
    }

    private void OpenMoonlight_Click(object sender, RoutedEventArgs e)
    {
        try { Moonlight.Open(_c.Config); } catch (Exception ex) { _c.Log($"Couldn't open Moonlight: {ex.Message}"); }
    }

    private void BrowseMoonlight_Click(object sender, RoutedEventArgs e)
    {
        if (SetupGuide.BrowseMoonlight(this, _c.Config)) { _c.SaveConfig(); SyncSettings(); }
    }

    // ------------------------------------------------------------------ updates

    private void SyncUpdates()
    {
        AutoUpdateToggle.IsChecked = _c.Config.CheckForUpdates;
        var current = $"v{Updates.Current.ToString(3)}";
        if (_checkingUpdates) { UpdateRow.Description = $"{current} · checking…"; return; }
        if (_c.AvailableUpdate is { } u)
        {
            UpdateRow.Description = $"{u.Tag} is available (you have {current})";
            UpdateButton.Content = $"Update to {u.Tag}";
            UpdateButton.SetResourceReference(StyleProperty, "AccentButtonStyle");
            return;
        }
        UpdateButton.Content = "Check now";
        UpdateButton.ClearValue(StyleProperty);
        UpdateRow.Description = _c.Config.LastUpdateCheck is { } last
            ? $"{current} · up to date (checked {last.ToLocalTime():g}) · checks GitHub once a day when on"
            : $"{current} · checks GitHub for new versions once a day when on";
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_c.AvailableUpdate is { } u)
        {
            await InstallUpdateAsync(u);
            return;
        }
        _checkingUpdates = true;
        UpdateButton.IsEnabled = false;
        SyncUpdates();
        var latest = await _c.CheckForUpdatesAsync(onlyIfDue: false);
        _checkingUpdates = false;
        if (!IsLoaded) return;
        UpdateButton.IsEnabled = true;
        SyncUpdates();
        SyncBanners();
        if (latest == null) _c.Log("Couldn't reach GitHub to check for updates");
        else if (_c.AvailableUpdate == null) _c.Log($"You're on the latest version (v{Updates.Current.ToString(3)})");
    }

    private async Task InstallUpdateAsync(Updates.Release u)
    {
        if (_c.Hosts.Any(h => h.Pending != null))
        {
            MessageDialog.Show(this, "Update", "A PC is still waking up. Update once it's done.", MessageDialogButtons.Ok, MessageDialogIcon.Information);
            return;
        }
        if (!MessageDialog.Show(this, $"Update to {u.Tag}",
                $"Download {u.Tag} from GitHub, check it, and install it?\n\nThe app closes and reopens on the new version. Your PCs and settings are kept.",
                MessageDialogButtons.YesNo, MessageDialogIcon.Question))
            return;

        UpdateButton.IsEnabled = false;
        UpdateBar.IsEnabled = false;
        var progress = new Progress<string>(s => { UpdateRow.Description = s; _c.Log(s); });
        try
        {
            await Updates.InstallAsync(u, progress);
            // Close cleanly (removes the tray icon); the installer waits for this, then installs and reopens the app.
            App.Current.ExitApp();
        }
        catch (Exception ex)
        {
            UpdateButton.IsEnabled = true;
            UpdateBar.IsEnabled = true;
            SyncUpdates();
            _c.Log($"Update failed: {ex.Message}");
            if (MessageDialog.Show(this, "Update", $"Couldn't update automatically:\n{ex.Message}\n\nOpen the download page instead?",
                    MessageDialogButtons.YesNo, MessageDialogIcon.Warning))
                Process.Start(new ProcessStartInfo(u.Url) { UseShellExecute = true });
        }
    }

    private void AutoUpdateToggle_Click(object sender, RoutedEventArgs e)
    {
        _c.Config.CheckForUpdates = AutoUpdateToggle.IsChecked == true;
        _c.SaveConfig();
        SyncUpdates();
    }

    // ------------------------------------------------------------------ diagnostics

    private async void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        DiagnosticsButton.IsEnabled = false;
        try
        {
            var report = await Diagnostics.BuildAsync(_c);
            for (var i = 0; ; i++)
            {
                try { Clipboard.SetText(report); break; }
                catch (System.Runtime.InteropServices.COMException) when (i < 4) { await Task.Delay(100); } // clipboard busy
            }
            _c.Log("Diagnostics copied: paste them to whoever is helping you");
        }
        catch (Exception ex) { _c.Log($"Couldn't copy diagnostics: {ex.Message}"); }
        finally { if (IsLoaded) DiagnosticsButton.IsEnabled = true; }
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{ConfigStore.FilePath}\"") { UseShellExecute = true });
}
