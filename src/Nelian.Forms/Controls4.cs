using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nelian.Forms;

// ====================================================================== TreeView

/// <summary>A node of a <see cref="TreeView"/>. Changes reach the page; <see cref="Tag"/> stays in C#.</summary>
public sealed class TreeNode
{
    private string _text;
    private string? _icon, _name;
    private bool _expanded;

    public TreeNode(string text = "") : this(text, null) { }

    public TreeNode(string text, string? icon)
    {
        _text = text ?? "";
        _icon = icon;
        Nodes = new TreeNodeCollection(this, null);
    }

    internal TreeView? View { get; set; }
    internal TreeNode? ParentNode { get; set; }

    public string Text { get => _text; set { _text = value ?? ""; View?.NodesChanged(); } }

    /// <summary>A Segoe Fluent glyph ("\uE8B7") or an image path / URL.</summary>
    public string? Icon { get => _icon; set { _icon = value; View?.NodesChanged(); } }

    /// <summary>Key for <see cref="TreeNodeCollection.Find"/>.</summary>
    public string? Name { get => _name; set { _name = value; View?.NodesChanged(); } }

    /// <summary>Your own data; never sent to the page.</summary>
    public object? Tag { get; set; }

    public TreeNodeCollection Nodes { get; }

    public TreeNode? Parent => ParentNode;
    public TreeView? TreeView => View;
    public bool IsExpanded => _expanded;
    public bool IsSelected => View != null && ReferenceEquals(View.SelectedNode, this);
    public int Level => ParentNode == null ? 0 : ParentNode.Level + 1;
    public int Index => (ParentNode?.Nodes ?? View?.Nodes)?.IndexOf(this) ?? -1;

    /// <summary>Texts from the root, joined with the view's PathSeparator ("\").</summary>
    public string FullPath => ParentNode == null ? Text : ParentNode.FullPath + (View?.PathSeparator ?? "\\") + Text;

    public void Expand() { if (!_expanded) { _expanded = true; View?.NodesChanged(); } }
    public void Collapse() { if (_expanded) { _expanded = false; View?.NodesChanged(); } }
    public void Toggle() { if (_expanded) Collapse(); else Expand(); }

    public void ExpandAll()
    {
        View?.BeginUpdate();
        try { _expanded = true; foreach (var n in Nodes) n.ExpandAll(); }
        finally { View?.EndUpdate(); }
    }

    /// <summary>Expands the parents so the node can be seen.</summary>
    public void EnsureVisible()
    {
        View?.BeginUpdate();
        try { for (var p = ParentNode; p != null; p = p.ParentNode) p._expanded = true; }
        finally { View?.EndUpdate(); }
    }

    public void Remove() => (ParentNode?.Nodes ?? View?.Nodes)?.Remove(this);

    internal void SetExpandedQuiet(bool v) => _expanded = v;

    internal int[] Path()
    {
        var list = new List<int>();
        for (var n = this; n != null; n = n.ParentNode) list.Insert(0, n.Index);
        return list.ToArray();
    }

    internal JsonObject ToJson()
    {
        var o = new JsonObject { ["text"] = _text };
        if (_icon != null) o["icon"] = _icon;
        if (_name != null) o["name"] = _name;
        if (_expanded) o["expanded"] = true;
        if (Nodes.Count > 0) o["children"] = new JsonArray(Nodes.Select(n => (JsonNode?)n.ToJson()).ToArray());
        return o;
    }

    internal static TreeNode FromJson(JsonNode? n)
    {
        if (n is JsonValue v) return new TreeNode(v.TryGetValue(out string? s) ? s : v.ToJsonString());
        var o = n as JsonObject;
        var node = new TreeNode((string?)o?["text"] ?? "", (string?)o?["icon"]) { _name = (string?)o?["name"], _expanded = o?["expanded"] is JsonValue e && e.TryGetValue(out bool b) && b };
        if (o?["children"] is JsonArray kids)
            foreach (var k in kids) node.Nodes.AddQuiet(FromJson(k));
        return node;
    }

