using System.Text;

namespace Nelian.Forms.Design;

/// <summary>New form files: Name.pui.json + Name.cs.</summary>
public static class FormScaffold
{
    public sealed record Result(string SchemaPath, string CodePath);

    /// <summary>New user control files: Name.pui.json ("userControl") + Name.cs.</summary>
    public static Result CreateUserControl(string directory, string fullName)
    {
        int dot = fullName.LastIndexOf('.');
        string ns = dot < 0 ? "" : fullName.Substring(0, dot);
        string name = dot < 0 ? fullName : fullName.Substring(dot + 1);
        Directory.CreateDirectory(directory);
        string schemaPath = Path.Combine(directory, name + ".pui.json");
        string codePath = Path.Combine(directory, name + ".cs");
        if (File.Exists(schemaPath)) throw new IOException(schemaPath + " already exists");
        if (File.Exists(codePath)) throw new IOException(codePath + " already exists");
        File.WriteAllText(schemaPath, $$"""
            {
              "userControl": "{{fullName}}",
              "width": 320,
              "height": 120,
              "controls": [
                { "id": "lblTitle", "type": "Label", "text": "{{name}}", "variant": "subtitle", "x": 16, "y": 16, "width": 288, "anchor": "top,left,right" }
              ]
            }

            """, new UTF8Encoding(false));
        File.WriteAllText(codePath, CodeFile(ns, name, null), new UTF8Encoding(true));
        return new Result(schemaPath, codePath);
    }

    public static Result Create(string directory, string formFullName, string? title = null)
    {
        int dot = formFullName.LastIndexOf('.');
        string ns = dot < 0 ? "" : formFullName.Substring(0, dot);
        string name = dot < 0 ? formFullName : formFullName.Substring(dot + 1);

        Directory.CreateDirectory(directory);
        string schemaPath = Path.Combine(directory, name + ".pui.json");
        string codePath = Path.Combine(directory, name + ".cs");
        if (File.Exists(schemaPath)) throw new IOException(schemaPath + " already exists");
        if (File.Exists(codePath)) throw new IOException(codePath + " already exists");

        File.WriteAllText(schemaPath, Schema(formFullName, title ?? name), new UTF8Encoding(false));
        File.WriteAllText(codePath, CodeFile(ns, name, null), new UTF8Encoding(true));
        return new Result(schemaPath, codePath);
    }

    public static string Schema(string formFullName, string title) =>
        $$"""
        {
          "form": "{{formFullName}}",
          "title": "{{title.Replace("\"", "\\\"")}}",
          "width": 640,
          "height": 420,
          "theme": "system",
          "controls": [
            { "id": "lblTitle", "type": "Label", "text": "{{title.Replace("\"", "\\\"")}}", "variant": "subtitle", "x": 24, "y": 24, "width": 592, "anchor": "top,left,right" },
            { "id": "btnOk", "type": "Button", "text": "OK", "variant": "accent", "x": 504, "y": 364, "width": 112, "anchor": "bottom,right" }
          ]
        }

        """;

    /// <summary>The user's half of the form. <paramref name="members"/> (indented by 4) goes inside the class.</summary>
    public static string CodeFile(string ns, string name, string? members)
    {
        var sb = new StringBuilder();
        sb.Append("using Nelian.Forms;\n\n");
        if (ns.Length > 0) sb.Append("namespace ").Append(ns).Append(";\n\n");
        sb.Append("public partial class ").Append(name).Append('\n');
        sb.Append("{\n");
        if (!string.IsNullOrEmpty(members)) sb.Append(members).Append('\n');
        sb.Append("}\n");
        return sb.ToString();
    }
}
