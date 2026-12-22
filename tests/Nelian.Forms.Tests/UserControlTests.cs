using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Nelian.Forms.Design;
using Xunit;

namespace Nelian.Forms.Tests;

/// <summary>A user control written the way the generator writes one.</summary>
internal sealed class ProfileCard : UserControl
{
    public const string Json = """
        { "userControl": "Tests.ProfileCard", "width": 300, "height": 80, "events": { "Load": "OnLoad" },
          "controls": [
            { "id": "lblName", "type": "Label", "text": "Name", "x": 12, "y": 12, "contextMenu": "ctx" },
            { "id": "btnFollow", "type": "Button", "text": "Follow", "x": 180, "y": 40, "events": { "Click": "OnFollow" } },
            { "id": "ctx", "type": "ContextMenu" }
          ] }
        """;

    public readonly Label lblName = new("lblName");
    public readonly Button btnFollow = new("btnFollow");
    public readonly ContextMenu ctx = new("ctx");
    public readonly List<string> Calls = new();

    public ProfileCard(string id) : base(id) { }
    protected override string SchemaJson => Json;
    protected override IEnumerable<Control> DesignerControls() => new Control[] { lblName, btnFollow, ctx };

    protected override Task? InvokeHandler(string controlId, string eventName, UiEventArgs e)
    {
        Calls.Add($"{controlId}.{eventName}");
        if (controlId == "btnFollow") btnFollow.Text = "Following";
        return null;
    }
}

/// <summary>A user control holding another one.</summary>
internal sealed class TeamPanel : UserControl
{
    public readonly ProfileCard lead = new("lead");
    public TeamPanel(string id) : base(id) { }
    protected override string SchemaJson => """{ "userControl": "Tests.TeamPanel", "width": 320, "height": 120, "controls": [ { "id": "lead", "type": "ProfileCard" } ] }""";
    protected override IEnumerable<Control> DesignerControls() => new Control[] { lead };
}

/// <summary>A user control whose root has its own style (a card look).</summary>
internal sealed class StyledCard : UserControl
{
    public readonly Label lbl = new("lbl");
    public StyledCard(string id) : base(id) { }
    protected override string SchemaJson => """{ "userControl": "Tests.StyledCard", "width": 200, "height": 60, "style": { "background": "#222", "borderRadius": 12 }, "anchor": "top,left,right", "states": { "hover": { "background": "#333" } }, "controls": [ { "id": "lbl", "type": "Label" } ] }""";
    protected override IEnumerable<Control> DesignerControls() => new Control[] { lbl };
}

internal sealed class PeopleForm : Form
{
    public readonly ProfileCard card1 = new("card1");
    public readonly ProfileCard card2 = new("card2");
    public readonly TeamPanel team = new("team");
    public readonly List<string> Calls = new();

    protected override string SchemaJson => """
        { "form": "Tests.PeopleForm", "width": 700, "height": 400, "controls": [
          { "id": "card1", "type": "ProfileCard", "x": 10, "y": 10, "events": { "Click": "OnCard" } },
          { "id": "card2", "type": "ProfileCard", "x": 10, "y": 100, "width": 400 },
          { "id": "team", "type": "TeamPanel", "x": 320, "y": 10 } ] }
        """;

    protected override IEnumerable<Control> DesignerControls() => new Control[] { card1, card2, team };

    protected override Task? InvokeHandler(string controlId, string eventName, UiEventArgs e)
    {
        Calls.Add($"{controlId}.{eventName}");
        return null;
    }
}

[Collection("dispatcher")]
public class UserControlTests
{
    public UserControlTests() => UiDispatcher.InlineForTests = true;

    private static (PeopleForm F, FakeHost H, JsonObject Cfg) Start()
    {
        var f = new PeopleForm();
        var h = new FakeHost();
        f.Attach(h);
        var cfg = f.BeginRender();
        f.OnMessage("""{"t":"ready","w":700,"h":400}""");
        return (f, h, cfg);
    }

