using System.Security;
using System.Text;
using Nelian.Forms.Schema;

namespace Nelian.Forms.Design;

/// <summary>A new Nelian.Forms app: project file, Program.cs, a first form, assets folder.</summary>
public static class ProjectScaffold
{
    public sealed record Options(
        string ParentDirectory,
        string Name,
        string? PackageVersion = null,
        string? PackageSource = null,   // folder or URL with the Nelian.Forms package; empty = nuget.org only
        string FirstForm = "MainForm",
        string TargetFramework = "net8.0");

    public sealed record Result(string Directory, string ProjectPath, string SchemaPath, string CodePath, IReadOnlyList<string> Warnings);

    /// <summary>The Nelian.Forms version this tool belongs to (the one new projects reference).</summary>
    public static string CurrentVersion
    {
        get
        {
            var v = typeof(ProjectScaffold).Assembly.GetName().Version ?? new Version(0, 1, 0);
            return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
    }

    /// <summary>Why a project name is unusable, or null. Names become the folder, the .csproj and the namespace.</summary>
    public static string? Validate(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "empty";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.') || name.StartsWith('.')) return "invalid";
        if (!name.Split('.').All(Identifier.IsValid)) return "invalid";
        return null;
    }

    public static Result Create(Options o)
    {
        string? problem = Validate(o.Name);
        if (problem != null) throw new ArgumentException($"'{o.Name}' cannot be a project name (use letters, digits, _ and dots; start with a letter)");
        if (!Identifier.IsValid(o.FirstForm)) throw new ArgumentException($"'{o.FirstForm}' is not a valid class name");

        string dir = Path.GetFullPath(Path.Combine(o.ParentDirectory, o.Name));
        if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
            throw new IOException($"{dir} already exists and is not empty");

        string version = string.IsNullOrWhiteSpace(o.PackageVersion) ? CurrentVersion : o.PackageVersion!.Trim();
        var warnings = new List<string>();
        string? source = string.IsNullOrWhiteSpace(o.PackageSource) ? null : o.PackageSource!.Trim();
        if (source != null && !source.Contains("://"))
        {
            source = Path.GetFullPath(source);
            if (!Directory.Exists(source))
                warnings.Add($"Package folder not found: {source}");
            else if (!File.Exists(Path.Combine(source, $"Nelian.Forms.{version}.nupkg")))
                warnings.Add($"Nelian.Forms.{version}.nupkg is not in {source}");
        }

        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(Path.Combine(dir, "assets"));
        var utf8 = new UTF8Encoding(false);
        string ns = o.Name;

        string project = Path.Combine(dir, o.Name + ".csproj");
        File.WriteAllText(project, $"""
            <Project Sdk="Microsoft.NET.Sdk">

              <PropertyGroup>
                <OutputType>WinExe</OutputType>
                <TargetFramework>{o.TargetFramework}</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <RootNamespace>{ns}</RootNamespace>
              </PropertyGroup>

              <ItemGroup>
                <PackageReference Include="Nelian.Forms" Version="{version}" />
              </ItemGroup>

              <ItemGroup>
                <!-- Images and other files the forms use ("image": "assets/logo.png"). -->
                <Content Include="assets\**" CopyToOutputDirectory="PreserveNewest" />
              </ItemGroup>

            </Project>

            """, utf8);

        File.WriteAllText(Path.Combine(dir, "Program.cs"), $$"""
            using Nelian.Forms;

            namespace {{ns}};

            internal static class Program
            {
                [STAThread]
                private static void Main() => Application.Run(new {{o.FirstForm}}());
            }

            """, utf8);

        File.WriteAllText(Path.Combine(dir, ".gitignore"), "bin/\nobj/\n.vs/\n*.user\n", utf8);

        if (source != null) WriteNugetConfig(dir, source);

        var form = FormScaffold.Create(dir, ns + "." + o.FirstForm, o.Name);
        return new Result(dir, project, form.SchemaPath, form.CodePath, warnings);
    }

    /// <summary>nuget.config with the package folder/URL (plus nuget.org) so the project restores Nelian.Forms.</summary>
    public static void WriteNugetConfig(string dir, string source)
    {
        if (!source.Contains("://")) source = Path.GetFullPath(source);
        File.WriteAllText(Path.Combine(dir, "nuget.config"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <add key="nelian" value="{SecurityElement.Escape(source)}" />
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
            </configuration>

            """, new UTF8Encoding(false));
    }

    /// <summary>A folder that holds Nelian.Forms packages: NELIAN_FORMS_FEED, else a "feed" folder above the tool, else none.</summary>
    public static string? DefaultSource()
    {
        if (Environment.GetEnvironmentVariable("NELIAN_FORMS_FEED") is { Length: > 0 } feed) return feed;
        // An SDK folder: the tool (nforms in tools/, Cheren...) next to a "feed" folder with the packages.
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string f = Path.Combine(d.FullName, "feed");
            if (Directory.Exists(f) && Directory.EnumerateFiles(f, "Nelian.Forms.*.nupkg").Any()) return f;
        }
        return null;
    }
}
