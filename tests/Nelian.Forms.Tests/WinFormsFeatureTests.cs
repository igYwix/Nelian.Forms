using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Nelian.Forms.Tests;

/// <summary>A form with the WinForms-style controls, written the way the generator writes one.</summary>
internal sealed class GalleryForm : Form
{
    public const string Json = """
        {
          "form": "Tests.GalleryForm", "width": 600, "height": 400, "acceptButton": "btnOk", "cancelButton": "btnCancel",
          "controls": [
            { "id": "menu", "type": "MenuStrip", "children": [
              { "id": "mnuFile", "type": "MenuItem", "text": "File", "children": [
                { "id": "mnuSave", "type": "MenuItem", "text": "Save", "shortcut": "Ctrl+S" },
                { "id": "sep1", "type": "MenuSeparator" }
              ] }
            ] },
            { "id": "grp", "type": "GroupBox", "text": "Size", "children": [
              { "id": "rbSmall", "type": "RadioButton", "text": "Small", "checked": true },
              { "id": "rbLarge", "type": "RadioButton", "text": "Large" }
            ] },
            { "id": "rbOther", "type": "RadioButton", "text": "Other group" },
            { "id": "cmb", "type": "ComboBox", "items": [ "Red", "Green", "Blue" ], "selectedIndex": 1 },
            { "id": "lst", "type": "ListBox", "items": [ "a", "b" ], "multiSelect": true },
            { "id": "num", "type": "NumericUpDown", "value": 5, "minimum": 0, "maximum": 10, "decimals": 1 },
            { "id": "trk", "type": "TrackBar", "maximum": 20, "value": 3 },
            { "id": "prg", "type": "ProgressBar", "value": 40 },
            { "id": "dtp", "type": "DateTimePicker", "value": "2026-12-20" },
            { "id": "grid", "type": "DataGrid", "columns": [ { "header": "Name" }, { "header": "Age" } ], "rows": [ [ "Ada", 36 ] ] },
            { "id": "tabs", "type": "TabControl", "children": [
              { "id": "tabA", "type": "TabPage", "text": "A" },
              { "id": "tabB", "type": "TabPage", "text": "B" }
            ] },
            { "id": "tmr", "type": "Timer", "interval": 20 },
            { "id": "btnOk", "type": "Button", "text": "OK", "dialogResult": "ok" },
            { "id": "btnCancel", "type": "Button", "text": "Cancel", "dialogResult": "cancel" }
          ]
        }
        """;

    public readonly MenuStrip menu = new("menu");
    public readonly MenuItem mnuFile = new("mnuFile");
    public readonly MenuItem mnuSave = new("mnuSave");
    public readonly MenuSeparator sep1 = new("sep1");
    public readonly GroupBox grp = new("grp");
    public readonly RadioButton rbSmall = new("rbSmall");
    public readonly RadioButton rbLarge = new("rbLarge");
    public readonly RadioButton rbOther = new("rbOther");
    public readonly ComboBox cmb = new("cmb");
    public readonly ListBox lst = new("lst");
    public readonly NumericUpDown num = new("num");
    public readonly TrackBar trk = new("trk");
    public readonly ProgressBar prg = new("prg");
    public readonly DateTimePicker dtp = new("dtp");
    public readonly DataGrid grid = new("grid");
    public readonly TabControl tabs = new("tabs");
    public readonly TabPage tabA = new("tabA");
    public readonly TabPage tabB = new("tabB");
    public readonly Timer tmr = new("tmr");
    public readonly Button btnOk = new("btnOk");
    public readonly Button btnCancel = new("btnCancel");
    public readonly List<string> Calls = new();

    protected override string SchemaJson => Json;

    protected override IEnumerable<Control> DesignerControls() =>
        new Control[] { menu, mnuFile, mnuSave, sep1, grp, rbSmall, rbLarge, rbOther, cmb, lst, num, trk, prg, dtp, grid, tabs, tabA, tabB, tmr, btnOk, btnCancel };

