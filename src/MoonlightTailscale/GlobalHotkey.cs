using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace MoonlightTailscale;

/// <summary>Low-level hotkey registration backend (abstracted for unit testing).</summary>
public interface IHotkeyBackend : IDisposable
{
    bool Register(int id, uint modifiers, uint virtualKey);
    void Unregister(int id);
}

/// <summary>Registers a system-wide Ctrl+Alt+M hotkey on a hidden message-only window.</summary>
public sealed class GlobalHotkey : IDisposable
{
    public const int HotkeyId = 1;
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModNoRepeat = 0x4000;
    public const uint VkM = 0x4D;

    private readonly IHotkeyBackend _backend;
    private bool _disposed;

    public bool IsRegistered { get; private set; }

    public GlobalHotkey(Action onPressed) : this(new Win32HotkeyBackend(onPressed)) { }

    internal GlobalHotkey(IHotkeyBackend backend) => _backend = backend;

    /// <summary>Registers or unregisters the hotkey to match <paramref name="enabled"/>. Returns false if registration failed.</summary>
    public bool Apply(bool enabled)
    {
        if (_disposed) return false;
        if (!enabled)
        {
            if (IsRegistered)
            {
                _backend.Unregister(HotkeyId);
                IsRegistered = false;
            }
            return true;
        }
        if (IsRegistered) return true;
        IsRegistered = _backend.Register(HotkeyId, ModControl | ModAlt | ModNoRepeat, VkM);
        return IsRegistered;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (IsRegistered)
        {
            _backend.Unregister(HotkeyId);
            IsRegistered = false;
        }
        _backend.Dispose();
    }

    private sealed class Win32HotkeyBackend : IHotkeyBackend
    {
        private const int WmHotkey = 0x0312;
        private static readonly IntPtr HwndMessage = new(-3);

        private readonly Action _onPressed;
        private HwndSource? _source;
        private int _registeredId;

        public Win32HotkeyBackend(Action onPressed) => _onPressed = onPressed;

        public bool Register(int id, uint modifiers, uint virtualKey)
        {
            EnsureSource();
            if (_source == null || _source.Handle == IntPtr.Zero) return false;
            if (!RegisterHotKey(_source.Handle, id, modifiers, virtualKey)) return false;
            _registeredId = id;
            return true;
        }

        public void Unregister(int id)
        {
            if (_source != null && _source.Handle != IntPtr.Zero)
                UnregisterHotKey(_source.Handle, id);
            if (_registeredId == id) _registeredId = 0;
        }

        private void EnsureSource()
        {
            if (_source != null) return;
            var p = new HwndSourceParameters("MoonlightTailscale.Hotkey")
            {
                ParentWindow = HwndMessage,
                Width = 0,
                Height = 0,
                WindowStyle = 0,
            };
            _source = new HwndSource(p);
            _source.AddHook(WndProc);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmHotkey && _registeredId != 0 && wParam.ToInt32() == _registeredId)
            {
                handled = true;
                _onPressed();
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_source == null) return;
            if (_registeredId != 0 && _source.Handle != IntPtr.Zero)
                UnregisterHotKey(_source.Handle, _registeredId);
            _registeredId = 0;
            _source.RemoveHook(WndProc);
            _source.Dispose();
            _source = null;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }
}
