using System.Reflection;
using Microsoft.CodeAnalysis;
using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

public sealed class CompilerTests : IDisposable
{
    private static readonly string FixtureAssembly = typeof(ColumnAttribute).Assembly.GetName().Name!;
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "gears-code-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    /// <summary>The entity spec, referencing the fixtures the way a downstream spec would: by assembly name only.</summary>
    private static CodeAssembly People()
        => TestSpecs.EntityWithInterface().HasReference(new CodeAssemblyReference(FixtureAssembly));

    [Fact]
    public void Compile_ProducesALoadableAssembly_WhoseTypesShareHostTypes()
    {
        var result = CodeCompiler.Compile(People());
        Assert.True(result.Success, result.ToString());
        var compiled = result.Value!;

        Assert.Equal("People", compiled.Name);
        Assert.NotEmpty(compiled.Image);
        Assert.NotNull(compiled.Pdb);
        Assert.Contains(compiled.References.Files, f => f.Source == CodeReferenceSource.TargetingPack);
        Assert.Contains(compiled.References.Files, f => f.Source == CodeReferenceSource.Assembly && f.SpecPath == "References[0]");

        using var context = compiled.LoadCollectible();
        var person = Activator.CreateInstance(context.GetType("People.Person"))!;
        context.GetType("People.Person").GetProperty("Name")!.SetValue(person, "Ada");

        var entity = Assert.IsAssignableFrom<IEntity>(person);
        entity.Id = Guid.NewGuid();
        Assert.IsAssignableFrom<EntityBase>(person);
        Assert.Equal("Ada", context.GetType("People.IPerson").GetProperty("Name")!.GetValue(person));
    }

    [Fact]
    public void CompileErrors_CarryTheCompilerCode_FileLine_AndSpecPath()
    {
        var assembly = CodeAssembly.Create("Broken");
        assembly.HasClass("Thing").HasProperty(p => p.WithName("Part").WithType("Widget"));

        var result = CodeCompiler.Compile(assembly);

        Assert.False(result.Success);
        Assert.Null(result.Value);
        var error = Assert.Single(result.Errors);
        Assert.Equal(CodeDiagnosticIds.CompileError, error.Id);
        Assert.Equal("CS0246", error.SourceId);
        Assert.Equal("Classes[0].Properties[0].Type", error.SpecPath);
        Assert.Equal("Thing.g.cs", error.FilePath);
        Assert.True(error.Line > 1);
        Assert.Contains(result.Warnings, w => w.Id == CodeDiagnosticIds.UnresolvedTypeReference);
    }

    [Fact]
    public void CompilerWarnings_AreReported_AndCanBeSuppressed()
    {
        var assembly = CodeAssembly.Create("Warn");
        assembly.HasClass("Thing").HasProperty<string>("Name");

        var result = CodeCompiler.Compile(assembly);

        Assert.True(result.Success);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal("CS8618", warning.SourceId);
        Assert.Equal("Classes[0].Properties[0]", warning.SpecPath);

        var quiet = new CodeCompileOptions { SuppressedWarnings = { "CS8618" } };
        Assert.Empty(CodeCompiler.Compile(assembly, quiet).Warnings);
    }

    private static CodeAssembly WithRequiredMethod()
    {
        var assembly = CodeAssembly.Create("Calc");
        assembly.HasClass("Calculator").HasMethod(m => m.WithName("Answer").Returns<int>().RequiresImplementation());
        return assembly;
    }

    [Fact]
    public void SpecAlone_CompilesWithScaffoldStubs()
    {
        var compiled = CodeCompiler.Compile(WithRequiredMethod()).GetValueOrThrow();

        using var context = compiled.LoadCollectible();
        var calculator = Activator.CreateInstance(context.GetType("Calc.Calculator"));
        var answer = context.GetType("Calc.Calculator").GetMethod("Answer")!;
        var thrown = Assert.Throws<TargetInvocationException>(() => answer.Invoke(calculator, null));
        Assert.IsType<NotImplementedException>(thrown.InnerException);
    }

    [Fact]
    public void DeveloperSources_ReplaceTheScaffolds_AndMayUseImplicitUsings()
    {
        var options = new CodeCompileOptions
        {
            DeveloperSources =
            {
                new CodeSourceFile("Calculator.cs", """
                    namespace Calc;
                    public partial class Calculator
                    {
                        public partial int Answer() => new List<int> { 40, 2 }.Sum();
                    }
                    """)
            }
        };

        var compiled = CodeCompiler.Compile(WithRequiredMethod(), options).GetValueOrThrow();

        using var context = compiled.LoadCollectible();
        var calculator = Activator.CreateInstance(context.GetType("Calc.Calculator"));
        Assert.Equal(42, context.GetType("Calc.Calculator").GetMethod("Answer")!.Invoke(calculator, null));

        options.Generation.ImplicitUsings = false;
        var withoutImplicitUsings = CodeCompiler.Compile(WithRequiredMethod(), options);
        Assert.Contains(withoutImplicitUsings.Errors, e => e.SourceId == "CS0246" && e.FilePath == "Calculator.cs");
    }