    private static void Evt(Form f, string id, string ev) =>
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id, ev, cid = 1, data = new { } }));

    [Fact]
    public void Instances_AreExpanded_WithPrefixedIds()
    {
        var (_, _, cfg) = Start();
        var controls = cfg["schema"]!["controls"]!.AsArray();
        var card1 = controls[0]!;
        Assert.Equal("UserControl", (string?)card1["type"]);
        Assert.Equal(300, (double)card1["width"]!);                          // from the user control
        Assert.Equal(400, (double)controls[1]!["width"]!);                   // the instance's own size wins
        var kids = card1["children"]!.AsArray().Select(k => (string?)k!["id"]).ToList();
        Assert.Equal(new[] { "card1.lblName", "card1.btnFollow", "card1.ctx" }, kids);
        Assert.Equal("card1.ctx", (string?)card1["children"]![0]!["contextMenu"]);
        // Nested: team > lead > lblName
        var lead = controls[2]!["children"]![0]!;
        Assert.Equal("team.lead", (string?)lead["id"]);
        Assert.Equal("team.lead.lblName", (string?)lead["children"]![0]!["id"]);
    }

    [Fact]
    public void ChildEvents_GoToTheUserControlsHandlers_AndUpdatesUseThePageId()
    {
        var (f, h, _) = Start();
        Evt(f, "card2.btnFollow", "Click");
        Assert.Equal(new[] { "btnFollow.Click" }, f.card2.Calls.Where(c => !c.StartsWith(".")));
        Assert.Empty(f.card1.Calls.Where(c => !c.StartsWith(".")));
        Assert.Equal("Following", f.card2.btnFollow.Text);
        Assert.Contains(h.Of("set"), m => (string?)m["id"] == "card2.btnFollow" && (string?)m["p"] == "text");

        // The instance's own event goes to the form.
        Evt(f, "card1", "Click");
        Assert.Contains("card1.Click", f.Calls);
    }

    [Fact]
    public void Load_RunsForEachUserControl_AfterTheForm()
    {
        var (f, _, _) = Start();
        Assert.Equal(".Load", f.card1.Calls[0]);
        Assert.Equal(".Load", f.team.lead.Calls[0]);
        Assert.Same(f.card1, f.card1.lblName.Owner);
        Assert.Same(f.card1.lblName, f.Controls["card1.lblName"]);
        Assert.Same(f.team.lead.btnFollow, f.Controls["team.lead.btnFollow"]);
    }

    [Fact]
    public void Generator_UserControl_AndAFormUsingIt()
    {
        const string uc = """{ "userControl": "App.ProfileCard", "width": 300, "height": 80, "controls": [ { "id": "btnFollow", "type": "Button", "events": { "Click": "OnFollow" } } ] }""";
        const string form = """{ "form": "App.MainForm", "controls": [ { "id": "card1", "type": "ProfileCard", "events": { "Click": "OnCard", "MouseEnter": "OnHover" } } ] }""";
        const string code = """
            using Nelian.Forms;
            namespace App;
            public partial class ProfileCard { private void OnFollow() { btnFollow.Text = "Following"; } }
            public partial class MainForm
            {
                private void OnCard(UiEventArgs e) { card1.Visible = false; }
                private void OnHover(MouseEventArgs e) { }
            }
            """;
        var r = GeneratorHarness.RunMany(new[] { (@"C:\app\ProfileCard.pui.json", uc), (@"C:\app\MainForm.pui.json", form) }, code);
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.GeneratorDiagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
        Assert.Contains(r.Sources, s => s.Contains("partial class ProfileCard : global::Nelian.Forms.UserControl") && s.Contains("public ProfileCard(string id) : base(id)"));
        Assert.Contains(r.Sources, s => s.Contains("private readonly global::App.ProfileCard card1 = new global::App.ProfileCard(\"card1\");"));
    }

    [Fact]
    public void Validator_NeedsTheUserControlList_AndRejectsSelfNesting()
    {
        const string form = """{ "form": "App.F", "controls": [ { "id": "c", "type": "ProfileCard" } ] }""";
        Assert.Contains(SchemaCheck.Run(form).Issues, i => i.Id == "NUI006");
        var map = new Dictionary<string, string> { ["ProfileCard"] = "App.ProfileCard", ["App.ProfileCard"] = "App.ProfileCard" };
        Assert.DoesNotContain(SchemaCheck.Run(form, map).Issues, i => i.Severity == "error");
        const string self = """{ "userControl": "App.ProfileCard", "controls": [ { "id": "c", "type": "ProfileCard" } ] }""";
        Assert.Contains(SchemaCheck.Run(self, map).Issues, i => i.Id == "NUI012");
        Assert.True(SchemaCheck.Run(self, map).IsUserControl);
    }

    [Fact]
    public void Bind_OnAnInstance_AndUserControlIndex()
    {
        string dir = Path.Combine(Path.GetTempPath(), "nf-uc-" + Guid.NewGuid().ToString("N"));
        try
        {
            FormScaffold.CreateUserControl(dir, "App.ProfileCard");
            File.WriteAllText(Path.Combine(dir, "App.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(dir, "MainForm.pui.json"), """{ "form": "App.MainForm", "controls": [ { "id": "card1", "type": "ProfileCard" } ] }""");
            File.WriteAllText(Path.Combine(dir, "MainForm.cs"), "namespace App;\npublic partial class MainForm\n{\n}\n");
            Assert.Equal("App.ProfileCard", UserControlIndex.Scan(dir)["ProfileCard"]);
            var r = EventBinder.Bind(Path.Combine(dir, "MainForm.pui.json"), "card1");
            Assert.True(r.StubCreated);
            Assert.Contains("\"Click\": \"OnCard1Click\"", File.ReadAllText(Path.Combine(dir, "MainForm.pui.json")));
            // And the user control's own Load
            var r2 = EventBinder.Bind(Path.Combine(dir, "ProfileCard.pui.json"), "Form", "Load");
            Assert.Contains("OnLoad", File.ReadAllText(Path.Combine(dir, "ProfileCard.cs")));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void AddedInCode_KeepsItsOwnSchemaStyle_UnderStylesSetBeforeAdd()
    {
        var (f, _, _) = Start();
        var card = new StyledCard("s1");
        card.SetStyle("outline", "1px solid red");
        card.SetStyle("background", "#333");
        f.Controls.Add(card);
        var def = f.Schema["controls"]!.AsArray().Last()!;
        var style = def["style"]!.AsObject();
        Assert.Equal("1px solid red", (string?)style["outline"]);
        Assert.Equal("#333", (string?)style["background"]);   // code wins
        Assert.Equal(12, (double)style["borderRadius"]!);     // the user control's own schema stays
        Assert.Equal("top,left,right", (string?)def["anchor"]);
        Assert.Equal("#333", (string?)def["states"]!["hover"]!["background"]);
    }
}
