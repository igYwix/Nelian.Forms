using System.Text.Json;

namespace Nelian.Forms;

/// <summary>How a background image is drawn (WinForms' ImageLayout).</summary>
public enum ImageLayout { None, Tile, Center, Stretch, Zoom }

/// <summary>A control's border. Default keeps the control's own look.</summary>
public enum BorderStyle { Default, None, FixedSingle, Fixed3D }

/// <summary>A font from the designer ("font": { "family", "size", "bold", "italic", "underline", "strikeout" }). Size in px; 0 = the theme's.</summary>
public sealed record Font(string? Family = null, double Size = 0, bool Bold = false, bool Italic = false, bool Underline = false, bool Strikeout = false)
{
    internal System.Text.Json.Nodes.JsonObject ToJson()
    {
        var o = new System.Text.Json.Nodes.JsonObject();
        if (!string.IsNullOrEmpty(Family)) o["family"] = Family;
        if (Size > 0) o["size"] = Size;
        o["bold"] = Bold;
        o["italic"] = Italic;
        if (Underline) o["underline"] = true;
        if (Strikeout) o["strikeout"] = true;
        return o;
    }

    internal static Font? FromJson(System.Text.Json.Nodes.JsonNode? n)
    {
        if (n is not System.Text.Json.Nodes.JsonObject o) return null;
        static bool B(System.Text.Json.Nodes.JsonNode? x) => x is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out bool b) && b;
        double size = o["size"] is System.Text.Json.Nodes.JsonValue sv && sv.TryGetValue(out double d) ? d : 0;
        string? family = o["family"] is System.Text.Json.Nodes.JsonValue fv && fv.TryGetValue(out string? f) ? f : null;
        return new Font(family, size, B(o["bold"]), B(o["italic"]), B(o["underline"]), B(o["strikeout"]));
    }
}

/// <summary>Normal, minimized or maximized (WinForms' FormWindowState).</summary>
public enum FormWindowState { Normal, Minimized, Maximized }

/// <summary>How a dialog was closed (WinForms' DialogResult).</summary>
public enum DialogResult { None, OK, Cancel, Abort, Retry, Ignore, Yes, No }

public enum MessageBoxButtons { OK, OKCancel, AbortRetryIgnore, YesNoCancel, YesNo, RetryCancel }

public enum MessageBoxIcon { None, Information, Warning, Error, Question }

public enum MessageBoxDefaultButton { Button1, Button2, Button3 }

/// <summary>A key pressed while the form has focus (Form.KeyDown).</summary>
public sealed class KeyEventArgs : UiEventArgs
{
    internal KeyEventArgs(JsonElement data, CancellationToken token) : this(null, "KeyDown", data, token) { }

    /// <summary>A control's KeyDown / KeyUp (the form's KeyDown has no sender).</summary>
    internal KeyEventArgs(Control? sender, string evt, JsonElement data, CancellationToken token) : base(sender, evt, data, token)
    {
        string? S(string n) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool B(string n) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        Key = S("key") ?? "";
        Code = S("code") ?? "";
        Control = B("ctrl");
        Shift = B("shift");
        Alt = B("alt");
        Target = S("target");
    }

    /// <summary>The key, as the browser names it: "a", "Enter", "F5", "ArrowLeft"...</summary>
    public string Key { get; }

    /// <summary>The physical key: "KeyA", "Digit1", "Enter"...</summary>
    public string Code { get; }

    public bool Control { get; }
    public bool Shift { get; }
    public bool Alt { get; }

    /// <summary>Id of the focused control, if any.</summary>
    public string? Target { get; }

    /// <summary>"Ctrl+Shift+S" style text, handy for shortcut checks.</summary>
    public string Shortcut => (Control ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + (Key.Length == 1 ? Key.ToUpperInvariant() : Key);
}

/// <summary>A double-clicked cell of a DataGrid.</summary>
public sealed class DataGridCellEventArgs : UiEventArgs
{
    internal DataGridCellEventArgs(Control sender, JsonElement data, CancellationToken token, string evt = "CellDoubleClick") : base(sender, evt, data, token)
    {
        RowIndex = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("row", out var r) && r.TryGetInt32(out int ri) ? ri : -1;
        ColumnIndex = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("col", out var c) && c.TryGetInt32(out int ci) ? ci : -1;
    }

    public int RowIndex { get; }
    public int ColumnIndex { get; }

    /// <summary>CellValueChanged: the new value (string, double or bool).</summary>
    public object? Value => Data.ValueKind == JsonValueKind.Object && Data.TryGetProperty("value", out var v)
        ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, JsonValueKind.Number => v.GetDouble(), JsonValueKind.String => v.GetString(), _ => null }
        : null;
}

/// <summary>Validating: set Cancel to keep the focus in the control (its value is not accepted yet).</summary>
public sealed class ValidatingEventArgs : UiEventArgs
{
    internal ValidatingEventArgs(Control? sender, JsonElement data, CancellationToken token) : base(sender, "Validating", data, token) { }
    public bool Cancel { get; set; }
}

/// <summary>Mouse buttons, as in WinForms.</summary>
[Flags]
public enum MouseButtons { None = 0, Left = 1, Right = 2, Middle = 4, XButton1 = 8, XButton2 = 16 }

/// <summary>MouseDown/Up/Move/Wheel/Enter/Leave of a control. X and Y are relative to the control's top-left corner.</summary>
public sealed class MouseEventArgs : UiEventArgs
{
    internal MouseEventArgs(Control? sender, string evt, JsonElement data, CancellationToken token) : base(sender, evt, data, token)
    {
        double D(string n) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(n, out var v) && v.TryGetDouble(out double d) ? d : 0;
        bool B(string n) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        X = D("x");
        Y = D("y");
        Clicks = (int)D("clicks");
        Delta = (int)D("delta");
        Control = B("ctrl");
        Shift = B("shift");
        Alt = B("alt");
        // Browser: 0 left, 1 middle, 2 right, 3 back, 4 forward (the changed button for down/up).
        Button = evt is "MouseDown" or "MouseUp" ? (int)D("button") switch { 0 => MouseButtons.Left, 1 => MouseButtons.Middle, 2 => MouseButtons.Right, 3 => MouseButtons.XButton1, 4 => MouseButtons.XButton2, _ => MouseButtons.None } : MouseButtons.None;
        // Held buttons (bit mask: 1 left, 2 right, 4 middle, 8 back, 16 forward), like Control.MouseButtons.
        int held = (int)D("buttons");
        Buttons = (MouseButtons)(held & 31);
        if (Button == MouseButtons.None && evt == "MouseMove") Button = Buttons;
    }

    public double X { get; }
    public double Y { get; }

    /// <summary>The button pressed or released (MouseDown/MouseUp); while moving, the buttons held.</summary>
    public MouseButtons Button { get; }

    /// <summary>All buttons held at the time.</summary>
    public MouseButtons Buttons { get; }

    /// <summary>1 or 2 (double click) for MouseDown.</summary>
    public int Clicks { get; }

    /// <summary>Wheel: +120 per notch away from the user (up), -120 toward (down), as in WinForms.</summary>
    public int Delta { get; }

    public bool Control { get; }
    public bool Shift { get; }
    public bool Alt { get; }

    public System.Drawing.PointF Location => new((float)X, (float)Y);
}
