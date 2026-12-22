using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nelian.Forms;

// ====================================================================== CheckedListBox

public sealed class ItemCheckEventArgs : UiEventArgs
{
    internal ItemCheckEventArgs(Control sender, JsonElement data, CancellationToken token) : base(sender, "ItemCheck", data, token)
    {
        Index = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("index", out var i) && i.TryGetInt32(out int n) ? n : -1;
        NewValue = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("checked", out var c) && c.ValueKind == JsonValueKind.True;
    }

    public int Index { get; }

    /// <summary>The item's check state after the click.</summary>
    public bool NewValue { get; }
}

/// <summary>A list whose items have check boxes (WinForms CheckedListBox).</summary>
public class CheckedListBox : ListControl
{
    public CheckedListBox(string id) : base(id) { }
    public override string TypeName => "CheckedListBox";

    public IReadOnlyList<int> CheckedIndices
    {
        get => (GetJson("checkedIndices") as JsonArray)?.Select(x => x is JsonValue v && v.TryGetValue(out int i) ? i : -1).Where(i => i >= 0 && i < Items.Count).Distinct().OrderBy(i => i).ToList() ?? new List<int>();
        set => SetJson("checkedIndices", new JsonArray(value.Distinct().OrderBy(i => i).Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()));
    }

    public IReadOnlyList<string> CheckedItems => CheckedIndices.Select(i => Items[i]).ToList();

    public bool GetItemChecked(int index) => CheckedIndices.Contains(index);

    public void SetItemChecked(int index, bool value)
    {
        var set = CheckedIndices.ToHashSet();
        if (value ? set.Add(index) : set.Remove(index)) CheckedIndices = set.ToList();
    }

    /// <summary>After the user checks or unchecks an item.</summary>
    public event EventHandler<ItemCheckEventArgs>? ItemCheck;

    internal override UiEventArgs? CreateArgs(string evt, JsonElement data, CancellationToken token) =>
        evt == "ItemCheck" ? new ItemCheckEventArgs(this, data, token) : null;

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        base.ApplyEventData(evt, data);
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("checkedIndices", out var c))
            SetFromPage("checkedIndices", JsonNode.Parse(c.GetRawText()));
    }

    private protected override void RaiseOther(string evt, UiEventArgs e) { if (evt == "ItemCheck" && e is ItemCheckEventArgs c) ItemCheck?.Invoke(this, c); }
}

// ====================================================================== MaskedTextBox

/// <summary>
/// WinForms mask characters: 0 digit, 9 optional digit, # digit/sign/space, L letter, ? optional letter,
/// A letter or digit, a optional letter or digit, &amp; any character, C optional any; \ escapes; others are literals.
/// </summary>
internal static class Mask
{
    public static bool IsSlot(char m) => "09#L?Aa&C".IndexOf(m) >= 0;
    public static bool Required(char m) => "0L&A".IndexOf(m) >= 0;

    public static bool Accepts(char m, char c) => m switch
    {
        '0' or '9' => char.IsDigit(c),
        '#' => char.IsDigit(c) || c is '+' or '-' or ' ',
        'L' or '?' => char.IsLetter(c),
        'A' or 'a' => char.IsLetterOrDigit(c),
        _ => true,
    };

    /// <summary>The mask as (char, isLiteral) positions.</summary>
    public static List<(char C, bool Literal)> Parse(string mask)
    {
        var list = new List<(char, bool)>();
        for (int i = 0; i < mask.Length; i++)
        {
            if (mask[i] == '\\' && i + 1 < mask.Length) { list.Add((mask[++i], true)); continue; }
            list.Add((mask[i], !IsSlot(mask[i])));
        }
        return list;
    }

    /// <summary>The user's characters from formatted text.</summary>
    public static string Strip(string mask, string text)
    {
        var p = Parse(mask);
        var sb = new StringBuilder();
        for (int i = 0; i < text.Length && i < p.Count; i++)
            if (!p[i].Literal && text[i] != '_' && text[i] != ' ' || (!p[i].Literal && p[i].C == '#' && text[i] == ' ')) sb.Append(text[i]);
        return sb.ToString();
    }

    public static bool Complete(string mask, string text)
    {
        var p = Parse(mask);
        for (int i = 0; i < p.Count; i++)
        {
            if (p[i].Literal || !Required(p[i].C)) continue;
            if (i >= text.Length || !Accepts(p[i].C, text[i])) return false;
        }
        return true;
    }
}

/// <summary>A text box that only accepts input matching a mask ("(000) 000-0000", "00/00/0000").</summary>
public class MaskedTextBox : Control
{
    public MaskedTextBox(string id) : base(id) { }
    public override string TypeName => "MaskedTextBox";
    private protected override bool TranslatesText => false;

    public string MaskText { get => GetString("mask"); set => Set("mask", value); }

    /// <summary>Shown for empty positions (default '_').</summary>
    public string PromptChar { get => GetString("promptChar", "_"); set => Set("promptChar", value); }

    public bool ReadOnly { get => GetBool("readOnly"); set => Set("readOnly", value); }

