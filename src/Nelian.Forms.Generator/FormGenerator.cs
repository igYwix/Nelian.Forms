#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Nelian.Forms.Schema;

namespace Nelian.Forms.Generator
{
    /// <summary>
    /// For every *.pui.json in AdditionalFiles: one field per control, the embedded schema and the event
    /// routing for the partial form class. Handlers live in the user's file; this never writes there.
    /// </summary>
    [Generator(LanguageNames.CSharp)]
    public sealed class FormGenerator : IIncrementalGenerator
    {
        private const string UiEventArgs = "Nelian.Forms.UiEventArgs";

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var schemas = context.AdditionalTextsProvider
                .Where(t => t.Path.EndsWith(".pui.json", StringComparison.OrdinalIgnoreCase))
                .Select((t, ct) =>
                {
                    var text = t.GetText(ct);
                    string content = text?.ToString() ?? "";
                    return new SchemaFile(t.Path, content, SchemaValidator.Validate(content));
                });

            var hotReload = context.AnalyzerConfigOptionsProvider.Select((o, _) =>
                o.GlobalOptions.TryGetValue("build_property.NelianFormsHotReload", out var v) &&
                string.Equals(v, "true", StringComparison.OrdinalIgnoreCase));

            var input = schemas.Collect().Combine(hotReload).Combine(context.CompilationProvider);

            context.RegisterSourceOutput(input, (spc, data) =>
            {
                var files = data.Left.Left;
                bool reload = data.Left.Right;
                var compilation = data.Right;

                // User controls of the project: forms place them by simple or full class name.
                var userControls = new Dictionary<string, string>(StringComparer.Ordinal);
                var ambiguous = new HashSet<string>(StringComparer.Ordinal);
                foreach (var f in files)
                    if (f.Model.IsUserControl && f.Model.FullName.Length > 0)
                    {
                        userControls[f.Model.FullName] = f.Model.FullName;
                        if (userControls.TryGetValue(f.Model.Name, out var prev) && prev != f.Model.FullName) ambiguous.Add(f.Model.Name);
                        else userControls[f.Model.Name] = f.Model.FullName;
                    }
                foreach (var a in ambiguous) userControls.Remove(a);   // same name in two namespaces: use the full name

                var seenForms = new Dictionary<string, SchemaFile>(StringComparer.Ordinal);
                foreach (var file in files)
                {
                    spc.CancellationToken.ThrowIfCancellationRequested();
                    var f = userControls.Count == 0 ? file : new SchemaFile(file.Path, file.Content, SchemaValidator.Validate(file.Content, userControls));
                    Generate(spc, f, reload, compilation, seenForms);
                }
            });
        }

