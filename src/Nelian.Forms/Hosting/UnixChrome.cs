using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nelian.Forms.Hosting;

/// <summary>
/// "titleBar": "custom" on macOS and Linux (Windows: <see cref="WindowChrome"/>).
/// <list type="bullet">
/// <item>Linux: the window is created chromeless (<see cref="WantChromeless"/>); moving and resizing go to the
/// window manager through gtk_window_begin_move_drag / begin_resize_drag (X11 and Wayland). The page draws
/// the eight resize edges.</item>
/// <item>macOS: the system title bar stays but turns transparent over a full-size content view, so the form's
/// own bar sits under the traffic lights (native resize, snap, full screen). Dragging calls
/// performWindowDragWithEvent:. The page hides WindowButtons and exposes --nf-caption-inset (78px).</item>
/// </list>
/// Photino gives no native handle outside Windows, so the window is found by its title.
/// NELIAN_FORMS_NATIVE_TITLEBAR=1 keeps the system title bar. Not yet tried on a real Mac / Linux desktop.
/// </summary>
internal sealed class UnixChrome
{
    private readonly IntPtr _window;   // GtkWindow* (Linux) or NSWindow* (macOS)

    private UnixChrome(IntPtr window) => _window = window;

    private static bool Disabled => Environment.GetEnvironmentVariable("NELIAN_FORMS_NATIVE_TITLEBAR") == "1";

    /// <summary>Linux: create the window without decorations? Decided before the window exists.</summary>
    public static bool WantChromeless()
    {
        if (!OperatingSystem.IsLinux() || Disabled) return false;
        // Without GTK the window could not be moved afterwards: keep the system title bar then.
        return NativeLibrary.TryLoad(Gtk, out _) && NativeLibrary.TryLoad(Gdk, out _);
    }

    /// <summary>macOS: custom chrome is possible (AppKit through the Objective-C runtime).</summary>
    public static bool Supported => !Disabled && (OperatingSystem.IsMacOS() || WantChromeless());

    /// <summary>From the window-created handler (UI thread). Null when the window was not found.</summary>
    public static UnixChrome? Attach(string title)
    {
        if (Disabled) return null;
        try
        {
            IntPtr w = OperatingSystem.IsLinux() ? FindGtkWindow(title) : OperatingSystem.IsMacOS() ? SetUpMac(title) : IntPtr.Zero;
            return w == IntPtr.Zero ? null : new UnixChrome(w);
        }
        catch (Exception) { return null; }
    }

    /// <summary>A native move (2) or resize (10..17, Win32 hit-test codes) while the mouse button is held.</summary>
    public void BeginDrag(int hitTest)
    {
        try
        {
            if (OperatingSystem.IsLinux()) LinuxDrag(_window, hitTest);
            else if (OperatingSystem.IsMacOS()) MacDrag(_window, hitTest);
        }
        catch (Exception) { }
    }

    // ------------------------------------------------------------------ Linux (GTK 3)

    private const string Gtk = "libgtk-3.so.0", Gdk = "libgdk-3.so.0", GLib = "libglib-2.0.so.0";

    [SupportedOSPlatform("linux")]
    private static IntPtr FindGtkWindow(string title)
    {
        IntPtr list = gtk_window_list_toplevels(), found = IntPtr.Zero, active = IntPtr.Zero;
        try
        {
            for (IntPtr node = list; node != IntPtr.Zero; node = Marshal.ReadIntPtr(node, IntPtr.Size))
            {
                IntPtr w = Marshal.ReadIntPtr(node);
                if (w == IntPtr.Zero) continue;
                if (Marshal.PtrToStringUTF8(gtk_window_get_title(w)) == title) { found = w; break; }
                if (active == IntPtr.Zero && gtk_window_is_active(w) != 0) active = w;
            }
        }
        finally { if (list != IntPtr.Zero) g_list_free(list); }
        return found != IntPtr.Zero ? found : active;
    }

