using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nelian.Forms;

// ---------------------------------------------------------------------- helpers

/// <summary>A list that tells its control when it changes (ComboBox/ListBox items).</summary>
public sealed class ItemCollection : Collection<string>
{
    private readonly Action _changed;
    private bool _quiet;

    internal ItemCollection(Action changed) => _changed = changed;

    public void AddRange(IEnumerable<string> items)
    {
        _quiet = true;
        try { foreach (var i in items) Add(i); }
        finally { _quiet = false; }
        _changed();
    }

    /// <summary>Replaces everything in one update.</summary>
    public void Reset(IEnumerable<string> items)
    {
        _quiet = true;
        try { base.ClearItems(); foreach (var i in items) base.InsertItem(Count, i); }
        finally { _quiet = false; }
        _changed();
    }

    internal void Load(IEnumerable<string> items)
    {
        _quiet = true;
        try { base.ClearItems(); foreach (var i in items) base.InsertItem(Count, i); }
        finally { _quiet = false; }
    }

    internal JsonArray ToJson() => new(this.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());

    protected override void InsertItem(int index, string item) { base.InsertItem(index, item ?? ""); if (!_quiet) _changed(); }
    protected override void SetItem(int index, string item) { base.SetItem(index, item ?? ""); if (!_quiet) _changed(); }
    protected override void RemoveItem(int index) { base.RemoveItem(index); if (!_quiet) _changed(); }
    protected override void ClearItems() { base.ClearItems(); if (!_quiet) _changed(); }
}

internal static class JsonRead
{
    public static IEnumerable<string> Strings(JsonNode? n) =>
        n is JsonArray a ? a.Select(x => x is JsonValue v && v.TryGetValue(out string? s) ? s : x?.ToJsonString() ?? "") : Enumerable.Empty<string>();

    public static int[] Ints(JsonElement e) =>
        e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).ToArray() : Array.Empty<int>();
}

/// <summary>Base for controls with a list of text items.</summary>
public abstract class ListControl : Control
{
    private readonly ItemCollection _items;

    protected ListControl(string id) : base(id) => _items = new ItemCollection(ScheduleItems);

    // Many Items.Add calls in one handler send the list once (after the handler), not once per item.
    private bool _itemsPending;

    private void ScheduleItems()
    {
        if (Form?.IsReady != true) { SetJson("items", _items.ToJson()); return; }
        if (_itemsPending) return;
        _itemsPending = true;
        UiDispatcher.Post(() => { if (_itemsPending) { _itemsPending = false; SetJson("items", _items.ToJson()); } });
    }

    private protected override void FlushPending(string changing)
    {
        if (!_itemsPending || changing == "items") return;
        _itemsPending = false;
        SetJson("items", _items.ToJson());
    }

    public ItemCollection Items => _items;

    /// <summary>-1 when nothing is selected.</summary>
    public int SelectedIndex
    {
        get => (int)GetDouble("selectedIndex", -1);
        set => Set("selectedIndex", Math.Max(-1, Math.Min(value, _items.Count - 1)));
    }

    public string? SelectedItem
    {
        get { int i = SelectedIndex; return i >= 0 && i < _items.Count ? _items[i] : null; }
        set => SelectedIndex = value == null ? -1 : _items.IndexOf(value);
    }

    public event EventHandler<UiEventArgs>? SelectedIndexChanged;

    // ------------------------------------------------------------ data binding (WinForms DataSource)

    private ListSource? _source;
    private List<object?> _data = new();
    private string? _displayMember, _valueMember;

    /// <summary>A list of objects (List, ObservableCollection, BindingList, DataTable); Items shows DisplayMember of each.</summary>
    public object? DataSource
    {
        get => _source?.Source;
        set
        {
            _source?.Dispose();
            _source = value == null ? null : new ListSource(value, () => UiDispatcher.Run(Refill));
            Refill();
        }
    }

    /// <summary>Property shown in the list (null = ToString()).</summary>
    public string? DisplayMember { get => _displayMember; set { _displayMember = value; Refill(); } }

    /// <summary>Property used as SelectedValue.</summary>
    public string? ValueMember { get => _valueMember; set => _valueMember = value; }

