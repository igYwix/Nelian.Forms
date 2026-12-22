using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nelian.Forms;

/// <summary>A container; children are positioned relative to it.</summary>
public class Panel : Control
{
    public Panel(string id) : base(id) { }

    public override string TypeName => "Panel";

    /// <summary>"card" (default: raised surface), "none" (transparent).</summary>
    public string Surface { get => GetString("surface", "card"); set => Set("surface", value); }

    public event EventHandler<UiEventArgs>? Click;
    public event EventHandler<UiEventArgs>? DoubleClick;

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "Click") Click?.Invoke(this, e);
        else if (evt == "DoubleClick") DoubleClick?.Invoke(this, e);
    }
}

/// <summary>Text. Variants: "body" (default), "title", "subtitle", "caption".</summary>
public class Label : Control
{
    public Label(string id) : base(id) { }

    public override string TypeName => "Label";

    public string Variant { get => GetString("variant", "body"); set => Set("variant", value); }

    public bool Wrap { get => GetBool("wrap", true); set => Set("wrap", value); }

    /// <summary>**Bold** parts in the text (never HTML).</summary>
    public bool Markup { get => GetBool("markup"); set => Set("markup", value); }

    public event EventHandler<UiEventArgs>? Click;
    public event EventHandler<UiEventArgs>? DoubleClick;

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "Click") Click?.Invoke(this, e);
        else if (evt == "DoubleClick") DoubleClick?.Invoke(this, e);
    }
}

/// <summary>A push button. Variants: "default", "accent", "subtle".</summary>
public class Button : Control
{
    public Button(string id) : base(id) { }

    public override string TypeName => "Button";

    public string Variant { get => GetString("variant", "default"); set => Set("variant", value); }

    private protected override string DefaultTextAlign => "center";

    /// <summary>A picture at its own size beside the text ("assets/save.png"; WinForms Button.Image).</summary>
    public string? Image { get => GetString("image") is { Length: > 0 } s ? s : null; set => Set("image", string.IsNullOrEmpty(value) ? null : value); }

    /// <summary>Where the image is: "left" of the text (default), "right", "top" or "bottom".</summary>
    public string ImageAlign { get => GetString("imageAlign", "left"); set => Set("imageAlign", value); }

    /// <summary>A Segoe glyph ("\uE710") or an image URL / data: URI shown before the text (WinForms Button.Image).</summary>
    public string? Icon { get => GetString("icon"); set => Set("icon", value); }

    /// <summary>A small muted text after the label, e.g. a count ("Mods 151"). Empty = none.</summary>
    public string Badge { get => GetString("badge"); set => Set("badge", value); }

    /// <summary>Icon size in px (default 16).</summary>
    public double IconSize { get => GetDouble("iconSize", 16); set => Set("iconSize", value); }

    /// <summary>Clicking it closes a modal form with this result (WinForms Button.DialogResult).</summary>
    public DialogResult DialogResult
    {
        get => Enum.TryParse<DialogResult>(GetString("dialogResult"), true, out var r) ? r : DialogResult.None;
        set => Set("dialogResult", value == DialogResult.None ? null : value.ToString().ToLowerInvariant());
    }

    public event EventHandler<UiEventArgs>? Click;

    /// <summary>Raises Click as if the user clicked (handlers included).</summary>
    public void PerformClick() => Form?.RaiseFromCode(this, "Click");

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "Click") Click?.Invoke(this, e);
    }
}

/// <summary>Single-line text input. <see cref="Control.Text"/> always holds what the user typed.</summary>
public class TextBox : Control
{
    public TextBox(string id) : base(id) { }

    public override string TypeName => "TextBox";

    private protected override bool TranslatesText => false;

    public string Placeholder { get => GetString("placeholder"); set => Set("placeholder", value); }

    public bool Password { get => GetBool("password"); set => Set("password", value); }

    public bool ReadOnly { get => GetBool("readOnly"); set => Set("readOnly", value); }

    /// <summary>0 = no limit.</summary>
    public int MaxLength { get => (int)GetDouble("maxLength"); set => Set("maxLength", value); }

    /// <summary>Several lines (Enter = new line; Ctrl+Enter raises Submit).</summary>
    public bool Multiline { get => GetBool("multiline"); set => Set("multiline", value); }

    public void AppendText(string text) => Text += text;

    public void Clear() => Text = "";

    /// <summary>Got keyboard focus.</summary>
    public event EventHandler<UiEventArgs>? Enter;

    /// <summary>Lost keyboard focus.</summary>
    public event EventHandler<UiEventArgs>? Leave;

    /// <summary>Raised for every change, typed or set from code (as in WinForms).</summary>
    public event EventHandler<UiEventArgs>? TextChanged;

    /// <summary>Enter pressed in the box.</summary>
    public event EventHandler<UiEventArgs>? Submit;

    private protected override void OnChangedByCode(string name)
    {
        if (name == "text") Form?.RaiseFromCode(this, "TextChanged");
    }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
            SetFromPage("text", JsonValue.Create(t.GetString()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "TextChanged") TextChanged?.Invoke(this, e);
        else if (evt == "Submit") Submit?.Invoke(this, e);
        else if (evt == "Enter") Enter?.Invoke(this, e);
        else if (evt == "Leave") Leave?.Invoke(this, e);
    }
}

/// <summary>A check box with a label (<see cref="Control.Text"/>).</summary>
public class CheckBox : Control
{
    public CheckBox(string id) : base(id) { }

    public override string TypeName => "CheckBox";

    public bool Checked { get => GetBool("checked"); set => Set("checked", value); }

    /// <summary>Raised for every change, clicked or set from code.</summary>
    public event EventHandler<UiEventArgs>? CheckedChanged;

    private protected override void OnChangedByCode(string name)
    {
        if (name == "checked") Form?.RaiseFromCode(this, "CheckedChanged");
    }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("checked", out var c) && c.ValueKind is JsonValueKind.True or JsonValueKind.False)
            SetFromPage("checked", JsonValue.Create(c.GetBoolean()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "CheckedChanged") CheckedChanged?.Invoke(this, e);
    }
}
