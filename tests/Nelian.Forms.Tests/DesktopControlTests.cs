using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Nelian.Forms.Tests;

/// <summary>TreeView, ListView, SplitContainer, ToolStrip, StatusStrip (0.4).</summary>
internal sealed class ExplorerForm : Form
{
    public const string Json = """
        {
          "form": "Tests.ExplorerForm", "width": 800, "height": 500,
          "controls": [
            { "id": "tools", "type": "ToolStrip", "children": [
              { "id": "tbNew", "type": "ToolStripButton", "text": "New", "icon": "\uE710" },
              { "id": "tbSep", "type": "ToolStripSeparator" },
              { "id": "tbPin", "type": "ToolStripButton", "text": "Pin", "checkOnClick": true }
            ] },
            { "id": "status", "type": "StatusStrip", "children": [
              { "id": "lblState", "type": "StatusLabel", "text": "Ready", "spring": true }
            ] },
            { "id": "split", "type": "SplitContainer", "dock": "fill", "splitterDistance": 240, "children": [
              { "id": "left", "type": "SplitterPanel", "children": [
                { "id": "tree", "type": "TreeView", "dock": "fill", "nodes": [
                  { "text": "Root", "expanded": true, "children": [ { "text": "A" }, { "text": "B", "children": [ "B1" ] } ] }
                ] }
              ] },
              { "id": "right", "type": "SplitterPanel", "children": [
                { "id": "list", "type": "ListView", "dock": "fill", "multiSelect": true,
                  "columns": [ { "header": "Name", "width": 200 }, "Size" ],
                  "items": [ { "text": "b.txt", "subItems": [ "2 KB" ] }, [ "a.txt", "1 KB" ] ] }
              ] }
            ] }
          ]
        }
        """;

    public readonly ToolStrip tools = new("tools");
    public readonly ToolStripButton tbNew = new("tbNew");
    public readonly ToolStripSeparator tbSep = new("tbSep");
    public readonly ToolStripButton tbPin = new("tbPin");
    public readonly StatusStrip status = new("status");
    public readonly StatusLabel lblState = new("lblState");
    public readonly SplitContainer split = new("split");
    public readonly SplitterPanel left = new("left");
    public readonly SplitterPanel right = new("right");
    public readonly TreeView tree = new("tree");
    public readonly ListView list = new("list");
    public readonly List<string> Calls = new();

    protected override string SchemaJson => Json;

    protected override IEnumerable<Control> DesignerControls() =>
        new Control[] { tools, tbNew, tbSep, tbPin, status, lblState, split, left, right, tree, list };

    protected override Task? InvokeHandler(string controlId, string eventName, UiEventArgs e)
    {
        lock (Calls) Calls.Add($"{controlId}.{eventName}" + (e is TreeViewEventArgs t ? $"({t.Node?.FullPath})" : e is ColumnClickEventArgs c ? $"({c.Column})" : ""));
        return null;
    }
}

[Collection("dispatcher")]
public class DesktopControlTests
{
    public DesktopControlTests() => UiDispatcher.InlineForTests = true;

