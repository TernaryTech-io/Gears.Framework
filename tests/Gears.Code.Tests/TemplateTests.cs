using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

/// <summary>
/// The <c>dotnet new</c> template layout from docs/Templates.md: a hand-written project whose
/// <c>Models/Generated</c> folder belongs to Gears.Framework and whose <c>Models</c> partials
/// belong to the developer.
/// </summary>
public sealed class TemplateTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "gears-code-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private string App => Path.Combine(_directory, "App");
    private string Generated => Path.Combine(App, "Models", "Generated");
    private string PathOf(string relative) => Path.Combine(App, relative);

    private static readonly CodeWriterOptions TemplateWriter = new() { WriteProject = false, ScaffoldPartials = true, ScaffoldDirectory = ".." };

    private static CodeAssembly Models(bool withCustomer = true)
    {
        var spec = CodeAssembly.Create("App");
        spec.RootNamespace = "App.Models";
        spec.SourceNameAttribute = CodeTypeRef.From<ColumnAttribute>();
        spec.HasClass("Order")
            .HasBaseClass<EntityBase>()
            .HasProperty(p => p.WithName("order_total").WithType<decimal>())
            .HasMethod(m => m.WithName("Recalculate").Returns<decimal>().RequiresImplementation());
        if (withCustomer)
            spec.HasClass("Customer").HasProperty(p => p.WithName("Name").WithType<string>());
        return spec;
    }

    /// <summary>The template: its own project and a developer service that uses the models.</summary>
    private void CreateTemplate()
    {
        Directory.CreateDirectory(App);
        File.WriteAllText(PathOf("App.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net{Environment.Version.Major}.{Environment.Version.Minor}</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="{typeof(ColumnAttribute).Assembly.GetName().Name}"><HintPath>{typeof(ColumnAttribute).Assembly.Location}</HintPath></Reference>
              </ItemGroup>
            </Project>
            """);
        Directory.CreateDirectory(PathOf("Services"));
        File.WriteAllText(PathOf("Services/Totals.cs"), """
            using App.Models;
            namespace App.Services;
            public static class Totals
            {
                public static decimal Of(Order order) => order.Recalculate();
            }
            """);
    }

    private void ImplementOrder()
        => File.WriteAllText(PathOf("Models/Order.cs"), """
            namespace App.Models;
            public partial class Order
            {
                public partial decimal Recalculate() => OrderTotal * 1.1m;
            }
            """);

    private CodeCompileOptions CompileWithTheTemplate()
    {
        var options = TestCompiler.Options();
        options.DeveloperSources.Clear();
        return options.AddDeveloperSourcesFrom(App);
    }

    [Fact]
    public void GeneratedFolder_IsOwnedByTernaryCode_AndPartialsByTheDeveloper()
    {
        CreateTemplate();

        var first = CodeWriter.WriteTo(Generated, TestCompiler.Generate(Models()), TemplateWriter).GetValueOrThrow();

        Assert.Equal(["Order.g.cs", "Customer.g.cs"], first.Written);
        Assert.Equal(["../Order.cs", "../Customer.cs"], first.Scaffolded);
        Assert.False(File.Exists(Path.Combine(Generated, "App.csproj")));

        // The developer implements the required method in their partial, and it all compiles together.
        ImplementOrder();
        var compiled = CodeCompiler.Compile(Models(), CompileWithTheTemplate());
        Assert.True(compiled.Success, compiled.ToString());

        // Regenerating after a spec change touches only the generated folder.
        var developerOrder = File.ReadAllText(PathOf("Models/Order.cs"));
        var second = CodeWriter.WriteTo(Generated, TestCompiler.Generate(Models(withCustomer: false)), TemplateWriter).GetValueOrThrow();
        Assert.Equal(["Customer.g.cs"], second.Deleted);
        Assert.Empty(second.Scaffolded);
        Assert.Equal(developerOrder, File.ReadAllText(PathOf("Models/Order.cs")));
        Assert.True(File.Exists(PathOf("Models/Customer.cs")), "The developer's partial must survive its generated half.");
        Assert.True(File.Exists(PathOf("Services/Totals.cs")));
    }

    [Fact]
    public void TemplateProject_ParsesBackToTheSpec()
    {
        CreateTemplate();
        var spec = Models();
        CodeWriter.WriteTo(Generated, TestCompiler.Generate(spec), TemplateWriter).ThrowIfFailed();
        ImplementOrder();

        var parsed = CSharpParser.ParseProject(PathOf("App.csproj"), ParserTests.Options(spec.SourceNameAttribute));

        Assert.True(parsed.Success, parsed.ToString());
        Assert.Empty(parsed.Diagnostics);
        var assembly = parsed.Value!;
        // Only the generated folder is the spec; the developer's partials and services aren't.
        // Files on disk don't record the spec's order, so types come back in path order.
        Assert.Equal(["Customer", "Order"], assembly.Classes.Select(c => c.Name));
        Assert.Single(assembly.Classes[1].Methods);

        // The template's project doesn't record the spec's root namespace, so the parsed types
        // carry it; restoring it gives the spec's normal form back.
        Assert.Equal("App.Models", assembly.Classes[1].Namespace);
        assembly.RootNamespace = "App.Models";
        Assert.Equal(
            TestCompiler.Generate(spec).Sources.Select(f => (f.Path, f.Content)).Order(),
            TestCompiler.Generate(assembly).Sources.Select(f => (f.Path, f.Content)).Order());
        Assert.Equal(spec.Normalize().ToJson(TypesOnly), assembly.Normalize().ToJson(TypesOnly));
    }

    private static readonly Func<CodeAssembly, CodeAssembly> TypesOnly = a =>
    {
        a.TargetFrameworks.Clear();
        a.References.Clear();
        a.Classes = [.. a.Classes.OrderBy(c => c.Name, StringComparer.Ordinal)];
        return a;
    };

    [Fact]
    [Trait("Category", "Integration")]
    public async Task TemplateProject_BuildsWithDotnet()
    {
        CreateTemplate();
        CodeWriter.WriteTo(Generated, TestCompiler.Generate(Models()), TemplateWriter).ThrowIfFailed();
        ImplementOrder();

        await DotnetCli.AssertBuildsAsync(PathOf("App.csproj"), TestContext.Current.CancellationToken);
    }
}

file static class SpecJsonExtensions
{
    internal static string ToJson(this CodeAssembly assembly, Func<CodeAssembly, CodeAssembly> trim) => trim(assembly).ToJson();
}
