using System.Text;
using Nelian.Forms.Schema;

namespace Nelian.Forms.Design;

/// <summary>Result of a double-click: what was bound and where the editor should go.</summary>
public sealed record BindResult(
    string SchemaPath,
    string CodePath,
    string ControlId,
    string Event,
    string Handler,
    int Line,
    int Column,
    bool SchemaChanged,
    bool StubCreated,
    bool FileCreated);

/// <summary>
/// The designer's double-click, as one operation:
/// 1. the event gets a handler name in the schema (an existing binding is reused),
/// 2. the partial class gets an empty handler if it has none (nothing else is touched),
/// 3. the caller gets file/line/column for the editor.
/// The generator picks up both files on the next build.
/// </summary>
public static class EventBinder
{
    /// <param name="schemaPath">The *.pui.json file.</param>
    /// <param name="controlId">Control id, or "Form" for Load/Shown/Closing.</param>
    /// <param name="evt">Event name; null = the control type's default event (Click, TextChanged...).</param>
    /// <param name="handler">Handler name; null = keep the bound one or pick one (btnLogin + Click = OnLoginClick).</param>
    /// <param name="codePath">The partial class file; null = Name.cs next to the schema, or any .cs there declaring the class.</param>
    /// <param name="async">Create the stub as 'async Task' (not for Closing).</param>
    public static BindResult Bind(string schemaPath, string controlId, string? evt = null, string? handler = null, string? codePath = null, bool async = false)
    {
        schemaPath = Path.GetFullPath(schemaPath);
        var (text, encoding) = StubWriter.Read(schemaPath);

        var userControls = UserControlIndex.ForSchema(schemaPath);
        var model = SchemaValidator.Validate(text, userControls);
        if (model.FullName.Length == 0)
            throw new InvalidOperationException("The schema has no valid \"form\" class name: " + string.Join("; ", model.Diagnostics.Select(d => d.Message)));

        string type = SchemaEditor.GetControlType(text, controlId)
            ?? throw new InvalidOperationException($"No control '{controlId}' in {Path.GetFileName(schemaPath)}");
        var events = (controlId == "Form" && model.IsUserControl ? Catalog.UserControlEvents : SchemaCheck.EventsOf(type))
            ?? (userControls.ContainsKey(type) ? Catalog.UserControlKind.Events : null)
            ?? throw new InvalidOperationException($"Unknown control type '{type}'");
        if (userControls.ContainsKey(type) && Catalog.Find(type) == null) type = "UserControl";
        evt ??= DefaultEvent(type, events);
        if (evt.Length == 0)
            throw new InvalidOperationException($"{type} '{controlId}' has no events");
        if (!events.Contains(evt))
            throw new InvalidOperationException($"{type} '{controlId}' has no event '{evt}'. Known: {string.Join(", ", events)}");
        if (handler != null && !Identifier.IsValid(handler))
            throw new InvalidOperationException($"'{handler}' is not a valid C# method name");

        // 1. Schema
        string? bound = SchemaEditor.GetHandler(text, controlId, evt);
        var taken = SchemaEditor.Handlers(text);
        // A user control's own Load is "OnLoad" (not "OnFormLoad").
        string name = handler ?? bound ?? (controlId == "Form" && model.IsUserControl && !taken.Contains("On" + evt) ? "On" + evt
            : HandlerNaming.Suggest(controlId == "Form" ? "" : controlId, evt, taken));
        bool schemaChanged = false;
        if (bound != name)
        {
            string updated = SchemaEditor.SetHandler(text, controlId, evt, name);
            var check = SchemaValidator.Validate(updated, userControls);
            var error = check.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error);
            if (error != null)
                throw new InvalidOperationException("Binding would make the schema invalid: " + error.Message);
            File.WriteAllText(schemaPath, updated, encoding);
            schemaChanged = true;
        }

        // 2. Code
        codePath ??= FindCodeFile(schemaPath, model.FullName);
        string args = model.Events.FirstOrDefault(e => e.Handler == name)?.ArgsType
            ?? (controlId == "Form" ? Catalog.FormArgsFor(evt) : Catalog.Find(type)?.ArgsFor(evt) ?? "Nelian.Forms.UiEventArgs");
        string shortArgs = args.Substring(args.LastIndexOf('.') + 1);
        var stub = StubWriter.Ensure(codePath, model.FullName, name, shortArgs, async && evt != "Closing");

        return new BindResult(schemaPath, stub.Path, controlId, evt, name, stub.Line, stub.Column, schemaChanged, stub.Created, stub.FileCreated);
    }

    /// <summary>The name Bind would pick: the bound one, else On + id stem + event, unique in the schema.</summary>
    public static string SuggestHandler(string schemaText, string controlId, string evt) =>
        SchemaEditor.GetHandler(schemaText, controlId, evt)
        ?? HandlerNaming.Suggest(controlId == "Form" ? "" : controlId, evt, SchemaEditor.Handlers(schemaText));

    /// <summary>The event a designer binds on double-click, as WinForms does (Button = Click, TextBox = TextChanged).</summary>
    public static string DefaultEvent(string type, IReadOnlyList<string> events) => DefaultOwn(type, events.Where(e => Array.IndexOf(Catalog.CommonEvents, e) < 0).ToList());

    private static string DefaultOwn(string type, IReadOnlyList<string> events) => type switch
    {
        "Form" => "Load",
        "TextBox" => "TextChanged",
        "CheckBox" or "RadioButton" => "CheckedChanged",
        "DataGrid" => "CellDoubleClick",
        "TreeView" => "AfterSelect",
        "ListView" => "SelectedIndexChanged",
        _ when events.Contains("Click") => "Click",
        _ => events.Count > 0 ? events[0] : "",   // ProgressBar, MenuStrip: no events
    };

    /// <summary>Name.cs next to Name.pui.json, else a .cs in the same folder that declares the class.</summary>
    public static string FindCodeFile(string schemaPath, string formFullName)
    {
        string dir = Path.GetDirectoryName(schemaPath)!;
        string baseName = Path.GetFileName(schemaPath);
        baseName = baseName.Substring(0, baseName.Length - ".pui.json".Length);
        string conventional = Path.Combine(dir, baseName + ".cs");
        if (File.Exists(conventional)) return conventional;

        string name = formFullName.Substring(formFullName.LastIndexOf('.') + 1);
        foreach (var cs in Directory.EnumerateFiles(dir, "*.cs"))
        {
            if (cs.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)) continue;
            string content = File.ReadAllText(cs, Encoding.UTF8);
            if (content.Contains("class " + name, StringComparison.Ordinal) && StubWriter.DeclaresClass(content, formFullName))
                return cs;
        }
        return conventional;   // created on demand
    }
}
