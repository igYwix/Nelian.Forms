using System.Diagnostics;
using System.Reflection;
using Nelian.Forms.Hosting;

namespace Nelian.Forms;

/// <summary>Entry point, as in WinForms: <c>Application.Run(new LoginForm());</c> from a [STAThread] Main.</summary>
public static class Application
{
    private static bool? _debug;

    /// <summary>
    /// Enables DevTools, the context menu and in-page error notices. Defaults to true for Debug builds of the
    /// entry assembly, or when NELIAN_FORMS_DEBUG=1.
    /// </summary>
    public static bool DebugMode
    {
        get => _debug ??= DetectDebug();
        set => _debug = value;
    }

    /// <summary>Shows the main form and runs the UI loop until it closes.</summary>
    public static void Run(Form mainForm)
    {
        ArgumentNullException.ThrowIfNull(mainForm);
        if (OperatingSystem.IsWindows() && Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("Mark Main with [STAThread]: WebView2 needs a single-threaded apartment.");

        UiDispatcher.Install();
        PhotinoFormHost.RunMain(mainForm, mainForm.SchemaPathForHost);
    }

    // ------------------------------------------------------------------ localisation

    private static Func<string, string?>? _strings;
    private static string _language = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    /// <summary>
    /// Looks up "@key" texts in schemas and code ("text": "@Main.Home"). Return null for unknown keys
    /// (the key is shown). "@@" starts a literal "@".
    /// </summary>
    public static Func<string, string?>? Strings
    {
        get => _strings;
        set { _strings = value; RelocalizeAll(); }
    }

    /// <summary>Current UI language (informational; set it, then the provider answers in that language).</summary>
    public static string Language
    {
        get => _language;
        set { _language = value; RelocalizeAll(); }
    }

    /// <summary>A text with "@key" resolved through <see cref="Strings"/>.</summary>
    public static string Translate(string? text)
    {
        if (string.IsNullOrEmpty(text) || text[0] != '@') return text ?? "";
        if (text.StartsWith("@@", StringComparison.Ordinal)) return text.Substring(1);
        string key = text.Substring(1);
        try { return _strings?.Invoke(key) ?? key; }
        catch { return key; }
    }

    /// <summary>Every "@key" used by a schema (and values set from code), resolved, for the page.</summary>
    internal static System.Text.Json.Nodes.JsonObject StringsFor(System.Text.Json.Nodes.JsonNode? schema, System.Text.Json.Nodes.JsonNode? state)
    {
        var o = new System.Text.Json.Nodes.JsonObject();
        void Walk(System.Text.Json.Nodes.JsonNode? n)
        {
            switch (n)
            {
                case System.Text.Json.Nodes.JsonObject obj: foreach (var (_, v) in obj) Walk(v); break;
                case System.Text.Json.Nodes.JsonArray arr: foreach (var v in arr) Walk(v); break;
                case System.Text.Json.Nodes.JsonValue v when v.TryGetValue(out string? str) && str.Length > 1 && str[0] == '@' && str[1] != '@':
                    string key = str.Substring(1);
                    if (!o.ContainsKey(key)) o[key] = Translate(str);
                    break;
            }
        }
        Walk(schema);
        Walk(state);
        return o;
    }

    private static void RelocalizeAll() => UiDispatcher.Run(() => { foreach (var f in Form.OpenForms) f.Relocalize(); });

    // ------------------------------------------------------------------ files

    private static readonly Dictionary<string, string> Folders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Serves a folder to the forms' pages under a prefix: MapFolder("user", dataDir) makes
    /// "user/wallpaper.png" usable as an image or HtmlView source. The app folder is always served.
    /// </summary>
    public static void MapFolder(string prefix, string directory)
    {
        prefix = prefix.Trim('/', '\\');
        if (prefix.Length == 0 || prefix.StartsWith("__nf", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Invalid prefix", nameof(prefix));
        lock (Folders) Folders[prefix] = Path.GetFullPath(directory);
    }

    /// <summary>A mapped file for a served path, or null.</summary>
    internal static string? MappedFile(string path)
    {
        lock (Folders)
            foreach (var (prefix, dir) in Folders)
                if (path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
                {
                    string full = Path.GetFullPath(Path.Combine(dir, path.Substring(prefix.Length + 1)));
                    string root = dir.EndsWith(Path.DirectorySeparatorChar) ? dir : dir + Path.DirectorySeparatorChar;
                    return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
                }
        return null;
    }

    /// <summary>All forms with an open window, main form first.</summary>
    public static IReadOnlyList<Form> OpenForms => Form.OpenForms;

    /// <summary>
    /// Closes every open form, as WinForms' Application.Exit: each form's Closing runs first and if any
    /// handler sets <c>e.Cancel</c>, nothing closes. Otherwise owned windows close, then the main form,
    /// and <see cref="Run(Form)"/> returns. Safe to call from any thread.
    /// </summary>
    public static void Exit() => UiDispatcher.Run(() => TryExit());

    /// <summary>Like <see cref="Exit"/>; returns false when a Closing handler cancelled (UI thread only).</summary>
    public static bool TryExit()
    {
        var forms = Form.OpenForms.Reverse().ToList();   // owned windows before the main form
        foreach (var f in forms)
            if (f.OnClosingRequested()) return false;
        foreach (var f in forms)
        {
            f.CloseApproved = true;
            f.Close();
        }
        return true;
    }

    private static bool DetectDebug()
    {
        string? env = Environment.GetEnvironmentVariable("NELIAN_FORMS_DEBUG");
        if (env != null) return env == "1" || env.Equals("true", StringComparison.OrdinalIgnoreCase);
        var entry = Assembly.GetEntryAssembly();
        return entry?.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;
    }
}