    internal void Attach(TreeView? view)
    {
        View = view;
        foreach (var n in Nodes) n.Attach(view);
    }
}

/// <summary>Child nodes of a node, or the root nodes of a <see cref="TreeView"/>.</summary>
public sealed class TreeNodeCollection : Collection<TreeNode>
{
    private readonly TreeNode? _owner;
    private readonly TreeView? _view;

    internal TreeNodeCollection(TreeNode? owner, TreeView? view) { _owner = owner; _view = view; }

    private TreeView? View => _view ?? _owner?.View;

    public TreeNode Add(string text, string? icon = null)
    {
        var n = new TreeNode(text, icon);
        Add(n);
        return n;
    }

    public void AddRange(IEnumerable<TreeNode> nodes)
    {
        View?.BeginUpdate();
        try { foreach (var n in nodes) Add(n); }
        finally { View?.EndUpdate(); }
    }

    /// <summary>Nodes whose <see cref="TreeNode.Name"/> is key; searchAllChildren looks at every level.</summary>
    public TreeNode[] Find(string key, bool searchAllChildren)
    {
        var found = new List<TreeNode>();
        void Walk(IEnumerable<TreeNode> list)
        {
            foreach (var n in list)
            {
                if (string.Equals(n.Name, key, StringComparison.OrdinalIgnoreCase)) found.Add(n);
                if (searchAllChildren) Walk(n.Nodes);
            }
        }
        Walk(this);
        return found.ToArray();
    }

    internal void AddQuiet(TreeNode n) { n.ParentNode = _owner; n.Attach(View); base.InsertItem(Count, n); }

    internal void ClearQuiet() => base.ClearItems();

    protected override void InsertItem(int index, TreeNode item)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.Remove();   // a node lives in one place
        item.ParentNode = _owner;
        item.Attach(View);
        base.InsertItem(index, item);
        View?.NodesChanged();
    }

    protected override void SetItem(int index, TreeNode item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Detach(this[index]);
        item.ParentNode = _owner;
        item.Attach(View);
        base.SetItem(index, item);
        View?.NodesChanged();
    }

    protected override void RemoveItem(int index)
    {
        var view = View;
        Detach(this[index]);
        base.RemoveItem(index);
        view?.NodesChanged();
    }

    protected override void ClearItems()
    {
        var view = View;
        foreach (var n in this) Detach(n);
        base.ClearItems();
        view?.NodesChanged();
    }

    private static void Detach(TreeNode n)
    {
        n.View?.ForgetSelection(n);
        n.ParentNode = null;
        n.Attach(null);
    }
}

public sealed class TreeViewEventArgs : UiEventArgs
{
    internal TreeViewEventArgs(TreeView view, string evt, JsonElement data, CancellationToken token) : base(view, evt, data, token)
    {
        Node = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("path", out var p) ? view.NodeAt(JsonRead.Ints(p)) : view.SelectedNode;
    }

    /// <summary>The node the event is about (selected, double-clicked, expanded or collapsed).</summary>
    public TreeNode? Node { get; }
}

/// <summary>A hierarchy of nodes with expand/collapse, like WinForms' TreeView.</summary>
public class TreeView : Control
{
    private int _update;
    private bool _dirty, _ownedByCode;
    private TreeNode? _selected;

    public TreeView(string id) : base(id) => Nodes = new TreeNodeCollection(null, this);

    public override string TypeName => "TreeView";

    public TreeNodeCollection Nodes { get; }

    public string PathSeparator { get; set; } = "\\";

    public bool ShowLines { get => GetBool("showLines", true); set => Set("showLines", value); }
    public bool FullRowSelect { get => GetBool("fullRowSelect", true); set => Set("fullRowSelect", value); }

