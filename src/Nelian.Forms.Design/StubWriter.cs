using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Nelian.Forms.Design;

/// <summary>Where a handler is (or was put): 1-based line/column of the first statement position.</summary>
public sealed record StubResult(string Path, int Line, int Column, bool Created, bool FileCreated);

/// <summary>
/// Adds an empty handler method to the user's partial class when it is missing. Existing code is
/// never changed or removed; the only edits are the new method and, if needed, a using directive.
/// </summary>
public static class StubWriter
{
    public static StubResult Ensure(string codePath, string formFullName, string handler, string argsType = "UiEventArgs", bool async = false)
    {
        SplitName(formFullName, out string ns, out string name);

        if (!File.Exists(codePath))
        {
            string created = FormScaffold.CodeFile(ns, name, Method(handler, argsType, async, "    ", "\n").TrimEnd('\n'));
            File.WriteAllText(codePath, created, new UTF8Encoding(true));
            return Locate(codePath, created, ns, name, handler, created: true, fileCreated: true)
                ?? throw new InvalidOperationException("Could not locate the generated stub");
        }

        var (text, encoding) = Read(codePath);
        var found = Locate(codePath, text, ns, name, handler, created: false, fileCreated: false);
        if (found != null) return found;

        var tree = CSharpSyntaxTree.ParseText(text);
        var cls = FindClass(tree.GetCompilationUnitRoot(), ns, name)
            ?? throw new InvalidOperationException($"{Path.GetFileName(codePath)} has no class '{formFullName}'");
        if (!cls.Modifiers.Any(SyntaxKind.PartialKeyword))
            throw new InvalidOperationException($"'{name}' in {Path.GetFileName(codePath)} must be 'partial'");

        string nl = text.Contains("\r\n") ? "\r\n" : "\n";
        string memberIndent = MemberIndent(text, cls);

        // Insert at the start of the line holding the class's closing brace.
        int close = cls.CloseBraceToken.SpanStart;
        int lineStart = text.LastIndexOf('\n', Math.Max(0, close - 1)) + 1;
        bool braceAlone = text.Substring(lineStart, close - lineStart).Trim().Length == 0;
        int insertAt = braceAlone ? lineStart : close;

        string method = Method(handler, argsType, async, memberIndent, nl);
        string prefix = cls.Members.Count > 0 ? nl : "";
        if (!braceAlone) prefix = nl + prefix;
        string updated = text.Insert(insertAt, prefix + method);

        updated = EnsureUsing(updated, nl, "Nelian.Forms", ns);
        if (async) updated = EnsureUsingIfNoImplicit(updated, nl, "System.Threading.Tasks", codePath);

        File.WriteAllText(codePath, updated, encoding);
        return Locate(codePath, updated, ns, name, handler, created: true, fileCreated: false)
            ?? throw new InvalidOperationException("Could not locate the generated stub");
    }

    /// <summary>The handler's position if the class already declares it.</summary>
    public static StubResult? Find(string codePath, string formFullName, string handler)
    {
        if (!File.Exists(codePath)) return null;
        SplitName(formFullName, out string ns, out string name);
        return Locate(codePath, Read(codePath).Text, ns, name, handler, false, false);
    }

    /// <summary>True if the source declares the class (in its namespace).</summary>
    public static bool DeclaresClass(string source, string formFullName)
    {
        SplitName(formFullName, out string ns, out string name);
        return FindClass(CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot(), ns, name) != null;
    }

    private static StubResult? Locate(string path, string text, string ns, string name, string handler, bool created, bool fileCreated)
    {
        var tree = CSharpSyntaxTree.ParseText(text);
        var cls = FindClass(tree.GetCompilationUnitRoot(), ns, name);
        var method = cls?.Members.OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.ValueText == handler);
        if (method == null) return null;

        // Caret on the first line inside the body (or on the name for expression-bodied methods).
        int pos;
        if (method.Body is { } body)
        {
            if (body.Statements.Count > 0) pos = body.Statements[0].SpanStart;
            else
            {
                var open = body.OpenBraceToken.GetLocation().GetLineSpan().StartLinePosition;
                var closeTok = body.CloseBraceToken.GetLocation().GetLineSpan().StartLinePosition;
                if (closeTok.Line - open.Line >= 2)
                {
                    // An empty line between the braces: put the caret there, indented.
                    var line = tree.GetText().Lines[open.Line + 1];
                    return new StubResult(path, open.Line + 2, line.Span.Length + 1, created, fileCreated);
                }
                pos = body.OpenBraceToken.Span.End;
            }
        }
        else pos = method.Identifier.SpanStart;

