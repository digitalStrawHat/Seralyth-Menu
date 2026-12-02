using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace ShutdownAnimator.Services;

public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private readonly HashSet<int> _registeredIds = [];
    private HwndSource? _source;
    private nint _handle;
    private bool _hooked;

    public event EventHandler<int>? HotkeyPressed;

    public bool Register(Window window, int id, ModifierKeys modifiers, Key key)
    {
        _handle = new WindowInteropHelper(window).Handle;
        _source ??= HwndSource.FromHwnd(_handle);
        if (!_hooked)
        {
            _source?.AddHook(WndProc);
            _hooked = true;
        }

        int virtualKey = KeyInterop.VirtualKeyFromKey(key);
        bool registered = RegisterHotKey(_handle, id, ((uint)modifiers) | ModNoRepeat, (uint)virtualKey);
        if (registered)
        {
            _registeredIds.Add(id);
        }

        return registered;
    }

    public void Dispose()
    {
        foreach (int id in _registeredIds)
        {
            UnregisterHotKey(_handle, id);
        }

        _registeredIds.Clear();
        _source?.RemoveHook(WndProc);
        _source = null;
        _hooked = false;
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            handled = true;
            HotkeyPressed?.Invoke(this, wParam.ToInt32());
        }

        return nint.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);
}