    /// <summary>The selected object of the DataSource (null without one).</summary>
    public object? SelectedDataItem { get { int i = SelectedIndex; return _source != null && i >= 0 && i < _data.Count ? _data[i] : null; } }

    /// <summary>ValueMember of the selected object; setting selects the first object with that value.</summary>
    public object? SelectedValue
    {
        get => _source == null ? SelectedItem : ListSource.Member(SelectedDataItem, _valueMember);
        set
        {
            if (_source == null) { SelectedItem = value?.ToString(); return; }
            SelectedIndex = _data.FindIndex(o => Equals(ListSource.Member(o, _valueMember), value));
        }
    }

    private void Refill()
    {
        if (_source == null) return;
        var keep = SelectedDataItem;
        _data = _source.Items();
        _items.Reset(_data.Select(o => ListSource.Text(o, _displayMember)));
        int i = keep == null ? -1 : _data.IndexOf(keep);
        if (i != SelectedIndex) SelectedIndex = i;
    }

    private protected override void OnDefaultsLoaded() { if (_source == null) _items.Load(JsonRead.Strings(GetJson("items"))); }

    private protected override void OnChangedByCode(string name)
    {
        if (name == "selectedIndex") Form?.RaiseFromCode(this, "SelectedIndexChanged");
    }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return;
        if (data.TryGetProperty("index", out var i) && i.TryGetInt32(out int idx)) SetFromPage("selectedIndex", JsonValue.Create(idx));
        if (data.TryGetProperty("indices", out var all)) SetFromPage("selectedIndices", JsonNode.Parse(all.GetRawText()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "SelectedIndexChanged") SelectedIndexChanged?.Invoke(this, e);
        else RaiseOther(evt, e);
    }

    private protected virtual void RaiseOther(string evt, UiEventArgs e) { }
}

// ---------------------------------------------------------------------- containers

/// <summary>A titled frame around other controls (<see cref="Control.Text"/> is the title).</summary>
public class GroupBox : Control
{
    public GroupBox(string id) : base(id) { }
    public override string TypeName => "GroupBox";
    public event EventHandler<UiEventArgs>? Click;
    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "Click") Click?.Invoke(this, e); }
}

/// <summary>Pages with tabs. Children are <see cref="TabPage"/>s.</summary>
public class TabControl : Control
{
    /// <summary>Animation when another page is shown: "none" (default), "fade", "slide", "drill".</summary>
    public string Transition { get => GetString("transition", "none"); set => Set("transition", value); }

    public TabControl(string id) : base(id) { }
    public override string TypeName => "TabControl";

    public int SelectedIndex { get => (int)GetDouble("selectedIndex", 0); set => Set("selectedIndex", Math.Max(0, value)); }

    /// <summary>The pages, in order.</summary>
    public IReadOnlyList<TabPage> TabPages => Form?.Controls.Values.OfType<TabPage>().Where(p => p.ParentId == Id).OrderBy(p => p.Order).ToList() ?? new List<TabPage>();

    public TabPage? SelectedTab
    {
        get { var pages = TabPages; int i = SelectedIndex; return i >= 0 && i < pages.Count ? pages[i] : null; }
        set { if (value != null) { int i = TabPages.ToList().IndexOf(value); if (i >= 0) SelectedIndex = i; } }
    }

    public event EventHandler<UiEventArgs>? SelectedIndexChanged;

    private protected override void OnChangedByCode(string name)
    {
        if (name == "selectedIndex") Form?.RaiseFromCode(this, "SelectedIndexChanged");
    }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("index", out var i) && i.TryGetInt32(out int idx))
            SetFromPage("selectedIndex", JsonValue.Create(idx));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "SelectedIndexChanged") SelectedIndexChanged?.Invoke(this, e); }
}

/// <summary>One page of a <see cref="TabControl"/>; <see cref="Control.Text"/> is the tab's title.</summary>
public class TabPage : Control
{
    public TabPage(string id) : base(id) { }
    public override string TypeName => "TabPage";

    /// <summary>Position among its TabControl's pages (from the schema).</summary>
    public int Order { get; internal set; }

    /// <summary>The page became the selected one.</summary>
    public event EventHandler<UiEventArgs>? Enter;

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "Enter") Enter?.Invoke(this, e); }
}

