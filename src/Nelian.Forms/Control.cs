using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nelian.Forms;

/// <summary>
/// A control placed in a *.pui.json schema. The generator creates one field per control in the form's
/// partial class; setting a property updates the page, and values the user types come back here.
/// Properties may be set from any thread.
/// </summary>
public abstract class Control
{
    private readonly object _lock = new();
    private readonly Dictionary<string, JsonNode?> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _changedByCode = new(StringComparer.Ordinal);

    protected Control(string id)
    {
        Id = id;
        PageId = id;
    }

    /// <summary>The control's id in the schema (also its field name).</summary>
    public string Id { get; }

    /// <summary>Its id in the page: Id, or "card1.lblTitle" for a control inside the user control card1.</summary>
    internal string PageId { get; set; } = "";

    /// <summary>The user control whose schema declares this control (its handlers run there); null in a form.</summary>
    public UserControl? Owner { get; internal set; }

    /// <summary>Your own data (never sent to the page).</summary>
    public object? Tag { get; set; }

    /// <summary>Its child controls (containers); Add/Remove change the page while the form runs.</summary>
    public ControlCollection Controls => Form != null ? (_controlsView ??= new ControlCollection(Form, this))
        : throw new InvalidOperationException($"{this} is not on a form yet; add it to one first.");
    private ControlCollection? _controlsView;

    /// <summary>Removes it from its form (WinForms: Parent.Controls.Remove(this)).</summary>
    public void Remove() => Form?.RemoveControl(this);

    public void BringToFront() => Form?.ZOrder(this, true);
    public void SendToBack() => Form?.ZOrder(this, false);

    /// <summary>CSS colour ("#1e1e1e", "rgb(...)", "transparent"); null = the designer's "backColor", or the theme's.</summary>
    /// <remarks>Set from code it goes into the inline style (over the designer's value and any background image's colour).</remarks>
    public string? BackColor { get => StyleValue("backgroundColor") ?? StyleValue("background") ?? GetNullable("backColor"); set => SetStyle("backgroundColor", value); }

    /// <summary>Text colour; null = the designer's "foreColor", or the theme's.</summary>
    public string? ForeColor { get => StyleValue("color") ?? GetNullable("foreColor"); set => SetStyle("color", value); }

    // ------------------------------------------------------------ appearance (Cheren's Properties grid)

    /// <summary>Image path or URL drawn behind the control ("assets/bg.png"); see <see cref="BackgroundImageLayout"/>.</summary>
    public string? BackgroundImage { get => GetNullable("backgroundImage"); set => Set("backgroundImage", string.IsNullOrEmpty(value) ? null : value); }

    /// <summary>How the background image is drawn (WinForms' ImageLayout; default Tile).</summary>
    public ImageLayout BackgroundImageLayout
    {
        get => GetString("backgroundImageLayout", "tile") switch { "none" => ImageLayout.None, "center" => ImageLayout.Center, "stretch" => ImageLayout.Stretch, "zoom" => ImageLayout.Zoom, _ => ImageLayout.Tile };
        set => Set("backgroundImageLayout", value.ToString().ToLowerInvariant());
    }

    /// <summary>The designer's font (family, size, bold, italic...); null = the theme's. FontSize/FontBold/FontFamily set inline styles over it.</summary>
    public Font? Font
    {
        get => Font.FromJson(GetJson("font"));
        set => SetJson("font", value?.ToJson());
    }

    /// <summary>Border: Default (the control's own), None, FixedSingle or Fixed3D.</summary>
    public BorderStyle BorderStyle
    {
        get => GetString("borderStyle") switch { "none" => BorderStyle.None, "fixedSingle" => BorderStyle.FixedSingle, "fixed3D" => BorderStyle.Fixed3D, _ => BorderStyle.Default };
        set => Set("borderStyle", value switch { BorderStyle.None => "none", BorderStyle.FixedSingle => "fixedSingle", BorderStyle.Fixed3D => "fixed3D", _ => null });
    }

    /// <summary>CSS colour of the border; null = the control's own.</summary>
    public string? BorderColor { get => GetNullable("borderColor"); set => Set("borderColor", string.IsNullOrEmpty(value) ? null : value); }

