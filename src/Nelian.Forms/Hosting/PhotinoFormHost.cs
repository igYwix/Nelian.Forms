using System.Drawing;
using System.Reflection;
using System.Text;
using Photino.NET;

namespace Nelian.Forms.Hosting;

/// <summary>
/// One Photino window showing one form. Pages are served without a server or port: on Windows Photino's
/// handler intercepts http://localhost/ (WebView2 refuses top-level navigation to custom schemes),
/// elsewhere app://localhost/. Paths other than __nf/* are files from the app folder (images...).
/// </summary>
internal sealed class PhotinoFormHost : IFormHost
{
    // Page background before the first paint (no white flash in dark mode). Keep in sync with runtime.css.
    private const uint DarkBg = 0x202020, LightBg = 0xF3F3F3;

    private static readonly string Scheme = OperatingSystem.IsWindows() ? "http" : "app";
    private static readonly string Origin = Scheme + "://localhost";
    private static PhotinoFormHost? _main;

    private readonly Form _form;
    private readonly PhotinoFormHost? _owner;
    private readonly bool _modal;
    private PhotinoWindow? _window;
    private HotReload? _hotReload;
    private byte[] _page = Array.Empty<byte>();
    private string _chrome = "system";   // what the window really got: system / custom / none
    private UnixChrome? _unix;
    private bool _hidden;

    private PhotinoFormHost(Form form, PhotinoFormHost? owner, bool modal)
    {
        _form = form;
        _owner = owner;
        _modal = modal;
    }

    public PhotinoWindow? Window => _window;

    // ------------------------------------------------------------------ entry points

    /// <summary>The main form: shows it and runs the message loop until it closes.</summary>
    public static void RunMain(Form form, string? schemaSourcePath)
    {
        if (OperatingSystem.IsWindows())
            WindowsNative.EnableDpiAwareness();
        var host = new PhotinoFormHost(form, null, false);
        _main = host;
        var w = host.Create(null, schemaSourcePath);
        w.WaitForClose();
        host.Finish();
        _main = null;
    }

    /// <summary>Another form, owned by <paramref name="owner"/> (modeless or modal). UI thread only.</summary>
    public static void ShowChild(Form form, Form? owner, bool modal)
    {
        var ownerHost = owner?.Host as PhotinoFormHost ?? _main
            ?? throw new InvalidOperationException("Show() and ShowDialogAsync() need a running application (Application.Run).");
        var host = new PhotinoFormHost(form, ownerHost, modal);
        var w = host.Create(ownerHost._window, form.SchemaPathForHost);
        if (modal && OperatingSystem.IsWindows() && ownerHost._window != null)
            WindowsNative.EnableWindow(ownerHost._window.WindowHandle, false);
        // Photino's message loop is already running: this only creates the window.
        w.WaitForClose();
    }

    /// <summary>The window native dialogs attach to: the owner's, else the main form's.</summary>
    public static PhotinoWindow WindowFor(Form? owner) =>
        (owner?.Host as PhotinoFormHost)?._window ?? _main?._window
        ?? throw new InvalidOperationException("File dialogs need a shown form.");

    // ------------------------------------------------------------------ window

    private PhotinoWindow Create(PhotinoWindow? parent, string? schemaSourcePath)
    {
        bool dark = ResolveDark(_form.Theme);
        uint bg = dark ? DarkBg : LightBg;
        if (OperatingSystem.IsWindows())
            Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "FF" + bg.ToString("X6"));

        // Photino sizes in physical pixels on Windows; the client area is fixed up once the window exists.
        double scale = OperatingSystem.IsWindows() ? WindowsNative.SystemScale() : 1;
        int Px(int dip) => (int)Math.Round(dip * scale);

        var w = (parent == null ? new PhotinoWindow { LogVerbosity = 0 } : new PhotinoWindow(parent) { LogVerbosity = 0 })
            .SetTitle(_form.Title)
            .SetUseOsDefaultSize(false)
            .SetUseOsDefaultLocation(false)
            .SetSize(Px(_form.DesignWidth), Px(_form.DesignHeight))
            .SetResizable(_form.Resizable)
            .SetContextMenuEnabled(Application.DebugMode)
            .SetDevToolsEnabled(Application.DebugMode)
            .SetZoom(100)
            .RegisterCustomSchemeHandler(Scheme, (object _, string _, string url, out string contentType) => Serve(url, out contentType)!);

