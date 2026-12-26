using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

/// <summary>
/// Shortcuts over <see cref="CSharpGenerator"/> and <see cref="CodeCompiler"/> for tests. Specs
/// compile against the SDK's reference assemblies plus the test assembly (for the fixtures).
/// </summary>
internal static class TestCompiler
{
    /// <summary>Generates the spec, throwing <see cref="CodeSpecException"/> when it doesn't validate.</summary>
    internal static GeneratedCode Generate(CodeAssembly assembly, CodeGenerationOptions? options = null)
        => CSharpGenerator.Generate(assembly, options).GetValueOrThrow();

    /// <summary>All generated C# files, concatenated, for substring assertions.</summary>
    internal static string GenerateCode(CodeAssembly assembly)
        => string.Join(Environment.NewLine, Generate(assembly).Sources.Select(f => f.Content));

    /// <summary>Compile options that reference the fixtures. Developer sources replace the scaffolds.</summary>
    internal static CodeCompileOptions Options(params string[] developerSources)
        => new()
        {
            References = { AdditionalAssemblyPaths = { typeof(ColumnAttribute).Assembly.Location } },
            ReportWarnings = false,
            IncludeScaffolds = false,
            DeveloperSources = developerSources.Select((s, i) => new CodeSourceFile($"Developer{i}.cs", s)).ToList()
        };

    internal static CodeResult<CompiledAssembly> Compile(CodeAssembly assembly, params string[] developerSources)
        => CodeCompiler.Compile(assembly, Options(developerSources));

    internal static IReadOnlyList<string> CompileErrors(CodeAssembly assembly, params string[] developerSources)
        => Compile(assembly, developerSources).Errors.Select(d => d.ToString()).ToList();

    /// <summary>Asserts the spec validates and compiles, showing the generated code on failure.</summary>
    internal static void AssertCompiles(CodeAssembly assembly, params string[] developerSources)
    {
        var validation = SpecValidator.Validate(assembly);
        Assert.True(validation.Success, validation.ToString());

        var errors = CompileErrors(assembly, developerSources);
        if (errors.Count > 0)
            Assert.Fail(string.Join(Environment.NewLine, errors) + Environment.NewLine + GenerateCode(assembly));
    }
}
