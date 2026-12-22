using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Nelian.Forms.Tests;

/// <summary>Appearance properties from Cheren's Properties grid (0.8): foreColor, backColor, backgroundImage, font, borderStyle...</summary>
internal sealed class LookForm : Form
{
    public const string Json = """
        {
          "form": "Tests.LookForm", "width": 400, "height": 300,
          "backColor": "#202020", "font": { "family": "Segoe UI", "size": 13 },
          "controls": [
            { "id": "btn", "type": "Button", "x": 10, "y": 10, "text": "Save",
              "foreColor": "#ffffff", "backColor": "#0067c0", "font": { "family": "Consolas", "size": 15, "bold": true, "italic": true },
              "borderStyle": "fixedSingle", "borderColor": "red", "image": "assets/save.png", "imageAlign": "top", "opacity": 0.8 },
            { "id": "pnl", "type": "Panel", "x": 10, "y": 60, "width": 200, "height": 100,
              "backgroundImage": "assets/bg.png", "backgroundImageLayout": "zoom", "padding": 12, "borderStyle": "fixed3D" },
            { "id": "lbl", "type": "Label", "x": 10, "y": 200, "text": "Hi", "textAlign": "right" }
          ]
        }
        """;

    public readonly Button btn = new("btn");
    public readonly Panel pnl = new("pnl");
    public readonly Label lbl = new("lbl");

    protected override string SchemaJson => Json;
    protected override IEnumerable<Control> DesignerControls() => new Control[] { btn, pnl, lbl };
    protected override Task? InvokeHandler(string controlId, string eventName, UiEventArgs e) => null;
}

[Collection("dispatcher")]
public class AppearanceTests
{
    public AppearanceTests() => UiDispatcher.InlineForTests = true;

    private static (LookForm F, FakeHost H) Start()
    {
        var f = new LookForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready","w":400,"h":300}""");
        return (f, h);
    }

    private static JsonNode? LastSet(FakeHost h, string id, string p) =>
        h.Of("set").LastOrDefault(m => (string?)m["id"] == id && (string?)m["p"] == p)?["v"];

    [Fact]
    public void SchemaValues_AreReadable()
    {
        var (f, _) = Start();
        Assert.Equal("#ffffff", f.btn.ForeColor);
        Assert.Equal("#0067c0", f.btn.BackColor);
        Assert.Equal(new Font("Consolas", 15, Bold: true, Italic: true), f.btn.Font);
        Assert.Equal(BorderStyle.FixedSingle, f.btn.BorderStyle);
        Assert.Equal("red", f.btn.BorderColor);
        Assert.Equal("assets/save.png", f.btn.Image);
        Assert.Equal("top", f.btn.ImageAlign);
        Assert.Equal(0.8, f.btn.Opacity);
        Assert.Equal("center", f.btn.TextAlign);          // a button's own default
        Assert.Equal("right", f.lbl.TextAlign);
        Assert.Equal("assets/bg.png", f.pnl.BackgroundImage);
        Assert.Equal(ImageLayout.Zoom, f.pnl.BackgroundImageLayout);
        Assert.Equal(BorderStyle.Fixed3D, f.pnl.BorderStyle);
        Assert.Equal("12px", f.pnl.Padding);
        Assert.Equal(BorderStyle.Default, f.lbl.BorderStyle);
        Assert.Null(f.lbl.Font);
        Assert.Equal(1, f.lbl.Opacity);
    }

    [Fact]
    public void CodeChanges_ReachThePage()
    {
        var (f, h) = Start();
        f.lbl.Font = new Font("Georgia", 20, Underline: true);
        var font = LastSet(h, "lbl", "font")!;
        Assert.Equal("Georgia", (string?)font["family"]);
        Assert.Equal(20, (double)font["size"]!);
        Assert.True((bool)font["underline"]!);
        Assert.False((bool)font["bold"]!);

        f.lbl.BorderStyle = BorderStyle.None;
        Assert.Equal("none", (string?)LastSet(h, "lbl", "borderStyle"));
        f.lbl.BorderStyle = BorderStyle.Default;
        Assert.Null(LastSet(h, "lbl", "borderStyle"));

        f.pnl.BackgroundImageLayout = ImageLayout.Stretch;
        Assert.Equal("stretch", (string?)LastSet(h, "pnl", "backgroundImageLayout"));
        f.btn.Opacity = 3;
        Assert.Equal(1, (double)LastSet(h, "btn", "opacity")!);
    }

    [Fact]
    public void BackColorFromCode_GoesIntoTheStyle_OverTheDesignersValue()
    {
        var (f, h) = Start();
        f.btn.BackColor = "green";
        Assert.Equal("green", f.btn.BackColor);
        Assert.Equal("green", (string?)LastSet(h, "btn", "style")!["backgroundColor"]);
        f.btn.BackColor = null;                            // back to the designer's colour
        Assert.Equal("#0067c0", f.btn.BackColor);
        f.lbl.ForeColor = "#123456";
        Assert.Equal("#123456", f.lbl.ForeColor);
    }

    [Fact]
    public void Generator_AcceptsTheProperties()
    {
        var r = GeneratorHarness.Run(LookForm.Json, "namespace Tests; public partial class LookForm { }");
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.GeneratorDiagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
    }

    [Theory]
    [InlineData("\"borderStyle\": \"dashed\"", "borderStyle")]
    [InlineData("\"backgroundImageLayout\": \"cover\"", "backgroundImageLayout")]
    [InlineData("\"textAlign\": \"justify\"", "textAlign")]
    [InlineData("\"imageAlign\": \"middle\"", "imageAlign")]
    [InlineData("\"opacity\": 2", "opacity")]
    [InlineData("\"font\": \"Arial\"", "font")]
    [InlineData("\"font\": { \"size\": 0 }", "size")]
    [InlineData("\"font\": { \"weight\": 700 }", "weight")]
    public void BadValues_AreReported(string prop, string mention)
    {
        string schema = """{ "form": "Tests.LookForm", "controls": [ { "id": "btn", "type": "Button", PROP } ] }""".Replace("PROP", prop);
        var r = GeneratorHarness.Run(schema, "namespace Tests; public partial class LookForm { }");
        Assert.Contains(r.GeneratorDiagnostics, d => d.Severity >= DiagnosticSeverity.Warning && d.GetMessage().Contains(mention));
    }
}
