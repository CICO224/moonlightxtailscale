using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MoonlightTailscale;

/// <summary>
/// "--demo-shots &lt;folder&gt;": draws the README pictures from made-up data.
/// Windows are rendered off-screen straight to PNG, so nothing else on the screen is ever captured,
/// and nothing is saved, polled or sent over the network.
/// </summary>
internal static class DemoShots
{
    private const double Scale = 2; // crisp on high-DPI screens

    public static void Run(string folder)
    {
        Directory.CreateDirectory(folder);
#pragma warning disable WPF0001 // ThemeMode is marked experimental
        foreach (var (theme, name) in new[] { (ThemeMode.Dark, "dark"), (ThemeMode.Light, "light") })
        {
            Application.Current.ThemeMode = theme;
#pragma warning restore WPF0001
            Dashboard(Path.Combine(folder, $"dashboard-{name}.png"));
            Sunshine(Path.Combine(folder, $"sunshine-{name}.png"));
            Setup(Path.Combine(folder, $"setup-{name}.png"));
            Preset(Path.Combine(folder, $"preset-{name}.png"));
        }
    }

    // ------------------------------------------------------------------ the pictures

    private static void Dashboard(string path)
    {
        var c = Controller(withPcs: true);
        c.SetDemoStatus(Status(), h => h.Name == "HOME-PC" ? (true, 24) : (false, null));
        c.FindHost("HOME-PC")!.SetStreaming(true, DateTime.Now.AddMinutes(-12));
        c.Log("Streaming Desktop from HOME-PC (Balanced, away)");
        Render(Window(c), path, height: 760);
    }

    private static void Sunshine(string path)
    {
        var c = Controller(withPcs: true);
        c.SetDemoStatus(Status(), _ => (false, null)); // HOME-PC on Tailscale, Sunshine silent
        Render(Window(c), path, height: 560);
    }

    private static void Setup(string path)
    {
        var c = Controller(withPcs: false);
        c.SetDemoStatus(Status(), _ => (false, null));
        var g = new SetupGuide(c);
        g.GoToStep(3);
        g.PeerList.SelectedIndex = 0;
        Render(g, path, height: double.MaxValue);
    }

    private static void Preset(string path)
    {
        var s = new PresetSettings { Height = 1080, Fps = 60, BitrateKbps = 25000, Codec = "HEVC" };
        Render(new PresetEditor(StreamPresets.Balanced, s, screen: (1920, 1200, 120)), path, height: double.MaxValue);
    }

    // ------------------------------------------------------------------ made-up data

    private static AppController Controller(bool withPcs)
    {
        var cfg = new AppConfig { SetupDone = true, CheckForUpdates = false };
        if (withPcs)
        {
            var relay = new WakeConfig { Mac = "AA-BB-CC-00-00-01", RelayHost = "100.64.0.20", RelayPort = 8022, RelayUser = "relay" };
            cfg.Hosts.Add(new HostConfig
            {
                Name = "HOME-PC", Address = "100.64.0.10", Apps = new() { "Desktop", "Steam Big Picture" },
                Preset = StreamPresets.Balanced, HomePreset = StreamPresets.MaxQuality, Wake = relay,
            });
            cfg.Hosts.Add(new HostConfig { Name = "LIVING-ROOM", Address = "100.64.0.11", Wake = relay.Clone() });
        }
        return new AppController(cfg, demo: true);
    }

    private static TailscaleStatus Status() => new()
    {
        Installed = true, BackendState = "Running", SelfName = "MY-LAPTOP", SelfIp = "100.64.0.5",
        Peers = new List<PeerInfo>
        {
            Peer("home-pc", "100.64.0.10", true, "windows", "203.0.113.7:41641"),
            Peer("living-room", "100.64.0.11", false, "windows", ""),
            Peer("android-phone", "100.64.0.20", true, "android", "203.0.113.7:41642"),
            Peer("work-laptop", "100.64.0.30", false, "macOS", ""),
        },
    };

    private static PeerInfo Peer(string name, string ip, bool online, string os, string curAddr) =>
        new(name, $"{name}.example.ts.net.", online, os, "", "sin", curAddr, new[] { ip });

    private static MainWindow Window(AppController c)
    {
        var w = new MainWindow(c);
        w.ConfigRow.Description = @"C:\Users\you\AppData\Roaming\MoonlightTailscale\config.json";
        return w;
    }

    // ------------------------------------------------------------------ rendering

    private static void Render(Window w, string path, double height)
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = -32000; w.Top = -32000; // off-screen: never visible, never captured
        w.ShowInTaskbar = false; w.ShowActivated = false;
        if (height != double.MaxValue) w.Height = height;
        w.Show();
        Settle();

        var root = (FrameworkElement)w.Content;
        var size = new Size(root.ActualWidth, root.ActualHeight);
        var bg = w.TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush ?? w.Background ?? Brushes.White;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var rect = new Rect(size);
            dc.DrawRectangle(bg, null, rect);
            dc.DrawRectangle(new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = rect, Stretch = Stretch.Fill }, null, rect);
        }
        var bmp = new RenderTargetBitmap((int)(size.Width * Scale), (int)(size.Height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using (var f = File.Create(path)) png.Save(f);
        w.Close();
    }

    /// <summary>Lets layout, bindings and animations finish before drawing.</summary>
    private static void Settle()
    {
        var until = DateTime.Now.AddMilliseconds(900);
        while (DateTime.Now < until)
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }
}