    /// <summary>Every required position is filled.</summary>
    public bool MaskCompleted => Mask.Complete(MaskText, Text);

    /// <summary>The text without the mask's literals ("(555) 123-4567" -> "5551234567").</summary>
    public string UnmaskedText => Mask.Strip(MaskText, Text);

    public event EventHandler<UiEventArgs>? TextChanged;

    /// <summary>A key the mask does not accept at that position.</summary>
    public event EventHandler<UiEventArgs>? MaskInputRejected;
    public event EventHandler<UiEventArgs>? Enter;
    public event EventHandler<UiEventArgs>? Leave;

    private protected override void OnChangedByCode(string name) { if (name == "text") Form?.RaiseFromCode(this, "TextChanged"); }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
            SetFromPage("text", JsonValue.Create(t.GetString()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "TextChanged") TextChanged?.Invoke(this, e);
        else if (evt == "MaskInputRejected") MaskInputRejected?.Invoke(this, e);
        else if (evt == "Enter") Enter?.Invoke(this, e);
        else if (evt == "Leave") Leave?.Invoke(this, e);
    }
}

// ====================================================================== MonthCalendar

/// <summary>A month grid to pick a date (WinForms MonthCalendar).</summary>
public class MonthCalendar : Control
{
    public MonthCalendar(string id) : base(id) { }
    public override string TypeName => "MonthCalendar";

    private static DateTime? Parse(string s) => DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    private static string Fmt(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The selected date (default today).</summary>
    public DateTime SelectionStart
    {
        get => Parse(GetString("value")) ?? DateTime.Today;
        set => Set("value", Fmt(value.Date));
    }

    public DateTime? MinDate { get => Parse(GetString("minDate")); set => Set("minDate", value == null ? null : Fmt(value.Value)); }
    public DateTime? MaxDate { get => Parse(GetString("maxDate")); set => Set("maxDate", value == null ? null : Fmt(value.Value)); }

    /// <summary>Dates drawn bold (holidays, events).</summary>
    public IReadOnlyList<DateTime> BoldedDates
    {
        get => JsonRead.Strings(GetJson("boldedDates")).Select(Parse).Where(d => d != null).Select(d => d!.Value).ToList();
        set => SetJson("boldedDates", new JsonArray(value.Select(d => (JsonNode?)JsonValue.Create(Fmt(d))).ToArray()));
    }

    public event EventHandler<UiEventArgs>? DateChanged;

    private protected override void OnChangedByCode(string name) { if (name == "value") Form?.RaiseFromCode(this, "DateChanged"); }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String)
            SetFromPage("value", JsonValue.Create(v.GetString()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "DateChanged") DateChanged?.Invoke(this, e); }
}

// ====================================================================== RichTextBox

/// <summary>
/// Multi-line text with coloured / bold runs, good for logs: rtb.SelectionColor = "#e5534b"; rtb.AppendText("error\n").
/// Editable (ReadOnly = false): what the user types comes back as plain Text.
/// </summary>
public class RichTextBox : Control
{
    private readonly List<JsonObject> _runs = new();
    private readonly object _runLock = new();

    public RichTextBox(string id) : base(id) { }
    public override string TypeName => "RichTextBox";
    private protected override bool TranslatesText => false;

    public bool ReadOnly { get => GetBool("readOnly"); set => Set("readOnly", value); }
    public bool WordWrap { get => GetBool("wordWrap", true); set => Set("wordWrap", value); }

    /// <summary>Keep at most this many lines (0 = all); old lines go first. Handy for logs.</summary>
    public int MaxLines { get; set; }

    /// <summary>Colour for the next AppendText (CSS colour; null = normal).</summary>
    public string? SelectionColor { get; set; }
    public bool SelectionBold { get; set; }
    public bool SelectionItalic { get; set; }

    /// <summary>Scroll to the end after each AppendText (default true).</summary>
    public bool AutoScroll { get; set; } = true;

    public new string Text
    {
        get { lock (_runLock) return string.Concat(_runs.Select(r => (string?)r["t"] ?? "")); }
        set
        {
            SyncRuns();   // PushAll compares with the stored value
            lock (_runLock)
            {
                _pending.Clear();   // replaced before it was sent
                _pendingTrim = 0;
                _runs.Clear();
                if (!string.IsNullOrEmpty(value)) _runs.Add(new JsonObject { ["t"] = value });
                CountLines();
            }
            PushAll();
        }
    }

    public void Clear() => Text = "";

    public void AppendText(string text) => AppendText(text, SelectionColor, SelectionBold, SelectionItalic);

    public void AppendText(string text, string? color, bool bold = false, bool italic = false)
    {
        if (string.IsNullOrEmpty(text)) return;
        var run = new JsonObject { ["t"] = text };
        if (color != null) run["c"] = color;
        if (bold) run["b"] = true;
        if (italic) run["i"] = true;
        bool post = false;
        lock (_runLock)
        {
            _runs.Add(run);
            _newlines += text.AsSpan().Count('\n');
            int trim = MaxLines > 0 ? Trim() : 0;
            _stale = true;
            if (Form != null)
            {
                post = _pending.Count == 0;
                _pending.Add(run.DeepClone());
                _pendingTrim += trim;
            }
        }
        // Appends made in one handler go to the page as one message (a log burst is one layout, not one per run).
        if (post) UiDispatcher.Post(SendPending);
    }

