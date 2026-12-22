using System.Diagnostics;

namespace Nelian.Forms.Design;

/// <summary>
/// Opens a file at a line in the user's editor. Order: the editor asked for, NFORMS_EDITOR
/// (a template such as "subl {file}:{line}:{col}"), then VS Code, Rider, Visual Studio.
/// </summary>
public static class EditorLauncher
{
    public static IReadOnlyList<string> Known => new[] { "code", "rider", "vs", "notepad++" };

    /// <returns>The editor that was started, or null if none could be found.</returns>
    public static string? Open(string file, int line, int column = 1, string? editor = null)
    {
        file = Path.GetFullPath(file);
        string? template = editor != null && editor.Contains("{file}") ? editor : null;
        template ??= editor == null ? Environment.GetEnvironmentVariable("NFORMS_EDITOR") : null;
        if (!string.IsNullOrWhiteSpace(template))
            return StartTemplate(template!, file, line, column) ? template : null;

        var order = editor != null ? new[] { editor } : Known;
        foreach (var name in order)
            if (TryStart(name, file, line, column))
                return name;
        return null;
    }

    private static bool TryStart(string name, string file, int line, int col)
    {
        switch (name.ToLowerInvariant())
        {
            case "code":
            case "vscode":
                return Run(Which("code"), "--reuse-window", "--goto", $"{file}:{line}:{col}");
            case "rider":
                return Run(Which("rider") ?? Which("rider64"), "--line", line.ToString(), "--column", (col - 1).ToString(), file);
            case "vs":
            case "devenv":
                return Run(Which("devenv") ?? VisualStudio(), "/edit", file, "/command", $"Edit.GoTo {line}");
            case "notepad++":
                return Run(Which("notepad++") ?? ProgramFile(@"Notepad++\notepad++.exe"), $"-n{line}", $"-c{col}", file);
            default:
                return Run(Which(name), file);
        }
    }

    private static bool StartTemplate(string template, string file, int line, int col)
    {
        // Split first, then fill in: a path with spaces stays one argument.
        var parts = SplitCommand(template)
            .Select(p => p.Replace("{file}", file).Replace("{line}", line.ToString()).Replace("{col}", col.ToString()))
            .ToList();
        if (parts.Count == 0) return false;
        return Run(Which(parts[0]) ?? parts[0], parts.Skip(1).ToArray());
    }

    private static bool Run(string? exe, params string[] args)
    {
        if (exe == null) return false;
        try
        {
            var psi = new ProcessStartInfo { UseShellExecute = false, CreateNoWindow = true };
            if (OperatingSystem.IsWindows() && (exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)))
            {
                // Batch launchers (code.cmd) need cmd.exe; quote every part for it.
                psi.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
                psi.Arguments = "/d /s /c \"" + string.Join(" ", new[] { exe }.Concat(args).Select(CmdQuote)) + "\"";
            }
            else
            {
                psi.FileName = exe;
                foreach (var a in args) psi.ArgumentList.Add(a);
            }
            using var p = Process.Start(psi);
            return p != null;
        }
        catch
        {
            return false;
        }
    }

    private static string CmdQuote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    /// <summary>Full path of a command on PATH (with PATHEXT on Windows).</summary>
    public static string? Which(string command)
    {
        if (Path.IsPathRooted(command)) return File.Exists(command) ? command : null;
        var exts = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries)
            : new[] { "" };
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var ext in exts)
            {
                string candidate = Path.Combine(dir.Trim('"'), command + ext.ToLowerInvariant());
                if (File.Exists(candidate)) return candidate;
            }
        return null;
    }

    private static string? ProgramFile(string relative)
    {
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            if (root.Length == 0) continue;
            string p = Path.Combine(root, relative);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    private static string? VisualStudio()
    {
        if (!OperatingSystem.IsWindows()) return null;
        string? vswhere = ProgramFile(@"Microsoft Visual Studio\Installer\vswhere.exe");
        if (vswhere == null) return null;
        try
        {
            var psi = new ProcessStartInfo(vswhere) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-latest", "-property", "productPath" }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            string path = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit(5000);
            return File.Exists(path) ? path : null;
        }
        catch { return null; }
    }

    private static List<string> SplitCommand(string s)
    {
        var parts = new List<string>();
        var cur = new System.Text.StringBuilder();
        bool quoted = false;
        foreach (char c in s)
        {
            if (c == '"') { quoted = !quoted; continue; }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (cur.Length > 0) { parts.Add(cur.ToString()); cur.Clear(); }
                continue;
            }
            cur.Append(c);
        }
        if (cur.Length > 0) parts.Add(cur.ToString());
        return parts;
    }
}
