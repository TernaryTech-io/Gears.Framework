using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.Extensions.Logging;

namespace Gears.Code;

/// <summary>
/// Compiles a spec in memory: validate → generate → resolve references → compile → emit a DLL,
/// PDB and XML docs. Every problem along the way comes back as a <see cref="CodeDiagnostic"/>,
/// and compiler errors carry the spec path of the element that caused them (see
/// <see cref="CodeSpecPath"/>), so the app builder can show them on the spec.
/// </summary>
public static class CodeCompiler
{
    /// <summary>The global usings <c>Microsoft.NET.Sdk</c> adds when <c>ImplicitUsings</c> is enabled.</summary>
    internal static readonly string[] ImplicitUsings =
    [
        "System", "System.Collections.Generic", "System.IO", "System.Linq",
        "System.Net.Http", "System.Threading", "System.Threading.Tasks"
    ];

    /// <summary>Compiles <paramref name="assembly"/>. The result has no value when anything failed.</summary>
    public static CodeResult<CompiledAssembly> Compile(CodeAssembly assembly, CodeCompileOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        options ??= new CodeCompileOptions();
        List<CodeDiagnostic> diagnostics = [];

        var generation = CSharpGenerator.GenerateLogged(assembly, options.Generation, options.Logger);
        diagnostics.AddRange(generation.Diagnostics);
        if (!generation.Success)
            return new(null, diagnostics);
        var code = generation.Value!;

        var targetFramework = options.TargetFramework ?? PickTargetFramework(assembly);
        var resolution = new CodeReferenceResolver(options.References, options.Logger).Resolve(assembly, targetFramework);
        diagnostics.AddRange(resolution.Diagnostics);
        if (!resolution.Success)
            return new(null, diagnostics);
        var references = resolution.Value!;

        CodeReferenceResolver.TryParseTargetFramework(targetFramework, out var frameworkVersion, out _);
        var parseOptions = CSharpParseOptions.Default
            .WithLanguageVersion(LanguageVersionFor(frameworkVersion))
            .WithDocumentationMode(DocumentationMode.Parse);
        var logger = options.Logger.OrNull();
        var start = Stopwatch.GetTimestamp();
        var trees = SyntaxTrees(assembly, code, options, parseOptions);

        var compilation = CSharpCompilation.Create(
            assembly.Name,
            trees,
            references.ToMetadataReferences(),
            new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    optimizationLevel: options.Optimization,
                    nullableContextOptions: NullableContextOptions.Enable,
                    deterministic: true)
                .WithSpecificDiagnosticOptions(options.SuppressedWarnings.ToDictionary(id => id, _ => ReportDiagnostic.Suppress)));

        using var image = new MemoryStream();
        using var pdb = options.EmitPdb ? new MemoryStream() : null;
        using var documentation = options.EmitDocumentation ? new MemoryStream() : null;
        var emit = compilation.Emit(
            image,
            pdbStream: pdb,
            xmlDocumentationStream: documentation,
            options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));

        var compileDiagnostics = emit.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error || (options.ReportWarnings && d.Severity == DiagnosticSeverity.Warning))
            .Where(d => !options.SuppressedWarnings.Contains(d.Id))
            .Select(ToDiagnostic)
            .ToList();
        diagnostics.AddRange(compileDiagnostics);
        logger.LogDiagnostics(compileDiagnostics);
        logger.LogStage(CodeDiagnosticStage.Compile, assembly.Name, new CodeResult(compileDiagnostics), start,
            $"{trees.Count} tree(s), {image.Length} bytes for {targetFramework}");
        if (!emit.Success)
            return new(null, diagnostics);

        var compiled = new CompiledAssembly(
            assembly.Name,
            targetFramework,
            image.ToArray(),
            pdb?.ToArray(),
            documentation is null ? null : Encoding.UTF8.GetString(documentation.ToArray()),
            code,
            references);
        return new(compiled, diagnostics);
    }

    /// <summary>The spec's framework matching the running runtime, else its first.</summary>
    internal static string PickTargetFramework(CodeAssembly assembly)
    {
        var running = $"net{Environment.Version.Major}.{Environment.Version.Minor}";
        return assembly.TargetFrameworks.FirstOrDefault(t => t.StartsWith(running, StringComparison.OrdinalIgnoreCase))
            ?? assembly.TargetFrameworks.FirstOrDefault()
            ?? running;
    }

    /// <summary>The C# version the SDK uses by default for a framework.</summary>
    internal static LanguageVersion LanguageVersionFor(Version framework) => framework.Major switch
    {
        >= 10 => LanguageVersion.CSharp14,
        9 => LanguageVersion.CSharp13,
        8 => LanguageVersion.CSharp12,
        7 => LanguageVersion.CSharp11,
        6 => LanguageVersion.CSharp10,
        _ => LanguageVersion.CSharp9
    };

    private static List<SyntaxTree> SyntaxTrees(CodeAssembly assembly, GeneratedCode code, CodeCompileOptions options, CSharpParseOptions parseOptions)
    {
        // Re-option the generated trees without re-parsing, so their spec-path annotations stay.
        List<SyntaxTree> trees = [.. code.SyntaxTrees.Select(t => t.WithRootAndOptions(t.GetRoot(), parseOptions))];
        trees.Add(CSharpSyntaxTree.ParseText(assembly.GetVersion().ToString(), parseOptions, "AssemblyVersion.g.cs", Encoding.UTF8));

        if (options.Generation.ImplicitUsings)
            trees.Add(CSharpSyntaxTree.ParseText(
                string.Concat(ImplicitUsings.Select(u => $"global using global::{u};\n")), parseOptions, "GlobalUsings.g.cs", Encoding.UTF8));

        var includeScaffolds = options.IncludeScaffolds ?? options.DeveloperSources.Count == 0;
        if (includeScaffolds)
            trees.AddRange(code.Scaffolds.Select(s => CSharpSyntaxTree.ParseText(s.Content, parseOptions, s.Path, Encoding.UTF8)));

        trees.AddRange(options.DeveloperSources.Select(s => CSharpSyntaxTree.ParseText(s.Content, parseOptions, s.Path, Encoding.UTF8)));
        return trees;
    }

    private static CodeDiagnostic ToDiagnostic(Diagnostic diagnostic)
    {
        var error = diagnostic.Severity == DiagnosticSeverity.Error;
        var span = diagnostic.Location.GetLineSpan();
        var inSource = diagnostic.Location.IsInSource;
        return new CodeDiagnostic(
            error ? CodeDiagnosticIds.CompileError : CodeDiagnosticIds.CompileWarning,
            error ? CodeDiagnosticSeverity.Error : CodeDiagnosticSeverity.Warning,
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            CodeSpecPath.Find(diagnostic))
        {
            SourceId = diagnostic.Id,
            FilePath = inSource ? span.Path : null,
            Line = inSource ? span.StartLinePosition.Line + 1 : null,
            Column = inSource ? span.StartLinePosition.Character + 1 : null
        };
    }
}
