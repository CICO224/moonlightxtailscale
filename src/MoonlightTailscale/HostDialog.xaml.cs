using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace MoonlightTailscale;

public partial class HostDialog : Window
{
    private readonly List<(string Name, string Address)> _paired;

    public HostConfig? Result { get; private set; }

    public HostDialog(HostConfig? existing)
    {
        InitializeComponent();
        _paired = Moonlight.PairedHosts();
        foreach (var p in _paired) NameBox.Items.Add(p.Name);

        if (existing != null)
        {
            Title = Heading.Text = "Edit PC";
            NameBox.Text = existing.Name;
            AddressBox.Text = existing.Address;
            var apps = existing.Apps.ToList();
            apps.Remove(existing.DefaultApp);
            apps.Insert(0, existing.DefaultApp);
            AppsBox.Text = string.Join(", ", apps);
            WakeBox.Text = existing.WakeCommand;
        }
        else
        {
            AppsBox.Text = "Desktop";
        }
        Loaded += (_, _) => NameBox.Focus();
    }

    private void NameBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NameBox.SelectedItem is not string name) return;
        var p = _paired.FirstOrDefault(x => x.Name == name);
        if (string.IsNullOrWhiteSpace(AddressBox.Text) || _paired.Any(x => x.Address == AddressBox.Text))
            AddressBox.Text = p.Address;
        var apps = Moonlight.AppsFor(name);
        if (apps.Count > 0)
        {
            var desktop = apps.FirstOrDefault(a => a == "Desktop");
            if (desktop != null) { apps.Remove(desktop); apps.Insert(0, desktop); }
            AppsBox.Text = string.Join(", ", apps);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var address = AddressBox.Text.Trim();
        var apps = AppsBox.Text.Split(',').Select(a => a.Trim()).Where(a => a.Length > 0).Distinct().ToList();

        string? error = null;
        if (name.Length == 0) error = "Enter the PC's name as it appears in Moonlight.";
        else if (address.Length == 0) error = "Enter the PC's Tailscale address.";
        else if (apps.Count == 0) error = "Enter at least one app, e.g. Desktop.";
        if (error != null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        Result = new HostConfig
        {
            Name = name,
            Address = address,
            Apps = apps,
            DefaultApp = apps[0],
            WakeCommand = WakeBox.Text.Trim(),
        };
        DialogResult = true;
    }
}