    // The page's copy of appended runs is sent as they come; the full "runs" value is only needed for a re-render,
    // so it is built then (SyncRuns), not on every append.
    private readonly List<JsonNode?> _pending = new();
    private int _pendingTrim, _newlines;
    private bool _stale;

    private void SendPending()
    {
        JsonObject m;
        lock (_runLock)
        {
            if (_pending.Count == 0) return;
            m = new JsonObject { ["t"] = "rtb", ["id"] = PageId, ["append"] = _pending.Count == 1 ? _pending[0] : new JsonArray(_pending.ToArray()), ["trim"] = _pendingTrim, ["scroll"] = AutoScroll };
            _pending.Clear();
            _pendingTrim = 0;
        }
        Form?.SendOrQueue(m);
    }

    private void SyncRuns()
    {
        lock (_runLock) { if (!_stale) return; _stale = false; }
        SetQuiet("runs", RunsJson());
    }

    // A snapshot already holds the appended runs: what waits must reach the page before it, not after.
    private protected override void BeforeSnapshot() { SendPending(); SyncRuns(); }

    private void CountLines() => _newlines = _runs.Sum(r => ((string?)r["t"] ?? "").AsSpan().Count('\n'));

    /// <summary>Drops whole lines from the start beyond MaxLines; returns the characters removed.</summary>
    private int Trim()
    {
        if (_runs.Count == 0) return 0;
        // A trailing newline ends the last line; it does not start one.
        int drop = _newlines + (((string?)_runs[^1]["t"] ?? "").EndsWith('\n') ? 0 : 1) - MaxLines;
        if (drop <= 0) return 0;
        _newlines -= drop;
        int cut = 0, whole = 0;
        while (drop > 0 && whole < _runs.Count)
        {
            string t = (string?)_runs[whole]["t"] ?? "";
            int at = 0;
            while (drop > 0 && t.IndexOf('\n', at) is var nl && nl >= 0) { at = nl + 1; drop--; }
            if (drop > 0 || at == t.Length) { cut += t.Length; whole++; continue; }   // the whole run goes
            cut += at;
            _runs[whole]["t"] = t[at..];
        }
        _runs.RemoveRange(0, whole);
        return cut;
    }

    private JsonArray RunsJson() { lock (_runLock) return new JsonArray(_runs.Select(r => (JsonNode?)r.DeepClone()).ToArray()); }

    private void PushAll() => SetJson("runs", RunsJson());

    public event EventHandler<UiEventArgs>? TextChanged;

    private protected override void OnDefaultsLoaded()
    {
        lock (_runLock)
        {
            if (_runs.Count > 0) return;
            if (GetJson("runs") is JsonArray a) _runs.AddRange(a.OfType<JsonObject>().Select(o => (JsonObject)o.DeepClone()));
            else if (GetString("text") is { Length: > 0 } t) _runs.Add(new JsonObject { ["t"] = t });
            CountLines();
        }
    }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
        {
            lock (_runLock) { _runs.Clear(); _runs.Add(new JsonObject { ["t"] = t.GetString() }); _runs.AddRange(_pending.Select(r => (JsonObject)r!.DeepClone())); CountLines(); _stale = false; }
            SetFromPage("runs", RunsJson());
        }
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "TextChanged") TextChanged?.Invoke(this, e); }
}

// ====================================================================== ErrorProvider

/// <summary>
/// Marks controls with an error (red frame and an icon whose tooltip is the message), like WinForms'
/// ErrorProvider: errors.SetError(txtMail, "Not an e-mail address"); SetError(txtMail, "") clears it.
/// </summary>
public class ErrorProvider : Control
{
    private readonly Dictionary<Control, string> _errors = new();

    public ErrorProvider(string id) : base(id) { }
    public override string TypeName => "ErrorProvider";

    public void SetError(Control control, string? message)
    {
        message ??= "";
        lock (_errors) { if (message.Length == 0) _errors.Remove(control); else _errors[control] = message; }
        control.Form?.SendOrQueue(new JsonObject { ["t"] = "errmark", ["id"] = control.PageId, ["text"] = message });
    }

    public string GetError(Control control) { lock (_errors) return _errors.TryGetValue(control, out var m) ? m : ""; }

    /// <summary>Removes every mark this provider set.</summary>
    public void Clear()
    {
        List<Control> all;
        lock (_errors) all = _errors.Keys.ToList();
        foreach (var c in all) SetError(c, "");
    }

    /// <summary>True when some control still has an error.</summary>
    public bool HasErrors { get { lock (_errors) return _errors.Count > 0; } }

    internal override void RaiseEvent(string evt, UiEventArgs e) { }
}