        // titleBar: "none" = frameless (splash); "custom" = our caption on Windows (system caption elsewhere for now).
        // "custom": our caption. Windows: WndProc hook. Linux: chromeless + GTK drags. macOS: transparent title bar.
        _chrome = _form.TitleBar == "none" ? "none"
            : _form.TitleBar == "custom" && (OperatingSystem.IsWindows() || UnixChrome.Supported) ? "custom" : "system";
        if (_chrome == "none" || (_chrome == "custom" && OperatingSystem.IsLinux())) w.SetChromeless(true);

        if (_form.StartBounds is { } sb)
        {
            w.SetLocation(new Point(Px(sb.X), Px(sb.Y)));
            w.SetSize(Px(sb.Width), Px(sb.Height));
        }
        else if (_form.Schema["startPosition"]?.GetValue<string>() == "manual")
        {
            int x = (int)(_form.Schema["x"]?.GetValue<double>() ?? 100), y = (int)(_form.Schema["y"]?.GetValue<double>() ?? 100);
            w.SetLocation(new Point(Px(x), Px(y)));
        }
        else if (parent != null && _owner?._window != null)
        {
            // Centred over the owner.
            var o = _owner._window;
            var loc = o.Location;
            var size = o.Size;
            w.SetLocation(new Point(loc.X + (size.Width - Px(_form.DesignWidth)) / 2, loc.Y + (size.Height - Px(_form.DesignHeight)) / 2));
        }
        else w.Center();

        if (_form.MinWidth > 0 || _form.MinHeight > 0)
            w.SetMinSize(Px(Math.Max(_form.MinWidth, 100)), Px(Math.Max(_form.MinHeight, 60)));

        if (_form.Icon is { Length: > 0 } icon && AppFile(icon) is { } iconPath)
            w.SetIconFile(iconPath);

