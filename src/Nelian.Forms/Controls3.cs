using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nelian.Forms;

// Controls for app-shell style UIs: layout panels, settings cards, navigation,
// embedded HTML, window buttons, status controls, context menus.

/// <summary>Base of containers that lay children out themselves (children ignore x/y/anchor).</summary>
public abstract class LayoutPanel : Control
{
    protected LayoutPanel(string id) : base(id) { }

    /// <summary>Gap between children (px).</summary>
    public double Spacing { get => GetDouble("spacing", 8); set => Set("spacing", value); }

    /// <summary>Scroll bars when children don't fit (WinForms AutoScroll).</summary>
    public bool AutoScroll { get => GetBool("autoScroll"); set => Set("autoScroll", value); }

    public event EventHandler<UiEventArgs>? Click;

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "Click") Click?.Invoke(this, e); }
}

/// <summary>Children one after another, vertically (default) or horizontally.</summary>
public class StackPanel : LayoutPanel
{
    public StackPanel(string id) : base(id) { }
    public override string TypeName => "StackPanel";

    /// <summary>"vertical" or "horizontal".</summary>
    public string Orientation { get => GetString("orientation", "vertical"); set => Set("orientation", value); }

    /// <summary>Cross-axis alignment: "stretch" (default), "start", "center", "end".</summary>
    public string Align { get => GetString("align", "stretch"); set => Set("align", value); }
}

/// <summary>Children left to right, wrapping to the next line (WinForms FlowLayoutPanel).</summary>
public class FlowLayoutPanel : LayoutPanel
{
    public FlowLayoutPanel(string id) : base(id) { }
    public override string TypeName => "FlowLayoutPanel";
    public string Align { get => GetString("align", "start"); set => Set("align", value); }
}

/// <summary>A grid. Columns/rows use CSS track sizes ("200px 1fr"); children set column/row (0-based).</summary>
public class TableLayoutPanel : LayoutPanel
{
    public TableLayoutPanel(string id) : base(id) { }
    public override string TypeName => "TableLayoutPanel";
    public string Columns { get => GetString("columns", "1fr"); set => Set("columns", value); }
    public string Rows { get => GetString("rows"); set => Set("rows", value); }
}

/// <summary>
/// A settings row (WinUI SettingsCard): icon, <see cref="Control.Text"/> as the header, a description,
/// and its children (the actual setting control) on the right.
/// </summary>
public class SettingsCard : Control
{
    public SettingsCard(string id) : base(id) { }
    public override string TypeName => "SettingsCard";

    public string Description { get => GetString("description"); set => Set("description", value); }

    /// <summary>A glyph (Segoe Fluent Icons / any character) or an image path.</summary>
    public string Icon { get => GetString("icon"); set => Set("icon", value); }

    /// <summary>The whole card is a button (shows a chevron, raises Click).</summary>
    public bool Clickable { get => GetBool("clickable"); set => Set("clickable", value); }

    public event EventHandler<UiEventArgs>? Click;

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "Click") Click?.Invoke(this, e); }
}

/// <summary>An on/off switch (WinUI ToggleSwitch).</summary>
public class ToggleSwitch : Control
{
    public ToggleSwitch(string id) : base(id) { }
    public override string TypeName => "ToggleSwitch";

    public bool Checked { get => GetBool("checked"); set => Set("checked", value); }
    public string OnText { get => GetString("onText"); set => Set("onText", value); }
    public string OffText { get => GetString("offText"); set => Set("offText", value); }

    public event EventHandler<UiEventArgs>? CheckedChanged;

    private protected override void OnChangedByCode(string name) { if (name == "checked") Form?.RaiseFromCode(this, "CheckedChanged"); }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("checked", out var c) && c.ValueKind is JsonValueKind.True or JsonValueKind.False)
            SetFromPage("checked", JsonValue.Create(c.GetBoolean()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "CheckedChanged") CheckedChanged?.Invoke(this, e); }
}

