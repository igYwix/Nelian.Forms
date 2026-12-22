using Nelian.Forms.Schema;

namespace Nelian.Forms.Design;

/// <summary>
/// The user controls of a project ("userControl" schemas), by simple and full class name, as the
/// generator sees them: a form may place { "type": "ProfileCard" } or the full name.
/// </summary>
public static class UserControlIndex
{
    private static readonly string[] Skip = { "bin", "obj", ".git", ".vs", "node_modules", "packages" };

    /// <summary>The user controls of the project that owns the schema (nearest .csproj folder, else the schema's folder).</summary>
    public static IReadOnlyDictionary<string, string> ForSchema(string schemaPath) => Scan(ProjectDir(schemaPath));

    public static string ProjectDir(string path)
    {
        for (var d = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(path))!); d != null; d = d.Parent)
            if (d.EnumerateFiles("*.csproj").Any()) return d.FullName;
        return Path.GetDirectoryName(Path.GetFullPath(path))!;
    }

    /// <summary>Simple and full name -> full name. A simple name used twice (two namespaces) is left out.</summary>
    public static IReadOnlyDictionary<string, string> Scan(string dir)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, full, _) in List(dir))
        {
            map[full] = full;
            if (map.TryGetValue(name, out var prev) && prev != full) ambiguous.Add(name);
            else map[name] = full;
        }
        foreach (var a in ambiguous) map.Remove(a);
        return map;
    }

    /// <summary>Every user control schema under dir: (class name, full name, file).</summary>
    public static IEnumerable<(string Name, string FullName, string Path)> List(string dir)
    {
        var stack = new Stack<string>();
        stack.Push(dir);
        while (stack.Count > 0)
        {
            string d = stack.Pop();
            string[] files, dirs;
            try { files = Directory.GetFiles(d, "*.pui.json"); dirs = Directory.GetDirectories(d); }
            catch (Exception) { continue; }
            foreach (var f in files)
            {
                string text;
                try { text = File.ReadAllText(f); } catch (IOException) { continue; }
                if (!text.Contains("\"userControl\"")) continue;
                var m = SchemaValidator.Validate(text);
                if (m.IsUserControl && m.FullName.Length > 0) yield return (m.Name, m.FullName, f);
            }
            foreach (var sub in dirs)
                if (Array.IndexOf(Skip, Path.GetFileName(sub).ToLowerInvariant()) < 0) stack.Push(sub);
        }
    }
}
