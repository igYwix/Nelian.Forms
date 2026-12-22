using System.Text.Json;
using System.Text.Json.Nodes;
using Nelian.Forms.Hosting;
using Xunit;

namespace Nelian.Forms.Tests;

/// <summary>A form written the way the generator writes one, with a fake window.</summary>
internal sealed class TestForm : Form
{
    public const string Json = """
        {
          "form": "Tests.TestForm", "title": "T", "width": 200, "height": 100,
          "controls": [
            { "id": "txt", "type": "TextBox", "text": "hello", "placeholder": "p" },
            { "id": "btn", "type": "Button", "text": "Go", "enabled": false },
            { "id": "chk", "type": "CheckBox", "checked": true }
          ]
        }
        """;

    public readonly TextBox txt = new("txt");
    public readonly Button btn = new("btn");
    public readonly CheckBox chk = new("chk");
    public readonly List<string> Calls = new();
    public Func<UiEventArgs, Task>? OnClickAsync;

    protected override string SchemaJson => Json;
    protected override IEnumerable<Control> DesignerControls() { yield return txt; yield return btn; yield return chk; }

    protected override Task? InvokeHandler(string controlId, string eventName, UiEventArgs e)
    {
        Calls.Add($"{controlId}.{eventName}");
        if (controlId == "btn" && eventName == "Click") return OnClickAsync?.Invoke(e);
        if (controlId == "chk" && eventName == "CheckedChanged" && !chk.Checked) throw new InvalidOperationException("boom");
        return null;
    }
}

internal sealed class FakeHost : IFormHost
{
    public readonly List<JsonObject> Sent = new();
    public string Title = "";

    public void Send(string json)
    {
        var n = JsonNode.Parse(json)!;   // one message, or an array: everything one handler changed
        lock (Sent) Sent.AddRange(n is JsonArray a ? a.Select(x => (JsonObject)x!.DeepClone()) : new[] { (JsonObject)n });
    }
    public void SetTitle(string title) => Title = title;
    public bool Closed;
    public void Close() => Closed = true;
    public void Activate() { }
    public FormWindowState WindowState { get; set; }
    public void SetWindowState(FormWindowState state) => WindowState = state;
    public System.Drawing.Rectangle? Bounds { get; set; }
    public void SetBounds(System.Drawing.Rectangle r) => Bounds = r;
    public bool TopMost, Hidden, Flashed;
    public int LastDrag;
    public string Theme = "";
    public void SetTopMost(bool on) => TopMost = on;
    public (bool Min, bool Max, bool Taskbar, double Opacity) Options = (true, true, true, 1);
    public void SetWindowOptions(bool minimizeBox, bool maximizeBox, bool showInTaskbar, double opacity) => Options = (minimizeBox, maximizeBox, showInTaskbar, opacity);
    public void SetVisible(bool visible) => Hidden = !visible;
    public void Flash() => Flashed = true;
    public void BeginDrag(int hitTest) => LastDrag = hitTest;
    public void ApplyTheme(string theme) => Theme = theme;

    public JsonObject[] Of(string t) { lock (Sent) return Sent.Where(m => (string?)m["t"] == t).ToArray(); }
}

[Collection("dispatcher")]
public class RuntimeTests
{
    public RuntimeTests() => UiDispatcher.InlineForTests = true;

    private static (TestForm Form, FakeHost Host) Start(bool ready = true)
    {
        Application.DebugMode = true;
        var f = new TestForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        if (ready) f.OnMessage("""{"t":"ready"}""");
        return (f, h);
    }

