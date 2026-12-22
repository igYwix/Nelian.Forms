using System.Text.Json;
using Nelian.Forms.Design;

// nforms: the command-line face of Nelian.Forms.Design (Cheren IDE calls the same library).
return Cli.Run(args);

internal static class Cli
{
    private const string Usage = """
        nforms - Nelian.Forms command line

          nforms new-project <Name> [--dir <parent folder>] [--source <package folder or URL>] [--version <x.y.z>]
              Create a Nelian.Forms app: Name/Name.csproj, Program.cs, MainForm, assets/.
              --source writes a nuget.config (default: NELIAN_FORMS_FEED, else nuget.org).

          nforms new <Namespace.FormName> [--dir <folder>] [--title <text>]
              Create FormName.pui.json and FormName.cs.

          nforms check <file.pui.json>...
              Validate schemas (same rules as the build). Exit code 1 on errors.

          nforms bind <file.pui.json> <controlId|Form> [Event] [--handler <Name>] [--code <File.cs>]
                      [--async] [--open [editor]] [--json]
              The designer's double-click: bind the event in the schema (default event if omitted),
              add an empty handler to the partial class if it has none, print file:line:col.
              --open starts the editor there (code, rider, vs, notepad++ or a template such as
              "subl {file}:{line}:{col}"; default: NFORMS_EDITOR, then the first one found).

          nforms open <file> <line> [column] [--editor <editor>]
              Open a file at a line.

          nforms events <Type>
              List the events of a control type (Button, TextBox... or Form).
        """;

    public static int Run(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            Console.WriteLine(Usage);
            return args.Length == 0 ? 2 : 0;
        }

        try
        {
            return args[0] switch
            {
                "new" => New(args[1..]),
                "new-project" => NewProject(args[1..]),
                "check" => Check(args[1..]),
                "bind" => Bind(args[1..]),
                "open" => Open(args[1..]),
                "events" => Events(args[1..]),
                _ => Fail($"Unknown command '{args[0]}'. Run 'nforms --help'."),
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or UnauthorizedAccessException)
        {
            return Fail(ex.Message);
        }
    }

    private static int New(string[] a)
    {
        var (pos, opt) = Parse(a, "dir", "title");
        if (pos.Count != 1) return Fail("Usage: nforms new <Namespace.FormName> [--dir <folder>] [--title <text>]");
        var r = FormScaffold.Create(opt.GetValueOrDefault("dir") ?? ".", pos[0], opt.GetValueOrDefault("title"));
        Console.WriteLine($"Created {r.SchemaPath}");
        Console.WriteLine($"Created {r.CodePath}");
        return 0;
    }

    private static int NewProject(string[] a)
    {
        var (pos, opt) = Parse(a, "dir", "source", "version");
        if (pos.Count != 1) return Fail("Usage: nforms new-project <Name> [--dir <parent>] [--source <folder|url>] [--version <x.y.z>]");
        var r = ProjectScaffold.Create(new ProjectScaffold.Options(
            opt.GetValueOrDefault("dir") ?? ".", pos[0], opt.GetValueOrDefault("version"),
            opt.GetValueOrDefault("source") ?? ProjectScaffold.DefaultSource()));
        foreach (var w in r.Warnings) Console.Error.WriteLine("warning: " + w);
        Console.WriteLine($"Created {r.Directory}");
        Console.WriteLine($"  dotnet run --project \"{r.ProjectPath}\"");
        return 0;
    }

    private static int Check(string[] a)
    {
        if (a.Length == 0) return Fail("Usage: nforms check <file.pui.json>...");
        int errors = 0;
        foreach (var file in a)
        {
            var summary = SchemaCheck.Run(File.ReadAllText(file));
            foreach (var issue in summary.Issues)
                (issue.Severity == "error" ? Console.Error : Console.Out).WriteLine(issue.Format(file));
            if (summary.HasErrors) errors++;
            else Console.WriteLine($"{file}: {summary.FormClass}, {summary.Controls.Count} controls, {summary.Events.Count} events");
        }
        return errors == 0 ? 0 : 1;
    }

