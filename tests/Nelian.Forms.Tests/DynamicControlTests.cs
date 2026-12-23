using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Nelian.Forms.Tests;

internal sealed class HostForm : Form
{
    public readonly Panel pnl = new("pnl");
    public readonly Timer tmr = new("tmr");
    protected override string SchemaJson => """{ "form": "Tests.HostForm", "width": 600, "height": 400, "controls": [ { "id": "pnl", "type": "Panel", "x": 10, "y": 10, "width": 300, "height": 200 }, { "id": "tmr", "type": "Timer" } ] }""";
    protected override IEnumerable<Control> DesignerControls() => new Control[] { pnl, tmr };
}

[Collection("dispatcher")]
public class DynamicControlTests
{
    public DynamicControlTests() => UiDispatcher.InlineForTests = true;

    private static (HostForm F, FakeHost H) Start(bool ready = true)
    {
        var f = new HostForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        if (ready) f.OnMessage("""{"t":"ready","w":600,"h":400}""");
        return (f, h);
    }

    [Fact]
    public void Add_SendsTheDefinition_WithValuesSetBefore()
    {
        var (f, h) = Start();
        var b = new Button("btnNew") { Text = "Save", X = 16, Y = 20 };
        b.Tag = 7;
        f.pnl.Controls.Add(b);
        var add = h.Of("add").Single();
        Assert.Equal("pnl", (string?)add["parent"]);
        Assert.Equal("btnNew", (string?)add["def"]!["id"]);
        Assert.Equal("Button", (string?)add["def"]!["type"]);
        Assert.Equal("Save", (string?)add["def"]!["text"]);
        Assert.Same(f, b.Form);
        Assert.Same(f.pnl, b.Parent);
        Assert.Same(b, f.pnl.Controls["btnNew"]);
        Assert.Single(f.pnl.Controls);
        Assert.Equal(7, b.Tag);
        // The schema keeps it (a language change redraws it).
        Assert.Contains(Form.AllControls(f.Schema), d => (string?)d["id"] == "btnNew");

        // Later changes go to the page; its events reach C#.
        b.Text = "Saved";
        Assert.Contains(h.Of("set"), m => (string?)m["id"] == "btnNew" && (string?)m["v"] == "Saved");
        int clicks = 0;
        b.Click += (_, _) => clicks++;
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id = "btnNew", ev = "Click", cid = 3, data = new { } }));
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Add_BringsTheTextsOfItsKeys()
    {
        Application.Strings = k => k switch { "Row.Last" => "Last used", "Row.Remove" => "Remove", _ => null };
        try
        {
            var (f, h) = Start();
            f.pnl.Controls.Add(new Button("btnKey") { Text = "@Row.Last", Tooltip = "@Row.Remove" });
            var strings = h.Of("add").Single()["strings"]!;
            Assert.Equal("Last used", (string?)strings["Row.Last"]);
            Assert.Equal("Remove", (string?)strings["Row.Remove"]);

            f.pnl.Controls.Add(new Button("btnPlain") { Text = "Save" });
            Assert.Null(h.Of("add").Last()["strings"]);
        }
        finally { Application.Strings = null; foreach (var x in Form.OpenForms) x.OnClosed(); }
    }

    [Fact]
    public void Remove_TakesChildrenToo_AndDuplicateIdsAreRefused()
    {
        var (f, h) = Start();
        var inner = new Panel("inner");
        f.Controls.Add(inner);
        inner.Controls.Add(new Label("lbl") { Text = "x" });
        Assert.Throws<ArgumentException>(() => f.Controls.Add(new Label("lbl")));
        Assert.Throws<InvalidOperationException>(() => f.Controls.Add(inner));
        inner.Remove();
        Assert.False(f.Controls.ContainsKey("inner"));
        Assert.False(f.Controls.ContainsKey("lbl"));
        Assert.Equal("inner", (string?)h.Of("remove").Single()["id"]);
        Assert.DoesNotContain(Form.AllControls(f.Schema), d => (string?)d["id"] == "lbl");
        // It can be added again (to another form or back).
        f.Controls.Add(inner);
        Assert.Same(f, inner.Form);
    }

    [Fact]
    public void BeforeTheForm_IsShown_AddsGoInTheStartSchema()
    {
        var f = new HostForm();
        f.Controls.Add(new Label("early") { Text = "hi" });
        var h = new FakeHost();
        f.Attach(h);
        var cfg = f.BeginRender();
        Assert.Contains(cfg["schema"]!["controls"]!.AsArray(), d => (string?)d!["id"] == "early");
        Assert.Empty(h.Of("add"));
    }

    [Fact]
    public void ZOrder_ColorsAndFont()
    {
        var (f, h) = Start();
        f.pnl.SendToBack();
        Assert.Equal("pnl", (string?)h.Of("zorder").Single()["id"]);
        f.pnl.BackColor = "#202020";
        f.pnl.FontSize = 14;
        f.pnl.FontBold = true;
        Assert.Equal("#202020", f.pnl.BackColor);
        Assert.Equal(14, f.pnl.FontSize);
        Assert.True(f.pnl.FontBold);
        var style = (JsonObject)h.Of("set").Last(m => (string?)m["p"] == "style")["v"]!;
        Assert.Equal("14px", (string?)style["fontSize"]);
    }

    [Fact]
    public void Clear_RemovesAContainersChildren()
    {
        var (f, _) = Start();
        f.pnl.Controls.AddRange(new Label("a"), new Label("b"));
        Assert.Equal(2, f.pnl.Controls.Count);
        f.pnl.Controls.Clear();
        Assert.Empty(f.pnl.Controls);
        Assert.True(f.Controls.ContainsKey("pnl"));
    }
}