    [SupportedOSPlatform("linux")]
    private static void LinuxDrag(IntPtr w, int hitTest)
    {
        int x = 0, y = 0;
        IntPtr display = gdk_display_get_default();
        IntPtr seat = display != IntPtr.Zero ? gdk_display_get_default_seat(display) : IntPtr.Zero;
        IntPtr pointer = seat != IntPtr.Zero ? gdk_seat_get_pointer(seat) : IntPtr.Zero;
        if (pointer != IntPtr.Zero) gdk_device_get_position(pointer, IntPtr.Zero, out x, out y);
        uint time = gtk_get_current_event_time();   // 0 (GDK_CURRENT_TIME) outside a GTK event
        // Win32 hit-test -> GdkWindowEdge
        int edge = hitTest switch { 13 => 0, 12 => 1, 14 => 2, 10 => 3, 11 => 4, 16 => 5, 15 => 6, 17 => 7, _ => -1 };
        if (edge < 0) gtk_window_begin_move_drag(w, 1, x, y, time);
        else gtk_window_begin_resize_drag(w, edge, 1, x, y, time);
    }

    [DllImport(Gtk)] private static extern IntPtr gtk_window_list_toplevels();
    [DllImport(Gtk)] private static extern IntPtr gtk_window_get_title(IntPtr window);
    [DllImport(Gtk)] private static extern int gtk_window_is_active(IntPtr window);
    [DllImport(Gtk)] private static extern void gtk_window_begin_move_drag(IntPtr window, int button, int rootX, int rootY, uint timestamp);
    [DllImport(Gtk)] private static extern void gtk_window_begin_resize_drag(IntPtr window, int edge, int button, int rootX, int rootY, uint timestamp);
    [DllImport(Gtk)] private static extern uint gtk_get_current_event_time();
    [DllImport(Gdk)] private static extern IntPtr gdk_display_get_default();
    [DllImport(Gdk)] private static extern IntPtr gdk_display_get_default_seat(IntPtr display);
    [DllImport(Gdk)] private static extern IntPtr gdk_seat_get_pointer(IntPtr seat);
    [DllImport(Gdk)] private static extern void gdk_device_get_position(IntPtr device, IntPtr screen, out int x, out int y);
    [DllImport(GLib)] private static extern void g_list_free(IntPtr list);

    // ------------------------------------------------------------------ macOS (AppKit through the Objective-C runtime)

    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const ulong NSWindowStyleMaskFullSizeContentView = 1UL << 15;
    private const long NSWindowTitleHidden = 1;

    [SupportedOSPlatform("macos")]
    private static IntPtr SetUpMac(string title)
    {
        IntPtr app = Msg(objc_getClass("NSApplication"), Sel("sharedApplication"));
        if (app == IntPtr.Zero) return IntPtr.Zero;
        IntPtr windows = Msg(app, Sel("windows"));
        ulong count = windows != IntPtr.Zero ? MsgU(windows, Sel("count")) : 0;
        IntPtr window = IntPtr.Zero;
        for (ulong i = 0; i < count && window == IntPtr.Zero; i++)
        {
            IntPtr w = MsgIdx(windows, Sel("objectAtIndex:"), i);
            IntPtr t = w != IntPtr.Zero ? Msg(w, Sel("title")) : IntPtr.Zero;
            if (t != IntPtr.Zero && Marshal.PtrToStringUTF8(Msg(t, Sel("UTF8String"))) == title) window = w;
        }
        if (window == IntPtr.Zero) return IntPtr.Zero;
        ulong mask = MsgU(window, Sel("styleMask"));
        MsgSetU(window, Sel("setStyleMask:"), mask | NSWindowStyleMaskFullSizeContentView);
        MsgSetBool(window, Sel("setTitlebarAppearsTransparent:"), true);
        MsgSetL(window, Sel("setTitleVisibility:"), NSWindowTitleHidden);
        return window;
    }

    [SupportedOSPlatform("macos")]
    private static void MacDrag(IntPtr window, int hitTest)
    {
        if (hitTest != 2) return;   // resizing stays native on macOS
        IntPtr app = Msg(objc_getClass("NSApplication"), Sel("sharedApplication"));
        IntPtr ev = app != IntPtr.Zero ? Msg(app, Sel("currentEvent")) : IntPtr.Zero;
        if (ev != IntPtr.Zero) MsgSet(window, Sel("performWindowDragWithEvent:"), ev);
    }

    private static IntPtr Sel(string name) => sel_registerName(name);

    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Msg(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern ulong MsgU(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr MsgIdx(IntPtr receiver, IntPtr selector, ulong index);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void MsgSet(IntPtr receiver, IntPtr selector, IntPtr arg);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void MsgSetU(IntPtr receiver, IntPtr selector, ulong arg);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void MsgSetL(IntPtr receiver, IntPtr selector, long arg);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void MsgSetBool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool arg);
}
