using System.Text.Json.Nodes;

namespace Nelian.Forms;

/// <summary>
/// A reusable piece of UI with its own *.pui.json ("userControl": "App.ProfileCard") and partial class, like
/// WinForms' UserControl. A form places it as { "id": "card1", "type": "ProfileCard" }; its controls are
/// fields of the user control class and their events go to its own handlers. In the page their ids are
/// "card1.lblName" (so two cards don't clash).
/// </summary>
public abstract class UserControl : Control
{
    private readonly JsonObject _schema;
    private readonly Dictionary<string, Control> _children = new(StringComparer.Ordinal);
    private bool _loaded;

    protected UserControl(string id) : base(id)
    {
        _schema = Form.ParseSchema(SchemaJson);
        foreach (var c in DesignerControls()) _children[c.Id] = c;
    }

    public override string TypeName => "UserControl";

    /// <summary>The user control's *.pui.json text, embedded by the generator.</summary>
    protected abstract string SchemaJson { get; }

    /// <summary>The control fields the generator created.</summary>
    protected abstract IEnumerable<Control> DesignerControls();

    /// <summary>Calls the handler its schema names for one of its controls' events.</summary>
    protected virtual Task? InvokeHandler(string controlId, string eventName, UiEventArgs e) => null;

    /// <summary>Its controls by their id in its own schema.</summary>
    public new IReadOnlyDictionary<string, Control> Controls => _children;

    /// <summary>Design size from its schema.</summary>
    public int DesignWidth => (int)(_schema["width"]?.GetValue<double>() ?? 300);
    public int DesignHeight => (int)(_schema["height"]?.GetValue<double>() ?? 200);

    public event EventHandler<UiEventArgs>? Click;

    /// <summary>After the form's Load, once.</summary>
    public event EventHandler<UiEventArgs>? Load;

    internal Task? InvokeOwn(string controlId, string evt, UiEventArgs e) => InvokeHandler(controlId, evt, e);

    internal void RaiseLoad()
    {
        if (_loaded) return;
        _loaded = true;
        var e = new UiEventArgs(this, "Load");
        try
        {
            Load?.Invoke(this, e);
            InvokeHandler("", "Load", e);
        }
        catch (Exception ex) { Form?.ReportError(PageId + ".Load", ex); }
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "Click") Click?.Invoke(this, e); }

    /// <summary>
    /// Replaces every user control instance in a schema with what the page draws: a container holding the
    /// user control's own controls (ids prefixed), and registers those controls with the form.
    /// </summary>
    internal static void ExpandAll(Form form, JsonObject schema, Dictionary<string, Control> registry, string? prefix)
    {
        if (schema["controls"] is JsonArray roots) Expand(form, roots, registry, prefix);
    }

    private static void Expand(Form form, JsonArray list, Dictionary<string, Control> registry, string? prefix)
    {
        foreach (var def in list.OfType<JsonObject>())
        {
            string? id = def["id"]?.GetValue<string>();
            if (id != null && registry.TryGetValue(id, out var c) && c is UserControl uc)
                uc.ExpandInto(form, def, registry);
            else if (def["children"] is JsonArray kids)
                Expand(form, kids, registry, prefix);
        }
    }

    internal void ExpandInto(Form form, JsonObject def, Dictionary<string, Control> registry)
    {
        string pageId = def["id"]!.GetValue<string>();
        def["type"] = "UserControl";
        def["userControl"] = GetType().FullName;
        if (def["width"] == null && _schema["width"] != null) def["width"] = _schema["width"]!.DeepClone();
        if (def["height"] == null && _schema["height"] != null) def["height"] = _schema["height"]!.DeepClone();
        foreach (var key in new[] { "states", "anchor", "foreColor", "backColor", "backgroundImage", "backgroundImageLayout", "font" })
            if (def[key] == null && _schema[key] != null) def[key] = _schema[key]!.DeepClone();
        // Its own schema style is the base; styles set on the instance (schema or code) win.
        if (_schema["style"] is JsonObject st)
        {
            var merged = (JsonObject)st.DeepClone();
            if (def["style"] is JsonObject own)
                foreach (var (k, v) in own) merged[k] = v?.DeepClone();
            def["style"] = merged;
        }

        var local = new Dictionary<string, Control>(_children, StringComparer.Ordinal);
        var kids = _schema["controls"]?.DeepClone() as JsonArray ?? new JsonArray();
        // Nested user controls first (their ids are local to this one), then prefix every id.
        Expand(form, kids, local, null);
        Prefix(kids, pageId);
        def["children"] = kids;

        foreach (var (localId, child) in _children)
        {
            child.Form = form;
            child.Owner = this;
            Rebase(child, pageId + "." + localId, registry);
        }
    }

    /// <summary>Gives a control (and, for a nested user control, its controls) its page id.</summary>
    private static void Rebase(Control c, string pageId, Dictionary<string, Control> registry)
    {
        c.PageId = pageId;
        registry[pageId] = c;
        if (c is UserControl inner)
            foreach (var (localId, child) in inner._children)
                Rebase(child, pageId + "." + localId, registry);
    }

    private static void Prefix(JsonArray list, string prefix)
    {
        foreach (var def in list.OfType<JsonObject>())
        {
            if (def["id"]?.GetValue<string>() is { } id && !id.StartsWith(prefix + ".", StringComparison.Ordinal)) def["id"] = prefix + "." + id;
            // References to its own controls follow the new ids.
            if (def["contextMenu"]?.GetValue<string>() is { Length: > 0 } menu) def["contextMenu"] = prefix + "." + menu;
            if (def["children"] is JsonArray kids) Prefix(kids, prefix);
        }
    }
}
