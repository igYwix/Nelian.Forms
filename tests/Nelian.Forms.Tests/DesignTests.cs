using System.Text;
using Nelian.Forms.Design;
using Xunit;

namespace Nelian.Forms.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nforms-test-" + Guid.NewGuid().ToString("N")[..8]);
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

public class SchemaEditorTests
{
    [Fact]
    public void AddsEventsToAOneLineControl_OnTheSameLine()
    {
        string s = "{ \"form\": \"A.F\", \"controls\": [\n  { \"id\": \"btnGo\", \"type\": \"Button\" }\n] }";
        string r = SchemaEditor.SetHandler(s, "btnGo", "Click", "OnGoClick");
        Assert.Equal("{ \"form\": \"A.F\", \"controls\": [\n  { \"id\": \"btnGo\", \"type\": \"Button\", \"events\": { \"Click\": \"OnGoClick\" } }\n] }", r);
    }

    [Fact]
    public void AddsToAMultiLineObject_WithItsIndentation_AndCrLf()
    {
        string s = "{\r\n  \"form\": \"A.F\",\r\n  \"controls\": [\r\n    {\r\n      \"id\": \"txt\",\r\n      \"type\": \"TextBox\"\r\n    }\r\n  ]\r\n}";
        string r = SchemaEditor.SetHandler(s, "txt", "Submit", "OnTxtSubmit");
        Assert.Contains("      \"type\": \"TextBox\",\r\n      \"events\": { \"Submit\": \"OnTxtSubmit\" }\r\n    }", r);
    }

    [Fact]
    public void AddsToAnExistingEventsObject()
    {
        string s = "{ \"form\": \"A.F\", \"controls\": [ { \"id\": \"t\", \"type\": \"TextBox\", \"events\": { \"Submit\": \"A\" } } ] }";
        Assert.Contains("\"events\": { \"Submit\": \"A\", \"TextChanged\": \"B\" }", SchemaEditor.SetHandler(s, "t", "TextChanged", "B"));
        string empty = s.Replace("{ \"Submit\": \"A\" }", "{}");
        Assert.Contains("\"events\": { \"TextChanged\": \"B\" }", SchemaEditor.SetHandler(empty, "t", "TextChanged", "B"));
    }

    [Fact]
    public void Rebinding_KeepsTheBusyOption()
    {
        string s = "{ \"form\": \"A.F\", \"controls\": [ { \"id\": \"b\", \"type\": \"Button\", \"events\": { \"Click\": { \"handler\": \"Old\", \"busy\": true } } } ] }";
        string r = SchemaEditor.SetHandler(s, "b", "Click", "New");
        Assert.Contains("{ \"handler\": \"New\", \"busy\": true }", r);
        Assert.Equal("New", SchemaEditor.GetHandler(r, "b", "Click"));
    }

    [Fact]
    public void FindsNestedControls_AndTheForm()
    {
        string s = "{ \"form\": \"A.F\", \"controls\": [ { \"id\": \"p\", \"type\": \"Panel\", \"children\": [ { \"id\": \"inner\", \"type\": \"Label\" } ] } ] }";
        Assert.Equal("Label", SchemaEditor.GetControlType(s, "inner"));
        Assert.Contains("\"events\": { \"Load\": \"OnFormLoad\" }", SchemaEditor.SetHandler(s, "Form", "Load", "OnFormLoad"));
    }

    [Theory]
    [InlineData("btnLogin", "Click", "OnLoginClick")]
    [InlineData("txtUserName", "TextChanged", "OnUserNameTextChanged")]
    [InlineData("save", "Click", "OnSaveClick")]
    [InlineData("", "Load", "OnFormLoad")]
    public void HandlerNames_FollowTheDesignerConvention(string id, string evt, string expected)
    {
        string s = $"{{ \"form\": \"A.F\", \"controls\": [ {{ \"id\": \"{(id.Length == 0 ? "x" : id)}\", \"type\": \"{(evt == "TextChanged" ? "TextBox" : "Button")}\" }} ] }}";
        using var dir = new TempDir();
        System.IO.File.WriteAllText(dir.File("F.pui.json"), s);
        var r = EventBinder.Bind(dir.File("F.pui.json"), id.Length == 0 ? "Form" : id, evt);
        Assert.Equal(expected, r.Handler);
    }

