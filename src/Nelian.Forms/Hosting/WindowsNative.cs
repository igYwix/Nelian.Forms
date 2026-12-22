using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nelian.Forms.Hosting;

/// <summary>Windows-only window tweaks: DPI awareness, exact client size, title bar colours.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsNative
{
    private static readonly IntPtr PerMonitorAwareV2 = new(-4);

    /// <summary>Crisp text on scaled displays. Must run before the first window.</summary>
    public static void EnableDpiAwareness()
    {
        try { SetProcessDpiAwarenessContext(PerMonitorAwareV2); }
        catch (EntryPointNotFoundException) { }
    }

    public static double ScaleFor(IntPtr hwnd)
    {
        try
        {
            uint dpi = GetDpiForWindow(hwnd);
            return dpi == 0 ? 1 : dpi / 96.0;
        }
        catch (EntryPointNotFoundException) { return 1; }
    }

    public static double SystemScale()
    {
        try
        {
            uint dpi = GetDpiForSystem();
            return dpi == 0 ? 1 : dpi / 96.0;
        }
        catch (EntryPointNotFoundException) { return 1; }
    }

    /// <summary>Resizes the window so its client area is exactly width x height (DIPs), keeping it centred.</summary>
    public static void FitClientSize(IntPtr hwnd, int width, int height, bool center = true)
    {
        if (!GetWindowRect(hwnd, out var wr) || !GetClientRect(hwnd, out var cr)) return;
        double scale = ScaleFor(hwnd);
        int frameW = (wr.Right - wr.Left) - (cr.Right - cr.Left);
        int frameH = (wr.Bottom - wr.Top) - (cr.Bottom - cr.Top);
        int w = (int)Math.Round(width * scale) + frameW;
        int h = (int)Math.Round(height * scale) + frameH;
        int x = center ? wr.Left + ((wr.Right - wr.Left) - w) / 2 : wr.Left;
        int y = center ? wr.Top + ((wr.Bottom - wr.Top) - h) / 2 : wr.Top;
        SetWindowPos(hwnd, IntPtr.Zero, Math.Max(0, x), Math.Max(0, y), w, h, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>Dark/light caption and, on Windows 11, a caption colour that matches the page.</summary>
    public static void StyleTitleBar(IntPtr hwnd, bool dark, uint bgr)
    {
        int on = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        int color = (int)bgr;
        DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref color, sizeof(int));
    }

    public static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    public static void EnableWindow(IntPtr hwnd, bool enable) => EnableWindowNative(hwnd, enable);

    /// <summary>Owned window: stays above its owner, minimises with it, no own taskbar button.</summary>
    public static void SetOwner(IntPtr hwnd, IntPtr owner) => SetWindowLongPtr(hwnd, -8 /* GWLP_HWNDPARENT */, owner);

    /// <summary>Minimize/maximize boxes, taskbar button and opacity (WinForms Form options).</summary>
    public static void SetWindowOptions(IntPtr hwnd, bool minimizeBox, bool maximizeBox, bool showInTaskbar, double opacity, IntPtr owner)
    {
        const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
        const long WS_MINIMIZEBOX = 0x20000, WS_MAXIMIZEBOX = 0x10000, WS_EX_LAYERED = 0x80000, WS_EX_APPWINDOW = 0x40000;
        long style = (long)GetWindowLongPtr(hwnd, GWL_STYLE);
        style = minimizeBox ? style | WS_MINIMIZEBOX : style & ~WS_MINIMIZEBOX;
        style = maximizeBox ? style | WS_MAXIMIZEBOX : style & ~WS_MAXIMIZEBOX;
        SetWindowLongPtr(hwnd, GWL_STYLE, (IntPtr)style);

        long ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        bool wasInTaskbar = (ex & WS_EX_APPWINDOW) != 0 || GetWindowLongPtr(hwnd, -8) == IntPtr.Zero;
        ex = opacity < 1 ? ex | WS_EX_LAYERED : ex & ~WS_EX_LAYERED;
        ex = showInTaskbar ? ex | WS_EX_APPWINDOW : ex & ~WS_EX_APPWINDOW;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)ex);
        if (opacity < 1) SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Clamp((int)Math.Round(opacity * 255), 0, 255), 2 /* LWA_ALPHA */);

        // Out of the taskbar: owned by a hidden window (how WinForms does it). Back in: its real owner.
        if (!showInTaskbar) SetWindowLongPtr(hwnd, -8, HiddenOwner());
        else if (GetWindowLongPtr(hwnd, -8) == _hiddenOwner) SetWindowLongPtr(hwnd, -8, owner);
        bool visible = IsWindowVisible(hwnd);
        if (visible && wasInTaskbar != showInTaskbar) { ShowWindow(hwnd, 0); ShowWindow(hwnd, 5); }   // the taskbar re-reads the window
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020);   // NOSIZE|NOMOVE|NOZORDER|NOACTIVATE|FRAMECHANGED
    }

    private static IntPtr _hiddenOwner;

    private static IntPtr HiddenOwner()
    {
        if (_hiddenOwner == IntPtr.Zero)
            _hiddenOwner = CreateWindowEx(0x80 /* WS_EX_TOOLWINDOW */, "Static", "", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return _hiddenOwner;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);

    public static void Show(IntPtr hwnd, bool visible) => ShowWindow(hwnd, visible ? 5 /* SW_SHOW */ : 0 /* SW_HIDE */);

    public static bool IsVisible(IntPtr hwnd) => IsWindowVisible(hwnd);

    /// <summary>Flashes the taskbar button until the window comes to the front.</summary>
    public static void Flash(IntPtr hwnd)
    {
        var info = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = hwnd, dwFlags = 3 | 12 /* ALL | TIMERNOFG */, uCount = uint.MaxValue };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }

    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FLASHWINFO info);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);

    public static void Foreground(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /* SW_RESTORE */);
        SetForegroundWindow(hwnd);
    }

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", EntryPoint = "EnableWindow")]
    private static extern bool EnableWindowNative(IntPtr hwnd, bool enable);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int cmd);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
