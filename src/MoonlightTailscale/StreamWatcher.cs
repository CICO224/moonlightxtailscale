using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MoonlightTailscale;

/// <summary>Result of a single <see cref="StreamWatcher.Update"/> step.</summary>
public readonly record struct StreamTransition(bool Changed, bool HideWindow, bool ReopenWindow);

/// <summary>Tracks whether Moonlight is running and whether the main window should hide and later reopen.</summary>
public sealed class StreamWatcher
{
    public const string ProcessName = "Moonlight";

    public bool IsRunning { get; private set; }
    public bool ReopenOnExit { get; private set; }

    /// <summary>Advances the streaming state machine and returns any window hide/reopen action to perform.</summary>
    public StreamTransition Update(bool running, bool windowOpen, bool hideWhileStreaming)
    {
        if (running == IsRunning) return default;
        if (running)
        {
            IsRunning = true;
            var hide = hideWhileStreaming && windowOpen;
            ReopenOnExit = hide;
            return new StreamTransition(Changed: true, HideWindow: hide, ReopenWindow: false);
        }

        IsRunning = false;
        var reopen = ReopenOnExit;
        ReopenOnExit = false;
        return new StreamTransition(Changed: true, HideWindow: false, ReopenWindow: reopen);
    }

    /// <summary>True if any Moonlight process is currently running (regardless of how it was launched).</summary>
    public static bool IsMoonlightRunning()
    {
        var procs = Process.GetProcessesByName(ProcessName);
        var running = procs.Length > 0;
        foreach (var p in procs) p.Dispose();
        return running;
    }

    /// <summary>Restores and focuses the running Moonlight window, if one exists.</summary>
    public static bool BringMoonlightToFront()
    {
        var procs = Process.GetProcessesByName(ProcessName);
        try
        {
            foreach (var p in procs)
            {
                var hwnd = p.MainWindowHandle;
                if (hwnd == IntPtr.Zero) continue;
                ShowWindow(hwnd, IsIconic(hwnd) ? SwRestore : SwShow);
                SetForegroundWindow(hwnd);
                return true;
            }
            return false;
        }
        finally
        {
            foreach (var p in procs) p.Dispose();
        }
    }

    private const int SwShow = 5;
    private const int SwRestore = 9;

    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
}
