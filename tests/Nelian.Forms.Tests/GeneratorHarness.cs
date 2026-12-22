using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Nelian.Forms.Generator;

namespace Nelian.Forms.Tests;

/// <summary>Runs the source generator on in-memory files and compiles the result.</summary>
internal static class GeneratorHarness
{
    public sealed record Result(
        ImmutableArray<Diagnostic> GeneratorDiagnostics,
        ImmutableArray<Diagnostic> CompileDiagnostics,
        string[] Sources)
    {
        public IEnumerable<Diagnostic> Errors => CompileDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error);
        public IEnumerable<string> Ids => GeneratorDiagnostics.Concat(CompileDiagnostics).Select(d => d.Id);
        public Diagnostic? Find(string id) => GeneratorDiagnostics.Concat(CompileDiagnostics).FirstOrDefault(d => d.Id == id);
    }

    private static readonly Lazy<MetadataReference[]> References = new(() =>
    {
        var tpa = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        return tpa.Where(p => Path.GetFileName(p).StartsWith("System.") || Path.GetFileName(p) is "mscorlib.dll" or "netstandard.dll")
            .Append(typeof(Form).Assembly.Location)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray();
    });

    public static Result Run(string schema, string code, bool hotReload = false, string schemaPath = @"C:\app\TestForm.pui.json") =>
        RunMany(new[] { (schemaPath, schema) }, code, hotReload);

    /// <summary>Several schemas in one project (forms and user controls).</summary>
    public static Result RunMany((string Path, string Schema)[] schemas, string code, bool hotReload = false)
    {
        var tree = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Latest), path: "TestForm.cs");
        var compilation = CSharpCompilation.Create("TestApp", new[] { tree, Usings() }, References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var driver = CSharpGeneratorDriver.Create(
            new[] { new FormGenerator().AsSourceGenerator() },
            schemas.Select(x => (AdditionalText)new MemoryText(x.Path, x.Schema)).ToArray(),
            (CSharpParseOptions)tree.Options,
            new Options(hotReload));

        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var genDiags);
        var run = driver.RunGenerators(compilation).GetRunResult();
        var sources = run.Results.SelectMany(r => r.GeneratedSources).Select(s => s.SourceText.ToString()).ToArray();
        return new Result(genDiags, output.GetDiagnostics(), sources);
    }

    private static SyntaxTree Usings() => CSharpSyntaxTree.ParseText(
        "global using System; global using System.Threading.Tasks; global using System.Collections.Generic; global using System.Linq;",
        new CSharpParseOptions(LanguageVersion.Latest), path: "Usings.cs");

    private sealed class MemoryText(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private sealed class Options(bool hotReload) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Global(hotReload);
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Global.Empty;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Global.Empty;

        private sealed class Global(bool hotReload) : AnalyzerConfigOptions
        {
            public static readonly Global Empty = new(false);

            public override bool TryGetValue(string key, out string value)
            {
                value = hotReload ? "true" : "";
                return key == "build_property.NelianFormsHotReload" && hotReload;
            }
        }
    }
}
