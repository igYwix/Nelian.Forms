using System.Text.Json.Nodes;

namespace Nelian.Forms.Hosting;

/// <summary>
/// Runs a Form inside a page you serve yourself (for example an iframe of an existing web app) instead of in
/// its own window. You deliver messages both ways:
/// <list type="bullet">
/// <item>page -> C#: pass what the page sends to <see cref="Receive"/>;</item>
/// <item>C# -> page: the host calls your <c>send</c> callback (on the UI thread); hand the text to the page's
/// <c>window.external.receiveMessage</c> callback.</item>
/// </list>
/// <see cref="BuildPage"/> returns the whole page (runtime inlined). Its <c>bridgeScript</c> must define
/// <c>window.external.sendMessage(text)</c> and <c>window.external.receiveMessage(callback)</c> for your transport.
/// Window operations (title, close, state...) are reported through events; there is no window of its own.
/// </summary>
public sealed class EmbeddedHost : IFormHost, IDisposable
{
    private readonly Form _form;
    private readonly Action<string> _send;
    private HotReload? _hotReload;

    public EmbeddedHost(Form form, Action<string> send)
    {
        _form = form ?? throw new ArgumentNullException(nameof(form));
        _send = send ?? throw new ArgumentNullException(nameof(send));
        form.Attach(this);
    }

    public Form Form => _form;

    /// <summary>The form's page: call once (it raises the form's Load), then load it in your frame.</summary>
    public string BuildPage(string bridgeScript, string theme = "dark")
    {
        _hotReload ??= HotReload.TryStart(_form, _form.SchemaPathForHost);
        var config = _form.BeginRender();
        config["chrome"] = "embedded";
        string os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "mac" : "linux";
        string th = _form.Schema["theme"]?.GetValue<string>() ?? theme;
        return HtmlPage.Build(_form.Title, config, th, os, null, bridgeScript);
    }

    /// <summary>Stops watching the form's *.pui.json (Debug builds). The form itself is yours to close.</summary>
    public void Dispose()
    {
        _hotReload?.Dispose();
        _hotReload = null;
    }

    /// <summary>A message the page sent (window.external.sendMessage).</summary>
    public void Receive(string message) => UiDispatcher.Run(() => _form.OnMessage(message));

    /// <summary>The form asked to close (Close(), a DialogResult button...).</summary>
    public event Action? CloseRequested;
    public event Action<string>? TitleChanged;
    /// <summary>The form asked to be shown in front (Activate()).</summary>
    public event Action? ActivateRequested;

    // ------------------------------------------------------------ IFormHost

    void IFormHost.Send(string json) => _send(json);
    void IFormHost.SetTitle(string title) => TitleChanged?.Invoke(title);
    void IFormHost.Close() => CloseRequested?.Invoke();
    void IFormHost.Activate() => ActivateRequested?.Invoke();
    FormWindowState IFormHost.WindowState => FormWindowState.Normal;
    void IFormHost.SetWindowState(FormWindowState state) { }
    System.Drawing.Rectangle? IFormHost.Bounds => null;
    void IFormHost.SetBounds(System.Drawing.Rectangle bounds) { }
    void IFormHost.SetTopMost(bool on) { }
    void IFormHost.SetWindowOptions(bool minimizeBox, bool maximizeBox, bool showInTaskbar, double opacity) { }
    void IFormHost.SetVisible(bool visible) { }
    void IFormHost.Flash() { }
    void IFormHost.BeginDrag(int hitTest) { }
    void IFormHost.ApplyTheme(string theme) { }
}
