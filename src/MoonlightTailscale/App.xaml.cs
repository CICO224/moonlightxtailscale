using System;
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

public partial class App : Application
{
    private const string MutexName = @"Local\MoonlightTailscale.Instance";
    private const string PipeName = "MoonlightTailscale.Commands";

    private Mutex? _mutex;
    private Forms.NotifyIcon? _tray;
    private AppController? _controller;
    private MainWindow? _main;
    private bool _toldAboutTray;

    public bool IsExiting { get; private set; }

    public static new App Current => (App)Application.Current;

    /// <summary>The main window while it's open; null while the app only lives in the tray.</summary>
    public Window? MainWindowIfOpen => _main;

    protected override void OnStartup(StartupEventArgs e)
    {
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
        CreateTray();
        UpdateJumpList();

        var wake = e.Args.Any(a => a.Equals("--wake", StringComparison.OrdinalIgnoreCase));
        var startInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        if (wake)
        {
            // Started from the jump list: get the PC's status first, then wake / stream it.
            var args = e.Args;
            _ = _controller.RefreshAsync().ContinueWith(_ => Dispatcher.BeginInvoke(() => _controller.HandleCommand(args)));
        }
        else if (!startInTray) ShowMain();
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

    private void Main_Closed(object? sender, EventArgs e)
    {
        if (_main != null) _main.Closed -= Main_Closed;
        _main = null;
        if (_controller != null) _controller.WindowOpen = false;
        if (IsExiting) return;

        if (_controller?.Config.CloseToTray != true)
        {
            ExitApp();
            return;
        }
        if (!_toldAboutTray)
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
        System.Drawing.Icon? icon = null;
        try
        {
            var stream = GetResourceStream(new Uri("pack://application:,,,/app.ico"))?.Stream;
            if (stream != null) icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
        }
        catch { }

        _tray = new Forms.NotifyIcon
        {
            Icon = icon ?? System.Drawing.SystemIcons.Application,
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

    public void SetTrayTooltip(string text)
    {
        if (_tray == null) return;
        _tray.Text = text.Length > 63 ? text[..63] : text;
    }

    public void Notify(string title, string message)
    {
        if (_tray == null || (_main?.IsVisible == true && _main.IsActive)) return;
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
                Header = h.State == HostState.Online ? $"Stream {h.Config.DefaultApp} on {h.Name}"
                       : h.State == HostState.Waking ? $"{h.Name}: waking…"
                       : $"Wake & stream {h.Name}",
                IsEnabled = h.State != HostState.Waking,
            };
            item.Click += (_, _) => c.PrimaryAction(h);
            menu.Items.Add(item);
        }
        if (c.Hosts.Count > 0) menu.Items.Add(new Separator());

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
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
        _main?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
