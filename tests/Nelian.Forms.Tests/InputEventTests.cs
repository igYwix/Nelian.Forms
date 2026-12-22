using System.Text.Json;
using Microsoft.CodeAnalysis;
using Nelian.Forms.Design;
using Xunit;

namespace Nelian.Forms.Tests;

[Collection("dispatcher")]
public class InputEventTests
{
    public InputEventTests() => UiDispatcher.InlineForTests = true;

    private static (ExplorerForm F, FakeHost H) Start()
    {
        var f = new ExplorerForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready","w":800,"h":500}""");
        return (f, h);
    }

    private static void Evt(Form f, string id, string ev, object data) =>
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id, ev, cid = 1, data }));

    [Fact]
    public void Subscribing_InCSharp_TellsThePage_AndArgsCarryPositionAndButton()
    {
        var (f, h) = Start();
        MouseEventArgs? got = null;
        f.tree.MouseDown += (_, e) => got = e;
        Assert.Contains(h.Of("listen"), m => (string?)m["ev"] == "tree:MouseDown" && (bool)m["on"]!);
        Evt(f, "tree", "MouseDown", new { x = 12, y = 34, button = 2, buttons = 2, clicks = 1, shift = true });
        Assert.NotNull(got);
        Assert.Equal(MouseButtons.Right, got!.Button);
        Assert.Equal((12d, 34d), (got.X, got.Y));
        Assert.True(got.Shift);
        Assert.Same(f.tree, got.Sender);
    }

    [Fact]
    public void Unsubscribing_StopsListening()
    {
        var (f, h) = Start();
        EventHandler<MouseEventArgs> handler = (_, _) => { };
        f.list.MouseMove += handler;
        f.list.MouseMove -= handler;
        Assert.Contains(h.Of("listen"), m => (string?)m["ev"] == "list:MouseMove" && !(bool)m["on"]!);
    }

    [Fact]
    public void WheelAndMoveAndKeys()
    {
        var (f, _) = Start();
        int delta = 0; MouseButtons held = MouseButtons.None; string? key = null;
        f.list.MouseWheel += (_, e) => delta = e.Delta;
        f.list.MouseMove += (_, e) => held = e.Button;
        f.list.KeyDown += (_, e) => key = e.Shortcut;
        Evt(f, "list", "MouseWheel", new { x = 1, y = 1, delta = -240 });
        Evt(f, "list", "MouseMove", new { x = 5, y = 5, buttons = 1 });
        Evt(f, "list", "KeyDown", new { key = "Delete", code = "Delete", ctrl = true });
        Assert.Equal(-240, delta);
        Assert.Equal(MouseButtons.Left, held);
        Assert.Equal("Ctrl+Delete", key);
    }

    [Fact]
    public void ListensFromBeforeTheFormIsShown_GoInTheStartConfig()
    {
        var f = new ExplorerForm();
        f.tbNew.MouseEnter += (_, _) => { };
        f.Attach(new FakeHost());
        var cfg = f.BeginRender();
        Assert.Contains(cfg["listen"]!.AsArray(), n => (string?)n == "tbNew:MouseEnter");
    }

    [Fact]
    public void DoubleClickDefault_StaysOnTheControlsOwnEvent()
    {
        Assert.Equal("Click", EventBinder.DefaultEvent("Button", SchemaCheck.EventsOf("Button")!));
        Assert.Equal("", EventBinder.DefaultEvent("ProgressBar", SchemaCheck.EventsOf("ProgressBar")!));
        Assert.Contains("MouseMove", SchemaCheck.EventsOf("ProgressBar")!);
        Assert.DoesNotContain("MouseDown", SchemaCheck.EventsOf("MenuItem")!);
    }

    [Fact]
    public void SchemaHandlers_GetTypedArgs()
    {
        const string schema = """
            { "form": "T.F", "controls": [
              { "id": "pnl", "type": "Panel", "events": { "MouseMove": "OnMove", "MouseWheel": "OnWheel" } },
              { "id": "txt", "type": "TextBox", "events": { "KeyDown": "OnKey" } } ] }
            """;
        const string code = """
            using Nelian.Forms;
            namespace T;
            public partial class F
            {
                private void OnMove(MouseEventArgs e) { }
                private void OnWheel(MouseEventArgs e) { }
                private void OnKey(KeyEventArgs e) { }
            }
            """;
        var r = GeneratorHarness.Run(schema, code);
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.GeneratorDiagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
        Assert.Contains("OnMove((global::Nelian.Forms.MouseEventArgs)e)", r.Sources[0]);
        Assert.Contains("OnKey((global::Nelian.Forms.KeyEventArgs)e)", r.Sources[0]);
    }
}
