using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

namespace Gears.Code;

/// <summary>A C# source file to compile alongside the generated code, e.g. a developer's partial class.</summary>
/// <param name="Path">The file's path, used in diagnostics.</param>
/// <param name="Content">The C# text.</param>
public sealed record CodeSourceFile(string Path, string Content);

/// <summary>How <see cref="CodeCompiler.Compile"/> builds a spec.</summary>
public sealed class CodeCompileOptions
{
    /// <summary>How code is generated. Its <see cref="CodeGenerationOptions.ImplicitUsings"/> also decides whether the SDK's implicit global usings are compiled in, as <c>dotnet build</c> would.</summary>
    public CodeGenerationOptions Generation { get; set; } = new();

    /// <summary>Where references are looked up.</summary>
    public CodeReferenceOptions References { get; set; } = new();

    /// <summary>
    /// The framework to compile for. Defaults to the spec's target framework that matches the
    /// running runtime, else its first one, so the result can be loaded here.
    /// </summary>
    public string? TargetFramework { get; set; }

    /// <summary>Debug or Release.</summary>
    public OptimizationLevel Optimization { get; set; } = OptimizationLevel.Debug;

    /// <summary>Emit a portable PDB, so the loaded assembly has file and line information.</summary>
    public bool EmitPdb { get; set; } = true;

    /// <summary>Emit the XML documentation file from <see cref="CodeBase.Description"/>s.</summary>
    public bool EmitDocumentation { get; set; }

    /// <summary>Developers' source files (partial classes) to compile with the generated code.</summary>
    public List<CodeSourceFile> DeveloperSources { get; set; } = [];

    /// <summary>
    /// Compile the generated scaffolds, whose stubs implement every
    /// <see cref="CodeMethod.RequiresImplementation"/> method. <see langword="null"/> (the default)
    /// includes them only when there are no <see cref="DeveloperSources"/>, which is how a spec
    /// is checked on its own; with developer code the scaffolds would duplicate it.
    /// </summary>
    public bool? IncludeScaffolds { get; set; }

    /// <summary>Report compiler warnings (nullable, obsolete, ...) as <see cref="CodeDiagnosticSeverity.Warning"/> diagnostics.</summary>
    public bool ReportWarnings { get; set; } = true;

    /// <summary>
    /// Compiler warnings to suppress, by code. Starts with the ones the SDK suppresses by default
    /// (<c>CS1701</c>, <c>CS1702</c>: assembly version unification).
    /// </summary>
    public HashSet<string> SuppressedWarnings { get; set; } = new(StringComparer.OrdinalIgnoreCase) { "CS1701", "CS1702" };

    /// <summary>
    /// Logs each stage (generate, resolve, compile): a Debug summary, detail at Trace. Also used
    /// for generation and resolution when <see cref="CodeGenerationOptions.Logger"/> or
    /// <see cref="CodeReferenceOptions.Logger"/> isn't set.
    /// </summary>
    public ILogger? Logger { get; set; }

    /// <summary>
    /// Adds every developer <c>.cs</c> file under <paramref name="directory"/>: files Gears.Framework
    /// generated (with <see cref="GeneratedFile.Marker"/>) and <c>bin</c>/<c>obj</c> are skipped.
    /// Paths are relative to <paramref name="directory"/>.
    /// </summary>
    public CodeCompileOptions AddDeveloperSourcesFrom(string directory)
    {
        var root = Path.GetFullPath(directory);
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Split('/').Any(s => s.Equals("bin", StringComparison.OrdinalIgnoreCase) || s.Equals("obj", StringComparison.OrdinalIgnoreCase)))
                continue;
            var content = File.ReadAllText(file);
            if (!GeneratedFile.IsGenerated(content))
                DeveloperSources.Add(new CodeSourceFile(relative, content));
        }
        return this;
    }
}