// ---------------------------------------------------------------------- text

/// <summary>Text that looks and acts like a link (no navigation: handle LinkClicked).</summary>
public class LinkLabel : Control
{
    public LinkLabel(string id) : base(id) { }
    public override string TypeName => "LinkLabel";
    public event EventHandler<UiEventArgs>? LinkClicked;
    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "LinkClicked") LinkClicked?.Invoke(this, e); }
}

// ---------------------------------------------------------------------- input

/// <summary>One choice of a group (same parent container, or the same <see cref="Group"/> name).</summary>
public class RadioButton : Control
{
    public RadioButton(string id) : base(id) { }
    public override string TypeName => "RadioButton";

    public bool Checked { get => GetBool("checked"); set => Set("checked", value); }

    /// <summary>Group name; empty = all radio buttons in the same container form one group.</summary>
    public string Group { get => GetString("group"); set => Set("group", value); }

    internal string GroupKey => Group.Length > 0 ? "g:" + Group : "p:" + (ParentId ?? "");

    public event EventHandler<UiEventArgs>? CheckedChanged;

    private protected override void OnChangedByCode(string name)
    {
        if (name != "checked") return;
        if (Checked && Form != null)
            foreach (var other in Form.Controls.Values.OfType<RadioButton>())
                if (other != this && other.Checked && other.GroupKey == GroupKey)
                    other.Checked = false;   // raises its own CheckedChanged, like WinForms
        Form?.RaiseFromCode(this, "CheckedChanged");
    }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("checked", out var c) && c.ValueKind is JsonValueKind.True or JsonValueKind.False)
            SetFromPage("checked", JsonValue.Create(c.GetBoolean()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "CheckedChanged") CheckedChanged?.Invoke(this, e); }
}

/// <summary>A drop-down list (WinForms ComboBox with DropDownList style).</summary>
public class ComboBox : ListControl
{
    public ComboBox(string id) : base(id) { }
    public override string TypeName => "ComboBox";
    public string Placeholder { get => GetString("placeholder"); set => Set("placeholder", value); }
}

/// <summary>A list of items; optionally several can be selected.</summary>
public class ListBox : ListControl
{
    public ListBox(string id) : base(id) { }
    public override string TypeName => "ListBox";

    public bool MultiSelect { get => GetBool("multiSelect"); set => Set("multiSelect", value); }

    public IReadOnlyList<int> SelectedIndices
    {
        get
        {
            var n = GetJson("selectedIndices");
            if (n is JsonArray a) return a.Select(x => x is JsonValue v && v.TryGetValue(out int i) ? i : -1).Where(i => i >= 0).ToList();
            return SelectedIndex >= 0 ? new[] { SelectedIndex } : Array.Empty<int>();
        }
        set => SetJson("selectedIndices", new JsonArray(value.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()));
    }

    public event EventHandler<UiEventArgs>? DoubleClick;

    private protected override void RaiseOther(string evt, UiEventArgs e) { if (evt == "DoubleClick") DoubleClick?.Invoke(this, e); }
}

/// <summary>A number box with up/down buttons.</summary>
public class NumericUpDown : Control
{
    public NumericUpDown(string id) : base(id) { }
    public override string TypeName => "NumericUpDown";

    public decimal Value { get => (decimal)GetDouble("value"); set => Set("value", (double)Math.Clamp(value, Minimum, Maximum)); }
    public decimal Minimum { get => (decimal)GetDouble("minimum", 0); set => Set("minimum", (double)value); }
    public decimal Maximum { get => (decimal)GetDouble("maximum", 100); set => Set("maximum", (double)value); }
    public decimal Increment { get => (decimal)GetDouble("increment", 1); set => Set("increment", (double)value); }
    public int DecimalPlaces { get => (int)GetDouble("decimals"); set => Set("decimals", value); }

    public event EventHandler<UiEventArgs>? ValueChanged;

    private protected override void OnChangedByCode(string name) { if (name == "value") Form?.RaiseFromCode(this, "ValueChanged"); }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number)
            SetFromPage("value", JsonValue.Create(v.GetDouble()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "ValueChanged") ValueChanged?.Invoke(this, e); }
}