/// <summary>A spinning busy indicator.</summary>
public class ProgressRing : Control
{
    public ProgressRing(string id) : base(id) { }
    public override string TypeName => "ProgressRing";
    public bool Active { get => GetBool("active", true); set => Set("active", value); }
    public double Size { get => GetDouble("size", 24); set => Set("size", value); }
    internal override void RaiseEvent(string evt, UiEventArgs e) { }
}

/// <summary>An inline message bar. Severity: "info", "success", "warning", "error".</summary>
public class InfoBar : Control
{
    public InfoBar(string id) : base(id) { }
    public override string TypeName => "InfoBar";

    public string Severity { get => GetString("severity", "info"); set => Set("severity", value); }
    public string Title { get => GetString("title"); set => Set("title", value); }
    public bool Closable { get => GetBool("closable", true); set => Set("closable", value); }

    /// <summary>Shows the bar with a message.</summary>
    public void Show(string text, string severity = "info", string? title = null)
    {
        Severity = severity;
        if (title != null) Title = title;
        Text = text;
        Visible = true;
    }

    /// <summary>The user closed it (it is hidden already).</summary>
    public event EventHandler<UiEventArgs>? Closed;

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (evt == "Closed") SetFromPage("visible", JsonValue.Create(false));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "Closed") Closed?.Invoke(this, e); }
}

/// <summary>A message from the page inside an <see cref="HtmlView"/> (<c>nelian.post(value)</c>).</summary>
public sealed class HtmlMessageEventArgs : UiEventArgs
{
    internal HtmlMessageEventArgs(Control sender, JsonElement data, CancellationToken token) : base(sender, "Message", data, token)
    {
        Message = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("data", out var d) ? d.Clone() : default;
    }

    /// <summary>The value the page posted.</summary>
    public JsonElement Message { get; }

    /// <summary>Message as a string ("" if it was not one).</summary>
    public string Text => Message.ValueKind == JsonValueKind.String ? Message.GetString()! : "";

    public T? As<T>() => Message.ValueKind == JsonValueKind.Undefined ? default : Message.Deserialize<T>();
}

/// <summary>
/// Your own HTML, CSS and JavaScript inside the form (a canvas, a video, an existing page). The page gets a
/// <c>nelian</c> object: <c>nelian.post(value)</c> raises <see cref="Message"/>, <c>nelian.onMessage(fn)</c>
/// receives <see cref="PostMessage"/>. <see cref="Src"/> is a path in the app folder (or a mapped folder).
/// </summary>
public class HtmlView : Control
{
    public HtmlView(string id) : base(id) { }
    public override string TypeName => "HtmlView";

    /// <summary>Inline HTML (used when <see cref="Src"/> is empty).</summary>
    public string Html { get => GetString("html"); set => Set("html", value); }

    /// <summary>Page to load: "assets/skin.html", "user/page.html" (see Application.MapFolder) or https://.</summary>
    public string Src { get => GetString("src"); set => Set("src", value); }

    public event EventHandler<HtmlMessageEventArgs>? Message;

    /// <summary>The page finished loading.</summary>
    public event EventHandler<UiEventArgs>? Loaded;

    /// <summary>Sends a value to the page's <c>nelian.onMessage</c> handlers (serialised as JSON).</summary>
    public void PostMessage(object? value) =>
        Form?.SendOrQueue(new JsonObject { ["t"] = "html", ["id"] = PageId, ["data"] = JsonSerializer.SerializeToNode(value) });

    /// <summary>Reloads the page.</summary>
    public void Reload() => Form?.SendOrQueue(new JsonObject { ["t"] = "html", ["id"] = PageId, ["reload"] = true });

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "Message" && e is HtmlMessageEventArgs m) Message?.Invoke(this, m);
        else if (evt == "Loaded") Loaded?.Invoke(this, e);
    }
}