    public TreeNode? SelectedNode
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value)) return;
            if (value != null && value.View != this) throw new ArgumentException("The node is not in this TreeView.", nameof(value));
            _selected = value;
            value?.EnsureVisible();
            SetJson("selected", value == null ? null : Ints(value.Path()));
            Form?.RaiseFromCode(this, "AfterSelect");
        }
    }

    public event EventHandler<TreeViewEventArgs>? AfterSelect;
    public event EventHandler<TreeViewEventArgs>? NodeDoubleClick;
    public event EventHandler<TreeViewEventArgs>? AfterExpand;
    public event EventHandler<TreeViewEventArgs>? AfterCollapse;

    /// <summary>Batch many changes into one page update.</summary>
    public void BeginUpdate() => _update++;

    public void EndUpdate()
    {
        if (_update > 0 && --_update == 0 && _dirty) { _dirty = false; Push(); }
    }

    public void ExpandAll() { BeginUpdate(); try { foreach (var n in Nodes) n.ExpandAll(); } finally { EndUpdate(); } }

    public void CollapseAll()
    {
        BeginUpdate();
        try { foreach (var n in All(Nodes)) n.SetExpandedQuiet(false); _dirty = true; }
        finally { EndUpdate(); }
    }

    /// <summary>Every node, depth first.</summary>
    public IEnumerable<TreeNode> AllNodes => All(Nodes);

    private static IEnumerable<TreeNode> All(IEnumerable<TreeNode> list)
    {
        foreach (var n in list)
        {
            yield return n;
            foreach (var c in All(n.Nodes)) yield return c;
        }
    }

    internal void NodesChanged()
    {
        _ownedByCode = true;
        if (_update > 0) { _dirty = true; return; }
        Push();
    }

    private void Push()
    {
        SetJson("nodes", new JsonArray(Nodes.Select(n => (JsonNode?)n.ToJson()).ToArray()));
        // Indexes may have moved: keep the selection on the same node.
        if (_selected != null) SetJson("selected", Ints(_selected.Path()));
    }

    internal void ForgetSelection(TreeNode removed)
    {
        for (var n = _selected; n != null; n = n.ParentNode)
            if (ReferenceEquals(n, removed)) { _selected = null; SetJson("selected", null); return; }
    }

    internal TreeNode? NodeAt(int[] path)
    {
        TreeNode? node = null;
        var list = Nodes;
        foreach (int i in path)
        {
            if (i < 0 || i >= list.Count) return null;
            node = list[i];
            list = node.Nodes;
        }
        return node;
    }

    private static JsonArray Ints(int[] path) => new(path.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());

    private protected override void OnDefaultsLoaded()
    {
        // Nodes built in code (with their Tags) win over the schema's sample nodes on hot reload.
        if (_ownedByCode) return;
        Nodes.ClearQuiet();
        if (GetJson("nodes") is JsonArray a)
            foreach (var n in a) Nodes.AddQuiet(TreeNode.FromJson(n));
        _selected = GetJson("selected") is JsonArray s ? NodeAt(s.Select(x => (int)x!).ToArray()) : null;
    }

    internal override UiEventArgs? CreateArgs(string evt, JsonElement data, CancellationToken token) =>
        evt is "AfterSelect" or "NodeDoubleClick" or "AfterExpand" or "AfterCollapse" ? new TreeViewEventArgs(this, evt, data, token) : null;

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("path", out var p)) return;
        var node = NodeAt(JsonRead.Ints(p));
        if (node == null) return;
        if (evt == "AfterSelect") { _selected = node; SetFromPage("selected", JsonNode.Parse(p.GetRawText())); }
        else if (evt is "AfterExpand" or "AfterCollapse")
        {
            node.SetExpandedQuiet(evt == "AfterExpand");
            SetFromPage("nodes", new JsonArray(Nodes.Select(n => (JsonNode?)n.ToJson()).ToArray()));
        }
    }

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (e is not TreeViewEventArgs t) return;
        switch (evt)
        {
            case "AfterSelect": AfterSelect?.Invoke(this, t); break;
            case "NodeDoubleClick": NodeDoubleClick?.Invoke(this, t); break;
            case "AfterExpand": AfterExpand?.Invoke(this, t); break;
            case "AfterCollapse": AfterCollapse?.Invoke(this, t); break;
        }
    }
}

