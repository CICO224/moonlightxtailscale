using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MoonlightTailscale;

public enum TrayBadge { None, Online, Streaming }

public partial class App : Application
{
    private const string MutexName = @"Local\MoonlightTailscale.Instance";
    private const string PipeName = "MoonlightTailscale.Commands";

    private Mutex? _mutex;
    private Forms.NotifyIcon? _tray;
    private Icon? _baseIcon;
    private bool _ownsBaseIcon;
    private readonly Dictionary<TrayBadge, Icon> _badgeIcons = new();
    private TrayBadge _currentBadge = TrayBadge.None;
    private GlobalHotkey? _hotkey;
    private AppController? _controller;
    private MainWindow? _main;
    private bool _toldAboutTray;
    private bool _hidingToTray;

    public bool IsExiting { get; private set; }

    public static new App Current => (App)Application.Current;

    /// <summary>The main window while it's open; null while the app only lives in the tray.</summary>
    public Window? MainWindowIfOpen => _main;

    protected override void OnStartup(StartupEventArgs e)
    {
        var demo = Array.FindIndex(e.Args, a => a.Equals("--demo-shots", StringComparison.OrdinalIgnoreCase));
        if (demo >= 0 && demo + 1 < e.Args.Length)
        {
            // README pictures from made-up data; no tray, no config, no second-instance hand-off.
            base.OnStartup(e);
            try { DemoShots.Run(e.Args[demo + 1]); }
            finally { Shutdown(); }
            return;
        }

        _mutex = new Mutex(true, MutexName, out var isFirst);
        if (!isFirst)
        {
            // Already running: hand our arguments (or "show") to the existing instance.
            SendToRunningInstance(e.Args);
            Shutdown();
            return;
        }

        base.OnStartup(e);
        StartCommandServer();

        AutoStart.Refresh();
        _controller = new AppController();
        _controller.HostsChanged += UpdateJumpList;
        _controller.StatusChanged += UpdateTrayIcon;
        _controller.StreamingChanged += UpdateTrayIcon;

        Notifications.Init(
            hostName => Dispatcher.BeginInvoke(() =>
            {
                var h = _controller?.FindHost(hostName);
                if (h != null && _controller != null) _ = StreamFromToastAsync(_controller, h);
                else ShowMain();
            }),
            () => Dispatcher.BeginInvoke(ShowMain));

        CreateTray();
        UpdateTrayIcon();
        UpdateJumpList();
        _hotkey = new GlobalHotkey(() => _controller.TriggerStreamHotkey());
        ApplyHotkey();

        var wake = e.Args.Any(a => a.Equals("--wake", StringComparison.OrdinalIgnoreCase));
        var startInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        var toastActivated = e.Args.Any(a => a.Equals("-ToastActivated", StringComparison.OrdinalIgnoreCase));
        if (wake)
        {
            // Started from the jump list: get the PC's status first, then wake / stream it.
            var args = e.Args;
            _ = _controller.RefreshAsync().ContinueWith(_ => Dispatcher.BeginInvoke(() => _controller.HandleCommand(args)));
        }
        else if (!startInTray && !toastActivated) ShowMain();
        else
        {
            // First status check, then give back the memory used while starting up.
            _ = _controller.RefreshAsync().ContinueWith(_ =>
                Dispatcher.BeginInvoke(AppController.TrimMemory, DispatcherPriority.ApplicationIdle));
        }
    }

    // ------------------------------------------------------------------ single instance + jump list