    /// <summary>"left", "center" or "right" (Button's default is center).</summary>
    public string TextAlign { get => GetString("textAlign", DefaultTextAlign); set => Set("textAlign", value); }

    private protected virtual string DefaultTextAlign => "left";

    /// <summary>Inner space: "12px", "8px 16px", or a number (px).</summary>
    public string Padding
    {
        get { var j = GetJson("padding"); return j is JsonValue v && v.TryGetValue(out double d) ? d.ToString(System.Globalization.CultureInfo.InvariantCulture) + "px" : GetString("padding"); }
        set => Set("padding", string.IsNullOrEmpty(value) ? null : value);
    }

    /// <summary>0 (invisible) .. 1 (opaque).</summary>
    public double Opacity { get => GetDouble("opacity", 1); set => Set("opacity", Math.Clamp(value, 0, 1)); }

    private string? GetNullable(string name) => GetString(name) is { Length: > 0 } s ? s : null;

    /// <summary>Font size in px (0 = the theme's) and weight.</summary>
    public double FontSize { get => double.TryParse(StyleValue("fontSize")?.TrimEnd('p', 'x'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0; set => SetStyle("fontSize", value > 0 ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "px" : null); }
    public bool FontBold { get => StyleValue("fontWeight") is "bold" or "600" or "700"; set => SetStyle("fontWeight", value ? "600" : null); }
    public string? FontFamily { get => StyleValue("fontFamily"); set => SetStyle("fontFamily", value); }

    /// <summary>"default", "pointer" (hand), "text", "move", "wait", "not-allowed"...</summary>
    public string? Cursor { get => StyleValue("cursor"); set => SetStyle("cursor", value); }

    private string? StyleValue(string key)
    {
        lock (_lock) return _values.TryGetValue("style", out var s) && s is JsonObject o && o[key] is JsonValue v ? v.ToString() : null;
    }

    /// <summary>Its schema definition for a control created in code: id, type and the values set so far.</summary>
    internal JsonObject ToDefinition(string pageId)
    {
        BeforeSnapshot();
        var def = new JsonObject { ["id"] = pageId, ["type"] = TypeName };
        lock (_lock)
            foreach (var (k, v) in _values)
                if (k is not ("id" or "type" or "children")) def[k] = v?.DeepClone();
        return def;
    }

    /// <summary>Schema type name ("Button", "TextBox"...).</summary>
    public abstract string TypeName { get; }

    /// <summary>The form this control belongs to.</summary>
    public Form? Form { get; internal set; }

    // ------------------------------------------------------------ mouse and keyboard (every control)

    private readonly HashSet<string> _listens = new(StringComparer.Ordinal);
    private EventHandler<MouseEventArgs>? _mouseDown, _mouseUp, _mouseMove, _mouseWheel, _mouseEnter, _mouseLeave;
    private EventHandler<KeyEventArgs>? _keyDown, _keyUp;
    private EventHandler<ValidatingEventArgs>? _validating;
    private EventHandler<FileDropEventArgs>? _dragDrop;

    /// <summary>Accept files and text dropped on it (then DragDrop is raised).</summary>
    public bool AllowDrop { get => GetBool("allowDrop"); set => Set("allowDrop", value); }

    /// <summary>Files or text were dropped on it (needs AllowDrop).</summary>
    public event EventHandler<FileDropEventArgs>? DragDrop { add { _dragDrop += value; Listen("DragDrop", true); } remove { _dragDrop -= value; Listen("DragDrop", _dragDrop != null); } }
    private EventHandler<UiEventArgs>? _validated;

    /// <summary>When the focus leaves the control; set e.Cancel to keep it there (WinForms validation).</summary>
    public event EventHandler<ValidatingEventArgs>? Validating { add { _validating += value; Listen("Validating", true); } remove { _validating -= value; Listen("Validating", _validating != null); } }
    /// <summary>After Validating was not cancelled.</summary>
    public event EventHandler<UiEventArgs>? Validated { add { _validated += value; Listen("Validated", true); } remove { _validated -= value; Listen("Validated", _validated != null); } }

    /// <summary>Events subscribed in C# (the page sends these even without a schema handler).</summary>
    internal IEnumerable<string> Listens { get { lock (_listens) return _listens.ToList(); } }

    private void Listen(string evt, bool on)
    {
        bool changed;
        lock (_listens) changed = on ? _listens.Add(evt) : _listens.Remove(evt);
        if (changed) Form?.ListenControl(PageId, evt, on);
    }

    public event EventHandler<MouseEventArgs>? MouseDown { add { _mouseDown += value; Listen("MouseDown", true); } remove { _mouseDown -= value; Listen("MouseDown", _mouseDown != null); } }
    public event EventHandler<MouseEventArgs>? MouseUp { add { _mouseUp += value; Listen("MouseUp", true); } remove { _mouseUp -= value; Listen("MouseUp", _mouseUp != null); } }
    /// <summary>At most once per frame while the pointer moves over the control.</summary>
    public event EventHandler<MouseEventArgs>? MouseMove { add { _mouseMove += value; Listen("MouseMove", true); } remove { _mouseMove -= value; Listen("MouseMove", _mouseMove != null); } }
    public event EventHandler<MouseEventArgs>? MouseWheel { add { _mouseWheel += value; Listen("MouseWheel", true); } remove { _mouseWheel -= value; Listen("MouseWheel", _mouseWheel != null); } }
    public event EventHandler<MouseEventArgs>? MouseEnter { add { _mouseEnter += value; Listen("MouseEnter", true); } remove { _mouseEnter -= value; Listen("MouseEnter", _mouseEnter != null); } }
    public event EventHandler<MouseEventArgs>? MouseLeave { add { _mouseLeave += value; Listen("MouseLeave", true); } remove { _mouseLeave -= value; Listen("MouseLeave", _mouseLeave != null); } }
    /// <summary>A key pressed while this control (or a part of it) has focus. The page has already handled the key.</summary>
    public event EventHandler<KeyEventArgs>? KeyDown { add { _keyDown += value; Listen("KeyDown", true); } remove { _keyDown -= value; Listen("KeyDown", _keyDown != null); } }
    public event EventHandler<KeyEventArgs>? KeyUp { add { _keyUp += value; Listen("KeyUp", true); } remove { _keyUp -= value; Listen("KeyUp", _keyUp != null); } }

    /// <summary>Args for the events every control has; null for the control's own events.</summary>
    internal UiEventArgs? CommonArgs(string evt, JsonElement data, CancellationToken token) => evt switch
    {
        "MouseDown" or "MouseUp" or "MouseMove" or "MouseWheel" or "MouseEnter" or "MouseLeave" => new MouseEventArgs(this, evt, data, token),
        "KeyDown" or "KeyUp" => new KeyEventArgs(this, evt, data, token),
        "Validating" => new ValidatingEventArgs(this, data, token),
        _ => null,
    };

    /// <summary>Raises a common event; false when evt is one of the control's own.</summary>
    internal bool RaiseCommon(string evt, UiEventArgs e)
    {
        switch (evt)
        {
            case "MouseDown": _mouseDown?.Invoke(this, (MouseEventArgs)e); return true;
            case "MouseUp": _mouseUp?.Invoke(this, (MouseEventArgs)e); return true;
            case "MouseMove": _mouseMove?.Invoke(this, (MouseEventArgs)e); return true;
            case "MouseWheel": _mouseWheel?.Invoke(this, (MouseEventArgs)e); return true;
            case "MouseEnter": _mouseEnter?.Invoke(this, (MouseEventArgs)e); return true;
            case "MouseLeave": _mouseLeave?.Invoke(this, (MouseEventArgs)e); return true;
            case "KeyDown": _keyDown?.Invoke(this, (KeyEventArgs)e); return true;
            case "KeyUp": _keyUp?.Invoke(this, (KeyEventArgs)e); return true;
            case "Validating": _validating?.Invoke(this, (ValidatingEventArgs)e); return true;
            case "Validated": _validated?.Invoke(this, e); return true;
            case "DragDrop": _dragDrop?.Invoke(this, (FileDropEventArgs)e); return true;
            default: return false;
        }
    }

    /// <summary>Id of the container this control is in (null = the form), from the schema.</summary>
    public string? ParentId { get; internal set; }

    /// <summary>The container this control is in, or null for the form.</summary>
    public Control? Parent => ParentId != null && Form != null && Form.Controls.TryGetValue(ParentId, out var p) ? p : null;

    /// <summary>Docking: "none", "top", "bottom", "left", "right", "fill" (WinForms Dock).</summary>
    public string Dock { get => GetString("dock", "none"); set => Set("dock", value); }

    /// <summary>Edges it stays attached to when its container grows, e.g. "top,left,right" (WinForms Anchor).</summary>
    public string Anchor { get => GetString("anchor", "top,left"); set => Set("anchor", value); }

    /// <summary>User input (TextBox) is never treated as an "@key".</summary>
    private protected virtual bool TranslatesText => true;

    /// <summary>The text; "@key" values come back translated (see Application.Strings).</summary>
    public string Text
    {
        get => TranslatesText ? Application.Translate(GetString("text")) : GetString("text");
        set => Set("text", value);
    }

    public bool Enabled
    {
        get => GetBool("enabled", true);
        set => Set("enabled", value);
    }

    public bool Visible
    {
        get => GetBool("visible", true);
        set => Set("visible", value);
    }

    public string Tooltip
    {
        get => GetString("tooltip");
        set => Set("tooltip", value);
    }

    public double X { get => GetDouble("x"); set => Set("x", value); }

    public double Y { get => GetDouble("y"); set => Set("y", value); }

    /// <summary>Design width; NaN when the control sizes to its content.</summary>
    public double Width { get => GetDouble("width", double.NaN); set => Set("width", value); }

    public double Height { get => GetDouble("height", double.NaN); set => Set("height", value); }

    /// <summary>Extra CSS class names (space separated).</summary>
    public string ClassName { get => GetString("className"); set => Set("className", value); }

    /// <summary>Sets one inline CSS property, e.g. SetStyle("color", "#e81123").</summary>
    /// <remarks>null restores the schema's value. Kept across hot reloads.</remarks>
    public void SetStyle(string property, string? value)
    {
        JsonObject next;
        lock (_lock)
            next = _values.TryGetValue("style", out var s) && s is JsonObject o ? (JsonObject)o.DeepClone() : new JsonObject();
        next[property] = value;
        SetNode("style", next);
    }

    /// <summary>Moves keyboard focus to the control.</summary>
    public void Focus() => Form?.SendOrQueue(new JsonObject { ["t"] = "focus", ["id"] = PageId });

    /// <summary>Plays an animation preset (fadeIn, fadeUp, shake, pulse...).</summary>
    public void Animate(string preset, int durationMs = 0, int delayMs = 0)
    {
        Form?.SendOrQueue(new JsonObject
        {
            ["t"] = "animate",
            ["id"] = PageId,
            ["a"] = new JsonObject { ["preset"] = preset, ["duration"] = durationMs, ["delay"] = delayMs },
        });
    }

    public override string ToString() => $"{TypeName} {Id}";

    // ------------------------------------------------------------------ values

    protected string GetString(string name, string fallback = "")
    {
        lock (_lock)
            return _values.TryGetValue(name, out var v) && v is JsonValue jv && jv.TryGetValue(out string? s) ? s : fallback;
    }

    protected bool GetBool(string name, bool fallback = false)
    {
        lock (_lock)
            return _values.TryGetValue(name, out var v) && v is JsonValue jv && jv.TryGetValue(out bool b) ? b : fallback;
    }

    protected double GetDouble(string name, double fallback = 0)
    {
        lock (_lock)
        {
            if (!_values.TryGetValue(name, out var v) || v is not JsonValue jv) return fallback;
            if (jv.TryGetValue(out double d)) return d;
            if (jv.TryGetValue(out int i)) return i;
            if (jv.TryGetValue(out long l)) return l;
            if (jv.TryGetValue(out JsonElement e) && e.ValueKind == JsonValueKind.Number) return e.GetDouble();
            return fallback;
        }
    }

    /// <summary>Changes a property from code: stored here and sent to the page.</summary>
    protected void Set(string name, string? value) => SetNode(name, value == null ? null : JsonValue.Create(value));

    protected void Set(string name, bool value) => SetNode(name, JsonValue.Create(value));

    protected void Set(string name, double value) => SetNode(name, double.IsNaN(value) ? null : JsonValue.Create(value));

    /// <summary>Arrays and objects (items, rows, columns).</summary>
    protected void SetJson(string name, JsonNode? value) => SetNode(name, value);

    protected JsonNode? GetJson(string name)
    {
        lock (_lock)
            return _values.TryGetValue(name, out var v) ? v?.DeepClone() : null;
    }

    /// <summary>Stores a value without telling the page (the page already has it, or will get it in a batch).</summary>
    private protected void SetQuiet(string name, JsonNode? value)
    {
        lock (_lock)
        {
            _values[name] = value;
            _changedByCode.Add(name);
        }
    }

    /// <summary>A batched collection update not sent yet (Items, Rows): sent before any other change keeps the order.</summary>
    private protected virtual void FlushPending(string changing) { }

    /// <summary>The stored values are about to be read for a render: bring lazily kept ones up to date.</summary>
    private protected virtual void BeforeSnapshot() { }

    private protected void SetNode(string name, JsonNode? value)
    {
        FlushPending(name);
        lock (_lock)
        {
            if (_values.TryGetValue(name, out var old) && JsonNode.DeepEquals(old, value))
                return;
            _values[name] = value;
            _changedByCode.Add(name);
        }
        Form?.SendOrQueue(new JsonObject { ["t"] = "set", ["id"] = PageId, ["p"] = name, ["v"] = value?.DeepClone() });
        OnChangedByCode(name);
    }

    /// <summary>A value changed by the user in the page: stored, not echoed back.</summary>
    internal void SetFromPage(string name, JsonNode? value)
    {
        lock (_lock)
        {
            _values[name] = value;
            // The page now holds the newest value; a hot reload must not overwrite it with the schema's.
            _changedByCode.Add(name);
        }
        _bindings?.FromPage(name);
    }

    /// <summary>Bindings to data objects (txt.DataBindings.Add("Text", person, "Name")).</summary>
    public ControlBindingsCollection DataBindings => _bindings ??= new ControlBindingsCollection(this);
    private ControlBindingsCollection? _bindings;

    /// <summary>Schema defaults (on construction and hot reload). Values changed by code win.</summary>
    internal void LoadDefaults(JsonObject def)
    {
        lock (_lock)
            foreach (var (key, value) in def)
            {
                if (key is "id" or "type" or "children" or "events" or "animations" or "states" or "style" || _changedByCode.Contains(key))
                    continue;
                _values[key] = value?.DeepClone();
            }
        OnDefaultsLoaded();
    }

    /// <summary>After schema values were (re)loaded: refresh cached views such as item collections.</summary>
    private protected virtual void OnDefaultsLoaded() { }

    /// <summary>Called once the page shows the control (timers start here).</summary>
    internal virtual void OnShown() { }

    /// <summary>The form is closing (timers stop here).</summary>
    internal virtual void OnFormClosed() { }

    /// <summary>Properties set by code (or typed by the user) since load, for the first render and hot reload.</summary>
    internal JsonObject? Snapshot()
    {
        BeforeSnapshot();
        lock (_lock)
        {
            if (_changedByCode.Count == 0) return null;
            var o = new JsonObject();
            foreach (var key in _changedByCode)
                o[key] = _values.TryGetValue(key, out var v) ? v?.DeepClone() : null;
            return o;
        }
    }

    /// <summary>Called after code changes a property (e.g. TextBox raises TextChanged like WinForms does).</summary>
    private protected virtual void OnChangedByCode(string name) { }

    /// <summary>Copies event payload into properties before handlers run (typed text, checked state).</summary>
    internal virtual void ApplyEventData(string evt, JsonElement data) { }

    /// <summary>Event args of a richer type for some events (TreeView's node); null = <see cref="UiEventArgs"/>.</summary>
    internal virtual UiEventArgs? CreateArgs(string evt, JsonElement data, CancellationToken token) => null;

    /// <summary>Raises the matching C# event (Click += ...). The schema handler is invoked separately.</summary>
    internal abstract void RaiseEvent(string evt, UiEventArgs e);
}