        if (OperatingSystem.IsWindows())
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName(), "WebView2");
            Directory.CreateDirectory(data);
            w.SetTemporaryFilesPath(data);
        }

        w.RegisterWindowCreatedHandler((_, _) =>
        {
            UiDispatcher.Attach(w);
            if (!OperatingSystem.IsWindows() && _chrome == "custom") _unix = UnixChrome.Attach(_form.Title);
            if (OperatingSystem.IsWindows())
            {
                if (_chrome == "custom" && !WindowChrome.Apply(w.WindowHandle)) _chrome = "system";
                if (_form.StartBounds == null)   // after the chrome hook, so the client area is exact
                    WindowsNative.FitClientSize(w.WindowHandle, _form.DesignWidth, _form.DesignHeight, center: parent == null && _form.Schema["startPosition"]?.GetValue<string>() != "manual");
                // COLORREF is 0x00BBGGRR
                uint bgr = ((bg & 0xFF) << 16) | (bg & 0xFF00) | ((bg >> 16) & 0xFF);
                WindowsNative.StyleTitleBar(w.WindowHandle, dark, bgr);
                if (_owner?._window != null) WindowsNative.SetOwner(w.WindowHandle, _owner._window.WindowHandle);
                if (!_form.MinimizeBox || !_form.MaximizeBox || !_form.ShowInTaskbar || _form.Opacity < 1)
                    WindowsNative.SetWindowOptions(w.WindowHandle, _form.MinimizeBox, _form.MaximizeBox, _form.ShowInTaskbar, _form.Opacity, _owner?._window?.WindowHandle ?? IntPtr.Zero);
            }
        });
        w.RegisterWebMessageReceivedHandler((_, msg) => _form.OnMessage(msg));
        w.RegisterMaximizedHandler((_, _) => _form.OnWindowStateChanged(FormWindowState.Maximized));
        w.RegisterMinimizedHandler((_, _) => _form.OnWindowStateChanged(FormWindowState.Minimized));
        w.RegisterRestoredHandler((_, _) => _form.OnWindowStateChanged(w.Maximized ? FormWindowState.Maximized : FormWindowState.Normal));
        if (_form.TopMost) w.SetTopMost(true);
        w.RegisterWindowClosingHandler((_, _) =>
        {
            if (_form.OnClosingRequested()) return true;
            if (_owner != null) UiDispatcher.Post(Finish);   // the main form finishes after WaitForClose
            return false;
        });

        _window = w;
        _form.Attach(this, _owner?._form);
        _hotReload = HotReload.TryStart(_form, schemaSourcePath);

        var config = _form.BeginRender();
        config["chrome"] = _chrome;
        string os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "mac" : "linux";
        _page = Encoding.UTF8.GetBytes(HtmlPage.Build(_form.Title, config, _form.Theme, os, Stylesheets(_form)));
        // At the root, so relative paths in the schema ("assets/logo.png") resolve to app files.
        w.Load(new Uri(Origin + "/"));
        return w;
    }

    private bool _finished;

    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        _hotReload?.Dispose();
        if (_modal && OperatingSystem.IsWindows() && _owner?._window != null)
        {
            WindowsNative.EnableWindow(_owner._window.WindowHandle, true);
            WindowsNative.Foreground(_owner._window.WindowHandle);
        }
        if (_owner == null && _window != null) UiDispatcher.Detach(_window);
        _form.OnClosed();
        _window = null;
    }

    // ------------------------------------------------------------------ files

    private Stream? Serve(string url, out string contentType)
    {
        string path = PathOf(url, out string host);
        contentType = Mime(path);
        if (host != "localhost") { contentType = "text/plain"; return null; }

        switch (path)
        {
            case "":
            case "__nf/page":
                contentType = "text/html";
                return new MemoryStream(_page, writable: false);
            case "__nf/htmlview.js":
                // For HtmlView pages loaded by src: <script src="/__nf/htmlview.js"></script> gives `nelian` at once.
                contentType = "text/javascript";
                return new MemoryStream(Encoding.UTF8.GetBytes(
                    "window.nelian=window.nelian||(parent.__nfHtmlBridge&&frameElement?parent.__nfHtmlBridge(frameElement.dataset.nfId):null);" +
                    "try{document.documentElement.style.colorScheme=parent.getComputedStyle(parent.document.documentElement).colorScheme}catch(e){}"));
            case "__nf/runtime.js":
            case "__nf/runtime.css":
                return typeof(Form).Assembly.GetManifestResourceStream("Nelian.Forms." + path.Substring(5));
        }

        string? file = Application.MappedFile(path) ?? AppFile(path);
        if (file == null) { contentType = "text/plain"; return null; }
        try { return File.OpenRead(file); }
        catch (IOException) { contentType = "text/plain"; return null; }
    }

    /// <summary>A file inside the app folder; null when missing or outside it.</summary>
    internal static string? AppFile(string relative)
    {
        string root = Path.GetFullPath(AppContext.BaseDirectory);
        string full = Path.GetFullPath(Path.Combine(root, relative));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
        return File.Exists(full) ? full : null;
    }

    internal static string PathOf(string url, out string host)
    {
        host = "";
        string p = url;
        int scheme = p.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) p = p.Substring(scheme + 3);
        int slash = p.IndexOf('/');
        host = (slash >= 0 ? p.Substring(0, slash) : p).ToLowerInvariant();
        int colon = host.IndexOf(':');
        if (colon >= 0) host = host.Substring(0, colon);
        p = slash >= 0 ? p.Substring(slash + 1) : "";
        int q = p.IndexOfAny(new[] { '?', '#' });
        if (q >= 0) p = p.Substring(0, q);
        p = Uri.UnescapeDataString(p).Replace('\\', '/');
        return string.Join('/', p.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(s => s != "." && s != ".."));
    }

    private static string Mime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" => "text/html",
        ".js" or ".mjs" => "text/javascript",
        ".css" => "text/css",
        ".json" => "application/json",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".ico" => "image/x-icon",
        ".woff2" => "font/woff2",
        ".mp4" => "video/mp4",
        ".mp3" => "audio/mpeg",
        _ => "application/octet-stream",
    };

    // ------------------------------------------------------------------ IFormHost

    public void Send(string json) => _window?.SendWebMessage(json);

    public void SetTitle(string title) => UiDispatcher.Run(() => _window?.SetTitle(title));

    public void Close() => _window?.Close();

    public void Activate()
    {
        if (_window == null) return;
        if (_hidden) SetVisible(true);
        if (_window.Minimized) _window.SetMinimized(false);
        if (OperatingSystem.IsWindows()) WindowsNative.Foreground(_window.WindowHandle);
    }

    public FormWindowState WindowState =>
        _window == null ? FormWindowState.Normal : _window.Minimized ? FormWindowState.Minimized : _window.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;

    public void SetWindowState(FormWindowState state)
    {
        if (_window == null) return;
        switch (state)
        {
            case FormWindowState.Maximized: _window.SetMaximized(true); break;
            case FormWindowState.Minimized: _window.SetMinimized(true); break;
            default:
                if (_window.Minimized) _window.SetMinimized(false);
                if (_window.Maximized) _window.SetMaximized(false);
                break;
        }
    }

    private double Scale => OperatingSystem.IsWindows() && _window != null ? WindowsNative.ScaleFor(_window.WindowHandle) : 1;

    public Rectangle? Bounds
    {
        get
        {
            if (_window == null) return null;
            double k = Scale;
            var l = _window.Location;
            var z = _window.Size;
            return new Rectangle((int)Math.Round(l.X / k), (int)Math.Round(l.Y / k), (int)Math.Round(z.Width / k), (int)Math.Round(z.Height / k));
        }
    }

    public void SetBounds(Rectangle r)
    {
        if (_window == null) return;
        double k = Scale;
        _window.SetLocation(new Point((int)Math.Round(r.X * k), (int)Math.Round(r.Y * k)));
        _window.SetSize((int)Math.Round(r.Width * k), (int)Math.Round(r.Height * k));
    }

    public void SetTopMost(bool on) => _window?.SetTopMost(on);

    public void SetWindowOptions(bool minimizeBox, bool maximizeBox, bool showInTaskbar, double opacity)
    {
        if (_window == null || !OperatingSystem.IsWindows()) return;
        WindowsNative.SetWindowOptions(_window.WindowHandle, minimizeBox, maximizeBox, showInTaskbar, opacity, _owner?._window?.WindowHandle ?? IntPtr.Zero);
    }

    public void SetVisible(bool visible)
    {
        if (_window == null) return;
        _hidden = !visible;
        if (OperatingSystem.IsWindows()) WindowsNative.Show(_window.WindowHandle, visible);
        else _window.SetMinimized(!visible);   // Photino has no hide outside Windows
    }

    public void Flash()
    {
        if (_window != null && OperatingSystem.IsWindows()) WindowsNative.Flash(_window.WindowHandle);
    }

    public void BeginDrag(int hitTest)
    {
        if (_window != null && OperatingSystem.IsWindows()) WindowChrome.BeginDrag(_window.WindowHandle, hitTest);
        else _unix?.BeginDrag(hitTest);
    }

    public void ApplyTheme(string theme)
    {
        if (_window == null || !OperatingSystem.IsWindows()) return;
        bool dark = ResolveDark(theme);
        uint bg = dark ? DarkBg : LightBg;
        uint bgr = ((bg & 0xFF) << 16) | (bg & 0xFF00) | ((bg >> 16) & 0xFF);
        WindowsNative.StyleTitleBar(_window.WindowHandle, dark, bgr);
    }

    /// <summary>The schema's "stylesheet" (a path or a list of paths), linked after the runtime's CSS.</summary>
    private static IEnumerable<string> Stylesheets(Form form) => form.Schema["stylesheet"] switch
    {
        System.Text.Json.Nodes.JsonArray a => a.Select(x => x?.GetValue<string>() ?? "").Where(x => x.Length > 0),
        System.Text.Json.Nodes.JsonValue v when v.TryGetValue(out string? one) && one.Length > 0 => new[] { one },
        _ => Array.Empty<string>(),
    };

    private static bool ResolveDark(string theme) => theme switch
    {
        "dark" => true,
        "light" => false,
        _ => OperatingSystem.IsWindows() && WindowsNative.SystemUsesDarkTheme(),
    };

    private static string AppName()
    {
        string name = Assembly.GetEntryAssembly()?.GetName().Name ?? "Nelian.Forms";
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }
}