        private static void Generate(SourceProductionContext spc, SchemaFile file, bool hotReload, Compilation compilation, Dictionary<string, SchemaFile> seen)
        {
            var model = file.Model;
            var text = SourceText.From(file.Content, Encoding.UTF8);

            foreach (var d in model.Diagnostics)
                spc.ReportDiagnostic(Diagnostic.Create(Descriptor(d.Id, d.Severity), At(file, text, d.Start, d.End), d.Message));

            if (model.HasErrors || model.Name.Length == 0)
                return;

            if (seen.TryGetValue(model.FullName, out var other))
            {
                spc.ReportDiagnostic(Diagnostic.Create(Descriptor(Ids.InvalidSchema, Severity.Error), At(file, text, model.FormNameStart, model.FormNameEnd),
                    $"'{model.FullName}' is already described by {Path.GetFileName(other.Path)}"));
                return;
            }
            seen[model.FullName] = file;

            var type = compilation.GetTypeByMetadataName(model.FullName);
            var uiArgs = compilation.GetTypeByMetadataName(UiEventArgs);
            var task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
            var valueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask");

            if (type != null)
            {
                bool partial = type.DeclaringSyntaxReferences.All(r =>
                    r.GetSyntax(spc.CancellationToken) is Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax t &&
                    t.Modifiers.Any(SyntaxKind.PartialKeyword));
                if (!partial || type.TypeKind != TypeKind.Class)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(Descriptor(Ids.NotPartial, Severity.Error), type.Locations.FirstOrDefault(),
                        $"'{model.Name}' must be declared 'public partial class {model.Name}' to receive the controls from {Path.GetFileName(file.Path)}"));
                    return;
                }
            }

            // Control ids become fields: they must not clash with what the user declared.
            var userMembers = type?.GetMembers().Where(m => !m.IsImplicitlyDeclared).ToLookup(m => m.Name) ?? Enumerable.Empty<ISymbol>().ToLookup(m => m.Name);
            bool collision = false;
            foreach (var c in model.Controls)
                if (userMembers.Contains(c.Id))
                {
                    var member = userMembers[c.Id].First();
                    spc.ReportDiagnostic(Diagnostic.Create(Descriptor(Ids.MemberCollision, Severity.Error), At(file, text, c.Start, c.End),
                        $"Control id '{c.Id}' clashes with the {member.Kind.ToString().ToLowerInvariant()} '{c.Id}' in {model.Name}; rename one of them"));
                    collision = true;
                }
            if (collision) return;

            // Resolve handlers against the user's partial class.
            var calls = new List<HandlerCall>();
            foreach (var ev in model.Events)
            {
                var methods = type?.GetMembers(ev.Handler).OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary).ToList() ?? new List<IMethodSymbol>();
                if (methods.Count == 0)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(Descriptor(Ids.HandlerMissing, Severity.Warning), At(file, text, ev.Start, ev.End),
                        $"{SchemaValidator.Describe(ev)} is bound to '{ev.Handler}', which {model.Name} does not declare yet. Add 'private void {ev.Handler}({Short(ev.ArgsType)} e) {{ }}' or run: nforms bind {Path.GetFileName(file.Path)} {(ev.ControlId.Length == 0 ? "Form" : ev.ControlId)} {ev.Event}"));
                    continue;
                }

                var argsType = compilation.GetTypeByMetadataName(ev.ArgsType);
                IMethodSymbol? ok = null;
                string why = "";
                foreach (var m in methods)
                {
                    why = Check(m, argsType, task, valueTask, ev);
                    if (why.Length == 0) { ok = m; break; }
                }
                if (ok == null)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(Descriptor(Ids.BadHandlerSignature, Severity.Error), methods[0].Locations.FirstOrDefault() ?? At(file, text, ev.Start, ev.End),
                        $"'{ev.Handler}' cannot handle {SchemaValidator.Describe(ev)}: {why}. Expected 'void {ev.Handler}({Short(ev.ArgsType)} e)' or 'async Task {ev.Handler}({Short(ev.ArgsType)} e)'"));
                    continue;
                }

                calls.Add(new HandlerCall(ev, ok.Parameters.Length == 1, Returns(ok, task, valueTask)));
            }

            // Methods shaped like handlers that nothing binds any more (the control was removed from the schema).
            if (type != null && uiArgs != null)
            {
                var bound = new HashSet<string>(model.Events.Select(e => e.Handler), StringComparer.Ordinal);
                foreach (var m in type.GetMembers().OfType<IMethodSymbol>())
                {
                    if (m.MethodKind != MethodKind.Ordinary || m.IsStatic || m.Parameters.Length != 1 || bound.Contains(m.Name)) continue;
                    if (m.DeclaredAccessibility != Accessibility.Private) continue;
                    if (!InheritsFrom(m.Parameters[0].Type, uiArgs)) continue;
                    spc.ReportDiagnostic(Diagnostic.Create(Descriptor(Ids.OrphanHandler, Severity.Warning), m.Locations.FirstOrDefault(),
                        $"'{m.Name}' looks like an event handler but no event in {Path.GetFileName(file.Path)} uses it (was its control removed?). It is kept; delete it or bind it again."));
                }
            }

            spc.AddSource(HintName(model.FullName), Emit(model, file, calls, hotReload));
        }

        private static string Check(IMethodSymbol m, INamedTypeSymbol? argsType, INamedTypeSymbol? task, INamedTypeSymbol? valueTask, EventBinding ev)
        {
            if (m.IsStatic) return "it is static";
            if (m.IsGenericMethod) return "it is generic";
            if (m.Parameters.Length > 1) return "it takes more than one parameter";
            if (m.Parameters.Length == 1)
            {
                var p = m.Parameters[0];
                if (p.RefKind != RefKind.None) return "its parameter is ref/out/in";
                if (argsType != null && !InheritsFrom(argsType, p.Type)) return $"its parameter is {p.Type.ToDisplayString()}, not {Short(ev.ArgsType)}";
            }
            var ret = Returns(m, task, valueTask);
            if (ret == Return.Other) return $"it returns {m.ReturnType.ToDisplayString()}";
            if (ev.Event == "Closing" && ev.ControlId.Length == 0 && ret != Return.Void) return "Closing must be synchronous (set e.Cancel before returning)";
            return "";
        }

        private enum Return { Void, Task, ValueTask, Other }

        private static Return Returns(IMethodSymbol m, INamedTypeSymbol? task, INamedTypeSymbol? valueTask)
        {
            if (m.ReturnsVoid) return Return.Void;
            if (task != null && InheritsFrom(m.ReturnType, task)) return Return.Task;
            if (valueTask != null && SymbolEqualityComparer.Default.Equals(m.ReturnType.OriginalDefinition, valueTask)) return Return.ValueTask;
            return Return.Other;
        }

        private static bool InheritsFrom(ITypeSymbol type, ITypeSymbol baseType)
        {
            for (ITypeSymbol? t = type; t != null; t = t.BaseType)
                if (SymbolEqualityComparer.Default.Equals(t.OriginalDefinition, baseType.OriginalDefinition)) return true;
            return false;
        }

        // ------------------------------------------------------------------ emit

        private static string Emit(FormModel model, SchemaFile file, List<HandlerCall> calls, bool hotReload)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated>");
            sb.AppendLine($"//   Generated by Nelian.Forms from {Path.GetFileName(file.Path)}. Do not edit: change the schema instead.");
            sb.AppendLine("// </auto-generated>");
            sb.AppendLine("#nullable enable");
            sb.AppendLine("#pragma warning disable CS0618, CS1591");
            sb.AppendLine();
            string indent = "";
            if (model.Namespace.Length > 0)
            {
                sb.AppendLine($"namespace {model.Namespace}");
                sb.AppendLine("{");
                indent = "    ";
            }

            sb.AppendLine($"{indent}[global::System.CodeDom.Compiler.GeneratedCode(\"Nelian.Forms.Generator\", \"0.1.0\")]");
            sb.AppendLine($"{indent}partial class {model.Name} : global::Nelian.Forms.{(model.IsUserControl ? "UserControl" : "Form")}");
            sb.AppendLine($"{indent}{{");
            string i2 = indent + "    ", i3 = i2 + "    ", i4 = i3 + "    ", i5 = i4 + "    ";

            if (model.IsUserControl)
            {
                // A form creates it with its id in that form ("card1").
                sb.AppendLine($"{i2}public {model.Name}(string id) : base(id) {{ }}");
                sb.AppendLine();
            }

            foreach (var c in model.Controls)
            {
                string t = c.UserControl != null ? "global::" + c.UserControl : "global::Nelian.Forms." + c.Type;
                sb.AppendLine($"{i2}private readonly {t} {c.Id} = new {t}(\"{c.Id}\");");
            }
            if (model.Controls.Count > 0) sb.AppendLine();

            sb.AppendLine($"{i2}protected override string SchemaJson => {Verbatim(file.Content)};");
            sb.AppendLine();
            if (hotReload && !model.IsUserControl)
            {
                sb.AppendLine($"{i2}protected override string? SchemaSourcePath => {Verbatim(file.Path)};");
                sb.AppendLine();
            }

            sb.AppendLine($"{i2}protected override global::System.Collections.Generic.IEnumerable<global::Nelian.Forms.Control> DesignerControls()");
            sb.AppendLine($"{i2}{{");
            if (model.Controls.Count == 0) sb.AppendLine($"{i3}yield break;");
            foreach (var c in model.Controls)
                sb.AppendLine($"{i3}yield return {c.Id};");
            sb.AppendLine($"{i2}}}");

            if (calls.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine($"{i2}protected override global::System.Threading.Tasks.Task? InvokeHandler(string controlId, string eventName, global::Nelian.Forms.UiEventArgs e)");
                sb.AppendLine($"{i2}{{");
                sb.AppendLine($"{i3}switch (controlId)");
                sb.AppendLine($"{i3}{{");
                foreach (var group in calls.GroupBy(c => c.Event.ControlId))
                {
                    sb.AppendLine($"{i4}case \"{group.Key}\":");
                    sb.AppendLine($"{i5}switch (eventName)");
                    sb.AppendLine($"{i5}{{");
                    foreach (var call in group)
                    {
                        string arg = call.TakesArgs ? (call.Event.ArgsType == UiEventArgs ? "e" : $"(global::{call.Event.ArgsType})e") : "";
                        string invoke = $"{call.Event.Handler}({arg})";
                        string body = call.Returns switch
                        {
                            Return.Task => $"return {invoke};",
                            Return.ValueTask => $"return {invoke}.AsTask();",
                            _ => $"{invoke}; return null;",
                        };
                        sb.AppendLine($"{i5}    case \"{call.Event.Event}\": {body}");
                    }
                    sb.AppendLine($"{i5}}}");
                    sb.AppendLine($"{i5}break;");
                }
                sb.AppendLine($"{i3}}}");
                sb.AppendLine($"{i3}return null;");
                sb.AppendLine($"{i2}}}");
            }

            sb.AppendLine($"{indent}}}");
            if (model.Namespace.Length > 0) sb.AppendLine("}");
            return sb.ToString();
        }

        private static string Verbatim(string s) => "@\"" + s.Replace("\"", "\"\"") + "\"";

        private static string Short(string fullName) => fullName.Substring(fullName.LastIndexOf('.') + 1);

        private static string HintName(string fullName) => fullName.Replace('<', '_').Replace('>', '_') + ".pui.g.cs";

        private static Location At(SchemaFile file, SourceText text, int start, int end)
        {
            start = Math.Max(0, Math.Min(start, text.Length));
            end = Math.Max(start, Math.Min(end, text.Length));
            var span = TextSpan.FromBounds(start, end);
            return Location.Create(file.Path, span, text.Lines.GetLinePositionSpan(span));
        }

        // ------------------------------------------------------------------ descriptors

        private static readonly Dictionary<string, (string Title, string Category)> Titles = new Dictionary<string, (string, string)>
        {
            [Ids.InvalidSchema] = ("Invalid form schema", "Schema"),
            [Ids.HandlerMissing] = ("Event handler not implemented", "Handlers"),
            [Ids.OrphanHandler] = ("Event handler is not bound", "Handlers"),
            [Ids.BadHandlerSignature] = ("Event handler has the wrong signature", "Handlers"),
            [Ids.DuplicateId] = ("Duplicate control id", "Schema"),
            [Ids.UnknownTypeOrEvent] = ("Unknown control type or event", "Schema"),
            [Ids.BadIdentifier] = ("Not a valid C# identifier", "Schema"),
            [Ids.SharedHandler] = ("Handler shared by several events", "Handlers"),
            [Ids.MemberCollision] = ("Control id clashes with a member", "Schema"),
            [Ids.UnknownProperty] = ("Unknown schema property", "Schema"),
            [Ids.NotPartial] = ("Form class must be partial", "Schema"),
            [Ids.BadParent] = ("Control in the wrong container", "Schema"),
            [Ids.BadReference] = ("Reference to a missing control", "Schema"),
        };

        private static readonly Dictionary<(string, Severity), DiagnosticDescriptor> Cache = new Dictionary<(string, Severity), DiagnosticDescriptor>();

        private static DiagnosticDescriptor Descriptor(string id, Severity severity)
        {
            lock (Cache)
            {
                if (Cache.TryGetValue((id, severity), out var d)) return d;
                var (title, category) = Titles.TryGetValue(id, out var t) ? t : ("Nelian.Forms", "Schema");
                d = new DiagnosticDescriptor(id, title, "{0}", "Nelian.Forms." + category,
                    severity == Severity.Error ? DiagnosticSeverity.Error : severity == Severity.Warning ? DiagnosticSeverity.Warning : DiagnosticSeverity.Info,
                    isEnabledByDefault: true);
                Cache[(id, severity)] = d;
                return d;
            }
        }

        private sealed class SchemaFile
        {
            public SchemaFile(string path, string content, FormModel model) { Path = path; Content = content; Model = model; }
            public string Path { get; }
            public string Content { get; }
            public FormModel Model { get; }
        }

        private sealed class HandlerCall
        {
            public HandlerCall(EventBinding ev, bool takesArgs, Return returns) { Event = ev; TakesArgs = takesArgs; Returns = returns; }
            public EventBinding Event { get; }
            public bool TakesArgs { get; }
            public Return Returns { get; }
        }
    }
}
