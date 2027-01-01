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
    public void HotReload_KeepsControlsAddedByCode()
    {
        var (f, h) = Start();
        var inner = new Panel("added");
        f.pnl.Controls.Add(inner);
        inner.Controls.Add(new Label("deep") { Text = "x" });
        f.Controls.Add(new Button("top") { Text = "Top" }, 0);
        var gone = new Button("gone");
        f.pnl.Controls.Add(gone);
        gone.Remove();

        var file = Form.ParseSchema("{ \"form\": \"Tests.HostForm\", \"width\": 600, \"height\": 400, \"controls\": [ { \"id\": \"pnl\", \"type\": \"Panel\", \"x\": 99, \"y\": 10, \"width\": 300, \"height\": 200 }, { \"id\": \"tmr\", \"type\": \"Timer\" } ] }");
        f.ReloadSchema(file);
        f.ReloadSchema(Form.ParseSchema("{ \"form\": \"Tests.HostForm\", \"controls\": [ { \"id\": \"pnl\", \"type\": \"Panel\", \"x\": 50 }, { \"id\": \"tmr\", \"type\": \"Timer\" } ] }"));

        var sent = h.Of("schema").Last()["schema"]!.AsObject();
        var all = Form.AllControlsWithParent(sent).Select(c => ((string?)c.Def["id"], c.Parent)).ToList();
        Assert.Equal(new[] { ("top", null), ("pnl", null), ("added", "pnl"), ("deep", "added"), ("tmr", (string?)null) }, all);
        Assert.Equal(50, (int?)Form.AllControls(sent).First(d => (string?)d["id"] == "pnl")["x"]);
        Assert.Same(f.pnl, inner.Parent);
    }

    [Fact]
    public async Task HotReload_WorksInAnEmbeddedHost()
    {
        string path = Path.Combine(Path.GetTempPath(), "nf-" + Guid.NewGuid().ToString("N") + ".pui.json");
        File.WriteAllText(path, new WatchedForm("").Json);
        try
        {
            var f = new WatchedForm(path);
            var sent = new System.Collections.Concurrent.ConcurrentQueue<string>();
            using var host = new Hosting.EmbeddedHost(f, sent.Enqueue);
            host.BuildPage("");
            host.Receive("{\"t\":\"ready\",\"w\":600,\"h\":400}");
            File.WriteAllText(path, f.Json.Replace("\"x\": 10", "\"x\": 77"));
            for (int i = 0; i < 100 && !sent.Any(m => m.Contains("\"schema\"") && m.Contains("77")); i++) await Task.Delay(50);
            Assert.Contains(sent, m => m.Contains("\"schema\"") && m.Contains("77"));
        }
        finally { File.Delete(path); }
    }

    private sealed class WatchedForm(string path) : Form
    {
        public string Json => "{ \"form\": \"Tests.WatchedForm\", \"width\": 600, \"height\": 400, \"controls\": [ { \"id\": \"btn\", \"type\": \"Button\", \"x\": 10, \"y\": 10 } ] }";
        protected override string SchemaJson => Json;
        protected override string? SchemaSourcePath => path;
        protected override IEnumerable<Control> DesignerControls() => new Control[] { new Button("btn") };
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