// ====================================================================== ListView

/// <summary>A column of a <see cref="ListView"/> in Details view.</summary>
public sealed class ColumnHeader
{
    private string _text;
    private int _width;
    internal ListView? View { get; set; }

    public ColumnHeader(string text = "", int width = 120) { _text = text ?? ""; _width = width; }

    public string Text { get => _text; set { _text = value ?? ""; View?.ColumnsChanged(); } }
    public int Width { get => _width; set { _width = value; View?.ColumnsChanged(); } }

    internal JsonObject ToJson() => new() { ["header"] = _text, ["width"] = _width };
}

public sealed class ColumnHeaderCollection : Collection<ColumnHeader>
{
    private readonly ListView _view;
    internal ColumnHeaderCollection(ListView view) => _view = view;

    public ColumnHeader Add(string text, int width = 120) { var c = new ColumnHeader(text, width); Add(c); return c; }

    internal void Load(JsonArray? a)
    {
        base.ClearItems();
        foreach (var c in a ?? new JsonArray())
        {
            var h = c is JsonObject o ? new ColumnHeader((string?)o["header"] ?? (string?)o["text"] ?? "", o["width"] is JsonValue w && w.TryGetValue(out double d) ? (int)d : 120)
                                      : new ColumnHeader(c?.ToString() ?? "");
            h.View = _view;
            base.InsertItem(Count, h);
        }
    }

    protected override void InsertItem(int index, ColumnHeader item) { item.View = _view; base.InsertItem(index, item); _view.ColumnsChanged(); }
    protected override void SetItem(int index, ColumnHeader item) { item.View = _view; base.SetItem(index, item); _view.ColumnsChanged(); }
    protected override void RemoveItem(int index) { base.RemoveItem(index); _view.ColumnsChanged(); }
    protected override void ClearItems() { base.ClearItems(); _view.ColumnsChanged(); }
}

/// <summary>A row/tile of a <see cref="ListView"/>: text, sub-items for the other columns, icon.</summary>
public sealed class ListViewItem
{
    private string _text;
    private string? _icon;
    internal ListView? View { get; set; }

    public ListViewItem(string text = "", string? icon = null)
    {
        _text = text ?? "";
        _icon = icon;
        SubItems = new ItemCollection(() => View?.ItemsChanged());
    }

    public ListViewItem(string[] cells, string? icon = null) : this(cells.Length > 0 ? cells[0] : "", icon) => SubItems.Load(cells.Skip(1));

    public string Text { get => _text; set { _text = value ?? ""; View?.ItemsChanged(); } }

    /// <summary>A Segoe Fluent glyph or an image path / URL.</summary>
    public string? Icon { get => _icon; set { _icon = value; View?.ItemsChanged(); } }

    /// <summary>Texts for the second, third... columns.</summary>
    public ItemCollection SubItems { get; }

    /// <summary>Your own data; never sent to the page.</summary>
    public object? Tag { get; set; }

    public int Index => View?.Items.IndexOf(this) ?? -1;
    public bool Selected => View != null && View.SelectedIndices.Contains(Index);

    internal JsonObject ToJson()
    {
        var o = new JsonObject { ["text"] = _text };
        if (SubItems.Count > 0) o["subItems"] = SubItems.ToJson();
        if (_icon != null) o["icon"] = _icon;
        return o;
    }

    internal static ListViewItem FromJson(JsonNode? n)
    {
        if (n is JsonObject o)
        {
            var item = new ListViewItem((string?)o["text"] ?? "", (string?)o["icon"]);
            item.SubItems.Load(JsonRead.Strings(o["subItems"]));
            return item;
        }
        if (n is JsonArray a) return new ListViewItem(JsonRead.Strings(a).ToArray());
        return new ListViewItem(n is JsonValue v && v.TryGetValue(out string? s) ? s : n?.ToJsonString() ?? "");
    }
}

