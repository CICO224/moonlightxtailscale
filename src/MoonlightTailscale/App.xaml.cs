using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace MoonlightTailscale;

public partial class App : Application
{
    private const string MutexName = @"Local\MoonlightTailscale.Instance";
    private const string ShowEventName = @"Local\MoonlightTailscale.Show";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private Forms.NotifyIcon? _tray;
    private MainWindow? _main;
    public bool IsExiting { get; private set; }

    public static new App Current => (App)Application.Current;

    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, MutexName, out var isFirst);
        if (!isFirst)
        {
            // Already running: ask the existing instance to show its window.
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }

        base.OnStartup(e);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var listener = new Thread(() =>
        {
            while (_showEvent.WaitOne())
            {
                if (IsExiting) return;
                Dispatcher.BeginInvoke(ShowMain);
            }
        }) { IsBackground = true };
        listener.Start();

        AutoStart.Refresh();
        _main = new MainWindow();
        CreateTray();

        var startInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        if (!startInTray) ShowMain();
        else _main.StartBackground();
    }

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
        if (_main == null) return;
        var menu = new ContextMenu();

        var open = new MenuItem { Header = "Open Moonlight x Tailscale", FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => ShowMain();
        menu.Items.Add(open);
        menu.Items.Add(new Separator());

        foreach (var host in _main.Hosts)
        {
            var h = host;
            var item = new MenuItem
            {
                Header = h.State == HostState.Online ? $"Stream {h.Config.DefaultApp} on {h.Name}"
                       : h.State == HostState.Waking ? $"{h.Name}: waking…"
                       : $"Wake & stream {h.Name}",
                IsEnabled = h.State != HostState.Waking,
            };
            item.Click += (_, _) => _main.PrimaryAction(h);
            menu.Items.Add(item);
        }
        if (_main.Hosts.Count > 0) menu.Items.Add(new Separator());

        if (TranslucentTb.IsInstalled)
        {
            var taskbar = new MenuItem { Header = "Transparent taskbar", IsCheckable = true, IsChecked = _main.TaskbarTransparent };
            taskbar.Click += (_, _) => _main.SetTaskbarTransparent(taskbar.IsChecked);
            menu.Items.Add(taskbar);
        }

        var startup = new MenuItem { Header = "Start with Windows", IsCheckable = true, IsChecked = AutoStart.IsEnabled };
        startup.Click += (_, _) => { AutoStart.Set(startup.IsChecked); _main.SyncSettings(); };
        menu.Items.Add(startup);

        var exit = new MenuItem { Header = "Exit" };
        exit.Click += (_, _) => ExitApp();
        menu.Items.Add(exit);

        // A foreground window is needed so the menu closes when clicking elsewhere.
        var handle = new WindowInteropHelper(_main).EnsureHandle();
        SetForegroundWindow(handle);
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    public void ShowMain()
    {
        if (_main == null) return;
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
        _main.Topmost = true;
        _main.Topmost = false;
        _main.Focus();
    }

    public void ExitApp()
    {
        IsExiting = true;
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
        _main?.Close();
        _showEvent?.Set();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
