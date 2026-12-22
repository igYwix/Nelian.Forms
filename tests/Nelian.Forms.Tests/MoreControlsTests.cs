using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Nelian.Forms.Tests;

internal sealed class MoreForm : Form
{
    public readonly CheckedListBox clb = new("clb");
    public readonly MaskedTextBox mtb = new("mtb");
    public readonly MonthCalendar cal = new("cal");
    public readonly RichTextBox rtb = new("rtb");
    public readonly ErrorProvider errors = new("errors");
    public readonly TextBox txt = new("txt");
    public readonly List<string> Calls = new();
    protected override string SchemaJson => """
        { "form": "Tests.MoreForm", "width": 600, "height": 400, "controls": [
          { "id": "clb", "type": "CheckedListBox", "items": [ "A", "B", "C" ], "checkedIndices": [ 1 ] },
          { "id": "mtb", "type": "MaskedTextBox", "mask": "(000) 000-0000" },
          { "id": "cal", "type": "MonthCalendar", "value": "2026-12-21" },
          { "id": "rtb", "type": "RichTextBox", "readOnly": true },
          { "id": "errors", "type": "ErrorProvider" },
          { "id": "txt", "type": "TextBox" } ] }
        """;
    protected override IEnumerable<Control> DesignerControls() => new Control[] { clb, mtb, cal, rtb, errors, txt };
    protected override Task? InvokeHandler(string controlId, string eventName, UiEventArgs e)
    {
        Calls.Add($"{controlId}.{eventName}" + (e is ItemCheckEventArgs c ? $"({c.Index},{c.NewValue})" : ""));
        return null;
    }
}

[Collection("dispatcher")]
public class MoreControlsTests
{
    public MoreControlsTests() => UiDispatcher.InlineForTests = true;

