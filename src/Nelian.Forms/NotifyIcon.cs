using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nelian.Forms;

public enum ToolTipIcon { None = 0, Info = 1, Warning = 2, Error = 3 }

/// <summary>
/// An icon in the taskbar's notification area (system tray), like WinForms' NotifyIcon: Click, DoubleClick,
/// ShowBalloonTip, and a right-click menu from a ContextMenu of the form. Windows only (elsewhere it does
/// nothing). Place it in a schema ({ "type": "NotifyIcon", "text": "Nelian", "contextMenu": "trayMenu" })
/// or create it in code; it is removed when its form closes or on Dispose().
/// </summary>
public class NotifyIcon : Control, IDisposable
{
    private Tray? _tray;
    private ContextMenu? _menu;
    private bool _active;   // placed on a shown form, or Visible set in code (WinForms: hidden until Visible = true)

    public NotifyIcon(string id) : base(id) { }
    public override string TypeName => "NotifyIcon";

    /// <summary>.ico file (relative to the app folder) or null = the form's icon, else the program's.</summary>
    public string? Icon { get => GetString("icon") is { Length: > 0 } s ? s : null; set => Set("icon", value); }

    /// <summary>The menu shown on right-click (a ContextMenu of the same form).</summary>
    public ContextMenu? ContextMenu
    {
        get => _menu ?? (GetString("contextMenu") is { Length: > 0 } id && Form?.Registry.TryGetValue(id, out var c) == true ? c as ContextMenu : null);
        set => _menu = value;
    }

    public event EventHandler<UiEventArgs>? Click;
    public event EventHandler<UiEventArgs>? DoubleClick;
    public event EventHandler<UiEventArgs>? BalloonTipClicked;

    /// <summary>A notification balloon / toast from the icon.</summary>
    public void ShowBalloonTip(int timeoutMs, string title, string text, ToolTipIcon icon = ToolTipIcon.Info) =>
        UiDispatcher.Run(() => { if (OperatingSystem.IsWindows()) _tray?.Balloon(Application.Translate(title), Application.Translate(text), icon, timeoutMs); });

    private void Apply()
    {
        if (!OperatingSystem.IsWindows()) return;
        UiDispatcher.Run(() =>
        {
            if (!OperatingSystem.IsWindows()) return;
            if (_active && Visible)
            {
                _tray ??= new Tray(this);
                _tray.Update(ResolveIcon(), Application.Translate(Text));
            }
            else { _tray?.Dispose(); _tray = null; }
        });
    }