    private static void SendToRunningInstance(string[] args)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            c.Connect(2000);
            using var w = new StreamWriter(c);
            w.Write(args.Length == 0 ? "--show" : string.Join("\n", args));
        }
        catch { }
    }

    /// <summary>Listens for commands from later launches (jump list, shortcuts). Only this Windows user can connect.</summary>
    private void StartCommandServer()
    {
        var t = new Thread(() =>
        {
            while (!IsExiting)
            {
                try
                {
                    using var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    s.WaitForConnection();
                    using var r = new StreamReader(s);
                    var text = r.ReadToEnd();
                    if (text.Length > 1000) continue;
                    var args = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    Dispatcher.BeginInvoke(() => HandleArgs(args));
                }
                catch { Thread.Sleep(500); }
            }
        }) { IsBackground = true, Name = "command-pipe" };
        t.Start();
    }

    private void HandleArgs(string[] args)
    {
        if (IsExiting || _controller == null) return;
        if (args.Any(a => a.Equals("-ToastActivated", StringComparison.OrdinalIgnoreCase))) return;
        if (args.Any(a => a.Equals("--wake", StringComparison.OrdinalIgnoreCase))) _controller.HandleCommand(args);
        else ShowMain();
    }

    /// <summary>Right-click the taskbar / Start icon → "Wake &amp; stream &lt;PC&gt;".</summary>
    private void UpdateJumpList()
    {
        if (_controller == null) return;
        try
        {
            var exe = Environment.ProcessPath!;
            var list = new System.Windows.Shell.JumpList { ShowRecentCategory = false, ShowFrequentCategory = false };
            foreach (var h in _controller.Hosts)
            {
                list.JumpItems.Add(new System.Windows.Shell.JumpTask
                {
                    Title = $"Wake & stream {h.Name}",
                    Description = $"Stream {h.Config.DefaultApp} from {h.Name}, waking it first if it's off",
                    ApplicationPath = exe,
                    Arguments = $"--wake \"{h.Name.Replace("\"", "\\\"")}\"",
                    IconResourcePath = exe,
                    CustomCategory = "PCs",
                });
            }
            System.Windows.Shell.JumpList.SetJumpList(this, list);
            list.Apply();
        }
        catch { }
    }

    // ------------------------------------------------------------------ main window

    public void ShowMain()
    {
        if (_controller == null || IsExiting) return;
        if (_main == null)
        {
            _main = new MainWindow(_controller);
            _main.Closed += Main_Closed;
            _controller.WindowOpen = true;
        }
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
        _main.Topmost = true;
        _main.Topmost = false;
        _main.Focus();
    }

    /// <summary>Closes the main window to the tray while streaming, without exiting or showing the first-time tray notice.</summary>
    /// <summary>"Stream now" on a notification: if the app was just started by the click, check the PC first so it isn't woken needlessly.</summary>
    private static async System.Threading.Tasks.Task StreamFromToastAsync(AppController c, HostViewModel h)
    {
        if (h.State == HostState.Checking) await c.RefreshAsync();
        c.PrimaryAction(h);
    }

    public void HideMainToTray()
    {
        if (_main == null || IsExiting) return;
        _hidingToTray = true;
        _main.Close();
    }

    /// <summary>Registers or unregisters the global stream hotkey according to Config.StreamHotkey.</summary>
    public void ApplyHotkey()
    {
        if (_hotkey == null || _controller == null || IsExiting) return;
        if (!_hotkey.Apply(_controller.Config.StreamHotkey))
            _controller.Log($"Couldn't register {AppController.StreamHotkeyText} (another app may be using it)");
    }

    private void Main_Closed(object? sender, EventArgs e)
    {
        if (_main != null) _main.Closed -= Main_Closed;
        _main = null;
        if (_controller != null) _controller.WindowOpen = false;
        var hidingForStream = _hidingToTray;
        _hidingToTray = false;
        if (IsExiting) return;

        if (!hidingForStream && _controller?.Config.CloseToTray != true)
        {
            ExitApp();
            return;
        }
        if (!hidingForStream && !_toldAboutTray)
        {
            _toldAboutTray = true;
            Notify("Still running", "Moonlight x Tailscale is in the system tray. Right-click the icon to exit.");
        }
        // Let WPF finish tearing the window down, then release its memory.
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) => { t.Stop(); if (_main == null) AppController.TrimMemory(); };
        t.Start();
    }

    // ------------------------------------------------------------------ tray

    private void CreateTray()
    {
        Icon? icon = null;
        try
        {
            var stream = GetResourceStream(new Uri("pack://application:,,,/app.ico"))?.Stream;
            if (stream != null) icon = new Icon(stream, Forms.SystemInformation.SmallIconSize);
        }
        catch { }

        _ownsBaseIcon = icon != null;
        _baseIcon = icon ?? SystemIcons.Application;
        _badgeIcons[TrayBadge.None] = _baseIcon;

        _tray = new Forms.NotifyIcon
        {
            Icon = _baseIcon,
            Text = "Moonlight x Tailscale",
            Visible = true,
        };
        _tray.MouseUp += (_, a) =>
        {
            if (a.Button == Forms.MouseButtons.Left) ShowMain();
            else if (a.Button == Forms.MouseButtons.Right) ShowTrayMenu();
        };
        _tray.BalloonTipClicked += (_, _) => ShowMain(); // "PC is ready" → open the dashboard
    }

    internal static TrayBadge ComputeTrayBadge(bool moonlightRunning, bool anyHostOnline) =>
        moonlightRunning ? TrayBadge.Streaming : anyHostOnline ? TrayBadge.Online : TrayBadge.None;

    private void UpdateTrayIcon()
    {
        if (_tray == null || _controller == null) return;
        var badge = ComputeTrayBadge(_controller.MoonlightRunning, _controller.Hosts.Any(h => h.State == HostState.Online));
        if (badge == _currentBadge) return;
        _currentBadge = badge;
        _tray.Icon = GetBadgeIcon(badge);
    }

    private Icon GetBadgeIcon(TrayBadge badge)
    {
        if (_badgeIcons.TryGetValue(badge, out var cached)) return cached;
        var baseIcon = _baseIcon ?? SystemIcons.Application;
        var created = CreateBadgedIcon(baseIcon, badge);
        _badgeIcons[badge] = created;
        return created;
    }

    private static Icon CreateBadgedIcon(Icon baseIcon, TrayBadge badge)
    {
        using var bmp = baseIcon.ToBitmap();
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var d = Math.Max(6, bmp.Width * 42 / 100);
            var x = bmp.Width - d - 1;
            var y = bmp.Height - d - 1;
            var color = badge == TrayBadge.Streaming
                ? Color.FromArgb(0x00, 0x78, 0xD4)
                : Color.FromArgb(0x22, 0xC5, 0x5E);
            using var fill = new SolidBrush(color);
            using var ring = new Pen(Color.FromArgb(210, 20, 20, 20), 1f);
            g.FillEllipse(fill, x, y, d, d);
            g.DrawEllipse(ring, x, y, d, d);
        }
        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private void DisposeTrayIcons()
    {
        foreach (var (badge, icon) in _badgeIcons)
        {
            if (badge == TrayBadge.None && !_ownsBaseIcon) continue;
            icon.Dispose();
        }
        _badgeIcons.Clear();
        _baseIcon = null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public void SetTrayTooltip(string text)
    {
        if (_tray == null) return;
        _tray.Text = text.Length > 63 ? text[..63] : text;
    }

    public void Notify(string title, string message) => Notify(title, message, null);

    public void Notify(string title, string message, HostViewModel? streamHost)
    {
        if (_tray == null || (_main?.IsVisible == true && _main.IsActive)) return;
        if (Notifications.TryShow(title, message, streamHost?.Name)) return;
        _tray.ShowBalloonTip(5000, title, message, Forms.ToolTipIcon.None);
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    private void ShowTrayMenu()
    {
        if (_controller == null) return;
        var c = _controller;
        var menu = new ContextMenu();

        var open = new MenuItem { Header = "Open Moonlight x Tailscale", FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => ShowMain();
        menu.Items.Add(open);
        menu.Items.Add(new Separator());

        foreach (var host in c.Hosts)
        {
            var h = host;
            var item = new MenuItem
            {
                Header = h.CanStream ? $"Stream {h.Config.DefaultApp} on {h.Name}"
                       : h.State == HostState.Waking ? $"{h.Name}: waking…"
                       : $"Wake & stream {h.Name}",
                IsEnabled = h.State != HostState.Waking,
            };
            item.Click += (_, _) => c.PrimaryAction(h);
            menu.Items.Add(item);
        }
        if (c.Hosts.Count > 0) menu.Items.Add(new Separator());

        // Quality for the next stream on every PC, without opening the window.
        var quality = new MenuItem { Header = "Stream quality" };
        foreach (var (preset, name) in StreamPresets.ForEveryPc)
        {
            var p = preset;
            var choice = new MenuItem { Header = name, IsCheckable = true, IsChecked = c.Config.QualityForAll == p };
            choice.Click += (_, _) => { c.SetQualityForAll(p); _main?.SyncSettings(); };
            quality.Items.Add(choice);
        }
        if (c.Config.BatterySaverOnBattery && c.Config.QualityForAll == null && Power.OnBattery())
            quality.Items.Add(new MenuItem { Header = "On battery: using Battery saver", IsEnabled = false });
        menu.Items.Add(quality);

        if (TranslucentTb.IsInstalled)
        {
            var taskbar = new MenuItem { Header = "Transparent taskbar", IsCheckable = true, IsChecked = TranslucentTb.IsRunning };
            taskbar.Click += (_, _) => { c.SetTaskbarTransparent(taskbar.IsChecked); _main?.SyncSettings(); };
            menu.Items.Add(taskbar);
        }

        var startup = new MenuItem { Header = "Start with Windows", IsCheckable = true, IsChecked = AutoStart.IsEnabled };
        startup.Click += (_, _) => { AutoStart.Set(startup.IsChecked); _main?.SyncSettings(); };
        menu.Items.Add(startup);

        var exit = new MenuItem { Header = "Exit" };
        exit.Click += (_, _) => ExitApp();
        menu.Items.Add(exit);

        // The menu needs a foreground window so it closes when you click elsewhere.
        // Use the main window if it's open, otherwise a tiny invisible window just for the menu.
        Window? anchor = _main;
        if (anchor == null)
        {
            anchor = new Window
            {
                Width = 0, Height = 0, Left = -10000, Top = -10000,
                WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = true,
                AllowsTransparency = false, ResizeMode = ResizeMode.NoResize,
            };
            anchor.Show();
            var temp = anchor;
            menu.Closed += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                temp.Close();
                if (_main == null) AppController.TrimMemory();
            }, DispatcherPriority.Background);
        }
        SetForegroundWindow(new WindowInteropHelper(anchor).EnsureHandle());
        menu.PlacementTarget = anchor;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    // ------------------------------------------------------------------ exit

    public void ExitApp()
    {
        if (IsExiting) return;
        IsExiting = true;
        _controller?.Stop();
        _hotkey?.Dispose();
        _hotkey = null;
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
        DisposeTrayIcons();
        _main?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _hotkey = null;
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
        DisposeTrayIcons();
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