    private static int Bind(string[] a)
    {
        var (pos, opt) = Parse(a, "handler", "code", "open?", "editor");
        if (pos.Count is < 2 or > 3) return Fail("Usage: nforms bind <file.pui.json> <controlId|Form> [Event] [--handler <Name>] [--open]");

        var r = EventBinder.Bind(pos[0], pos[1], pos.Count > 2 ? pos[2] : null, opt.GetValueOrDefault("handler"), opt.GetValueOrDefault("code"), opt.ContainsKey("async"));

        string? editor = null;
        if (opt.ContainsKey("open"))
        {
            editor = EditorLauncher.Open(r.CodePath, r.Line, r.Column, opt.GetValueOrDefault("open") ?? opt.GetValueOrDefault("editor"));
            if (editor == null) Console.Error.WriteLine("No editor found; set NFORMS_EDITOR or pass --open <editor>.");
        }

        if (opt.ContainsKey("json"))
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schema = r.SchemaPath, code = r.CodePath, control = r.ControlId, @event = r.Event, handler = r.Handler,
                line = r.Line, column = r.Column, schemaChanged = r.SchemaChanged, stubCreated = r.StubCreated, fileCreated = r.FileCreated, editor,
            }));
            return 0;
        }

        Console.WriteLine($"{r.ControlId}.{r.Event} -> {r.Handler}");
        Console.WriteLine(r.SchemaChanged ? $"  schema: bound in {Path.GetFileName(r.SchemaPath)}" : "  schema: already bound");
        Console.WriteLine(r.FileCreated ? $"  code:   created {Path.GetFileName(r.CodePath)}" : r.StubCreated ? $"  code:   stub added to {Path.GetFileName(r.CodePath)}" : "  code:   handler exists, nothing changed");
        Console.WriteLine($"{r.CodePath}:{r.Line}:{r.Column}");
        return 0;
    }

    private static int Open(string[] a)
    {
        var (pos, opt) = Parse(a, "editor");
        if (pos.Count is < 2 or > 3 || !int.TryParse(pos[1], out int line)) return Fail("Usage: nforms open <file> <line> [column] [--editor <editor>]");
        int col = pos.Count == 3 && int.TryParse(pos[2], out int c) ? c : 1;
        var editor = EditorLauncher.Open(pos[0], line, col, opt.GetValueOrDefault("editor"));
        if (editor == null) return Fail("No editor found; set NFORMS_EDITOR or pass --editor.");
        Console.WriteLine($"Opened in {editor}");
        return 0;
    }

    private static int Events(string[] a)
    {
        if (a.Length != 1) return Fail("Usage: nforms events <Type>   (types: Form, " + string.Join(", ", SchemaCheck.ControlTypes) + ")");
        var events = SchemaCheck.EventsOf(a[0]);
        if (events == null) return Fail($"Unknown type '{a[0]}'. Types: Form, {string.Join(", ", SchemaCheck.ControlTypes)}");
        string def = EventBinder.DefaultEvent(a[0], events);
        foreach (var e in events) Console.WriteLine(e == def ? e + "  (default)" : e);
        return 0;
    }

    /// <summary>Positional args and --options. "name?" = value optional; flags without values get "".</summary>
    private static (List<string> Positional, Dictionary<string, string?> Options) Parse(string[] a, params string[] valued)
    {
        var withValue = valued.Where(v => !v.EndsWith('?')).ToHashSet();
        var optionalValue = valued.Where(v => v.EndsWith('?')).Select(v => v.TrimEnd('?')).ToHashSet();
        var pos = new List<string>();
        var opt = new Dictionary<string, string?>();
        for (int i = 0; i < a.Length; i++)
        {
            if (!a[i].StartsWith("--")) { pos.Add(a[i]); continue; }
            string key = a[i][2..];
            if (withValue.Contains(key))
            {
                if (i + 1 >= a.Length) throw new ArgumentException($"--{key} needs a value");
                opt[key] = a[++i];
            }
            else if (optionalValue.Contains(key) && i + 1 < a.Length && !a[i + 1].StartsWith("--"))
            {
                // --open code  vs  --open (then the next positional would be swallowed: only known editors count)
                if (EditorLauncher.Known.Contains(a[i + 1]) || a[i + 1].Contains("{file}")) opt[key] = a[++i];
                else opt[key] = null;
            }
            else opt[key] = null;
        }
        return (pos, opt);
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine("nforms: " + message);
        return 1;
    }
}