    private string? ResolveIcon()
    {
        string? rel = Icon ?? Form?.Icon;
        if (rel == null) return null;
        string full = Path.IsPathRooted(rel) ? rel : Path.Combine(AppContext.BaseDirectory, rel.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(full) ? full : null;
    }

    private protected override void OnChangedByCode(string name)
    {
        if (name == "visible") _active = true;
        if (name is "visible" or "text" or "icon") Apply();
    }

    internal override void OnShown() { _active = true; Apply(); }
    internal override void OnFormClosed() => Dispose();

    public void Dispose()
    {
        UiDispatcher.Run(() => { if (OperatingSystem.IsWindows()) _tray?.Dispose(); _tray = null; });
        GC.SuppressFinalize(this);
    }

    /// <summary>Tests: the icon is in the notification area; send it a mouse message (0x202 click, 0x203 double click).</summary>
    internal bool IsInTray => OperatingSystem.IsWindows() && _tray?.Added == true;
    internal void SimulateMouse(int msg) { if (OperatingSystem.IsWindows()) _tray?.Send(msg); }

    private void Raise(string evt)
    {
        if (Form != null) Form.RaiseFromCode(this, evt);
        else RaiseEvent(evt, new UiEventArgs(this, evt));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        switch (evt)
        {
            case "Click": Click?.Invoke(this, e); break;
            case "DoubleClick": DoubleClick?.Invoke(this, e); break;
            case "BalloonTipClicked": BalloonTipClicked?.Invoke(this, e); break;
        }
    }

    /// <summary>The menu's items in schema order (text, enabled, checked, children), for the native popup.</summary>
    private List<(Control Item, List<(Control, object)> Kids)> MenuItems(Control menu)
    {
        var form = menu.Form;
        var result = new List<(Control, List<(Control, object)>)>();
        if (form == null) return result;
        foreach (var (def, parent, _) in Form.AllControlsWithParent(form.Schema))
            if (parent == menu.PageId && def["id"]?.GetValue<string>() is { } id && form.Registry.TryGetValue(id, out var c))
                result.Add((c, MenuItems(c).Select(x => (x.Item, (object)x.Kids)).ToList()));
        return result;
    }

    [SupportedOSPlatform("windows")]
    private sealed class Tray : IDisposable
    {
        private const int WM_APP_TRAY = 0x8000 + 0x4E, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203, WM_RBUTTONUP = 0x205, WM_CONTEXTMENU = 0x7B;
        private const int NIN_BALLOONUSERCLICK = 0x405, NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
        private const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
        private static int _nextId = 1;
        private static readonly WndProc Proc = WindowProc;
        private static readonly Dictionary<IntPtr, Tray> ByWindow = new();
        private static ushort _class;
        private static uint _taskbarCreated;

        private readonly NotifyIcon _owner;
        private readonly IntPtr _hwnd;
        private readonly uint _id = (uint)Interlocked.Increment(ref _nextId);
        private IntPtr _icon;
        private bool _ownsIcon, _added;
        private string _tip = "";

        public Tray(NotifyIcon owner)
        {
            _owner = owner;
            if (_class == 0)
            {
                var wc = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc), hInstance = GetModuleHandle(null), lpszClassName = "NelianFormsTray" };
                _class = RegisterClassEx(ref wc);
                _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            }
            // A hidden top-level window (message-only windows do not get TaskbarCreated after Explorer restarts).
            _hwnd = CreateWindowEx(0, "NelianFormsTray", "", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            ByWindow[_hwnd] = this;
        }

        public void Update(string? iconFile, string tip)
        {
            if (_ownsIcon && _icon != IntPtr.Zero) DestroyIcon(_icon);
            _icon = IntPtr.Zero; _ownsIcon = false;
            if (iconFile != null) { _icon = LoadImage(IntPtr.Zero, iconFile, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0x10); _ownsIcon = _icon != IntPtr.Zero; }
            if (_icon == IntPtr.Zero && Environment.ProcessPath is { } exe) { ExtractIconEx(exe, 0, IntPtr.Zero, out _icon, 1); _ownsIcon = _icon != IntPtr.Zero; }
            if (_icon == IntPtr.Zero) _icon = LoadIcon(IntPtr.Zero, (IntPtr)32512);   // IDI_APPLICATION
            _tip = tip.Length > 127 ? tip[..127] : tip;
            var d = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
            if (!_added) { _added = Shell_NotifyIcon(NIM_ADD, ref d); d.uVersion = 4; Shell_NotifyIcon(NIM_SETVERSION, ref d); }
            else Shell_NotifyIcon(NIM_MODIFY, ref d);
        }

        public bool Added => _added;
        public void Send(int msg) => SendMessage(_hwnd, WM_APP_TRAY, IntPtr.Zero, (IntPtr)msg);

        public void Balloon(string title, string text, ToolTipIcon icon, int timeout)
        {
            var d = Data(NIF_INFO);
            d.szInfoTitle = title.Length > 63 ? title[..63] : title;
            d.szInfo = text.Length > 255 ? text[..255] : text;
            d.dwInfoFlags = (int)icon;
            d.uVersion = (uint)Math.Clamp(timeout, 1000, 30000);
            Shell_NotifyIcon(NIM_MODIFY, ref d);
        }

        private NOTIFYICONDATA Data(int flags) => new()
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _hwnd, uID = _id, uFlags = flags,
            uCallbackMessage = WM_APP_TRAY, hIcon = _icon, szTip = _tip, szInfo = "", szInfoTitle = "",
        };

