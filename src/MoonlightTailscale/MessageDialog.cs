using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MoonlightTailscale;

public enum MessageDialogButtons { Ok, YesNo }
public enum MessageDialogIcon { Information, Question, Warning, Error }

/// <summary>Windows 11 styled replacement for MessageBox (follows the app's Fluent theme and light/dark mode).</summary>
public static class MessageDialog
{
    /// <summary>Returns true for OK / Yes.</summary>
    public static bool Show(Window? owner, string title, string text,
        MessageDialogButtons buttons = MessageDialogButtons.Ok, MessageDialogIcon icon = MessageDialogIcon.Information)
    {
        var (glyph, brushKey) = icon switch
        {
            MessageDialogIcon.Warning => ("", "SystemFillColorCautionBrush"),
            MessageDialogIcon.Error => ("", "SystemFillColorCriticalBrush"),
            MessageDialogIcon.Question => ("", "AccentFillColorDefaultBrush"),
            _ => ("", "AccentFillColorDefaultBrush"),
        };

        var iconBlock = new TextBlock
        {
            Text = glyph, FontSize = 28, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 16, 0),
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        };
        iconBlock.SetResourceReference(TextBlock.ForegroundProperty, brushKey);

        var message = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 14, MaxWidth = 440 };
        var content = new DockPanel { Margin = new Thickness(24, 22, 24, 20) };
        DockPanel.SetDock(iconBlock, Dock.Left);
        content.Children.Add(iconBlock);
        content.Children.Add(message);

        var result = false;
        Window? w = null;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button MakeButton(string label, bool value, bool primary)
        {
            var b = new Button { Content = label, MinWidth = 100, Margin = new Thickness(8, 0, 0, 0), IsDefault = primary, IsCancel = !primary || buttons == MessageDialogButtons.Ok };
            if (primary) b.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
            b.Click += (_, _) => { result = value; w!.Close(); };
            return b;
        }
        if (buttons == MessageDialogButtons.YesNo)
        {
            panel.Children.Add(MakeButton("Yes", true, true));
            panel.Children.Add(MakeButton("No", false, false));
        }
        else panel.Children.Add(MakeButton("OK", true, true));

        var footer = new Border { Padding = new Thickness(24, 14, 24, 14), Child = panel };
        footer.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorSecondaryBrush");
        DockPanel.SetDock(footer, Dock.Bottom);

        var root = new DockPanel();
        root.Children.Add(footer);
        root.Children.Add(content);

        w = new Window
        {
            Title = title,
            Content = root,
            SizeToContent = SizeToContent.WidthAndHeight,
            MinWidth = 380,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = owner == null,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Topmost = owner == null,
        };
        if (owner != null && owner.IsVisible) w.Owner = owner;
        try { w.Icon = new System.Windows.Media.Imaging.BitmapImage(new System.Uri("pack://application:,,,/app.ico")); } catch { }
        w.ShowDialog();
        return result;
    }
}