/// <summary>A slider (WinForms TrackBar).</summary>
public class TrackBar : Control
{
    public TrackBar(string id) : base(id) { }
    public override string TypeName => "TrackBar";

    public int Value { get => (int)GetDouble("value"); set => Set("value", Math.Clamp(value, Minimum, Maximum)); }
    public int Minimum { get => (int)GetDouble("minimum", 0); set => Set("minimum", value); }
    public int Maximum { get => (int)GetDouble("maximum", 10); set => Set("maximum", value); }
    public int Step { get => (int)GetDouble("step", 1); set => Set("step", value); }

    public event EventHandler<UiEventArgs>? ValueChanged;

    private protected override void OnChangedByCode(string name) { if (name == "value") Form?.RaiseFromCode(this, "ValueChanged"); }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number)
            SetFromPage("value", JsonValue.Create(v.GetDouble()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "ValueChanged") ValueChanged?.Invoke(this, e); }
}

/// <summary>Date and/or time input. Format: "date" (default), "time", "datetime".</summary>
public class DateTimePicker : Control
{
    public DateTimePicker(string id) : base(id) { }
    public override string TypeName => "DateTimePicker";

    public string Format { get => GetString("format", "date"); set => Set("format", value); }

    /// <summary>The chosen value; null when the box is empty.</summary>
    public DateTime? Value
    {
        get => DateTime.TryParse(GetString("value"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d) ? d : null;
        set => Set("value", value == null ? null : ToText(value.Value));
    }

    public DateTime? MinDate { get => Parse(GetString("minDate")); set => Set("minDate", value == null ? null : ToText(value.Value)); }
    public DateTime? MaxDate { get => Parse(GetString("maxDate")); set => Set("maxDate", value == null ? null : ToText(value.Value)); }

    public event EventHandler<UiEventArgs>? ValueChanged;

    private string ToText(DateTime d) => Format switch
    {
        "time" => d.ToString("HH:mm", CultureInfo.InvariantCulture),
        "datetime" => d.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture),
        _ => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
    };

    private static DateTime? Parse(string s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d) ? d : null;

    private protected override void OnChangedByCode(string name) { if (name == "value") Form?.RaiseFromCode(this, "ValueChanged"); }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String)
            SetFromPage("value", JsonValue.Create(v.GetString()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "ValueChanged") ValueChanged?.Invoke(this, e); }
}

// ---------------------------------------------------------------------- display

public class ProgressBar : Control
{
    public ProgressBar(string id) : base(id) { }
    public override string TypeName => "ProgressBar";

    public int Value { get => (int)GetDouble("value"); set => Set("value", Math.Clamp(value, Minimum, Maximum)); }
    public int Minimum { get => (int)GetDouble("minimum", 0); set => Set("minimum", value); }
    public int Maximum { get => (int)GetDouble("maximum", 100); set => Set("maximum", value); }

    /// <summary>Moving bar for work of unknown length (WinForms ProgressBarStyle.Marquee).</summary>
    public bool Marquee { get => GetBool("marquee"); set => Set("marquee", value); }

    public int Step { get; set; } = 10;

    public void PerformStep() => Value = Math.Min(Maximum, Value + Step);

    public void Increment(int value) => Value = Math.Clamp(Value + value, Minimum, Maximum);

    internal override void RaiseEvent(string evt, UiEventArgs e) { }
}

/// <summary>An image. SizeMode: "zoom" (fit, default), "stretch", "cover", "center", "normal".</summary>
public class PictureBox : Control
{
    public PictureBox(string id) : base(id) { }
    public override string TypeName => "PictureBox";

    /// <summary>Path relative to the app folder (copy it to the output), or an https:// / data: URL.</summary>
    public string Image { get => GetString("image"); set => Set("image", value); }

    public string SizeMode { get => GetString("sizeMode", "zoom"); set => Set("sizeMode", value); }

    /// <summary>Shows image bytes (PNG, JPEG, GIF, WebP, SVG).</summary>
    public void SetImage(byte[] data, string mimeType = "image/png") => Image = "data:" + mimeType + ";base64," + Convert.ToBase64String(data);

