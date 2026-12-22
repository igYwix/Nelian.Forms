using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Nelian.Forms.Tests;

/// <summary>App-shell controls: written the way the generator writes a form.</summary>
internal sealed class ShellForm : Form
{
    public const string Json = """
        {
          "form": "Tests.ShellForm", "title": "@App.Title", "titleBar": "custom", "width": 900, "height": 600,
          "controls": [
            { "id": "bar", "type": "Panel", "dock": "top", "height": 32, "dragRegion": true, "children": [
              { "id": "wb", "type": "WindowButtons", "x": 762, "y": 0, "anchor": "top,right" }
            ] },
            { "id": "nav", "type": "NavigationView", "dock": "left", "width": 80, "compact": true, "children": [
              { "id": "navHome", "type": "NavigationItem", "text": "@Main.Home", "icon": "\uE80F" },
              { "id": "navSettings", "type": "NavigationItem", "text": "@Main.Settings", "icon": "\uE713", "footer": true }
            ] },
            { "id": "stack", "type": "StackPanel", "dock": "fill", "spacing": 4, "autoScroll": true, "children": [
              { "id": "card", "type": "SettingsCard", "text": "@Settings.Discord", "description": "Rich presence", "icon": "\uE8BD", "children": [
                { "id": "tglDiscord", "type": "ToggleSwitch", "checked": true }
              ] },
              { "id": "info", "type": "InfoBar", "severity": "warning", "title": "Java", "text": "Java 21 needed", "visible": false },
              { "id": "ring", "type": "ProgressRing" },
              { "id": "web", "type": "HtmlView", "html": "<canvas></canvas>", "height": 200, "contextMenu": "ctx" }
            ] },
            { "id": "ctx", "type": "ContextMenu", "children": [
              { "id": "mnuReload", "type": "MenuItem", "text": "@Common.Reload" }
            ] }
          ]
        }
        """;

    public readonly Panel bar = new("bar");
    public readonly WindowButtons wb = new("wb");
    public readonly NavigationView nav = new("nav");
    public readonly NavigationItem navHome = new("navHome");
    public readonly NavigationItem navSettings = new("navSettings");
    public readonly StackPanel stack = new("stack");
    public readonly SettingsCard card = new("card");
    public readonly ToggleSwitch tglDiscord = new("tglDiscord");
    public readonly InfoBar info = new("info");
    public readonly ProgressRing ring = new("ring");
    public readonly HtmlView web = new("web");
    public readonly ContextMenu ctx = new("ctx");
    public readonly MenuItem mnuReload = new("mnuReload");
    public readonly List<string> Calls = new();

    protected override string SchemaJson => Json;

    protected override IEnumerable<Control> DesignerControls() =>
        new Control[] { bar, wb, nav, navHome, navSettings, stack, card, tglDiscord, info, ring, web, ctx, mnuReload };

    protected override Task? InvokeHandler(string controlId, string eventName, UiEventArgs e)
    {
        lock (Calls) Calls.Add($"{controlId}.{eventName}" + (e is HtmlMessageEventArgs m ? "(" + m.Message.GetRawText() + ")" : ""));
        return null;
    }
}

[Collection("dispatcher")]
public class ShellFeatureTests
{
    public ShellFeatureTests() => UiDispatcher.InlineForTests = true;