    private static void Evt(Form f, string id, string ev, int cid, object? data = null) =>
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id, ev, cid, data = data ?? new { } }));

    [Fact]
    public void SchemaValues_AreVisibleFromCode()
    {
        var f = new TestForm();
        Assert.Equal("hello", f.txt.Text);
        Assert.Equal("p", f.txt.Placeholder);
        Assert.False(f.btn.Enabled);
        Assert.True(f.chk.Checked);
        Assert.True(f.txt.Visible);
        Assert.Equal("T", f.Title);
        Assert.Equal(200, f.DesignWidth);
    }

    [Fact]
    public void ChangesBeforeTheFirstRender_GoIntoTheSnapshot_NotTheQueue()
    {
        var f = new TestForm();
        var h = new FakeHost();
        f.Attach(h);
        f.btn.Text = "Ready";
        var cfg = f.BeginRender();
        Assert.Equal("Ready", (string?)cfg["state"]!["btn"]!["text"]);
        f.OnMessage("""{"t":"ready"}""");
        Assert.Empty(h.Of("set"));
    }

    [Fact]
    public void SettingAProperty_SendsOneMessage_OnlyWhenItChanges()
    {
        var (f, h) = Start();
        f.btn.Enabled = true;
        f.btn.Enabled = true;
        var set = Assert.Single(h.Of("set"));
        Assert.Equal("btn", (string?)set["id"]);
        Assert.Equal("enabled", (string?)set["p"]);
        Assert.True((bool)set["v"]!);
    }

    [Fact]
    public void TypedText_UpdatesTheControl_ThenRunsTheHandler_ThenAcks()
    {
        var (f, h) = Start();
        string? seen = null;
        f.txt.TextChanged += (_, _) => seen = f.txt.Text;
        Evt(f, "txt", "TextChanged", 7, new { text = "typed" });

        Assert.Equal("typed", f.txt.Text);
        Assert.Equal("typed", seen);
        Assert.Contains("txt.TextChanged", f.Calls);
        var ack = Assert.Single(h.Of("ack"));
        Assert.Equal(7, (int)ack["cid"]!);
        Assert.True((bool)ack["ok"]!);
        Assert.Empty(h.Of("set"));   // not echoed back to the page
    }

    [Fact]
    public void SettingTextFromCode_RaisesTextChanged_LikeWinForms()
    {
        var (f, _) = Start();
        int raised = 0;
        f.txt.TextChanged += (_, _) => raised++;
        f.txt.Text = "new";
        f.txt.Text = "new";
        Assert.Equal(1, raised);
        Assert.Contains("txt.TextChanged", f.Calls);
    }

    [Fact]
    public void HandlerException_AcksWithError_AndRaisesHandlerError()
    {
        var (f, h) = Start();
        HandlerErrorEventArgs? err = null;
        f.HandlerError += (_, e) => err = e;
        Evt(f, "chk", "CheckedChanged", 3, new { @checked = false });

        Assert.Equal("chk.CheckedChanged", err?.Source);
        Assert.False((bool)h.Of("ack").Single()["ok"]!);
        Assert.Single(h.Of("error"));   // debug mode shows it in the page
    }

    [Fact]
    public async Task AsyncHandler_AcksWhenItFinishes()
    {
        var (f, h) = Start();
        var gate = new TaskCompletionSource();
        f.OnClickAsync = async _ => { await gate.Task; f.btn.Text = "done"; };
        Evt(f, "btn", "Click", 11);
        Assert.Empty(h.Of("ack"));

        gate.SetResult();
        await WaitFor(() => h.Of("ack").Length == 1);
        Assert.True((bool)h.Of("ack")[0]["ok"]!);
        Assert.Equal("done", f.btn.Text);
    }

    [Fact]
    public async Task SlowHandler_TimesOut_CancelsItsToken_AndUnlocksThePage()
    {
        var (f, h) = Start();
        f.HandlerTimeout = TimeSpan.FromMilliseconds(80);
        CancellationToken token = default;
        f.OnClickAsync = async e => { token = e.Cancellation; await Task.Delay(Timeout.Infinite, e.Cancellation); };
        Evt(f, "btn", "Click", 5);

        await WaitFor(() => h.Of("ack").Length == 1);
        var ack = h.Of("ack")[0];
        Assert.False((bool)ack["ok"]!);
        Assert.Equal("timeout", (string?)ack["error"]);
        Assert.True(token.IsCancellationRequested);
    }

    [Fact]
    public void HotReload_KeepsValuesSetByCode_AndTakesNewDefaults()
    {
        var (f, h) = Start();
        f.btn.Text = "From code";
        f.ReloadSchema(Form.ParseSchema(TestForm.Json.Replace("\"Go\"", "\"Go!\"").Replace("\"p\"", "\"new placeholder\"")));

        Assert.Equal("From code", f.btn.Text);
        Assert.Equal("new placeholder", f.txt.Placeholder);
        var msg = Assert.Single(h.Of("schema"));
        Assert.Equal("From code", (string?)msg["state"]!["btn"]!["text"]);
    }

    [Fact]
    public void Closing_CanBeCancelled()
    {
        var (f, _) = Start();
        f.Closing += (_, e) => e.Cancel = true;
        Assert.True(f.OnClosingRequested());
    }

    [Fact]
    public void SetStyle_MergesAndIsPartOfTheState()
    {
        var (f, h) = Start();
        f.btn.SetStyle("color", "red");
        f.btn.SetStyle("fontSize", "20px");
        var last = h.Of("set").Last();
        Assert.Equal("style", (string?)last["p"]);
        Assert.Equal("red", (string?)last["v"]!["color"]);
        Assert.Equal("20px", (string?)last["v"]!["fontSize"]);
    }

    [Fact]
    public void Page_ContainsRuntimeAndEscapedConfig()
    {
        var cfg = new JsonObject { ["schema"] = new JsonObject { ["title"] = "</script><b>" } };
        string html = HtmlPage.Build("A & B", cfg, "dark", "win");
        Assert.Contains("data-theme=\"dark\"", html);
        Assert.Contains("<title>A &amp; B</title>", html);
        Assert.DoesNotContain("</script><b>", html);
        Assert.Contains("window.__nfRuntime", html);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }
}