/// <summary>Minimize / maximize / close buttons for a form with "titleBar": "custom".</summary>
public class WindowButtons : Control
{
    public WindowButtons(string id) : base(id) { }
    public override string TypeName => "WindowButtons";
    public bool Minimize { get => GetBool("minimize", true); set => Set("minimize", value); }
    public bool Maximize { get => GetBool("maximize", true); set => Set("maximize", value); }
    internal override void RaiseEvent(string evt, UiEventArgs e) { }
}

/// <summary>A navigation rail / sidebar (WinUI NavigationView); children are <see cref="NavigationItem"/>s.</summary>
public class NavigationView : Control
{
    public NavigationView(string id) : base(id) { }
    public override string TypeName => "NavigationView";

    /// <summary>Index among the items (footer items included, in schema order); -1 = none.</summary>
    public int SelectedIndex { get => (int)GetDouble("selectedIndex", 0); set => Set("selectedIndex", value); }

    /// <summary>Rail look: icon over a small label.</summary>
    public bool Compact { get => GetBool("compact"); set => Set("compact", value); }

    public IReadOnlyList<NavigationItem> Items => Form?.Controls.Values.OfType<NavigationItem>().Where(i => i.ParentId == Id).OrderBy(i => i.Order).ToList() ?? new List<NavigationItem>();

    public NavigationItem? SelectedItem
    {
        get { var items = Items; int i = SelectedIndex; return i >= 0 && i < items.Count ? items[i] : null; }
        set { if (value != null) SelectedIndex = Items.ToList().IndexOf(value); }
    }

    public event EventHandler<UiEventArgs>? SelectionChanged;

    private protected override void OnChangedByCode(string name) { if (name == "selectedIndex") Form?.RaiseFromCode(this, "SelectionChanged"); }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("index", out var i) && i.TryGetInt32(out int idx))
            SetFromPage("selectedIndex", JsonValue.Create(idx));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "SelectionChanged") SelectionChanged?.Invoke(this, e); }
}

/// <summary>One entry of a <see cref="NavigationView"/>: icon (glyph or image path), text, optional badge.</summary>
public class NavigationItem : Control
{
    public NavigationItem(string id) : base(id) { }
    public override string TypeName => "NavigationItem";

    public string Icon { get => GetString("icon"); set => Set("icon", value); }

    /// <summary>Shown at the bottom of the rail (settings, account...).</summary>
    public bool Footer { get => GetBool("footer"); set => Set("footer", value); }

    /// <summary>Small counter / dot text ("" = none).</summary>
    public string Badge { get => GetString("badge"); set => Set("badge", value); }

    internal int Order { get; set; }

    public event EventHandler<UiEventArgs>? Click;

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "Click") Click?.Invoke(this, e); }
}

/// <summary>
/// A right-click menu (component, children are MenuItems). Attach it with a control's "contextMenu": "id"
/// in the schema, or <see cref="Show"/> it from code.
/// </summary>
public class ContextMenu : Control
{
    public ContextMenu(string id) : base(id) { }
    public override string TypeName => "ContextMenu";

    /// <summary>About to open; <see cref="SourceControl"/> is the control that was right-clicked.</summary>
    public event EventHandler<UiEventArgs>? Opening;

    /// <summary>The control the menu was opened on (null when shown from code).</summary>
    public Control? SourceControl { get; private set; }

    /// <summary>Opens the menu at the mouse position (or the given client point).</summary>
    public void Show(double? x = null, double? y = null) =>
        Form?.SendOrQueue(new JsonObject { ["t"] = "ctxmenu", ["id"] = PageId, ["x"] = x, ["y"] = y });

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        SourceControl = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("source", out var s) && s.ValueKind == JsonValueKind.String
            && Form != null && Form.Controls.TryGetValue(s.GetString()!, out var c) ? c : null;
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "Opening") Opening?.Invoke(this, e); }
}
