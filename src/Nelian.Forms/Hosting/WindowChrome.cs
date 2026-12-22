using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nelian.Forms.Hosting;

/// <summary>
/// "titleBar": "custom" on Windows: the native caption is removed while the resize borders, shadow,
/// snap and minimize/maximize animations stay. The page draws its own
/// bar and starts moves/resizes with <see cref="BeginDrag"/>.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowChrome
{
    private const int GWLP_WNDPROC = -4;
    private const uint WM_NCCALCSIZE = 0x0083, WM_NCLBUTTONDOWN = 0x00A1, WM_NCDESTROY = 0x0082;
    private const int SM_CYFRAME = 33, SM_CXPADDEDBORDER = 92;
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_FRAMECHANGED = 0x20;

    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private sealed class Hooked
    {
        public required WndProc Proc;   // kept alive while the window lives
        public IntPtr Old;
    }

    private static readonly Dictionary<IntPtr, Hooked> Windows = new();

    public static bool Apply(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        lock (Windows) if (Windows.ContainsKey(hwnd)) return true;
        try
        {
            var h = new Hooked { Proc = Hook };
            lock (Windows) Windows[hwnd] = h;
            h.Old = SetWindowLongPtr(hwnd, GWLP_WNDPROC, Marshal.GetFunctionPointerForDelegate(h.Proc));
            if (h.Old == IntPtr.Zero) { lock (Windows) Windows.Remove(hwnd); return false; }
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED);
            return true;
        }
        catch
        {
            lock (Windows) Windows.Remove(hwnd);
            return false;
        }
    }

    private static IntPtr Hook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        Hooked? h;
        lock (Windows) Windows.TryGetValue(hWnd, out h);
        if (h == null) return IntPtr.Zero;

        if (msg == WM_NCCALCSIZE && wParam != IntPtr.Zero)
        {
            // Let Windows compute the normal client area, then give the caption back to the client.
            int top = Marshal.ReadInt32(lParam, 4);
            IntPtr r = CallWindowProc(h.Old, hWnd, msg, wParam, lParam);
            int newTop = top;
            if (IsZoomed(hWnd))
                newTop += GetSystemMetrics(SM_CYFRAME) + GetSystemMetrics(SM_CXPADDEDBORDER);
            Marshal.WriteInt32(lParam, 4, newTop);
            return r;
        }
        if (msg == WM_NCDESTROY)
        {
            var old = h.Old;
            lock (Windows) Windows.Remove(hWnd);
            return CallWindowProc(old, hWnd, msg, wParam, lParam);
        }
        return CallWindowProc(h.Old, hWnd, msg, wParam, lParam);
    }

    /// <summary>A native move (2 = HTCAPTION) or resize (10..17) as if that frame part was pressed.</summary>
    public static void BeginDrag(IntPtr hwnd, int hitTest)
    {
        if (hwnd == IntPtr.Zero) return;
        ReleaseCapture();
        SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)hitTest, IntPtr.Zero);
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")] private static extern IntPtr CallWindowProc(IntPtr prev, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