    private static (ExplorerForm F, FakeHost H) Start()
    {
        var f = new ExplorerForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready","w":800,"h":500}""");
        return (f, h);
    }

    private static void Evt(Form f, string id, string ev, object? data = null) =>
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id, ev, cid = 1, data = data ?? new { } }));

    private static JsonNode? LastSet(FakeHost h, string id, string p) =>
        h.Of("set").LastOrDefault(m => (string?)m["id"] == id && (string?)m["p"] == p)?["v"];

    [Fact]
    public void TreeView_SchemaNodes_BecomeTreeNodes()
    {
        var (f, _) = Start();
        Assert.Single(f.tree.Nodes);
        var root = f.tree.Nodes[0];
        Assert.True(root.IsExpanded);
        Assert.Equal(new[] { "A", "B" }, root.Nodes.Select(n => n.Text));
        Assert.Equal("Root\\B\\B1", root.Nodes[1].Nodes[0].FullPath);
        Assert.Equal(2, root.Nodes[1].Nodes[0].Level);
    }

    [Fact]
    public void TreeView_CodeChanges_ReachThePage_InOneBatch()
    {
        var (f, h) = Start();
        int before = h.Of("set").Length;
        f.tree.BeginUpdate();
        var docs = f.tree.Nodes.Add("Docs", "\uE8B7");
        docs.Nodes.Add("readme.md").Tag = 42;
        docs.Expand();
        f.tree.EndUpdate();
        Assert.Equal(before + 1, h.Of("set").Length);
        var nodes = (JsonArray)LastSet(h, "tree", "nodes")!;
        Assert.Equal("Docs", (string?)nodes[1]!["text"]);
        Assert.Equal("readme.md", (string?)nodes[1]!["children"]![0]!["text"]);
        Assert.Equal(42, docs.Nodes[0].Tag);   // Tag stays in C#
        Assert.Null(nodes[1]!["children"]![0]!["tag"]);
    }

    [Fact]
    public void TreeView_PageSelectionAndExpansion_UpdateNodes_AndRaiseWithTheNode()
    {
        var (f, _) = Start();
        Evt(f, "tree", "AfterExpand", new { path = new[] { 0, 1 } });
        Assert.True(f.tree.Nodes[0].Nodes[1].IsExpanded);
        Evt(f, "tree", "AfterSelect", new { path = new[] { 0, 1, 0 } });
        Assert.Equal("B1", f.tree.SelectedNode?.Text);
        Evt(f, "tree", "NodeDoubleClick", new { path = new[] { 0, 0 } });
        Assert.Equal(new[] { "tree.AfterExpand(Root\\B)", "tree.AfterSelect(Root\\B\\B1)", "tree.NodeDoubleClick(Root\\A)" }, f.Calls.Where(c => !c.StartsWith(".")));
    }

    [Fact]
    public void TreeView_SelectingInCode_ExpandsParents_AndRaisesAfterSelect()
    {
        var (f, h) = Start();
        var b1 = f.tree.Nodes[0].Nodes[1].Nodes[0];
        f.tree.SelectedNode = b1;
        Assert.True(f.tree.Nodes[0].Nodes[1].IsExpanded);
        Assert.Equal("[0,1,0]", LastSet(h, "tree", "selected")!.ToJsonString());
        Assert.Contains("tree.AfterSelect(Root\\B\\B1)", f.Calls);

        // Removing the selected node's parent clears the selection.
        f.tree.Nodes[0].Nodes.RemoveAt(1);
        Assert.Null(f.tree.SelectedNode);
        Assert.Single(f.tree.Nodes[0].Nodes);
    }

    [Fact]
    public void TreeView_Find_SearchesByName()
    {
        var (f, _) = Start();
        f.tree.Nodes[0].Nodes[0].Name = "a";
        Assert.Single(f.tree.Nodes.Find("a", true));
        Assert.Empty(f.tree.Nodes.Find("a", false));
    }

    [Fact]
    public void ListView_SchemaItemsAndColumns()
    {
        var (f, _) = Start();
        Assert.Equal(new[] { "Name", "Size" }, f.list.Columns.Select(c => c.Text));
        Assert.Equal(200, f.list.Columns[0].Width);
        Assert.Equal(new[] { "b.txt", "a.txt" }, f.list.Items.Select(i => i.Text));
        Assert.Equal("1 KB", f.list.Items[1].SubItems[0]);
        Assert.Equal("details", f.list.View);
    }

    [Fact]
    public void ListView_Sort_KeepsTheSelectionOnTheSameItems()
    {
        var (f, h) = Start();
        Evt(f, "list", "SelectedIndexChanged", new { selected = new[] { 0 } });   // b.txt
        Assert.Equal("b.txt", f.list.SelectedItem?.Text);
        f.list.Items.Sort((a, b) => string.Compare(a.Text, b.Text, StringComparison.Ordinal));
        Assert.Equal(new[] { "a.txt", "b.txt" }, f.list.Items.Select(i => i.Text));
        Assert.Equal("[1]", LastSet(h, "list", "selected")!.ToJsonString());
        Assert.Equal("b.txt", f.list.SelectedItem?.Text);
    }

    [Fact]
    public void ListView_Events()
    {
        var (f, h) = Start();
        Evt(f, "list", "ColumnClick", new { column = 1 });
        Evt(f, "list", "ItemActivate", new { selected = new[] { 1 } });
        Assert.Equal(new[] { "list.ColumnClick(1)", "list.ItemActivate" }, f.Calls.Where(c => !c.StartsWith(".")));
        f.list.Items.Add("c.txt", "3 KB").Tag = "x";
        var items = (JsonArray)LastSet(h, "list", "items")!;
        Assert.Equal("3 KB", (string?)items[2]!["subItems"]![0]);
    }

    [Fact]
    public void SplitContainer_SplitterMoved_UpdatesDistance()
    {
        var (f, _) = Start();
        Assert.Equal(240, f.split.SplitterDistance);
        Evt(f, "split", "SplitterMoved", new { distance = 300.4 });
        Assert.Equal(300, f.split.SplitterDistance);
        Assert.Contains("split.SplitterMoved", f.Calls);
    }

    [Fact]
    public void ToolStripButton_CheckOnClick_FromPage()
    {
        var (f, _) = Start();
        Evt(f, "tbPin", "CheckedChanged", new { @checked = true });
        Assert.True(f.tbPin.Checked);
        f.tbNew.PerformClick();
        Assert.Contains("tbNew.Click", f.Calls);
        Assert.True(f.lblState.Spring);
    }
}