    public event EventHandler<UiEventArgs>? Click;
    public event EventHandler<UiEventArgs>? DoubleClick;

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "Click") Click?.Invoke(this, e);
        else if (evt == "DoubleClick") DoubleClick?.Invoke(this, e);
    }
}

/// <summary>A read-only table: columns from the schema (or code), rows from code.</summary>
public class DataGrid : Control
{
    public DataGrid(string id) : base(id)
    {
        Rows = new DataGridRowCollection(this);
    }

    public override string TypeName => "DataGrid";

    public DataGridRowCollection Rows { get; }

    /// <summary>Column headers. Setting replaces the columns (and keeps the rows).</summary>
    public IReadOnlyList<string> Columns
    {
        get => (GetJson("columns") as JsonArray)?.Select(c => c is JsonObject o ? (string?)o["header"] ?? (string?)o["name"] ?? "" : c?.GetValue<string>() ?? "").ToList() ?? new List<string>();
        set => SetJson("columns", new JsonArray(value.Select(h => (JsonNode?)new JsonObject { ["header"] = h }).ToArray()));
    }

    public bool MultiSelect { get => GetBool("multiSelect"); set => Set("multiSelect", value); }

    /// <summary>Selected row indexes (first = current row).</summary>
    public IReadOnlyList<int> SelectedRows => (GetJson("selected") as JsonArray)?.Select(x => x is JsonValue v && v.TryGetValue(out int i) ? i : -1).Where(i => i >= 0).ToList() ?? new List<int>();

    public int SelectedIndex => SelectedRows.Count > 0 ? SelectedRows[0] : -1;

    public event EventHandler<UiEventArgs>? SelectionChanged;
    public event EventHandler<DataGridCellEventArgs>? CellDoubleClick;

    /// <summary>After the user edited a cell ("readOnly": false). With a DataSource the object's property is already updated.</summary>
    public event EventHandler<DataGridCellEventArgs>? CellValueChanged;

    /// <summary>False: cells can be edited (double-click, F2; check boxes with one click). Default true.</summary>
    public bool ReadOnly { get => GetBool("readOnly", true); set => Set("readOnly", value); }

    // Many Rows.Add calls in one handler send the rows once.
    private bool _rowsPending;

    internal void RowsChanged()
    {
        if (Form?.IsReady != true) { SetJson("rows", Rows.ToJson()); return; }
        if (_rowsPending) return;
        _rowsPending = true;
        UiDispatcher.Post(() => { if (_rowsPending) { _rowsPending = false; SetJson("rows", Rows.ToJson()); } });
    }

    private protected override void FlushPending(string changing)
    {
        if (!_rowsPending || changing == "rows") return;
        _rowsPending = false;
        SetJson("rows", Rows.ToJson());
    }

    // ------------------------------------------------------------ data binding

    private ListSource? _source;
    private List<object?> _data = new();
    private List<string> _members = new();

    /// <summary>Make columns from the objects' properties when DataSource is set (default true).</summary>
    public bool AutoGenerateColumns { get; set; } = true;

    /// <summary>
    /// Objects as rows (List, ObservableCollection, BindingList, DataTable). Columns come from their public
    /// properties, or from schema columns with "property". The grid follows collection and item changes.
    /// </summary>
    public object? DataSource
    {
        get => _source?.Source;
        set
        {
            bool wasBound = _source != null;
            _source?.Dispose();
            _source = value == null ? null : new ListSource(value, () => UiDispatcher.Run(FillFromSource));
            _members = new List<string>();
            if (value == null && wasBound) { _data = new(); Rows.Clear(); }   // unbinding empties the grid (WinForms)
            if (value != null)
            {
                var cols = GetJson("columns") as JsonArray;
                var named = cols?.OfType<JsonObject>().Select(c => (string?)c["property"]).ToList();
                if (named != null && named.Count > 0 && named.All(n => n != null)) _members = named!;
                else if (AutoGenerateColumns)
                {
                    var props = MemberNames(value);
                    _members = props;
                    Columns = props;
                }
            }
            FillFromSource();
        }
    }

    /// <summary>The object behind the current row (DataSource set).</summary>
    public object? SelectedDataItem { get { int i = SelectedIndex; return i >= 0 && i < _data.Count ? _data[i] : null; } }