    private static (MoreForm F, FakeHost H) Start()
    {
        var f = new MoreForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready","w":600,"h":400}""");
        return (f, h);
    }

    private static void Evt(Form f, string id, string ev, object data) =>
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id, ev, cid = 1, data }));

    [Fact]
    public void CheckedListBox_ChecksFromSchemaPageAndCode()
    {
        var (f, _) = Start();
        Assert.Equal(new[] { 1 }, f.clb.CheckedIndices);
        Evt(f, "clb", "ItemCheck", new { index = 2, @checked = true, checkedIndices = new[] { 1, 2 } });
        Assert.Equal(new[] { "B", "C" }, f.clb.CheckedItems);
        Assert.Contains("clb.ItemCheck(2,True)", f.Calls);
        f.clb.SetItemChecked(1, false);
        Assert.Equal(new[] { 2 }, f.clb.CheckedIndices);
        Assert.True(f.clb.GetItemChecked(2));
    }

    [Fact]
    public void MaskedTextBox_Completion()
    {
        var (f, _) = Start();
        Evt(f, "mtb", "TextChanged", new { text = "(555) 123-45" });
        Assert.False(f.mtb.MaskCompleted);
        Evt(f, "mtb", "TextChanged", new { text = "(555) 123-4567" });
        Assert.True(f.mtb.MaskCompleted);
        Assert.Equal("5551234567", f.mtb.UnmaskedText);
    }

    [Fact]
    public void MonthCalendar_Value()
    {
        var (f, _) = Start();
        Assert.Equal(new DateTime(2026, 12, 21), f.cal.SelectionStart);
        Evt(f, "cal", "DateChanged", new { value = "2027-01-02" });
        Assert.Equal(new DateTime(2027, 1, 2), f.cal.SelectionStart);
        f.cal.BoldedDates = new[] { new DateTime(2027, 1, 1) };
        Assert.Single(f.cal.BoldedDates);
    }

    [Fact]
    public void RichTextBox_AppendsRuns_AndTrimsLines()
    {
        var (f, h) = Start();
        f.rtb.MaxLines = 2;
        f.rtb.SelectionColor = "#e5534b";
        f.rtb.AppendText("one\n");
        f.rtb.SelectionColor = null;
        f.rtb.AppendText("two\n", null, bold: true);
        f.rtb.AppendText("three");
        Assert.Equal("two\nthree", f.rtb.Text);
        var appends = h.Of("rtb");
        Assert.Equal(3, appends.Length);
        Assert.Equal("#e5534b", (string?)appends[0]["append"]!["c"]);
        Assert.Equal(4, (int)appends[2]["trim"]!);   // "one\n" dropped
        f.rtb.Clear();
        Assert.Equal("", f.rtb.Text);
    }

    [Fact]
    public void RichTextBox_TrimMatchesTheText_ForAnyRuns()
    {
        var rnd = new Random(7);
        for (int round = 0; round < 200; round++)
        {
            var (f, h) = Start();
            int max = f.rtb.MaxLines = rnd.Next(1, 6);
            string page = "", all = "";
            for (int i = 0; i < 25; i++)
            {
                string t = string.Concat(Enumerable.Range(0, rnd.Next(1, 7)).Select(_ => "ab\n\n"[rnd.Next(4)]));
                f.rtb.AppendText(t, rnd.Next(2) == 0 ? "#fff" : null);
                all += t;
                var m = h.Of("rtb").Last();
                page = (page + t)[(int)m["trim"]!..];
                var lines = all.Split('\n').ToList();
                if (lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
                string want = string.Join("\n", lines.TakeLast(max)) + (all.EndsWith('\n') ? "\n" : "");
                Assert.Equal(want, f.rtb.Text);
                Assert.Equal(want, page);
            }
        }
    }

    [Fact]
    public void RichTextBox_AppendsReachAReRender_AndClearAfterAppendIsSent()
    {
        var (f, h) = Start();
        f.rtb.AppendText("a\n");
        f.rtb.AppendText("b\n", "#f00");
        f.Relocalize();
        Assert.Equal(2, h.Of("strings").Last()["state"]!["rtb"]!["runs"]!.AsArray().Count);
        f.rtb.Clear();
        Assert.Empty(h.Of("set").Last(m => (string?)m["p"] == "runs")["v"]!.AsArray());
        f.rtb.AppendText("c");
        Assert.Equal("c", f.rtb.Text);
    }

    [Fact]
    public void ErrorProvider_MarksAndClears()
    {
        var (f, h) = Start();
        f.errors.SetError(f.txt, "Required");
        Assert.True(f.errors.HasErrors);
        Assert.Equal("Required", f.errors.GetError(f.txt));
        Assert.Equal("txt", (string?)h.Of("errmark").Last()["id"]);
        f.errors.Clear();
        Assert.False(f.errors.HasErrors);
        Assert.Equal("", (string?)h.Of("errmark").Last()["text"]);
    }

    [Fact]
    public void Validating_CancelKeepsFocus_OtherwiseValidated()
    {
        var (f, h) = Start();
        bool cancel = true, validated = false;
        f.txt.Validating += (_, e) => e.Cancel = cancel;
        f.txt.Validated += (_, _) => validated = true;
        Assert.Contains(h.Of("listen"), m => (string?)m["ev"] == "txt:Validating");
        Evt(f, "txt", "Validating", new { });
        Assert.Contains(h.Of("focus"), m => (string?)m["id"] == "txt");
        Assert.False(validated);
        cancel = false;
        Evt(f, "txt", "Validating", new { });
        Assert.True(validated);
    }

    [Fact]
    public void Generator_TypedArgs()
    {
        const string schema = """
            { "form": "T.F", "controls": [
              { "id": "clb", "type": "CheckedListBox", "events": { "ItemCheck": "OnCheck" } },
              { "id": "txt", "type": "TextBox", "events": { "Validating": "OnValidate" } },
              { "id": "ep", "type": "ErrorProvider" } ] }
            """;
        const string code = """
            using Nelian.Forms;
            namespace T;
            public partial class F
            {
                private void OnCheck(ItemCheckEventArgs e) { }
                private void OnValidate(ValidatingEventArgs e) { e.Cancel = txt.Text.Length == 0; ep.SetError(txt, e.Cancel ? "Required" : ""); }
            }
            """;
        var r = GeneratorHarness.Run(schema, code);
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.GeneratorDiagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
    }
}
