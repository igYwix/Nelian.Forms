using System.Text;
using Nelian.Forms.Schema;

namespace Nelian.Forms.Design;

/// <summary>
/// Small, layout-preserving edits to a *.pui.json: the text is changed only where needed, so a
/// hand-formatted schema keeps its formatting and diffs stay one line long.
/// </summary>
public static class SchemaEditor
{
    /// <summary>The handler bound to an event, or null.</summary>
    public static string? GetHandler(string schemaText, string controlId, string evt)
    {
        var target = FindTarget(JsonReader.Parse(schemaText), controlId);
        var h = target?["events"]?[evt];
        if (h == null) return null;
        return h.IsString ? h.Text : h["handler"]?.Text;
    }

    /// <summary>The control's type ("Form" for the form), or null if there is no such control.</summary>
    public static string? GetControlType(string schemaText, string controlId)
    {
        var root = JsonReader.Parse(schemaText);
        if (IsForm(controlId)) return "Form";
        return FindControl(root, controlId)?["type"]?.Text;
    }

    /// <summary>Adds <c>"evt": "handler"</c> to the control (or the form). Returns the new text.</summary>
    public static string SetHandler(string schemaText, string controlId, string evt, string handler)
    {
        var root = JsonReader.Parse(schemaText);
        var target = FindTarget(root, controlId) ?? throw new InvalidOperationException($"No control '{controlId}' in the schema");

        string pair = $"{Quote(evt)}: {Quote(handler)}";
        var events = target["events"];
        if (events != null)
        {
            if (events.Kind != JsonKind.Object)
                throw new InvalidOperationException($"\"events\" of '{controlId}' is not an object");
            var existing = events[evt];
            if (existing != null)
            {
                // Rebind: replace the name, keep { "busy": ... } if present.
                var nameNode = existing.IsString ? existing : existing["handler"];
                if (nameNode == null) throw new InvalidOperationException($"Event '{evt}' of '{controlId}' has no handler name");
                return Replace(schemaText, nameNode.Start, nameNode.End, Quote(handler));
            }
            return AddMember(schemaText, events, pair);
        }
        return AddMember(schemaText, target, $"{Quote("events")}: {{ {pair} }}");
    }

    private static string AddMember(string text, JsonNode obj, string member)
    {
        int close = obj.End - 1;                       // the '}'
        bool empty = obj.Members!.Count == 0;
        bool multiLine = text.IndexOf('\n', obj.Start, obj.End - obj.Start) >= 0;

        if (!multiLine || empty)
        {
            // { "a": 1 }  ->  { "a": 1, "b": 2 }
            int insertAt = empty ? obj.Start + 1 : obj.Members![^1].Value.End;
            string s = empty ? " " + member + " " : ", " + member;
            if (empty) return text.Substring(0, insertAt) + s + text.Substring(close);
            return text.Insert(insertAt, s);
        }

        // Multi-line: a new line with the indentation of the last member.
        var last = obj.Members![^1];
        string nl = text.Contains("\r\n") ? "\r\n" : "\n";
        string indent = IndentOf(text, last.Key.Start);
        return text.Insert(last.Value.End, "," + nl + indent + member);
    }

    private static string IndentOf(string text, int offset)
    {
        int lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        var sb = new StringBuilder();
        for (int i = lineStart; i < offset && (text[i] == ' ' || text[i] == '\t'); i++) sb.Append(text[i]);
        return sb.ToString();
    }

    private static string Replace(string text, int start, int end, string with) => text.Substring(0, start) + with + text.Substring(end);

    private static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static bool IsForm(string id) => id.Length == 0 || id == "Form";

    private static JsonNode? FindTarget(JsonNode root, string controlId) => IsForm(controlId) ? root : FindControl(root, controlId);

    internal static JsonNode? FindControl(JsonNode root, string id)
    {
        var stack = new Stack<JsonNode>();
        if (root["controls"]?.Items is { } top)
            for (int i = top.Count - 1; i >= 0; i--) stack.Push(top[i]);
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            if (c.Kind != JsonKind.Object) continue;
            if (c["id"]?.Text == id) return c;
            if (c["children"]?.Items is { } kids)
                for (int i = kids.Count - 1; i >= 0; i--) stack.Push(kids[i]);
        }
        return null;
    }

    /// <summary>All handler names in use (for unique naming).</summary>
    public static IReadOnlyList<string> Handlers(string schemaText) =>
        SchemaValidator.Validate(schemaText).Events.Select(e => e.Handler).ToList();
}