    private static List<string> MemberNames(object source)
    {
        if (source is System.Data.DataTable t) return t.Columns.Cast<System.Data.DataColumn>().Select(c => c.ColumnName).ToList();
        var type = source.GetType();
        var item = type.IsArray ? type.GetElementType()
            : type.GetInterfaces().Concat(new[] { type }).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];
        if (item == null || item == typeof(object))
            item = ((System.Collections.IEnumerable)source).Cast<object?>().FirstOrDefault(o => o != null)?.GetType();
        if (item == null) return new List<string>();
        if (item == typeof(string) || item.IsPrimitive) return new List<string> { "" };
        return item.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0).Select(p => p.Name).ToList();
    }

    private void FillFromSource()
    {
        if (_source == null) return;
        _data = _source.Items();
        Rows.Reset(_data.Select(o => _members.Select(m => m.Length == 0 ? o : ListSource.Member(o, m)).ToArray()));
    }

    private protected override void OnDefaultsLoaded() { if (_source == null) Rows.Load(GetJson("rows") as JsonArray); }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("selected", out var s))
            SetFromPage("selected", JsonNode.Parse(s.GetRawText()));
        if (evt == "CellValueChanged" && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("row", out var r) && data.TryGetProperty("col", out var c)
            && r.TryGetInt32(out int row) && c.TryGetInt32(out int col) && row >= 0 && row < Rows.Count && data.TryGetProperty("value", out var v))
        {
            object? value = v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, JsonValueKind.Number => v.GetDouble(), JsonValueKind.String => v.GetString(), _ => null };
            Rows.SetQuiet(row, col, value);
            SetFromPage("rows", Rows.ToJson());
            // Bound: write it to the object (converted to the property's type; a bad value leaves the object as it was).
            if (_source != null && row < _data.Count && col < _members.Count && _members[col].Length > 0 && _data[row] is { } item)
            {
                var prop = item.GetType().GetProperty(_members[col]);
                if (prop?.CanWrite == true)
                    try { prop.SetValue(item, Binding.Convert(value, prop.PropertyType)); } catch (Exception) { }
                else if (item is System.Data.DataRowView drv)
                    try { drv[_members[col]] = value ?? DBNull.Value; } catch (Exception) { }
            }
        }
    }

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "SelectionChanged") SelectionChanged?.Invoke(this, e);
        else if (evt == "CellDoubleClick" && e is DataGridCellEventArgs c) CellDoubleClick?.Invoke(this, c);
        else if (evt == "CellValueChanged" && e is DataGridCellEventArgs v) CellValueChanged?.Invoke(this, v);
    }
}

public sealed class DataGridRowCollection
{
    private readonly DataGrid _grid;
    private readonly List<object?[]> _rows = new();

    internal DataGridRowCollection(DataGrid grid) => _grid = grid;

    public int Count => _rows.Count;

    public object?[] this[int index] => (object?[])_rows[index].Clone();

    /// <summary>Adds a row; values are shown with ToString() (bool as a check mark). Returns its index.</summary>
    public int Add(params object?[] values) { _rows.Add(values); _grid.RowsChanged(); return _rows.Count - 1; }

    public void AddRange(IEnumerable<object?[]> rows) { _rows.AddRange(rows); _grid.RowsChanged(); }

    public void Insert(int index, params object?[] values) { _rows.Insert(index, values); _grid.RowsChanged(); }

    public void RemoveAt(int index) { _rows.RemoveAt(index); _grid.RowsChanged(); }

    public void Clear() { _rows.Clear(); _grid.RowsChanged(); }

    internal void Reset(IEnumerable<object?[]> rows) { _rows.Clear(); _rows.AddRange(rows); _grid.RowsChanged(); }

    /// <summary>A cell the page already shows (user edit): no message back.</summary>
    internal void SetQuiet(int row, int column, object? value)
    {
        var r = _rows[row];
        if (column >= r.Length) Array.Resize(ref r, column + 1);
        r[column] = value;
        _rows[row] = r;
    }

    /// <summary>Replaces one cell.</summary>
    public void SetCell(int row, int column, object? value)
    {
        var r = _rows[row];
        if (column >= r.Length) Array.Resize(ref r, column + 1);
        r[column] = value;
        _rows[row] = r;
        _grid.RowsChanged();
    }

