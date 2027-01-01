using System.Text.Json;
using System.Text.Json.Nodes;
using Nelian.Forms.Hosting;

namespace Nelian.Forms;

/// <summary>
/// Base class of every form. Declare <c>public partial class LoginForm</c> next to <c>LoginForm.pui.json</c>;
/// the generator adds this base class, one field per control and the event routing.
/// </summary>
public abstract class Form
{
    private static readonly JsonDocumentOptions SchemaJsonOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly List<Form> Open = new();

    private readonly Dictionary<string, Control> _controls = new(StringComparer.Ordinal);
    private readonly object _queueLock = new();
    private readonly List<(string Json, bool IsState)> _queue = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Dictionary<int, TaskCompletionSource<string?>> _dialogs = new();
    private readonly HashSet<string> _listening = new(StringComparer.Ordinal);
    private int _dialogSeq;
    private JsonObject _schema;
    private bool _ready;
    private string _title;
    private TaskCompletionSource<DialogResult>? _modal;
    private EventHandler<KeyEventArgs>? _keyDown;
    private EventHandler<UiEventArgs>? _resize;

    protected Form()
    {
        _schema = ParseSchema(SchemaJson);
        foreach (var c in DesignerControls())
        {
            c.Form = this;
            _controls[c.Id] = c;
        }
        UserControl.ExpandAll(this, _schema, _controls, null);
        ApplySchemaDefaults();
        _title = Application.Translate(_schema["title"]?.GetValue<string>() ?? GetType().Name);
    }

    // ------------------------------------------------------------------ generated members

    /// <summary>The *.pui.json text, embedded by the generator.</summary>
    protected abstract string SchemaJson { get; }

    /// <summary>Path of the *.pui.json file in Debug builds (hot reload), otherwise null.</summary>
    protected virtual string? SchemaSourcePath => null;

    /// <summary>The control fields the generator created.</summary>
    protected abstract IEnumerable<Control> DesignerControls();

    /// <summary>Calls the handler the schema names for this event; returns its Task when it is async.</summary>
    protected virtual Task? InvokeHandler(string controlId, string eventName, UiEventArgs e) => null;