public sealed class ListViewItemCollection : Collection<ListViewItem>
{
    private readonly ListView _view;
    internal ListViewItemCollection(ListView view) => _view = view;

    /// <summary>One row from cells: first = Text, the rest = SubItems. With an icon: Add(new ListViewItem(cells, icon)).</summary>
    public ListViewItem Add(params string[] cells) { var i = new ListViewItem(cells); Add(i); return i; }

    public void AddRange(IEnumerable<ListViewItem> items)
    {
        _view.BeginUpdate();
        try { foreach (var i in items) Add(i); }
        finally { _view.EndUpdate(); }
    }

    /// <summary>Sorts in place (e.g. on ColumnClick).</summary>
    public void Sort(Comparison<ListViewItem> comparison)
    {
        _view.BeforeChange();
        var list = this.ToList();
        list.Sort(comparison);
        base.ClearItems();
        foreach (var i in list) base.InsertItem(Count, i);
        _view.ItemsChanged();
    }

    internal void Load(JsonArray? a)
    {
        base.ClearItems();
        foreach (var n in a ?? new JsonArray()) { var i = ListViewItem.FromJson(n); i.View = _view; base.InsertItem(Count, i); }
    }

    protected override void InsertItem(int index, ListViewItem item) { ArgumentNullException.ThrowIfNull(item); _view.BeforeChange(); item.View = _view; base.InsertItem(index, item); _view.ItemsChanged(); }
    protected override void SetItem(int index, ListViewItem item) { ArgumentNullException.ThrowIfNull(item); _view.BeforeChange(); this[index].View = null; item.View = _view; base.SetItem(index, item); _view.ItemsChanged(); }
    protected override void RemoveItem(int index) { _view.BeforeChange(); this[index].View = null; base.RemoveItem(index); _view.ItemsChanged(); }
    protected override void ClearItems() { _view.BeforeChange(); foreach (var i in this) i.View = null; base.ClearItems(); _view.ItemsChanged(); }
}

public sealed class ColumnClickEventArgs : UiEventArgs
{
    internal ColumnClickEventArgs(Control sender, JsonElement data, CancellationToken token) : base(sender, "ColumnClick", data, token) =>
        Column = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("column", out var c) && c.TryGetInt32(out int i) ? i : -1;

    public int Column { get; }
}

/// <summary>Items as a details table, a list or icon tiles, like WinForms' ListView.</summary>
public class ListView : Control
{
    private int _update;
    private bool _itemsDirty, _colsDirty, _ownedByCode;
    private List<ListViewItem>? _selectedBeforeSort;

    public ListView(string id) : base(id)
    {
        Items = new ListViewItemCollection(this);
        Columns = new ColumnHeaderCollection(this);
    }

    public override string TypeName => "ListView";

    public ListViewItemCollection Items { get; }
    public ColumnHeaderCollection Columns { get; }

    /// <summary>"details", "list", "largeIcon" or "tile".</summary>
    public string View { get => GetString("view", "details"); set => Set("view", value); }

    public bool MultiSelect { get => GetBool("multiSelect"); set => Set("multiSelect", value); }
    public bool GridLines { get => GetBool("gridLines"); set => Set("gridLines", value); }

    public IReadOnlyList<int> SelectedIndices
    {
        get => (GetJson("selected") as JsonArray)?.Select(x => x is JsonValue v && v.TryGetValue(out int i) ? i : -1).Where(i => i >= 0 && i < Items.Count).ToList() ?? new List<int>();
        set
        {
            SetJson("selected", new JsonArray(value.Where(i => i >= 0 && i < Items.Count).Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()));
            Form?.RaiseFromCode(this, "SelectedIndexChanged");
        }
    }

    public IReadOnlyList<ListViewItem> SelectedItems => SelectedIndices.Select(i => Items[i]).ToList();

