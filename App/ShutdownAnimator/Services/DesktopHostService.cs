using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ShutdownAnimator.Services;

public static class DesktopHostService
{
    private const int GwlStyle = -16;
    private const long WsChild = 0x40000000L;
    private const uint SpawnWorkerW = 0x052C;
    private const uint SmtoNormal = 0x0000;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const int SmXvirtualscreen = 76;
    private const int SmYvirtualscreen = 77;
    private const int SmCxvirtualscreen = 78;
    private const int SmCyvirtualscreen = 79;

    public static bool AttachToDesktop(Window window)
    {
        nint windowHandle = new WindowInteropHelper(window).Handle;
        if (windowHandle == nint.Zero)
        {
            return false;
        }

        nint desktopHost = FindDesktopHostWindow();
        if (desktopHost == nint.Zero)
        {
            return false;
        }

        nint style = GetWindowLongPtr(windowHandle, GwlStyle);
        SetWindowLongPtr(windowHandle, GwlStyle, new nint(style.ToInt64() | WsChild));
        SetParent(windowHandle, desktopHost);

        NativeRect bounds = GetDesktopBounds(desktopHost);
        SetWindowPos(windowHandle, nint.Zero, 0, 0, bounds.Width, bounds.Height, SwpNoZOrder | SwpNoActivate | SwpShowWindow);
        return true;
    }

    public static Rect GetDesktopBounds()
    {
        NativeRect bounds = GetDesktopBounds(FindDesktopHostWindow());
        return new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
    }

    private static nint FindDesktopHostWindow()
    {
        nint progman = FindWindow("Progman", null);
        if (progman == nint.Zero)
        {
            return nint.Zero;
        }

        SendMessageTimeout(progman, SpawnWorkerW, nint.Zero, nint.Zero, SmtoNormal, 1000, out _);

        nint workerW = nint.Zero;
        EnumWindows((topHandle, _) =>
        {
            nint shellView = FindWindowEx(topHandle, nint.Zero, "SHELLDLL_DefView", null);
            if (shellView == nint.Zero)
            {
                return true;
            }

            workerW = FindWindowEx(nint.Zero, topHandle, "WorkerW", null);
            return false;
        }, nint.Zero);

        return workerW != nint.Zero ? workerW : progman;
    }

    private static NativeRect GetDesktopBounds(nint desktopHost)
    {
        if (desktopHost != nint.Zero && GetWindowRect(desktopHost, out NativeRect hostRect) && hostRect.Width > 0 && hostRect.Height > 0)
        {
            return hostRect;
        }

        int x = GetSystemMetrics(SmXvirtualscreen);
        int y = GetSystemMetrics(SmYvirtualscreen);
        int width = Math.Max(1, GetSystemMetrics(SmCxvirtualscreen));
        int height = Math.Max(1, GetSystemMetrics(SmCyvirtualscreen));
        return new NativeRect
        {
            Left = x,
            Top = y,
            Right = x + width,
            Bottom = y + height
        };
    }

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Math.Max(1, Right - Left);

        public int Height => Math.Max(1, Bottom - Top);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint FindWindowEx(nint hwndParent, nint hwndChildAfter, string lpszClass, string? lpszWindow);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(nint hWnd, out NativeRect lpRect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetParent(nint hWndChild, nint hWndNewParent);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SendMessageTimeout(nint hWnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
}