    [Fact]
    public void AddDeveloperSourcesFrom_SkipsGeneratedFiles()
    {
        var assembly = WithRequiredMethod();
        CodeWriter.WriteTo(_directory, TestCompiler.Generate(assembly), new CodeWriterOptions { ScaffoldPartials = true }).GetValueOrThrow();
        File.WriteAllText(Path.Combine(_directory, "Calculator.cs"), """
            namespace Calc;
            public partial class Calculator { public partial int Answer() => 7; }
            """);

        var options = new CodeCompileOptions().AddDeveloperSourcesFrom(_directory);

        Assert.Equal(["Calculator.cs"], options.DeveloperSources.Select(s => s.Path));
        var compiled = CodeCompiler.Compile(assembly, options).GetValueOrThrow();
        using var context = compiled.LoadCollectible();
        Assert.Equal(7, context.GetType("Calc.Calculator").GetMethod("Answer")!.Invoke(Activator.CreateInstance(context.GetType("Calc.Calculator")), null));
    }

    [Fact]
    public void InvalidSpecs_StopBeforeCompiling()
    {
        var assembly = CodeAssembly.Create("Bad Name");

        var result = CodeCompiler.Compile(assembly);

        Assert.Null(result.Value);
        Assert.Equal(CodeDiagnosticIds.InvalidNamespace, Assert.Single(result.Errors).Id);
    }

    [Fact]
    public void UnresolvedReferences_StopBeforeCompiling()
    {
        var assembly = CodeAssembly.Create("Refs").HasReference(new CodeAssemblyReference("Nope.Missing"));

        var result = CodeCompiler.Compile(assembly);

        var error = Assert.Single(result.Errors);
        Assert.Equal(CodeDiagnosticIds.UnresolvedReference, error.Id);
        Assert.Equal("References[0]", error.SpecPath);
    }

    [Fact]
    public void UnsupportedTargetFrameworks_AreReported()
    {
        var result = CodeCompiler.Compile(CodeAssembly.Create("Std"), new CodeCompileOptions { TargetFramework = "netstandard2.0" });

        Assert.Equal(CodeDiagnosticIds.UnsupportedTargetFramework, Assert.Single(result.Errors).Id);
    }

    [Fact]
    public void Compile_IsDeterministic()
    {
        var first = CodeCompiler.Compile(People()).GetValueOrThrow();
        var second = CodeCompiler.Compile(People()).GetValueOrThrow();

        Assert.Equal(first.Image, second.Image);
    }

    [Fact]
    public void TargetFramework_DefaultsToTheRunningRuntime_WhenTheSpecTargetsIt()
    {
        var running = $"net{Environment.Version.Major}.{Environment.Version.Minor}";
        var assembly = CodeAssembly.Create("Multi").TargetsFrameworks("net8.0", running);

        Assert.Equal(running, CodeCompiler.Compile(assembly).GetValueOrThrow().TargetFramework);
        Assert.Equal("net8.0", CodeCompiler.Compile(CodeAssembly.Create("Old").TargetsFrameworks("net8.0")).GetValueOrThrow().TargetFramework);
    }

    [Fact]
    public void SaveTo_WritesDllPdbAndDocumentation()
    {
        var assembly = CodeAssembly.Create("Docs");
        assembly.HasClass("Thing").WithDescription("A documented thing.");
        var options = new CodeCompileOptions { EmitDocumentation = true, Optimization = OptimizationLevel.Release };

        var compiled = CodeCompiler.Compile(assembly, options).GetValueOrThrow();
        var dll = compiled.SaveTo(_directory);

        Assert.True(File.Exists(dll));
        Assert.True(File.Exists(Path.ChangeExtension(dll, ".pdb")));
        Assert.Contains("A documented thing.", File.ReadAllText(Path.ChangeExtension(dll, ".xml")));
        Assert.Equal("Docs", AssemblyName.GetAssemblyName(dll).Name);
        Assert.Equal(new Version(0, 0, 0, 0), AssemblyName.GetAssemblyName(dll).Version);
    }

    [Fact]
    public void Version_ComesFromTheSpec()
    {
        var compiled = CodeCompiler.Compile(CodeAssembly.Create("Versioned").WithVersion(1, 2, 3)).GetValueOrThrow();
        var dll = compiled.SaveTo(_directory);

        Assert.Equal(new Version(1, 2, 3, 0), AssemblyName.GetAssemblyName(dll).Version);
    }
}