    /// <summary>The first selected item.</summary>
    public ListViewItem? SelectedItem
    {
        get { var s = SelectedIndices; return s.Count > 0 ? Items[s[0]] : null; }
        set => SelectedIndices = value == null ? Array.Empty<int>() : new[] { Items.IndexOf(value) };
    }

    public event EventHandler<UiEventArgs>? SelectedIndexChanged;
    /// <summary>Double-click or Enter on an item.</summary>
    public event EventHandler<UiEventArgs>? ItemActivate;
    public event EventHandler<ColumnClickEventArgs>? ColumnClick;

    public void BeginUpdate() => _update++;

    public void EndUpdate()
    {
        if (_update == 0 || --_update > 0) return;
        if (_colsDirty) { _colsDirty = false; PushColumns(); }
        if (_itemsDirty) { _itemsDirty = false; PushItems(); }
    }

    internal void ColumnsChanged()
    {
        _ownedByCode = true;
        if (_update > 0) { _colsDirty = true; return; }
        PushColumns();
    }

    /// <summary>Before the items move: remember which items are selected (selection follows items, not indexes).</summary>
    internal void BeforeChange() => _selectedBeforeSort ??= SelectedItems.ToList();

    internal void ItemsChanged()
    {
        _ownedByCode = true;
        if (_update > 0) { _itemsDirty = true; return; }
        PushItems();
    }

    private void PushColumns() => SetJson("columns", new JsonArray(Columns.Select(c => (JsonNode?)c.ToJson()).ToArray()));

    private void PushItems()
    {
        // Selection follows the items (after a sort or a removal).
        var keep = _selectedBeforeSort ?? SelectedItems.ToList();
        _selectedBeforeSort = null;
        SetJson("items", new JsonArray(Items.Select(i => (JsonNode?)i.ToJson()).ToArray()));
        var idx = keep.Select(i => Items.IndexOf(i)).Where(i => i >= 0).ToArray();
        SetJson("selected", new JsonArray(idx.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()));
    }

    private protected override void OnDefaultsLoaded()
    {
        if (_ownedByCode) return;
        Columns.Load(GetJson("columns") as JsonArray);
        Items.Load(GetJson("items") as JsonArray);
    }

    internal override UiEventArgs? CreateArgs(string evt, JsonElement data, CancellationToken token) =>
        evt == "ColumnClick" ? new ColumnClickEventArgs(this, data, token) : null;

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("selected", out var s))
            SetFromPage("selected", JsonNode.Parse(s.GetRawText()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        switch (evt)
        {
            case "SelectedIndexChanged": SelectedIndexChanged?.Invoke(this, e); break;
            case "ItemActivate": ItemActivate?.Invoke(this, e); break;
            case "ColumnClick" when e is ColumnClickEventArgs c: ColumnClick?.Invoke(this, c); break;
        }
    }
}

// ====================================================================== SplitContainer

/// <summary>
/// Two panels with a movable splitter. orientation "vertical" (default, as in WinForms) = side by side,
/// "horizontal" = one above the other. Its two children are <see cref="SplitterPanel"/>s.
/// </summary>
public class SplitContainer : Control
{
    public SplitContainer(string id) : base(id) { }
    public override string TypeName => "SplitContainer";

    public string Orientation { get => GetString("orientation", "vertical"); set => Set("orientation", value); }

    /// <summary>Size of the first panel in pixels.</summary>
    public int SplitterDistance
    {
        get => (int)GetDouble("splitterDistance", 200);
        set => Set("splitterDistance", Math.Max(0, value));
    }

    /// <summary>"none" (panels share a resize), "panel1" or "panel2" (keeps its size).</summary>
    public string FixedPanel { get => GetString("fixedPanel", "none"); set => Set("fixedPanel", value); }