public class DesktopSchemaTests
{
    private const string Code = """
        using Nelian.Forms;
        namespace Tests;
        public partial class ExplorerForm
        {
            private void OnSelect(TreeViewEventArgs e) { }
            private void OnColumn(ColumnClickEventArgs e) { }
            private void OnPin(UiEventArgs e) { }
        }
        """;

    [Fact]
    public void Generates_TypedHandlers()
    {
        string schema = ExplorerForm.Json
            .Replace("\"id\": \"tree\", \"type\": \"TreeView\",", "\"id\": \"tree\", \"type\": \"TreeView\", \"events\": { \"AfterSelect\": \"OnSelect\" },")
            .Replace("\"id\": \"list\", \"type\": \"ListView\",", "\"id\": \"list\", \"type\": \"ListView\", \"events\": { \"ColumnClick\": \"OnColumn\" },")
            .Replace("\"checkOnClick\": true", "\"checkOnClick\": true, \"events\": { \"CheckedChanged\": \"OnPin\" }");
        var r = GeneratorHarness.Run(schema, Code);
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.GeneratorDiagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
        Assert.Contains("OnSelect((global::Nelian.Forms.TreeViewEventArgs)e)", r.Sources[0]);
        Assert.Contains("OnColumn((global::Nelian.Forms.ColumnClickEventArgs)e)", r.Sources[0]);
    }

    [Theory]
    [InlineData("{ \"id\": \"p\", \"type\": \"SplitterPanel\" }")]                                          // outside a SplitContainer
    [InlineData("{ \"id\": \"s\", \"type\": \"SplitContainer\", \"children\": [ { \"id\": \"b\", \"type\": \"Button\" } ] }")]
    [InlineData("{ \"id\": \"b\", \"type\": \"ToolStripButton\" }")]                                        // outside a ToolStrip
    public void ContainerRules(string control)
    {
        string schema = "{ \"form\": \"T.F\", \"controls\": [ " + control + " ] }";
        var r = GeneratorHarness.Run(schema, "namespace T; public partial class F { }");
        Assert.Contains(r.GeneratorDiagnostics, d => d.Id == "NUI012");
    }
}