    [Fact]
    public void SecondControlWithTheSameShortName_GetsTheFullId()
    {
        using var dir = new TempDir();
        System.IO.File.WriteAllText(dir.File("F.pui.json"),
            "{ \"form\": \"A.F\", \"controls\": [ { \"id\": \"btnSave\", \"type\": \"Button\", \"events\": { \"Click\": \"OnSaveClick\" } }, { \"id\": \"save\", \"type\": \"Button\" } ] }");
        Assert.Equal("OnSaveClick2", EventBinder.Bind(dir.File("F.pui.json"), "save").Handler);
    }
}

public class StubWriterTests
{
    private const string Existing = "using Nelian.Forms;\r\n\r\nnamespace App;\r\n\r\npublic partial class LoginForm\r\n{\r\n    private int _n;\r\n\r\n    private void OnOk(UiEventArgs e)\r\n    {\r\n        _n++;\r\n    }\r\n}\r\n";

    [Fact]
    public void AddsAStub_WithoutTouchingExistingCode()
    {
        using var dir = new TempDir();
        string path = dir.File("LoginForm.cs");
        File.WriteAllText(path, Existing, new UTF8Encoding(true));

        var r = StubWriter.Ensure(path, "App.LoginForm", "OnLoginClick");
        byte[] bytes = File.ReadAllBytes(path);
        string text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        Assert.Equal(0xEF, bytes[0]);                                   // BOM kept
        Assert.StartsWith(Existing.Substring(0, Existing.LastIndexOf('}')), text);   // old code untouched
        Assert.Contains("\r\n    private void OnLoginClick(UiEventArgs e)\r\n    {\r\n        \r\n    }\r\n}", text);
        Assert.Equal(text.Split("\r\n").Length, text.Split('\n').Length);  // CRLF only
        Assert.True(r.Created);
        Assert.Equal(16, r.Line);
        Assert.Equal(9, r.Column);
    }

    [Fact]
    public void IsIdempotent_AndFindsExistingHandlers()
    {
        using var dir = new TempDir();
        string path = dir.File("LoginForm.cs");
        File.WriteAllText(path, Existing);
        var first = StubWriter.Ensure(path, "App.LoginForm", "OnOk");
        Assert.False(first.Created);
        Assert.Equal(11, first.Line);                                    // at "_n++;"
        Assert.Equal(Existing, File.ReadAllText(path));
    }

    [Fact]
    public void BlockNamespace_MissingUsing_AndAsync()
    {
        using var dir = new TempDir();
        string path = dir.File("F.cs");
        File.WriteAllText(path, "using System;\n\nnamespace A.B\n{\n    partial class F\n    {\n    }\n}\n");
        StubWriter.Ensure(path, "A.B.F", "OnGo", async: true);
        string text = File.ReadAllText(path);
        Assert.Contains("using System;\nusing Nelian.Forms;\n", text);
        Assert.Contains("using System.Threading.Tasks;", text);       // no project with ImplicitUsings here
        Assert.Contains("        private async Task OnGo(UiEventArgs e)\n        {\n            \n        }\n    }\n}", text);
    }

    [Fact]
    public void CreatesTheFile_WhenMissing()
    {
        using var dir = new TempDir();
        var r = StubWriter.Ensure(dir.File("New.cs"), "App.New", "OnFormLoad");
        Assert.True(r.FileCreated);
        Assert.Contains("public partial class New", File.ReadAllText(r.Path));
    }

