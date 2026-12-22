using Nelian.Forms.Schema;

namespace Nelian.Forms.Design;

/// <summary>One schema problem, with a 1-based position.</summary>
public sealed record SchemaIssue(string Id, string Severity, string Message, int Line, int Column, int EndLine, int EndColumn)
{
    /// <summary>MSBuild/VS Code format: file(line,col): error NUI006: message</summary>
    public string Format(string file) => $"{file}({Line},{Column}): {Severity} {Id}: {Message}";
}

/// <summary>What a schema describes, for tools (Cheren IDE's control tree, the CLI).</summary>
public sealed record SchemaSummary(
    string FormClass,
    IReadOnlyList<(string Id, string Type)> Controls,
    IReadOnlyList<(string Control, string Event, string Handler)> Events,
    IReadOnlyList<SchemaIssue> Issues,
    bool IsUserControl = false)
{
    public bool HasErrors => Issues.Any(i => i.Severity == "error");
}

/// <summary>A control type as tools see it (toolbox, inspector).</summary>
public sealed record ControlTypeInfo(string Name, bool IsContainer, IReadOnlyList<string> Events, string DefaultEvent, IReadOnlyList<string> Properties,
    IReadOnlyList<string>? Children, IReadOnlyList<string>? Parents, bool Visual);

/// <summary>Everything a designer needs to know about the schema vocabulary.</summary>
public sealed record SchemaCatalog(
    IReadOnlyList<ControlTypeInfo> Controls,
    IReadOnlyList<string> CommonProperties,
    IReadOnlyList<string> FormProperties,
    IReadOnlyList<string> FormEvents,
    IReadOnlyList<string> AnimationTriggers,
    IReadOnlyList<string> AnimationPresets,
    IReadOnlyList<string> Docks, IReadOnlyList<string> CommonEvents,
    ControlTypeInfo UserControl, IReadOnlyList<string> UserControlEvents);

/// <summary>The same rules the build uses (the generator links the same source).</summary>
public static class SchemaCheck
{
    /// <param name="schemaText">The *.pui.json text.</param>
    /// <param name="userControls">The project's user controls (UserControlIndex), so forms may place them.</param>
    public static SchemaSummary Run(string schemaText, IReadOnlyDictionary<string, string>? userControls = null)
    {
        var model = SchemaValidator.Validate(schemaText, userControls);
        var lines = new LineMap(schemaText);
        var issues = model.Diagnostics
            .Select(d =>
            {
                var (l1, c1) = lines.At(d.Start);
                var (l2, c2) = lines.At(d.End);
                return new SchemaIssue(d.Id, d.Severity.ToString().ToLowerInvariant(), d.Message, l1, c1, l2, c2);
            })
            .ToList();
        return new SchemaSummary(
            model.FullName,
            model.Controls.Select(c => (c.Id, c.UserControl ?? c.Type)).ToList(),
            model.Events.Select(e => (e.ControlId.Length == 0 ? "Form" : e.ControlId, e.Event, e.Handler)).ToList(),
            issues,
            model.IsUserControl);
    }

    /// <summary>Events a control type supports ("Form" for the form itself); null for an unknown type.</summary>
    public static IReadOnlyList<string>? EventsOf(string type) =>
        type == "Form" ? Catalog.FormEvents : Catalog.Find(type)?.Events;

    public static IReadOnlyList<string> ControlTypes => Catalog.Kinds.Select(k => k.Name).ToList();

    public static SchemaCatalog Describe() => new(
        Catalog.Kinds.Select(k => new ControlTypeInfo(k.Name, k.IsContainer, k.Events, EventBinder.DefaultEvent(k.Name, k.OwnEvents), k.Properties, k.Children, k.Parents, k.Visual)).ToList(),
        Catalog.CommonProperties,
        Catalog.FormProperties,
        Catalog.FormEvents,
        Catalog.AnimationTriggers,
        Catalog.AnimationPresets,
        Catalog.Docks,
        Catalog.CommonEvents,
        Info(Catalog.UserControlKind),
        Catalog.UserControlEvents);

    private static ControlTypeInfo Info(ControlKind k) =>
        new(k.Name, k.IsContainer, k.Events, EventBinder.DefaultEvent(k.Name, k.OwnEvents), k.Properties, k.Children, k.Parents, k.Visual);
}

/// <summary>Offset to 1-based line/column.</summary>
internal sealed class LineMap
{
    private readonly List<int> _starts = new() { 0 };

    public LineMap(string text)
    {
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\n') _starts.Add(i + 1);
    }

    public (int Line, int Column) At(int offset)
    {
        int idx = _starts.BinarySearch(offset);
        if (idx < 0) idx = ~idx - 1;
        return (idx + 1, offset - _starts[idx] + 1);
    }
}
