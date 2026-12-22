using Microsoft.CodeAnalysis;
using Xunit;

namespace Nelian.Forms.Tests;

public class GeneratorTests
{
    private const string Schema = """
        {
          "form": "App.TestForm",
          "title": "Test",
          "width": 300, "height": 200,
          "events": { "Load": "OnFormLoad", "Closing": "OnFormClosing" },
          "controls": [
            { "id": "pnl", "type": "Panel", "children": [
              { "id": "txtName", "type": "TextBox", "events": { "TextChanged": "OnNameChanged", "Submit": { "handler": "OnSave", "busy": true } } }
            ] },
            { "id": "btnSave", "type": "Button", "text": "Save", "events": { "Click": { "handler": "OnSave", "busy": true } } },
            { "id": "chkAgree", "type": "CheckBox", "events": { "CheckedChanged": "OnAgree" } }
          ]
        }
        """;

    private const string Code = """
        using Nelian.Forms;
        namespace App;
        public partial class TestForm
        {
            private void OnFormLoad(UiEventArgs e) { txtName.Text = "x"; }
            private void OnFormClosing(FormClosingEventArgs e) { e.Cancel = false; }
            private void OnNameChanged() { }
            private async Task OnSave(UiEventArgs e) { await Task.Yield(); btnSave.Enabled = chkAgree.Checked; }
            private ValueTask OnAgree(UiEventArgs e) => default;
        }
        """;

    [Fact]
    public void ValidForm_CompilesWithoutDiagnostics()
    {
        var r = GeneratorHarness.Run(Schema, Code);
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.GeneratorDiagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
        string src = Assert.Single(r.Sources);
        Assert.Contains("private readonly global::Nelian.Forms.TextBox txtName", src);
        Assert.Contains("case \"Submit\": return OnSave(e);", src);
        Assert.Contains("case \"TextChanged\": OnNameChanged(); return null;", src);
        Assert.Contains("case \"CheckedChanged\": return OnAgree(e).AsTask();", src);
        Assert.Contains("OnFormClosing((global::Nelian.Forms.FormClosingEventArgs)e)", src);
        Assert.DoesNotContain("SchemaSourcePath", src);
    }

    [Fact]
    public void HotReload_EmbedsSchemaPath()
    {
        var r = GeneratorHarness.Run(Schema, Code, hotReload: true);
        Assert.Contains(@"SchemaSourcePath => @""C:\app\TestForm.pui.json""", r.Sources[0]);
    }

    [Fact]
    public void MissingHandler_IsAWarningAndStillCompiles()
    {
        var r = GeneratorHarness.Run(Schema, Code.Replace("private void OnNameChanged() { }", ""));
        var d = r.Find("NUI002");
        Assert.NotNull(d);
        Assert.Equal(DiagnosticSeverity.Warning, d!.Severity);
        Assert.Contains("nforms bind TestForm.pui.json txtName TextChanged", d.GetMessage());
        Assert.Equal(@"C:\app\TestForm.pui.json", d.Location.GetLineSpan().Path);
        Assert.Empty(r.Errors);
    }

    [Fact]
    public void WrongSignature_IsAnError()
    {
        var r = GeneratorHarness.Run(Schema, Code.Replace("OnNameChanged()", "OnNameChanged(int x)"));
        Assert.Equal(DiagnosticSeverity.Error, r.Find("NUI004")!.Severity);
    }

    [Fact]
    public void AsyncClosing_IsRejected()
    {
        var r = GeneratorHarness.Run(Schema, Code.Replace("private void OnFormClosing(FormClosingEventArgs e) { e.Cancel = false; }", "private async Task OnFormClosing(FormClosingEventArgs e) { await Task.Yield(); }"));
        Assert.Contains("synchronous", r.Find("NUI004")!.GetMessage());
    }

    [Fact]
    public void RemovedControl_LeavesOrphanWarningOnTheMethod()
    {
        var r = GeneratorHarness.Run(Schema.Replace("\"events\": { \"CheckedChanged\": \"OnAgree\" }", "\"text\": \"x\""), Code);
        var d = r.Find("NUI003");
        Assert.NotNull(d);
        Assert.Equal("TestForm.cs", d!.Location.GetLineSpan().Path);
        Assert.Empty(r.Errors);
    }

    [Theory]
    [InlineData("\"id\": \"chkAgree\"", "\"id\": \"btnSave\"", "NUI005")]
    [InlineData("\"type\": \"CheckBox\"", "\"type\": \"Checkbox\"", "NUI006")]
    [InlineData("\"type\": \"Button\", \"text\": \"Save\"", "\"type\": \"Button\", \"txt\": \"Save\"", "NUI010")]
    [InlineData("\"id\": \"chkAgree\"", "\"id\": \"chk-agree\"", "NUI007")]
    [InlineData("\"width\": 300", "\"width\": \"wide\"", "NUI001")]
    public void SchemaMistakes_AreReported(string from, string to, string id)
    {
        var r = GeneratorHarness.Run(Schema.Replace(from, to), Code);
        Assert.Contains(id, r.Ids);
    }

    [Fact]
    public void UnknownProperty_SuggestsTheRightName()
    {
        var r = GeneratorHarness.Run(Schema.Replace("\"text\": \"Save\"", "\"txt\": \"Save\""), Code);
        Assert.Contains("did you mean 'text'", r.Find("NUI010")!.GetMessage());
    }

    [Fact]
    public void BrokenJson_PointsAtTheSpot()
    {
        var r = GeneratorHarness.Run(Schema.Replace("\"title\": \"Test\",", "\"title\": \"Test\""), Code);
        var d = r.Find("NUI001")!;
        Assert.Equal(3, d.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Fact]
    public void NonPartialClass_IsAnError()
    {
        var r = GeneratorHarness.Run(Schema, Code.Replace("public partial class", "public class"));
        Assert.Contains("NUI011", r.Ids);
    }

    [Fact]
    public void ControlIdClashingWithAMember_IsAnError()
    {
        var r = GeneratorHarness.Run(Schema, Code.Replace("{\n    private void OnFormLoad", "{\n    private int btnSave;\n    private void OnFormLoad").Replace("{\r\n    private void OnFormLoad", "{\r\n    private int btnSave;\r\n    private void OnFormLoad"));
        Assert.Contains("NUI009", r.Ids);
    }

    [Fact]
    public void SharedHandlerWithDifferentArgs_IsAnError()
    {
        var r = GeneratorHarness.Run(Schema.Replace("\"Closing\": \"OnFormClosing\"", "\"Closing\": \"OnAgree\""), Code);
        var d = r.GeneratorDiagnostics.First(x => x.Id == "NUI008");
        Assert.Equal(DiagnosticSeverity.Error, d.Severity);
    }

    [Fact]
    public void JsonComments_AreAllowed()
    {
        var r = GeneratorHarness.Run("// login\n" + Schema.Replace("\"title\": \"Test\",", "\"title\": \"Test\", /* window title */"), Code);
        Assert.Empty(r.Errors);
    }
}