        var lp = tree.GetLineSpan(new Microsoft.CodeAnalysis.Text.TextSpan(pos, 0)).StartLinePosition;
        return new StubResult(path, lp.Line + 1, lp.Character + 1, created, fileCreated);
    }

    private static ClassDeclarationSyntax? FindClass(CompilationUnitSyntax root, string ns, string name)
    {
        foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            if (cls.Identifier.ValueText != name || cls.Parent is TypeDeclarationSyntax) continue;
            string declared = string.Join(".", cls.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()));
            if (declared == ns) return cls;
        }
        return null;
    }

    private static string Method(string handler, string argsType, bool async, string indent, string nl)
    {
        string sig = async ? $"private async Task {handler}({argsType} e)" : $"private void {handler}({argsType} e)";
        return indent + sig + nl + indent + "{" + nl + indent + "    " + nl + indent + "}" + nl;
    }

    private static string MemberIndent(string text, ClassDeclarationSyntax cls)
    {
        var member = cls.Members.FirstOrDefault();
        if (member != null)
        {
            int start = member.GetFirstToken().SpanStart;
            int lineStart = text.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
            string lead = text.Substring(lineStart, start - lineStart);
            if (lead.Trim().Length == 0) return lead;
        }
        int clsStart = cls.GetFirstToken().SpanStart;
        int ls = text.LastIndexOf('\n', Math.Max(0, clsStart - 1)) + 1;
        string clsIndent = text.Substring(ls, clsStart - ls);
        return (clsIndent.Trim().Length == 0 ? clsIndent : "") + "    ";
    }

    private static string EnsureUsing(string text, string nl, string ns, string formNamespace)
    {
        if (formNamespace == ns || formNamespace.StartsWith(ns + ".", StringComparison.Ordinal)) return text;
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        if (root.Usings.Any(u => u.Name?.ToString() == ns && u.Alias == null && u.StaticKeyword.IsKind(SyntaxKind.None))) return text;
        // Assume a project-wide 'global using Nelian.Forms;' only if this file declares it.
        if (root.Usings.Count > 0)
        {
            var last = root.Usings[^1];
            return text.Insert(last.FullSpan.End, $"using {ns};{nl}");
        }
        return $"using {ns};{nl}{nl}" + text;
    }

    private static string EnsureUsingIfNoImplicit(string text, string nl, string ns, string codePath)
    {
        // SDK projects with ImplicitUsings (in the .csproj or a Directory.Build.props) already import it.
        if (HasImplicitUsings(Path.GetDirectoryName(Path.GetFullPath(codePath))!)) return text;
        return EnsureUsing(text, nl, ns, "");
    }

    internal static bool HasImplicitUsings(string dir)
    {
        bool projectSeen = false;
        for (var d = new DirectoryInfo(dir); d != null; d = d.Parent)
        {
            var files = d.GetFiles("*.csproj").Concat(d.GetFiles("Directory.Build.props")).ToList();
            projectSeen |= files.Any(f => f.Extension == ".csproj");
            foreach (var f in files)
            {
                string content = File.ReadAllText(f.FullName);
                if (content.Contains("<ImplicitUsings>enable</ImplicitUsings>", StringComparison.OrdinalIgnoreCase) ||
                    content.Contains("<ImplicitUsings>true</ImplicitUsings>", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (projectSeen && d.GetFiles("Directory.Build.props").Length == 0 && d.GetFiles("*.sln*").Length > 0)
                break;   // stop at the solution root
        }
        return false;
    }

    internal static (string Text, Encoding Encoding) Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var enc = new UTF8Encoding(bom);
        return (enc.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)), enc);
    }

    private static void SplitName(string full, out string ns, out string name)
    {
        int dot = full.LastIndexOf('.');
        ns = dot < 0 ? "" : full.Substring(0, dot);
        name = dot < 0 ? full : full.Substring(dot + 1);
    }
}