    public int Panel1MinSize { get => (int)GetDouble("panel1MinSize", 25); set => Set("panel1MinSize", value); }
    public int Panel2MinSize { get => (int)GetDouble("panel2MinSize", 25); set => Set("panel2MinSize", value); }
    public bool IsSplitterFixed { get => GetBool("isSplitterFixed"); set => Set("isSplitterFixed", value); }
    public bool Panel1Collapsed { get => GetBool("panel1Collapsed"); set => Set("panel1Collapsed", value); }
    public bool Panel2Collapsed { get => GetBool("panel2Collapsed"); set => Set("panel2Collapsed", value); }

    /// <summary>After the user dragged the splitter.</summary>
    public event EventHandler<UiEventArgs>? SplitterMoved;

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("distance", out var d) && d.TryGetDouble(out double v))
            SetFromPage("splitterDistance", JsonValue.Create(Math.Round(v)));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "SplitterMoved") SplitterMoved?.Invoke(this, e); }
}

/// <summary>One side of a <see cref="SplitContainer"/>; holds controls like a Panel.</summary>
public class SplitterPanel : Control
{
    public SplitterPanel(string id) : base(id) { }
    public override string TypeName => "SplitterPanel";
    internal override void RaiseEvent(string evt, UiEventArgs e) { }
}

// ====================================================================== ToolStrip / StatusStrip

/// <summary>A tool bar (docks to the top): ToolStripButtons, separators and any small control.</summary>
public class ToolStrip : Control
{
    public ToolStrip(string id) : base(id) { }
    public override string TypeName => "ToolStrip";
    internal override void RaiseEvent(string evt, UiEventArgs e) { }
}

/// <summary>A status bar (docks to the bottom): StatusLabels, a ProgressBar...</summary>
public class StatusStrip : Control
{
    public StatusStrip(string id) : base(id) { }
    public override string TypeName => "StatusStrip";
    internal override void RaiseEvent(string evt, UiEventArgs e) { }
}

/// <summary>A tool bar button: icon and/or text; with CheckOnClick it toggles.</summary>
public class ToolStripButton : Control
{
    public ToolStripButton(string id) : base(id) { }
    public override string TypeName => "ToolStripButton";

    public string Icon { get => GetString("icon"); set => Set("icon", value); }

    /// <summary>"icon", "text" or "iconAndText".</summary>
    public string DisplayStyle { get => GetString("displayStyle", "iconAndText"); set => Set("displayStyle", value); }

    public bool Checked { get => GetBool("checked"); set => Set("checked", value); }
    public bool CheckOnClick { get => GetBool("checkOnClick"); set => Set("checkOnClick", value); }

    public event EventHandler<UiEventArgs>? Click;
    public event EventHandler<UiEventArgs>? CheckedChanged;

    /// <summary>Clicks the button from code.</summary>
    public void PerformClick() => Form?.RaiseFromCode(this, "Click");

    private protected override void OnChangedByCode(string name) { if (name == "checked") Form?.RaiseFromCode(this, "CheckedChanged"); }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("checked", out var c) && c.ValueKind is JsonValueKind.True or JsonValueKind.False)
            SetFromPage("checked", JsonValue.Create(c.GetBoolean()));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "Click") Click?.Invoke(this, e);
        else if (evt == "CheckedChanged") CheckedChanged?.Invoke(this, e);
    }
}

public class ToolStripSeparator : Control
{
    public ToolStripSeparator(string id) : base(id) { }
    public override string TypeName => "ToolStripSeparator";
    internal override void RaiseEvent(string evt, UiEventArgs e) { }
}

/// <summary>Text (and icon) in a status bar; Spring takes the free space, pushing the rest to the right.</summary>
public class StatusLabel : Control
{
    public StatusLabel(string id) : base(id) { }
    public override string TypeName => "StatusLabel";

    public string Icon { get => GetString("icon"); set => Set("icon", value); }
    public bool Spring { get => GetBool("spring"); set => Set("spring", value); }

    public event EventHandler<UiEventArgs>? Click;

    internal override void RaiseEvent(string evt, UiEventArgs e) { if (evt == "Click") Click?.Invoke(this, e); }
}
