using Microsoft.Extensions.Logging;

namespace Gears.Code;

/// <summary>
/// How <see cref="CSharpGenerator"/> lays out and formats the generated project.
/// </summary>
public sealed class CodeGenerationOptions
{
    /// <summary>The extension of generated C# files. Defaults to <c>.g.cs</c>, which tools and <see cref="CodeWriter"/> treat as generated.</summary>
    public string FileExtension { get; set; } = ".g.cs";

    /// <summary>
    /// Put each type in a folder for its namespace, relative to the root namespace:
    /// <c>Acme.Shop.Billing.Invoice</c> with root <c>Acme.Shop</c> goes to
    /// <c>Billing/Invoice.g.cs</c>. When off, every file is in the output root.
    /// </summary>
    public bool NamespaceFolders { get; set; } = true;

    /// <summary>Mark every generated type with <c>[GeneratedCode("Gears.Framework", version)]</c>, so analyzers and coverage tools skip it.</summary>
    public bool GeneratedCodeAttribute { get; set; } = true;

    /// <summary>The default <see cref="HeaderNote"/>.</summary>
    public const string DefaultHeaderNote = "Changes to this file are lost when it is regenerated. Put custom code in the partial class file.";

    /// <summary>
    /// The line under the marker in each generated file's <c>&lt;auto-generated&gt;</c> header.
    /// Tools that read edits back from generated files (through <see cref="CSharpParser"/>)
    /// set it to say which edits survive. Single line; an empty value leaves it out.
    /// </summary>
    public string HeaderNote { get; set; } = DefaultHeaderNote;

    /// <summary>The line ending of generated files.</summary>
    public string EndOfLine { get; set; } = "\r\n";

    /// <summary>Generate the <c>.csproj</c>.</summary>
    public bool IncludeProject { get; set; } = true;

    /// <summary>Generate partial-class scaffolds for developers (see <see cref="GeneratedFileKind.Scaffold"/>).</summary>
    public bool IncludeScaffolds { get; set; } = true;

    /// <summary>The project's <c>ImplicitUsings</c> setting. Generated files import what they need either way; this is for developers' partial files.</summary>
    public bool ImplicitUsings { get; set; } = true;

    /// <summary>
    /// Leave <c>Version</c> off package references, for destinations that use central package
    /// management (<c>Directory.Packages.props</c>), where a version in the project is an error.
    /// </summary>
    public bool OmitPackageVersions { get; set; }

    /// <summary>The pre-release label appended to the version when <see cref="CodeAssembly.Released"/> is <see langword="false"/>: <c>0.0.1-preview</c>.</summary>
    public string PreReleaseLabel { get; set; } = "preview";

    /// <summary>Extra MSBuild properties for the project, e.g. <c>LangVersion</c> or <c>GenerateDocumentationFile</c>.</summary>
    public Dictionary<string, string> ProjectProperties { get; set; } = [];

    /// <summary>Logs generation: a Debug summary, each file at Trace. <see cref="CodeCompiler"/> uses <see cref="CodeCompileOptions.Logger"/> when this is <see langword="null"/>.</summary>
    public ILogger? Logger { get; set; }
}
