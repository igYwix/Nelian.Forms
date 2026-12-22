using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Nelian.Forms.Design;

/// <summary>A method of the form's partial class, as written in the code file.</summary>
public sealed record CodeMethod(string Name, int Line, int Column, IReadOnlyList<string> ParameterTypes, string ReturnType, bool IsStatic);

/// <summary>
/// Syntax-only look at the user's partial class (no build needed), so a designer can show missing and
/// unbound handlers while the user works. The generator does the exact, semantic check at build time.
/// </summary>
public static class CodeInspector
{
    /// <summary>Methods of the class in one source file; empty if the class is not there.</summary>
    public static IReadOnlyList<CodeMethod> Methods(string source, string formFullName)
    {
        int dot = formFullName.LastIndexOf('.');
        string ns = dot < 0 ? "" : formFullName.Substring(0, dot);
        string name = dot < 0 ? formFullName : formFullName.Substring(dot + 1);
        var tree = CSharpSyntaxTree.ParseText(source);
        var result = new List<CodeMethod>();
        foreach (var cls in tree.GetCompilationUnitRoot().DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            if (cls.Identifier.ValueText != name || cls.Parent is TypeDeclarationSyntax) continue;
            string declared = string.Join(".", cls.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()));
            if (declared != ns) continue;
            foreach (var m in cls.Members.OfType<MethodDeclarationSyntax>())
            {
                var pos = m.Identifier.GetLocation().GetLineSpan().StartLinePosition;
                result.Add(new CodeMethod(
                    m.Identifier.ValueText,
                    pos.Line + 1,
                    pos.Character + 1,
                    m.ParameterList.Parameters.Select(p => p.Type?.ToString() ?? "").ToList(),
                    m.ReturnType.ToString(),
                    m.Modifiers.Any(SyntaxKind.StaticKeyword)));
            }
        }
        return result;
    }

    /// <summary>Methods in every .cs file of a folder (partial classes may be split).</summary>
    public static IReadOnlyList<CodeMethod> MethodsInFolder(string folder, string formFullName)
    {
        var all = new List<CodeMethod>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.cs"))
        {
            if (file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)) continue;
            string text;
            try { text = File.ReadAllText(file); } catch (IOException) { continue; }
            if (!text.Contains(formFullName.Substring(formFullName.LastIndexOf('.') + 1), StringComparison.Ordinal)) continue;
            all.AddRange(Methods(text, formFullName));
        }
        return all;
    }
}