    internal void Load(JsonArray? rows)
    {
        _rows.Clear();
        if (rows == null) return;
        foreach (var r in rows)
            _rows.Add(r is JsonArray a ? a.Select(Cell).ToArray() : new object?[] { r?.ToString() });
    }

    private static object? Cell(JsonNode? n) => n switch
    {
        JsonValue v when v.TryGetValue(out bool b) => b,
        JsonValue v when v.TryGetValue(out double d) => d,
        JsonValue v when v.TryGetValue(out string? s) => s,
        _ => n?.ToJsonString(),
    };

    internal JsonArray ToJson() => new(_rows.Select(r => (JsonNode?)new JsonArray(r.Select(ToCell).ToArray())).ToArray());

    private static JsonNode? ToCell(object? v) => v switch
    {
        null => null,
        bool b => JsonValue.Create(b),
        int or long or short or byte or float or double or decimal => JsonValue.Create(Convert.ToDouble(v, CultureInfo.InvariantCulture)),
        DateTime d => JsonValue.Create(d.ToString("g", CultureInfo.CurrentCulture)),
        IFormattable f => JsonValue.Create(f.ToString(null, CultureInfo.CurrentCulture)),
        _ => JsonValue.Create(v.ToString()),
    };
}

// ---------------------------------------------------------------------- menus

/// <summary>The form's menu bar; children are <see cref="MenuItem"/>s. Docks to the top.</summary>
public class MenuStrip : Control
{
    public MenuStrip(string id) : base(id) { }
    public override string TypeName => "MenuStrip";
    internal override void RaiseEvent(string evt, UiEventArgs e) { }
}

/// <summary>A menu command or submenu. Shortcut like "Ctrl+S" also works while the menu is closed.</summary>
public class MenuItem : Control
{
    public MenuItem(string id) : base(id) { }
    public override string TypeName => "MenuItem";

    public string Shortcut { get => GetString("shortcut"); set => Set("shortcut", value); }
    public bool Checked { get => GetBool("checked"); set => Set("checked", value); }

    public event EventHandler<UiEventArgs>? Click;

    public void PerformClick() => Form?.RaiseFromCode(this, "Click");

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "Click") Click?.Invoke(this, e); }
}

public class MenuSeparator : Control
{
    public MenuSeparator(string id) : base(id) { }
    public override string TypeName => "MenuSeparator";
    internal override void RaiseEvent(string evt, UiEventArgs e) { }
}

// ---------------------------------------------------------------------- components

/// <summary>Raises Tick every <see cref="Interval"/> ms on the UI thread while enabled.</summary>
public class Timer : Control
{
    private System.Threading.Timer? _timer;
    private bool _shown;
    private int _pending;

    public Timer(string id) : base(id) { }
    public override string TypeName => "Timer";

    public int Interval { get => Math.Max(1, (int)GetDouble("interval", 100)); set => Set("interval", Math.Max(1, value)); }

    /// <summary>Running (WinForms Timer.Enabled; false unless the schema says "enabled": true).</summary>
    public new bool Enabled { get => GetBool("enabled", false); set => Set("enabled", value); }

    public void Start() => Enabled = true;

    public void Stop() => Enabled = false;

    public event EventHandler<UiEventArgs>? Tick;

    private protected override void OnChangedByCode(string name)
    {
        if (name is "enabled" or "interval") Apply();
    }

    internal override void OnShown() { _shown = true; Apply(); }

    internal override void OnFormClosed() { _shown = false; Apply(); }

    private void Apply()
    {
        _timer?.Dispose();
        _timer = null;
        if (!_shown || !Enabled) return;
        int ms = Interval;
        _timer = new System.Threading.Timer(_ =>
        {
            // Ticks never pile up: a slow handler skips the ones in between.
            if (Interlocked.Exchange(ref _pending, 1) == 1) return;
            UiDispatcher.Post(() =>
            {
                Interlocked.Exchange(ref _pending, 0);
                if (_shown && Enabled) Form?.RaiseFromCode(this, "Tick");
            });
        }, null, ms, ms);
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "Tick") Tick?.Invoke(this, e); }
}
