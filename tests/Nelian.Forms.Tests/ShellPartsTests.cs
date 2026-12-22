using System.Text.Json;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Nelian.Forms.Tests;

[Collection("dispatcher")]
public class ShellPartsTests
{
    public ShellPartsTests() => UiDispatcher.InlineForTests = true;

    [Fact]
    public void Expander_AndFlyout()
    {
        var exp = new Expander("exp");
        var fly = new Flyout("fly");
        var btn = new Button("btn");
        var f = new HostForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready","w":600,"h":400}""");
        f.Controls.Add(exp);
        f.Controls.Add(fly);
        f.Controls.Add(btn);
        bool collapsed = false;
        exp.Collapsed += (_, _) => collapsed = true;
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id = "exp", ev = "Collapsed", cid = 1, data = new { expanded = false } }));
        Assert.False(exp.IsExpanded);
        Assert.True(collapsed);

        fly.ShowAt(btn, "right");
        var m = h.Of("flyout").Last();
        Assert.Equal(("fly", true, "btn", "right"), ((string?)m["id"], (bool)m["show"]!, (string?)m["at"], (string?)m["placement"]));
        Assert.True(fly.IsOpen);
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id = "fly", ev = "Closed", cid = 2, data = new { } }));
        Assert.False(fly.IsOpen);
    }

    [Fact]
    public void Schema_FlyoutTransitionExpander()
    {
        const string schema = """
            { "form": "T.F", "controls": [
              { "id": "pages", "type": "TabControl", "headerVisible": false, "transition": "slide", "children": [ { "id": "p1", "type": "TabPage" } ] },
              { "id": "btn", "type": "Button", "flyout": "fly" },
              { "id": "fly", "type": "Flyout", "placement": "top", "events": { "Closed": "OnClosed" }, "children": [ { "id": "txt", "type": "TextBox" } ] },
              { "id": "exp", "type": "Expander", "expanded": false, "events": { "Expanded": "OnExpanded" }, "children": [ { "id": "chk", "type": "CheckBox" } ] } ] }
            """;
        const string code = "using Nelian.Forms; namespace T; public partial class F { private void OnClosed() { } private void OnExpanded(UiEventArgs e) { pages.Transition = \"fade\"; } }";
        var r = GeneratorHarness.Run(schema, code);
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.GeneratorDiagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
    }

    [Fact]
    public void ListBox_ManyAdds_KeepSelectionOrder()
    {
        var f = new GalleryForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready","w":600,"h":400}""");
        for (int i = 0; i < 500; i++) f.lst.Items.Add("Item " + i);
        f.lst.SelectedIndex = 499;
        // The items reach the page before the selection that needs them.
        var sets = h.Of("set").Where(m => (string?)m["id"] == "lst").Select(m => (string?)m["p"]).ToList();
        Assert.True(sets.LastIndexOf("items") < sets.LastIndexOf("selectedIndex"));
        Assert.Equal(499, f.lst.SelectedIndex);
    }
}
