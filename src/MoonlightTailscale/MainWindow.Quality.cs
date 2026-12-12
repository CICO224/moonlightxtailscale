using System.Windows;
using System.Windows.Controls;

namespace MoonlightTailscale;

// Settings › Stream quality: one preset for every PC, Battery saver when unplugged, and the preset editors.
public partial class MainWindow
{
    private bool _syncingQuality;

    private void SyncQuality()
    {
        _syncingQuality = true;
        if (QualityAllBox.Items.Count == 0)
            foreach (var (_, name) in StreamPresets.ForEveryPc) QualityAllBox.Items.Add(name);
        QualityAllBox.SelectedIndex = System.Array.FindIndex(StreamPresets.ForEveryPc, c => c.Preset == _c.Config.QualityForAll);
        BatteryRuleToggle.IsChecked = _c.Config.BatterySaverOnBattery;
        foreach (var row in new[] { BatteryPresetRow, BalancedPresetRow, MaxPresetRow })
        {
            var preset = (string)row.Tag;
            var edited = _c.Config.CustomPresets.ContainsKey(preset);
            row.Description = StreamPresets.Describe(preset, _c.Config.CustomPresets) + (edited ? " (your settings)" : "");
        }
        _syncingQuality = false;
    }

    private void QualityAll_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingQuality || QualityAllBox.SelectedIndex < 0) return;
        _c.SetQualityForAll(StreamPresets.ForEveryPc[QualityAllBox.SelectedIndex].Preset);
    }

    private void BatteryRule_Click(object sender, RoutedEventArgs e)
    {
        _c.Config.BatterySaverOnBattery = BatteryRuleToggle.IsChecked == true;
        _c.SaveConfig();
        _c.Log(_c.Config.BatterySaverOnBattery ? "Will use Battery saver while unplugged" : "Battery saver no longer follows the charger");
        _c.RefreshQuality();
    }

    private void EditPreset_Click(object sender, RoutedEventArgs e)
    {
        if (FindRow(sender as DependencyObject)?.Tag is not string preset) return;
        var current = StreamPresets.Get(preset, _c.Config.CustomPresets)!.Clone();
        var dlg = new PresetEditor(preset, current) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        // Store only presets that differ from the defaults, so a later release can improve the defaults.
        if (dlg.Result.SameAs(StreamPresets.DefaultsFor(preset))) _c.Config.CustomPresets.Remove(preset);
        else _c.Config.CustomPresets[preset] = dlg.Result;
        _c.SaveConfig();
        _c.Log($"{preset}: {StreamPresets.Describe(preset, _c.Config.CustomPresets)}");
        SyncQuality();
        _c.RefreshQuality();
    }

    private static SettingRow? FindRow(DependencyObject? d)
    {
        while (d != null && d is not SettingRow) d = LogicalTreeHelper.GetParent(d) ?? System.Windows.Media.VisualTreeHelper.GetParent(d);
        return d as SettingRow;
    }
}
