using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MoonlightTailscale;

/// <summary>Simple themed dialog that shows selectable monospace text.</summary>
public static class InfoDialog
{
    public static void Show(Window owner, string title, string text)
    {
        var box = new TextBox
        {
            Text = text.TrimEnd(),
            IsReadOnly = true,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
        };
        var ok = new Button { Content = "Close", MinWidth = 96, IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        ok.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");

        var footer = new Border { Padding = new Thickness(24, 14, 24, 14), Child = ok };
        footer.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorSecondaryBrush");
        DockPanel.SetDock(footer, Dock.Bottom);

        var heading = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(heading, Dock.Top);
        var body = new DockPanel { Margin = new Thickness(24, 20, 24, 16) };
        body.Children.Add(heading);
        body.Children.Add(box);

        var root = new DockPanel();
        root.Children.Add(footer);
        root.Children.Add(body);

        var w = new Window
        {
            Title = title,
            Owner = owner,
            Content = root,
            Width = 620, Height = 440, MinWidth = 400, MinHeight = 260,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.CanResize,
        };
        ok.Click += (_, _) => w.Close();
        w.ShowDialog();
    }
}