        private void OnMessage(int msg)
        {
            switch (msg)
            {
                case WM_LBUTTONUP: _owner.Raise("Click"); break;
                case WM_LBUTTONDBLCLK: _owner.Raise("DoubleClick"); break;
                case WM_RBUTTONUP: case WM_CONTEXTMENU: ShowMenu(); break;
                case NIN_BALLOONUSERCLICK: _owner.Raise("BalloonTipClicked"); break;
            }
        }

        private void ShowMenu()
        {
            var menu = _owner.ContextMenu;
            if (menu?.Form == null) return;
            var actions = new Dictionary<int, Control>();
            IntPtr Build(List<(Control Item, List<(Control, object)> Kids)> items)
            {
                IntPtr h = CreatePopupMenu();
                foreach (var (item, kids) in items)
                {
                    if (item is MenuSeparator) { AppendMenu(h, 0x800, UIntPtr.Zero, null); continue; }
                    if (!item.Visible) continue;
                    uint flags = (item.Enabled ? 0u : 0x3u) | (item is MenuItem mi && mi.Checked ? 0x8u : 0u);
                    string text = Application.Translate(item.Text).Replace("&", "&&");
                    if (kids.Count > 0)
                        AppendMenu(h, flags | 0x10, (UIntPtr)(ulong)Build(kids.Select(k => (k.Item1, (List<(Control, object)>)k.Item2)).ToList()), text);
                    else
                    {
                        int cmd = actions.Count + 1;
                        actions[cmd] = item;
                        AppendMenu(h, flags, (UIntPtr)cmd, text);
                    }
                }
                return h;
            }
            IntPtr popup = Build(_owner.MenuItems(menu));
            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);   // so the menu closes when clicking elsewhere
            int chosen = TrackPopupMenuEx(popup, 0x100 | 0x80, pt.X, pt.Y, _hwnd, IntPtr.Zero);   // RETURNCMD | NONOTIFY... (0x100 = TPM_RETURNCMD)
            DestroyMenu(popup);
            PostMessage(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);
            if (chosen > 0 && actions.TryGetValue(chosen, out var c) && c.Form != null) c.Form.RaiseFromCode(c, "Click");
        }

        public void Dispose()
        {
            if (_added) { var d = Data(0); Shell_NotifyIcon(NIM_DELETE, ref d); _added = false; }
            if (_ownsIcon && _icon != IntPtr.Zero) DestroyIcon(_icon);
            _icon = IntPtr.Zero;
            ByWindow.Remove(_hwnd);
            DestroyWindow(_hwnd);
        }

        private static IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l)
        {
            if (ByWindow.TryGetValue(hwnd, out var t))
            {
                if (msg == WM_APP_TRAY) { t.OnMessage((int)((long)l & 0xFFFF)); return IntPtr.Zero; }
                if (msg == _taskbarCreated && _taskbarCreated != 0) { t._added = false; t.Update(null, t._tip); }   // Explorer restarted
            }
            return DefWindowProc(hwnd, msg, w, l);
        }

        private delegate IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public int cbSize; public int style; public IntPtr lpfnWndProc; public int cbClsExtra; public int cbWndExtra;
            public IntPtr hInstance; public IntPtr hIcon; public IntPtr hCursor; public IntPtr hbrBackground;
            public string? lpszMenuName; public string lpszClassName; public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATA
        {
            public int cbSize; public IntPtr hWnd; public uint uID; public int uFlags; public int uCallbackMessage; public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public int dwState; public int dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public int dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATA data);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint ExtractIconEx(string file, int index, IntPtr large, out IntPtr small, uint count);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadImage(IntPtr inst, string name, int type, int cx, int cy, int flags);
        [DllImport("user32.dll")] private static extern IntPtr LoadIcon(IntPtr inst, IntPtr name);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);
        [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
        [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    }
}