    // ------------------------------------------------------------------ public surface

    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? "";
            Host?.SetTitle(_title);
        }
    }

    /// <summary>Design size of the client area, from the schema.</summary>
    public int DesignWidth => (int)(_schema["width"]?.GetValue<double>() ?? 800);

    public int DesignHeight => (int)(_schema["height"]?.GetValue<double>() ?? 600);

    public int MinWidth => (int)(_schema["minWidth"]?.GetValue<double>() ?? 0);

    public int MinHeight => (int)(_schema["minHeight"]?.GetValue<double>() ?? 0);

    public bool Resizable => _schema["resizable"]?.GetValue<bool>() ?? true;

    /// <summary>"system", "light" or "dark".</summary>
    public string Theme => _schema["theme"]?.GetValue<string>() ?? "system";

    /// <summary>Window icon: path relative to the app folder (.ico on Windows, .png elsewhere).</summary>
    public string? Icon => _schema["icon"]?.GetValue<string>();

    /// <summary>Controls by id.</summary>
    public ControlCollection Controls => _controlsView ??= new ControlCollection(this, null);
    private ControlCollection? _controlsView;

    internal IReadOnlyDictionary<string, Control> Registry => _controls;
    private bool _shown;
    /// <summary>Page ids of controls added while running: not in the *.pui.json, so a hot reload has to bring them along.</summary>
    private readonly HashSet<string> _added = new(StringComparer.Ordinal);

    /// <summary>Puts a control on the form (or in a container) while it runs; see <see cref="ControlCollection.Add"/>.</summary>
    internal void AddControl(Control c, Control? parent, int index)
    {
        if (c.Form != null) throw new InvalidOperationException($"{c} is already on a form; remove it first.");
        if (parent != null && parent.Form != this) throw new InvalidOperationException($"{parent} is not on this form.");
        // Inside a user control the page id carries its prefix ("card1.btnNew").
        var owner = parent as UserControl ?? parent?.Owner;
        string pageId = owner != null ? owner.PageId + "." + c.Id : c.Id;
        if (_controls.ContainsKey(pageId)) throw new ArgumentException($"There is already a control '{pageId}' on the form.", nameof(c));

        var def = c.ToDefinition(pageId);
        c.PageId = pageId;
        c.Form = this;
        c.ParentId = parent?.PageId;
        c.Owner = owner;
        _controls[pageId] = c;
        if (c is UserControl uc) uc.ExpandInto(this, def, _controls);

        // The schema keeps it (a language change or hot reload redraws it).
        JsonArray list;
        if (parent == null) list = _schema["controls"] as JsonArray ?? (JsonArray)(_schema["controls"] = new JsonArray());
        else
        {
            var pdef = AllControls(_schema).FirstOrDefault(d => d["id"]?.GetValue<string>() == parent.PageId)
                ?? throw new InvalidOperationException($"{parent} has no place in the page.");
            list = pdef["children"] as JsonArray ?? (JsonArray)(pdef["children"] = new JsonArray());
        }
        if (index < 0 || index > list.Count) index = list.Count;
        list.Insert(index, def);
        _added.Add(pageId);

        var all = new List<Control> { c };
        if (c is UserControl ucc) all.AddRange(_controls.Values.Where(x => x.Owner == ucc || (x.Owner != null && x.PageId.StartsWith(pageId + ".", StringComparison.Ordinal))));
        {
            var state = new JsonObject();
            foreach (var x in all) if (x.Snapshot() is { } s) state[x.PageId] = s;
            var add = new JsonObject { ["t"] = "add", ["def"] = def.DeepClone(), ["parent"] = parent?.PageId, ["index"] = index, ["state"] = state };
            // The page only knows the "@key" texts it was rendered with: bring the new control's own.
            if (Application.StringsFor(def, state) is { Count: > 0 } strings) add["strings"] = strings;
            SendOrQueue(add);
            foreach (var x in all) foreach (var ev in x.Listens) ListenControl(x.PageId, ev, true);
        }
        if (_shown) foreach (var x in all) x.OnShown();
        if (c is UserControl l && _ready) l.RaiseLoad();
    }

    /// <summary>Takes a control (and its contents) off the form and the page.</summary>
    internal void RemoveControl(Control c)
    {
        if (c.Form != this) return;
        string pid = c.PageId;
        var gone = _controls.Values.Where(x => x == c || IsInside(x, pid)).ToList();
        foreach (var x in gone)
        {
            _controls.Remove(x.PageId);
            _added.Remove(x.PageId);
            try { x.OnFormClosed(); } catch (Exception ex) { ReportError(x.PageId + ".Removed", ex); }
            x.Form = null;
        }
        foreach (var (def, _, _) in AllControlsWithParent(_schema).ToList())
            if (def["id"]?.GetValue<string>() == pid) { (def.Parent as JsonArray)?.Remove(def); break; }
        SendOrQueue(new JsonObject { ["t"] = "remove", ["id"] = pid });
    }

    private bool IsInside(Control x, string pid)
    {
        if (x.PageId.StartsWith(pid + ".", StringComparison.Ordinal)) return true;   // inside a user control
        for (string? p = x.ParentId; p != null; p = _controls.TryGetValue(p, out var pc) ? pc.ParentId : null)
            if (p == pid) return true;
        return false;
    }

    /// <summary>Moves a control in front of (or behind) its siblings.</summary>
    internal void ZOrder(Control c, bool front)
    {
        foreach (var (def, _, _) in AllControlsWithParent(_schema).ToList())
            if (def["id"]?.GetValue<string>() == c.PageId && def.Parent is JsonArray list)
            {
                list.Remove(def);
                if (front) list.Add(def); else list.Insert(0, def);
                break;
            }
        SendOrQueue(new JsonObject { ["t"] = "zorder", ["id"] = c.PageId, ["front"] = front });
    }

    /// <summary>Size of the client area right now (DIPs); updated when the window is resized.</summary>
    public (int Width, int Height) ClientSize { get; private set; }

    /// <summary>How long an async handler may run before its <see cref="UiEventArgs.Cancellation"/> fires
    /// and the page stops showing it as busy. <see cref="Timeout.InfiniteTimeSpan"/> disables it.</summary>
    public TimeSpan HandlerTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The result <see cref="ShowDialogAsync"/> returns. Setting it on a modal form closes it (WinForms).</summary>
    public DialogResult DialogResult
    {
        get => _dialogResult;
        set
        {
            _dialogResult = value;
            if (value != DialogResult.None && IsModal) Close();
        }
    }
    private DialogResult _dialogResult;

    /// <summary>Shown with <see cref="ShowDialogAsync"/>.</summary>
    public bool IsModal => _modal != null;

    /// <summary>The form this one was shown over, if any.</summary>
    public Form? Owner { get; private set; }

    /// <summary>True while the window exists.</summary>
    public bool Visible => Host != null && !_closed;
    private bool _closed;

    /// <summary>All forms with an open window, main form first.</summary>
    public static IReadOnlyList<Form> OpenForms { get { lock (Open) return Open.ToList(); } }

    /// <summary>Before the window shows its content. Changes made here are in the first frame.</summary>
    public event EventHandler<UiEventArgs>? Load;

    /// <summary>The page has rendered and is interactive.</summary>
    public event EventHandler<UiEventArgs>? Shown;

    /// <summary>The user or <see cref="Close"/> is closing the window; set Cancel to keep it.</summary>
    public event EventHandler<FormClosingEventArgs>? Closing;

    public event EventHandler? Closed;

    /// <summary>A key went down anywhere in the form (WinForms KeyDown with KeyPreview).</summary>
    public event EventHandler<KeyEventArgs>? KeyDown
    {
        add { _keyDown += value; Listen("KeyDown", true); }
        remove { _keyDown -= value; Listen("KeyDown", _keyDown != null || HasSchemaEvent("KeyDown")); }
    }

    /// <summary>The window's client area changed size (see <see cref="ClientSize"/>).</summary>
    public event EventHandler<UiEventArgs>? Resize
    {
        add { _resize += value; Listen("Resize", true); }
        remove { _resize -= value; Listen("Resize", _resize != null || HasSchemaEvent("Resize")); }
    }

    /// <summary>An event handler threw. Set Handled to suppress the default report.</summary>
    public event EventHandler<HandlerErrorEventArgs>? HandlerError;

    // ------------------------------------------------------------------ window

    /// <summary>"system" (default), "custom" (the form draws its own: drag regions + WindowButtons), "none" (frameless, e.g. a splash).</summary>
    public string TitleBar => _schema["titleBar"]?.GetValue<string>() ?? "system";

    /// <summary>Normal / minimized / maximized.</summary>
    public FormWindowState WindowState
    {
        get => Host?.WindowState ?? _pendingState;
        set { _pendingState = value; UiDispatcher.Run(() => Host?.SetWindowState(value)); }
    }
    private FormWindowState _pendingState = FormWindowState.Normal;

    /// <summary>Window position and size in DIPs (outer bounds). Null before the window exists.</summary>
    public System.Drawing.Rectangle? Bounds
    {
        get => Host?.Bounds;
        set { if (value is { } r) { _startBounds = r; UiDispatcher.Run(() => Host?.SetBounds(r)); } }
    }
    private System.Drawing.Rectangle? _startBounds;

    /// <summary>Where the window first appears; set before Show/Run (else from the schema, else centred).</summary>
    internal System.Drawing.Rectangle? StartBounds => _startBounds;

    /// <summary>Stays above other windows.</summary>
    public bool TopMost
    {
        get => _topMost;
        set { _topMost = value; UiDispatcher.Run(() => Host?.SetTopMost(value)); }
    }
    private bool _topMost;

    /// <summary>Hides the window without closing it (Show() brings it back as it was).</summary>
    public void Hide() => UiDispatcher.Run(() => Host?.SetVisible(false));

    /// <summary>Flashes the taskbar button until the window is activated (Windows).</summary>
    public void Flash() => UiDispatcher.Run(() => Host?.Flash());

    /// <summary>Raised when the window is minimized, maximized or restored.</summary>
    public event EventHandler? WindowStateChanged;

    internal void OnWindowStateChanged(FormWindowState state)
    {
        SendOrQueue(new JsonObject { ["t"] = "winstate", ["state"] = state.ToString().ToLowerInvariant() });
        try { WindowStateChanged?.Invoke(this, EventArgs.Empty); } catch (Exception ex) { ReportError("Form.WindowStateChanged", ex); }
    }

    // ------------------------------------------------------------------ look at run time

    /// <summary>A short message in the corner (WinUI-style toast). Severity: info, success, warning, error.</summary>
    public void ShowToast(string text, string severity = "info", int milliseconds = 4000) =>
        SendOrQueue(new JsonObject { ["t"] = "toast", ["text"] = Application.Translate(text), ["severity"] = severity, ["ms"] = milliseconds });

    /// <summary>Switches between "system", "light" and "dark" while running.</summary>
    public void SetTheme(string theme)
    {
        _schema["theme"] = theme;
        SendOrQueue(new JsonObject { ["t"] = "theme", ["theme"] = theme });
        UiDispatcher.Run(() => Host?.ApplyTheme(theme));
    }

    /// <summary>Accent colour (#rrggbb) while running; null = the schema's / default.</summary>
    public string? Accent
    {
        get => _accent ?? _schema["accent"]?.GetValue<string>();
        set { _accent = value; SendOrQueue(new JsonObject { ["t"] = "css", ["name"] = "--nf-accent", ["value"] = value ?? _schema["accent"]?.GetValue<string>() }); }
    }
    private string? _accent;

    /// <summary>Sets a CSS custom property on the page (e.g. "--surface-alpha", ".6") for stylesheet-driven themes.</summary>
    public void SetCssVariable(string name, string? value) =>
        SendOrQueue(new JsonObject { ["t"] = "css", ["name"] = name.StartsWith("--") ? name : "--" + name, ["value"] = value });

    /// <summary>Re-resolves "@key" texts after <see cref="Application.Language"/> changed.</summary>
    public void Relocalize()
    {
        _title = Application.Translate(_schema["title"]?.GetValue<string>() ?? _title);
        Host?.SetTitle(_title);
        // Re-render with the current state (selected tab, typed text...), not the schema's defaults.
        var state = StateSnapshot();
        SendOrQueue(new JsonObject { ["t"] = "strings", ["strings"] = Application.StringsFor(_schema, state), ["schema"] = _schema.DeepClone(), ["state"] = state });
    }

    /// <summary>Runs work on the UI thread (WinForms' BeginInvoke).</summary>
    public void BeginInvoke(Action action) => UiDispatcher.Post(action);

    public void Close() => UiDispatcher.Post(() => Host?.Close());

    /// <summary>Brings the window to the front.</summary>
    public void Activate() => UiDispatcher.Post(() => Host?.Activate());

    /// <summary>Opens the form in its own window and returns (modeless). Needs a running application.</summary>
    public void Show(Form? owner = null)
    {
        if (Host != null) { Activate(); return; }
        UiDispatcher.Run(() => PhotinoFormHost.ShowChild(this, owner ?? OpenForms.FirstOrDefault(), modal: false));
    }

    /// <summary>
    /// Opens the form over <paramref name="owner"/>, which is disabled until it closes (Windows), and
    /// completes with <see cref="DialogResult"/> (Cancel when closed with the window's close button).
    /// </summary>
    public Task<DialogResult> ShowDialogAsync(Form owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (Host != null) throw new InvalidOperationException("The form is already shown.");
        _modal = new TaskCompletionSource<DialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dialogResult = DialogResult.None;
        var task = _modal.Task;
        UiDispatcher.Run(() => PhotinoFormHost.ShowChild(this, owner, modal: true));
        return task;
    }

    // ------------------------------------------------------------------ host side

    internal IFormHost? Host { get; private set; }

    internal JsonObject Schema => _schema;

    internal bool IsReady => _ready;

    internal string? SchemaPathForHost => SchemaSourcePath;

    internal void Attach(IFormHost host, Form? owner = null)
    {
        Host = host;
        Owner = owner;
        _closed = false;
        CloseApproved = false;
        lock (Open) if (!Open.Contains(this)) Open.Add(this);
    }

    /// <summary>Raises Load, then returns the page's start configuration (schema + state so far).</summary>
    internal JsonObject BeginRender()
    {
        Dispatch("", "Load", 0, default);
        // Then each user control's Load (after the form's, as in WinForms).
        foreach (var uc in _controls.Values.OfType<UserControl>().ToList()) uc.RaiseLoad();
        lock (_queueLock)
        {
            // The snapshot below already carries every property change made so far.
            _queue.RemoveAll(q => q.IsState);
            return new JsonObject
            {
                ["schema"] = _schema.DeepClone(),
                ["state"] = StateSnapshot(),
                ["debug"] = Application.DebugMode,
                ["listen"] = new JsonArray(_listening.Concat(SchemaFormEvents())
                    .Concat(_controls.Values.SelectMany(c => c.Listens.Select(ev => c.PageId + ":" + ev)))
                    .Distinct().Select(e => (JsonNode?)JsonValue.Create(e)).ToArray()),
                ["labels"] = MessageBox.Labels(),
                ["strings"] = Application.StringsFor(_schema, StateSnapshot()),
                ["state0"] = WindowState.ToString().ToLowerInvariant(),
            };
        }
    }

    internal void OnMessage(string raw)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(raw); }
        catch (JsonException) { return; }

        using (doc)
        {
            var r = doc.RootElement;
            string? t = r.TryGetProperty("t", out var tv) ? tv.GetString() : null;
            switch (t)
            {
                case "ready":
                    string[] queued;
                    lock (_queueLock)
                    {
                        _ready = true;
                        queued = _queue.Select(q => q.Json).ToArray();
                        _queue.Clear();
                    }
                    SendAll(queued);
                    if (r.TryGetProperty("w", out var w0) && r.TryGetProperty("h", out var h0))
                        ClientSize = (w0.GetInt32(), h0.GetInt32());
                    _shown = true;
                    foreach (var c in _controls.Values.ToList()) c.OnShown();
                    Dispatch("", "Shown", 0, default);
                    break;

                case "evt":
                    Dispatch(
                        r.GetProperty("id").GetString() ?? "",
                        r.GetProperty("ev").GetString() ?? "",
                        r.TryGetProperty("cid", out var cid) ? cid.GetInt32() : 0,
                        r.TryGetProperty("data", out var data) ? data.Clone() : default);
                    break;

                case "filechunk":
                    _fileReads.Chunk(r);
                    break;

                case "dialogResult":
                    if (r.TryGetProperty("cid", out var dc))
                    {
                        TaskCompletionSource<string?>? tcs;
                        lock (_dialogs) { _dialogs.Remove(dc.GetInt32(), out tcs); }
                        tcs?.TrySetResult(r.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null);
                    }
                    break;

                case "win":
                    // Custom title bar: drag/resize from the page, window buttons.
                    string a = r.TryGetProperty("a", out var av) ? av.GetString() ?? "" : "";
                    switch (a)
                    {
                        case "drag": Host?.BeginDrag(r.TryGetProperty("ht", out var ht) ? ht.GetInt32() : 2); break;
                        case "min": WindowState = FormWindowState.Minimized; break;
                        case "max": WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; break;
                        case "close": Close(); break;
                    }
                    break;

                case "log":
                    Console.Error.WriteLine("[Nelian.Forms page] " + (r.TryGetProperty("msg", out var m) ? m.GetString() : raw));
                    break;
            }
        }
    }

    /// <summary>Set by Application.Exit after every form agreed: the window closes without asking again.</summary>
    internal bool CloseApproved;

    /// <summary>Native close request. Returns true to cancel.</summary>
    internal bool OnClosingRequested()
    {
        if (CloseApproved) return false;
        var e = new FormClosingEventArgs();
        try
        {
            Closing?.Invoke(this, e);
            InvokeHandler("", "Closing", e);
        }
        catch (Exception ex)
        {
            ReportError("Form.Closing", ex);
        }
        return e.Cancel;
    }

    private readonly FileReads _fileReads = new();

    /// <summary>Reads a dropped file's content from the page (in chunks).</summary>
    internal async Task<byte[]> ReadDroppedAsync(int drop, int index, CancellationToken cancellation)
    {
        var (cid, task) = _fileReads.Start();
        SendOrQueue(new JsonObject { ["t"] = "readfile", ["cid"] = cid, ["drop"] = drop, ["index"] = index });
        using var reg = cancellation.Register(() => _fileReads.Cancel(cid));
        return await task.ConfigureAwait(false);
    }

    /// <summary>The window's minimize button (system title bar; WindowButtons has its own "minimize").</summary>
    public bool MinimizeBox { get => Opt("minimizeBox", true); set => SetOpt("minimizeBox", value); }
    public bool MaximizeBox { get => Opt("maximizeBox", true); set => SetOpt("maximizeBox", value); }

    /// <summary>False: no taskbar button (tool windows, tray apps).</summary>
    public bool ShowInTaskbar { get => Opt("showInTaskbar", true); set => SetOpt("showInTaskbar", value); }

    /// <summary>0 (invisible) .. 1 (opaque) for the whole window.</summary>
    public double Opacity
    {
        get => _schema["opacity"]?.GetValue<double>() ?? 1;
        set { _schema["opacity"] = Math.Clamp(value, 0, 1); ApplyWindowOptions(); }
    }

    private bool Opt(string key, bool fallback) => _schema[key]?.GetValue<bool>() ?? fallback;
    private void SetOpt(string key, bool value) { _schema[key] = value; ApplyWindowOptions(); }
    private void ApplyWindowOptions() => UiDispatcher.Run(() => Host?.SetWindowOptions(MinimizeBox, MaximizeBox, ShowInTaskbar, Opacity));

    /// <summary>Accept files and text dropped anywhere on the form (raises the form's DragDrop).</summary>
    public bool AllowDrop
    {
        get => _schema["allowDrop"]?.GetValue<bool>() ?? false;
        set { _schema["allowDrop"] = value; SendOrQueue(new JsonObject { ["t"] = "formdrop", ["on"] = value }); }
    }

    /// <summary>Files or text dropped on the form itself ("allowDrop": true at the top level).</summary>
    public event EventHandler<FileDropEventArgs>? DragDrop;

    internal void OnClosed()
    {
        _closed = true;
        _fileReads.FailAll();
        lock (Open) Open.Remove(this);
        foreach (var c in _controls.Values.ToList())
            try { c.OnFormClosed(); } catch (Exception ex) { ReportError(c.Id + ".Closed", ex); }
        lock (_dialogs)
        {
            foreach (var d in _dialogs.Values) d.TrySetResult(null);
            _dialogs.Clear();
        }
        try
        {
            Closed?.Invoke(this, EventArgs.Empty);
            InvokeHandler("", "Closed", new UiEventArgs(null, "Closed"));
        }
        catch (Exception ex) { ReportError("Form.Closed", ex); }
        _lifetime.Cancel();
        Host = null;
        lock (_queueLock) { _ready = false; _queue.Clear(); }
        var modal = _modal;
        _modal = null;
        modal?.TrySetResult(_dialogResult == DialogResult.None ? DialogResult.Cancel : _dialogResult);
    }

    /// <summary>Queues a message for the page; sent in order on the UI thread once the page is ready.</summary>
    internal void SendOrQueue(JsonObject message)
    {
        string json = message.ToJsonString();
        // Changes the start configuration already carries (schema + state) once the page is rendered.
        bool isState = message["t"]?.GetValue<string>() is "set" or "rtb" or "add" or "remove" or "zorder";
        lock (_queueLock)
        {
            if (!_ready || Host == null)
            {
                _queue.Add((json, isState));
                return;
            }
            _outgoing.Add(json);
            if (_outgoing.Count > 1) return;   // goes with the batch already on its way
        }
        UiDispatcher.Post(SendOutgoing);
    }

    // Everything one handler changes reaches the page as one message, so it appears at once instead of piece by piece.
    private readonly List<string> _outgoing = new();

    private void SendOutgoing()
    {
        string[] all;
        lock (_queueLock)
        {
            all = _outgoing.ToArray();
            _outgoing.Clear();
        }
        SendAll(all);
    }

    private void SendAll(string[] messages)
    {
        if (messages.Length == 0) return;
        Host?.Send(messages.Length == 1 ? messages[0] : "[" + string.Join(",", messages) + "]");
    }

    /// <summary>Shows an in-page dialog; completes with the chosen button's value (null = dismissed).</summary>
    internal Task<string?> DialogAsync(JsonObject spec)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        int cid;
        lock (_dialogs) { cid = ++_dialogSeq; _dialogs[cid] = tcs; }
        spec["t"] = "dialog";
        spec["cid"] = cid;
        SendOrQueue(spec);
        return tcs.Task;
    }

    /// <summary>An event caused by code (TextBox.Text = ..., Button.PerformClick(), Timer.Tick).</summary>
    internal void RaiseFromCode(Control control, string evt) => UiDispatcher.Run(() => Dispatch(control.PageId, evt, 0, default));

    private void Listen(string evt, bool on)
    {
        bool changed = on ? _listening.Add(evt) : _listening.Remove(evt);
        if (changed && _ready) SendOrQueue(new JsonObject { ["t"] = "listen", ["ev"] = evt, ["on"] = on || HasSchemaEvent(evt) });
    }

    /// <summary>A control's event subscribed in C# ("id:Event" in the page's listen set).</summary>
    internal void ListenControl(string id, string evt, bool on)
    {
        SendOrQueue(new JsonObject { ["t"] = "listen", ["ev"] = id + ":" + evt, ["on"] = on });
    }

    private bool HasSchemaEvent(string evt) => _schema["events"] is JsonObject ev && ev.ContainsKey(evt);

    private IEnumerable<string> SchemaFormEvents() => _schema["events"] is JsonObject ev ? ev.Select(p => p.Key) : Enumerable.Empty<string>();

    private UiEventArgs MakeArgs(Control? control, string evt, JsonElement data, CancellationToken token) =>
        evt == "DragDrop" ? new FileDropEventArgs(this, control, data, token)
        : control?.CommonArgs(evt, data, token) is { } common ? common
        : control?.CreateArgs(evt, data, token) is { } own ? own
        : control == null && evt == "KeyDown" ? new KeyEventArgs(data, token)
        : control is DataGrid && evt is "CellDoubleClick" or "CellValueChanged" ? new DataGridCellEventArgs(control!, data, token, evt)
        : control is HtmlView && evt == "Message" ? new HtmlMessageEventArgs(control, data, token)
        : new UiEventArgs(control, evt, data, token);

    private async void Dispatch(string controlId, string evt, int cid, JsonElement data)
    {
        Control? control = null;
        if (controlId.Length > 0 && !_controls.TryGetValue(controlId, out control))
        {
            // A control added by hot reload has no field until the next build.
            Ack(cid, false, $"'{controlId}' has no C# field yet; rebuild to handle its events");
            return;
        }

        string source = (controlId.Length == 0 ? "Form" : controlId) + "." + evt;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var e = MakeArgs(control, evt, data, cts.Token);
        Task? task = null;
        try
        {
            if (control != null)
            {
                control.ApplyEventData(evt, data);
                if (!control.RaiseCommon(evt, e)) control.RaiseEvent(evt, e);
            }
            else
            {
                switch (evt)
                {
                    case "Load": Load?.Invoke(this, e); break;
                    case "DragDrop": DragDrop?.Invoke(this, (FileDropEventArgs)e); break;
                    case "Shown": Shown?.Invoke(this, e); break;
                    case "KeyDown": _keyDown?.Invoke(this, (KeyEventArgs)e); break;
                    case "Resize":
                        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("w", out var w) && data.TryGetProperty("h", out var h))
                            ClientSize = (w.GetInt32(), h.GetInt32());
                        _resize?.Invoke(this, e);
                        break;
                }
            }
            // A control inside a user control: its handlers are in that user control's class.
            task = control?.Owner is { } owner ? owner.InvokeOwn(control.Id, evt, e) : InvokeHandler(controlId, evt, e);
        }
        catch (Exception ex)
        {
            ReportError(source, ex);
            Ack(cid, false, ex.Message);
            return;
        }

        if (task != null && !task.IsCompleted)
        {
            var timeout = HandlerTimeout;
            if (timeout != Timeout.InfiniteTimeSpan && timeout > TimeSpan.Zero)
            {
                var finished = await Task.WhenAny(task, Task.Delay(timeout, _lifetime.Token));
                if (finished != task)
                {
                    cts.Cancel();
                    if (!_lifetime.IsCancellationRequested)
                        Report(source, $"{source} is still running after {timeout.TotalSeconds:0.#} s; its Cancellation token was cancelled");
                    Ack(cid, false, "timeout");
                    try { await task; }
                    catch (OperationCanceledException) { }
                    catch (Exception ex) { ReportError(source, ex); }
                    return;
                }
            }
            try { await task; }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            catch (Exception) { }
        }

        bool ok = task == null || task.IsCompletedSuccessfully || task.IsCanceled;
        Ack(cid, ok, Fail(source, task));

        // Validation: a cancelled Validating keeps the focus; otherwise Validated follows.
        if (ok && control != null && e is ValidatingEventArgs v)
        {
            if (v.Cancel) control.Focus();
            else Dispatch(control.PageId, "Validated", 0, default);
        }

        // WinForms: a button with a DialogResult closes its modal form after Click.
        if (ok && control is Button b && evt == "Click" && b.DialogResult != DialogResult.None && IsModal)
            DialogResult = b.DialogResult;
    }

    private string? Fail(string source, Task? task)
    {
        if (task?.Exception is not { } agg) return null;
        var ex = agg.InnerExceptions.Count == 1 ? agg.InnerException! : agg;
        ReportError(source, ex);
        return ex.Message;
    }

    private void Ack(int cid, bool ok, string? error)
    {
        if (cid == 0) return;
        SendOrQueue(new JsonObject { ["t"] = "ack", ["cid"] = cid, ["ok"] = ok, ["error"] = error });
    }

    internal void ReportError(string source, Exception ex)
    {
        var args = new HandlerErrorEventArgs(source, ex);
        try { HandlerError?.Invoke(this, args); }
        catch (Exception inner) { Console.Error.WriteLine("[Nelian.Forms] HandlerError threw: " + inner); }
        if (args.Handled) return;
        Console.Error.WriteLine($"[Nelian.Forms] {source} threw: {ex}");
        Report(source, $"{source}: {ex.GetType().Name}: {ex.Message}");
    }

    private void Report(string source, string message)
    {
        if (Application.DebugMode)
            SendOrQueue(new JsonObject { ["t"] = "error", ["msg"] = message });
        else
            Console.Error.WriteLine("[Nelian.Forms] " + message);
    }

    // ------------------------------------------------------------------ schema

    internal static JsonObject ParseSchema(string json)
    {
        var node = JsonNode.Parse(json, documentOptions: SchemaJsonOptions) as JsonObject;
        return node ?? throw new FormatException("A *.pui.json schema must be a JSON object");
    }

    /// <summary>Hot reload: new layout, styles and defaults; values changed by code are kept.</summary>
    internal void ReloadSchema(JsonObject schema)
    {
        var old = _schema;
        _schema = schema;
        UserControl.ExpandAll(this, _schema, _controls, null);
        KeepAdded(old);
        ApplySchemaDefaults();
        if (schema["title"]?.GetValue<string>() is { } title)
            Title = title;

        var unknown = AllControls(schema).Select(c => c["id"]?.GetValue<string>()).Where(id => id != null && !_controls.ContainsKey(id)).ToList();
        if (unknown.Count > 0)
            Console.Error.WriteLine($"[Nelian.Forms] Hot reload: {string.Join(", ", unknown)} will have C# fields after the next build.");

        var state = StateSnapshot();
        SendOrQueue(new JsonObject { ["t"] = "schema", ["schema"] = schema.DeepClone(), ["state"] = state, ["strings"] = Application.StringsFor(schema, state) });
    }

    /// <summary>Puts the controls added while running into the reloaded schema, in the container they were in.</summary>
    private void KeepAdded(JsonObject old)
    {
        if (_added.Count == 0) return;
        // Parents come first: what was added to an added control is in its definition already.
        foreach (var (def, parent, index) in AllControlsWithParent(old).ToList())
        {
            if (def["id"]?.GetValue<string>() is not { } id || !_added.Contains(id)) continue;
            var now = AllControls(_schema).ToList();
            if (now.Any(d => d["id"]?.GetValue<string>() == id)) continue;
            // Its container is gone from the form: back to the form itself is no place for it.
            if ((parent == null ? _schema : now.FirstOrDefault(d => d["id"]?.GetValue<string>() == parent)) is not { } into) continue;
            string key = parent == null ? "controls" : "children";
            var list = into[key] as JsonArray ?? (JsonArray)(into[key] = new JsonArray());
            list.Insert(Math.Min(index, list.Count), def.DeepClone());
        }
    }

    private void ApplySchemaDefaults()
    {
        foreach (var (def, parent, index) in AllControlsWithParent(_schema))
            if (def["id"]?.GetValue<string>() is { } id && _controls.TryGetValue(id, out var c))
            {
                c.ParentId = parent;
                if (c is TabPage page) page.Order = index;
                if (c is NavigationItem nav) nav.Order = index;
                c.LoadDefaults(def);
            }
    }

    private JsonObject StateSnapshot()
    {
        var state = new JsonObject();
        foreach (var c in _controls.Values)
            if (c.Snapshot() is { } s)
                state[c.PageId] = s;
        return state;
    }

    internal static IEnumerable<JsonObject> AllControls(JsonObject schema) => AllControlsWithParent(schema).Select(x => x.Def);

    /// <summary>Every control with its container's id (null = the form) and its index in that container.</summary>
    internal static IEnumerable<(JsonObject Def, string? Parent, int Index)> AllControlsWithParent(JsonObject schema)
    {
        if (schema["controls"] is not JsonArray roots) yield break;
        var stack = new Stack<(JsonObject, string?, int)>();
        var top = roots.OfType<JsonObject>().ToList();
        for (int i = top.Count - 1; i >= 0; i--) stack.Push((top[i], null, i));
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            yield return item;
            if (item.Item1["children"] is JsonArray kids)
            {
                var list = kids.OfType<JsonObject>().ToList();
                string? pid = item.Item1["id"]?.GetValue<string>();
                for (int i = list.Count - 1; i >= 0; i--) stack.Push((list[i], pid, i));
            }
        }
    }
}