    private static (ShellForm F, FakeHost H) Start()
    {
        var f = new ShellForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready"}""");
        return (f, h);
    }

    private static void Evt(Form f, string id, string ev, object? data = null, int cid = 1) =>
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id, ev, cid, data = data ?? new { } }));

    [Fact]
    public void Localisation_ResolvesKeys_InCodeAndForThePage()
    {
        Application.Strings = key => key switch { "App.Title" => "Nelian", "Main.Home" => "Ana Sayfa", _ => null };
        try
        {
            var f = new ShellForm();
            Assert.Equal("Nelian", f.Title);
            Assert.Equal("Ana Sayfa", f.navHome.Text);
            Assert.Equal("Main.Settings", f.navSettings.Text);          // unknown key: the key
            Assert.Equal("@x", Application.Translate("@@x"));             // literal @
            var cfg = f.BeginRender();
            Assert.Equal("Ana Sayfa", (string?)cfg["strings"]!["Main.Home"]);
            Assert.True(cfg["strings"]!.AsObject().ContainsKey("Common.Reload"));
            var tb = new TextBox("t");
            tb.Text = "@user";
            Assert.Equal("@user", tb.Text);                               // typed text is never a key
        }
        finally { Application.Strings = null; }
    }

    [Fact]
    public void LanguageChange_ReRendersWithTheCurrentState()
    {
        var (f, h) = Start();
        Evt(f, "nav", "SelectionChanged", new { index = 1 });
        Application.Strings = k => k == "Main.Home" ? "Home" : null;
        try
        {
            var m = h.Of("strings").Last();
            Assert.Equal(1, (int)m["state"]!["nav"]!["selectedIndex"]!);
            Assert.NotNull(m["schema"]);
        }
        finally { Application.Strings = null; foreach (var x in Form.OpenForms) x.OnClosed(); }
    }

    [Fact]
    public void Navigation_SettingsCards_Toggles()
    {
        var (f, _) = Start();
        Assert.Equal(new[] { f.navHome, f.navSettings }, f.nav.Items);
        Assert.True(f.navSettings.Footer);
        Evt(f, "nav", "SelectionChanged", new { index = 1 });
        Assert.Same(f.navSettings, f.nav.SelectedItem);
        Evt(f, "tglDiscord", "CheckedChanged", new { @checked = false });
        Assert.False(f.tglDiscord.Checked);
        Assert.Equal("stack", f.card.ParentId);
        Assert.Contains("tglDiscord.CheckedChanged", f.Calls);
    }

    [Fact]
    public void HtmlView_MessagesBothWays()
    {
        var (f, h) = Start();
        string? got = null;
        f.web.Message += (_, e) => got = e.As<JsonObject>()?["skin"]?.GetValue<string>();
        Evt(f, "web", "Message", new { data = new { skin = "steve" } });
        Assert.Equal("steve", got);
        Assert.Contains(f.Calls, c => c.StartsWith("web.Message("));
        f.web.PostMessage(new { yaw = 30 });
        var m = h.Of("html").Last();
        Assert.Equal(30, (int)m["data"]!["yaw"]!);
    }

    [Fact]
    public void Window_CommandsFromThePage_AndFromCode()
    {
        var (f, h) = Start();
        Assert.Equal("custom", f.TitleBar);
        f.OnMessage("""{"t":"win","a":"drag","ht":13}""");
        Assert.Equal(13, h.LastDrag);
        f.OnMessage("""{"t":"win","a":"max"}""");
        Assert.Equal(FormWindowState.Maximized, f.WindowState);
        f.OnMessage("""{"t":"win","a":"max"}""");
        Assert.Equal(FormWindowState.Normal, f.WindowState);
        f.TopMost = true; f.Hide(); f.Flash();
        Assert.True(h.TopMost && h.Hidden && h.Flashed);
        f.SetTheme("light");
        Assert.Equal("light", h.Theme);
        f.Accent = "#ff8800";
        Assert.Equal("#ff8800", (string?)h.Of("css").Last()["value"]);
        f.ShowToast("Saved", "success");
        Assert.Equal("success", (string?)h.Of("toast").Last()["severity"]);
    }

    [Fact]
    public void ContextMenu_KnowsItsSource_InfoBarCloses()
    {
        var (f, _) = Start();
        Evt(f, "ctx", "Opening", new { source = "web" });
        Assert.Same(f.web, f.ctx.SourceControl);
        f.info.Show("Java 21 needed", "warning");
        Assert.True(f.info.Visible);
        Evt(f, "info", "Closed");
        Assert.False(f.info.Visible);
    }

    [Fact]
    public void Schema_GeneratesAndCompiles_AndChecksContainers()
    {
        var r = GeneratorHarness.Run(ShellForm.Json, "namespace Tests; public partial class ShellForm { }");
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.GeneratorDiagnostics, d => d.Severity >= DiagnosticSeverity.Warning);

        var bad = GeneratorHarness.Run("{ \"form\": \"Tests.F\", \"controls\": [ { \"id\": \"n\", \"type\": \"NavigationItem\" }, { \"id\": \"c\", \"type\": \"ContextMenu\", \"children\": [ { \"id\": \"b\", \"type\": \"Button\" } ] } ] }",
            "namespace Tests; public partial class F { }");
        Assert.Equal(2, bad.Ids.Count(i => i == "NUI012"));
    }
}