    [Fact]
    public void WrongClass_IsAnError_AndNothingIsWritten()
    {
        using var dir = new TempDir();
        string path = dir.File("F.cs");
        File.WriteAllText(path, Existing);
        Assert.Throws<InvalidOperationException>(() => StubWriter.Ensure(path, "Other.LoginForm", "X"));
        Assert.Equal(Existing, File.ReadAllText(path));
    }
}

public class EndToEndTests
{
    [Fact]
    public void Scaffold_Bind_Generate_Compiles()
    {
        using var dir = new TempDir();
        var files = FormScaffold.Create(dir.Path, "Demo.MainForm", "Main");
        Assert.False(SchemaCheck.Run(File.ReadAllText(files.SchemaPath)).HasErrors);

        var click = EventBinder.Bind(files.SchemaPath, "btnOk");
        var load = EventBinder.Bind(files.SchemaPath, "Form");
        var closing = EventBinder.Bind(files.SchemaPath, "Form", "Closing");
        Assert.Equal(("OnOkClick", "OnFormLoad", "OnFormClosing"), (click.Handler, load.Handler, closing.Handler));

        var again = EventBinder.Bind(files.SchemaPath, "btnOk");
        Assert.False(again.SchemaChanged);
        Assert.False(again.StubCreated);

        var r = GeneratorHarness.Run(File.ReadAllText(files.SchemaPath), File.ReadAllText(files.CodePath));
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.GeneratorDiagnostics, d => d.Severity >= Microsoft.CodeAnalysis.DiagnosticSeverity.Warning);
    }

    [Fact]
    public void Check_ReportsLineAndColumn()
    {
        var s = SchemaCheck.Run("{\n  \"form\": \"A.F\",\n  \"controls\": [ { \"id\": \"b\", \"type\": \"Buton\" } ]\n}");
        var issue = Assert.Single(s.Issues);
        Assert.Equal(("NUI006", 3, 38), (issue.Id, issue.Line, issue.Column));   // the "Buton" token
    }
}

public class ProjectScaffoldTests
{
    [Fact]
    public void CreatesABuildableLayout()
    {
        using var dir = new TempDir();
        var r = ProjectScaffold.Create(new ProjectScaffold.Options(dir.Path, "Acme.Tools", "0.2.0", dir.Path));
        Assert.True(File.Exists(r.ProjectPath));
        Assert.Contains("<PackageReference Include=\"Nelian.Forms\" Version=\"0.2.0\" />", File.ReadAllText(r.ProjectPath));
        Assert.Contains("<OutputType>WinExe</OutputType>", File.ReadAllText(r.ProjectPath));
        Assert.Contains("Application.Run(new MainForm())", File.ReadAllText(Path.Combine(r.Directory, "Program.cs")));
        Assert.Contains("namespace Acme.Tools;", File.ReadAllText(r.CodePath));
        Assert.True(Directory.Exists(Path.Combine(r.Directory, "assets")));
        Assert.Contains(dir.Path, File.ReadAllText(Path.Combine(r.Directory, "nuget.config")));
        Assert.Contains(r.Warnings, w => w.Contains("Nelian.Forms.0.2.0.nupkg"));   // the temp folder has no package
        Assert.False(SchemaCheck.Run(File.ReadAllText(r.SchemaPath)).HasErrors);

        var gen = GeneratorHarness.Run(File.ReadAllText(r.SchemaPath), File.ReadAllText(r.CodePath));
        Assert.Empty(gen.Errors);
    }

    [Theory]
    [InlineData("1App")]
    [InlineData("My App")]
    [InlineData("class")]
    [InlineData("a/b")]
    [InlineData("")]
    public void RejectsBadNames(string name) => Assert.NotNull(ProjectScaffold.Validate(name));

    [Fact]
    public void RefusesANonEmptyFolder()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, "App"));
        File.WriteAllText(Path.Combine(dir.Path, "App", "x.txt"), "x");
        Assert.Throws<IOException>(() => ProjectScaffold.Create(new ProjectScaffold.Options(dir.Path, "App")));
    }
}