    protected override Task? InvokeHandler(string controlId, string eventName, UiEventArgs e)
    {
        lock (Calls) Calls.Add($"{controlId}.{eventName}" + (e is DataGridCellEventArgs c ? $"({c.RowIndex},{c.ColumnIndex})" : e is KeyEventArgs k ? $"({k.Shortcut})" : ""));
        return null;
    }
}

[Collection("dispatcher")]
public class WinFormsFeatureTests
{
    public WinFormsFeatureTests() => UiDispatcher.InlineForTests = true;

    private static (GalleryForm F, FakeHost H) Start()
    {
        var f = new GalleryForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready","w":600,"h":400}""");
        return (f, h);
    }

    private static void Evt(Form f, string id, string ev, object? data = null, int cid = 1) =>
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id, ev, cid, data = data ?? new { } }));

    [Fact]
    public void SchemaValues_ReachTheTypedProperties()
    {
        var f = new GalleryForm();
        Assert.Equal(new[] { "Red", "Green", "Blue" }, f.cmb.Items);
        Assert.Equal("Green", f.cmb.SelectedItem);
        Assert.Equal(5m, f.num.Value);
        Assert.Equal(1, f.num.DecimalPlaces);
        Assert.Equal(20, f.trk.Maximum);
        Assert.Equal(new DateTime(2026, 12, 20), f.dtp.Value);
        Assert.Equal(new[] { "Name", "Age" }, f.grid.Columns);
        Assert.Equal("Ada", f.grid.Rows[0][0]);
        Assert.Equal(DialogResult.OK, f.btnOk.DialogResult);
        Assert.Equal("Ctrl+S", f.mnuSave.Shortcut);
        Assert.Equal("grp", f.rbSmall.ParentId);
        Assert.Equal(new[] { f.tabA, f.tabB }, f.tabs.TabPages);
        Assert.False(f.tmr.Enabled);
    }

    [Fact]
    public void Items_ChangesAreSentAsOneArray()
    {
        var (f, h) = Start();
        f.cmb.Items.Add("Black");
        var set = h.Of("set").Last();
        Assert.Equal("items", (string?)set["p"]);
        Assert.Equal(4, set["v"]!.AsArray().Count);
        f.lst.Items.Reset(new[] { "x", "y", "z" });
        Assert.Equal(3, h.Of("set").Last()["v"]!.AsArray().Count);
    }

    [Fact]
    public void ListSelection_FromThePage()
    {
        var (f, _) = Start();
        Evt(f, "lst", "SelectedIndexChanged", new { index = 1, indices = new[] { 0, 1 } });
        Assert.Equal(1, f.lst.SelectedIndex);
        Assert.Equal(new[] { 0, 1 }, f.lst.SelectedIndices);
        Assert.Contains("lst.SelectedIndexChanged", f.Calls);
        f.cmb.SelectedIndex = 2;
        Assert.Contains("cmb.SelectedIndexChanged", f.Calls);
    }

    [Fact]
    public void Radio_CheckingOneUnchecksItsGroupOnly()
    {
        var (f, _) = Start();
        f.rbOther.Checked = true;
        f.rbLarge.Checked = true;
        Assert.False(f.rbSmall.Checked);   // same GroupBox
        Assert.True(f.rbOther.Checked);    // another container
        Assert.Equal(2, f.Calls.Count(c => c.StartsWith("rbSmall.") || c.StartsWith("rbLarge.")));
    }

    [Fact]
    public void Numeric_Clamps_AndReadsPageValues()
    {
        var (f, _) = Start();
        f.num.Value = 99;
        Assert.Equal(10m, f.num.Value);
        Evt(f, "trk", "ValueChanged", new { value = 7 });
        Assert.Equal(7, f.trk.Value);
        f.prg.PerformStep();
        Assert.Equal(50, f.prg.Value);
    }

    [Fact]
    public void Grid_Rows_Selection_AndCellArgs()
    {
        var (f, h) = Start();
        f.grid.Rows.Add("Linus", 55, true);
        var rows = h.Of("set").Last(m => (string?)m["p"] == "rows")["v"]!.AsArray();
        Assert.Equal(2, rows.Count);
        Assert.True((bool)rows[1]![2]!);
        Evt(f, "grid", "SelectionChanged", new { selected = new[] { 1 } });
        Assert.Equal(1, f.grid.SelectedIndex);
        Evt(f, "grid", "CellDoubleClick", new { row = 1, col = 0 });
        Assert.Contains("grid.CellDoubleClick(1,0)", f.Calls);
    }

    [Fact]
    public void Tabs_SelectedTab()
    {
        var (f, _) = Start();
        f.tabs.SelectedTab = f.tabB;
        Assert.Equal(1, f.tabs.SelectedIndex);
        Assert.Contains("tabs.SelectedIndexChanged", f.Calls);
    }

    [Fact]
    public async Task Timer_TicksWhileEnabled_AndStopsOnClose()
    {
        var (f, _) = Start();
        f.tmr.Start();
        for (int i = 0; i < 100 && f.Calls.Count(c => c == "tmr.Tick") < 2; i++) await Task.Delay(10);
        Assert.True(f.Calls.Count(c => c == "tmr.Tick") >= 2);
        f.OnClosed();
        int n = f.Calls.Count(c => c == "tmr.Tick");
        await Task.Delay(80);
        Assert.Equal(n, f.Calls.Count(c => c == "tmr.Tick"));
    }

    [Fact]
    public void KeyDown_HasKeyArgs_AndListenFlagReachesThePage()
    {
        var f = new GalleryForm();
        var h = new FakeHost();
        f.Attach(h);
        string? seen = null;
        f.KeyDown += (_, e) => seen = e.Shortcut;
        var cfg = f.BeginRender();
        Assert.Contains("KeyDown", cfg["listen"]!.AsArray().Select(x => (string?)x));
        f.OnMessage("""{"t":"ready"}""");
        Evt(f, "", "KeyDown", new { key = "s", code = "KeyS", ctrl = true }, cid: 0);
        Assert.Equal("Ctrl+S", seen);
        Assert.Contains("Form.KeyDown(Ctrl+S)".Replace("Form", ""), f.Calls);
    }

    [Fact]
    public async Task MessageBox_RoundTrip()
    {
        var (f, h) = Start();
        var task = MessageBox.ShowAsync(f, "Delete?", "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        var dlg = Assert.Single(h.Of("dialog"));
        Assert.Equal("question", (string?)dlg["icon"]);
        Assert.Equal(2, dlg["buttons"]!.AsArray().Count);
        Assert.Null(dlg["escape"]);   // Yes/No: Esc does nothing, like WinForms
        f.OnMessage(JsonSerializer.Serialize(new { t = "dialogResult", cid = (int)dlg["cid"]!, value = "Yes" }));
        Assert.Equal(DialogResult.Yes, await task);
    }

    [Fact]
    public void DialogResultButton_ClosesAModalForm()
    {
        var owner = Start().F;
        var f = new GalleryForm();
        var h = new FakeHost();
        // ShowDialogAsync needs a window; emulate its state: modal + attached.
        typeof(Form).GetField("_modal", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(f, new TaskCompletionSource<DialogResult>());
        f.Attach(h, owner);
        f.BeginRender();
        f.OnMessage("""{"t":"ready"}""");
        Evt(f, "btnOk", "Click");
        Assert.Equal(DialogResult.OK, f.DialogResult);
        Assert.True(h.Closed);
        Assert.Same(owner, f.Owner);
    }
}

public class WinFormsSchemaTests
{
    private const string Code = """
        using Nelian.Forms;
        namespace Tests;
        public partial class GalleryForm
        {
            private void OnGridCell(DataGridCellEventArgs e) { }
            private void OnKey(KeyEventArgs e) { }
            private void OnTick(UiEventArgs e) { }
        }
        """;

    [Fact]
    public void AllControlTypes_GenerateAndCompile()
    {
        string schema = GalleryForm.Json.Replace("\"interval\": 20", "\"interval\": 20, \"events\": { \"Tick\": \"OnTick\" }")
            .Replace("\"rows\": [ [ \"Ada\", 36 ] ]", "\"rows\": [ [ \"Ada\", 36 ] ], \"events\": { \"CellDoubleClick\": \"OnGridCell\" }")
            .Replace("\"cancelButton\": \"btnCancel\",", "\"cancelButton\": \"btnCancel\", \"events\": { \"KeyDown\": \"OnKey\" },");
        var r = GeneratorHarness.Run(schema, Code);
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.GeneratorDiagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
        Assert.Contains("global::Nelian.Forms.Timer tmr", r.Sources[0]);
        Assert.Contains("OnGridCell((global::Nelian.Forms.DataGridCellEventArgs)e)", r.Sources[0]);
    }

    [Theory]
    [InlineData("{ \"id\": \"p\", \"type\": \"TabPage\" }", "NUI012")]                                       // TabPage outside a TabControl
    [InlineData("{ \"id\": \"t\", \"type\": \"TabControl\", \"children\": [ { \"id\": \"b\", \"type\": \"Button\" } ] }", "NUI012")]
    [InlineData("{ \"id\": \"m\", \"type\": \"MenuItem\" }", "NUI012")]
    [InlineData("{ \"id\": \"p\", \"type\": \"Panel\", \"children\": [ { \"id\": \"t\", \"type\": \"Timer\" } ] }", "NUI012")]
    [InlineData("{ \"id\": \"b\", \"type\": \"Button\", \"children\": [] }", "NUI012")]
    [InlineData("{ \"id\": \"b\", \"type\": \"Button\", \"dock\": \"middle\" }", "NUI001")]
    public void ContainerRules(string control, string id)
    {
        var r = GeneratorHarness.Run("{ \"form\": \"Tests.F\", \"controls\": [ " + control + " ] }", "namespace Tests; public partial class F { }");
        Assert.Contains(id, r.Ids);
    }

    [Fact]
    public void AcceptButton_MustBeAButton()
    {
        var r = GeneratorHarness.Run("{ \"form\": \"Tests.F\", \"acceptButton\": \"lbl\", \"controls\": [ { \"id\": \"lbl\", \"type\": \"Label\" } ] }", "namespace Tests; public partial class F { }");
        Assert.Contains("NUI013", r.Ids);
    }
}

[Collection("dispatcher")]
public class ApplicationExitTests
{
    public ApplicationExitTests()
    {
        UiDispatcher.InlineForTests = true;
        foreach (var f in Form.OpenForms) f.OnClosed();   // forms other tests left open
    }

    private static (GalleryForm F, FakeHost H) Open()
    {
        var f = new GalleryForm();
        var h = new FakeHost();
        f.Attach(h);
        return (f, h);
    }

    [Fact]
    public void Exit_ClosesEveryForm()
    {
        var (a, ha) = Open();
        var (b, hb) = Open();
        Assert.Contains(a, Application.OpenForms);
        Assert.True(Application.TryExit());
        Assert.True(ha.Closed && hb.Closed);
        foreach (var f in new[] { a, b }) f.OnClosed();
    }

    [Fact]
    public void Exit_IsCancelledByAnyClosingHandler()
    {
        var (a, ha) = Open();
        var (b, hb) = Open();
        b.Closing += (_, e) => e.Cancel = true;
        Assert.False(Application.TryExit());
        Assert.False(ha.Closed || hb.Closed);
        foreach (var f in new[] { a, b }) f.OnClosed();
    }
}
