using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

public sealed class WriterTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "gears-code-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private static CodeAssembly Shop(bool withInvoice = true)
    {
        var assembly = CodeAssembly.Create("Acme.Shop");
        var order = assembly.HasClass("Order").HasProperty(p => p.WithName("Total").WithType<decimal>());
        order.HasMethod(m => m.WithName("Recalculate").Returns<decimal>().RequiresImplementation());
        if (withInvoice)
            assembly.HasClass(c => { c.Name = "Invoice"; c.Namespace = "Acme.Shop.Billing"; });
        return assembly;
    }

    private CodeResult<CodeWriteResult> Write(CodeAssembly assembly, CodeWriterOptions? options = null)
        => CodeWriter.WriteTo(_directory, TestCompiler.Generate(assembly), options);

    private string PathOf(string relative) => Path.Combine(_directory, relative);

    [Fact]
    public void WritesSourcesAndProject_ThenLeavesUnchangedFilesAlone()
    {
        var first = Write(Shop()).GetValueOrThrow();

        Assert.Equal(["Order.g.cs", "Billing/Invoice.g.cs", "Acme.Shop.csproj"], first.Written);
        Assert.True(File.Exists(PathOf("Billing/Invoice.g.cs")));
        Assert.Empty(first.Scaffolded);

        var stamp = File.GetLastWriteTimeUtc(PathOf("Order.g.cs"));
        var second = Write(Shop()).GetValueOrThrow();

        Assert.Empty(second.Written);
        Assert.Equal(3, second.Unchanged.Count);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(PathOf("Order.g.cs")));
    }

    [Fact]
    public void DeletesStaleGeneratedFiles_ButNeverDeveloperFiles()
    {
        Write(Shop()).GetValueOrThrow();
        File.WriteAllText(PathOf("Notes.cs"), "// a developer's file");
        Directory.CreateDirectory(PathOf("obj"));
        File.Copy(PathOf("Order.g.cs"), PathOf("obj/Order.g.cs"));

        var result = Write(Shop(withInvoice: false)).GetValueOrThrow();

        Assert.Equal(["Billing/Invoice.g.cs"], result.Deleted);
        Assert.False(File.Exists(PathOf("Billing/Invoice.g.cs")));
        Assert.True(File.Exists(PathOf("Notes.cs")));
        Assert.True(File.Exists(PathOf("obj/Order.g.cs")));
    }

    [Fact]
    public void NeverOverwritesFilesItDidNotGenerate()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(PathOf("Order.g.cs"), "// hand written");

        var result = Write(Shop());

        Assert.True(result.Success);
        Assert.Equal(["Order.g.cs"], result.Value!.Skipped);
        Assert.Equal(CodeDiagnosticIds.FileNotOwned, Assert.Single(result.Warnings).Id);
        Assert.Equal("// hand written", File.ReadAllText(PathOf("Order.g.cs")));
    }

    [Fact]
    public void Scaffolds_AreCreatedOnce_AndNeverChanged()
    {
        var options = new CodeWriterOptions { ScaffoldPartials = true };

        var first = Write(Shop(), options).GetValueOrThrow();
        Assert.Equal(["Order.cs", "Billing/Invoice.cs"], first.Scaffolded);

        File.WriteAllText(PathOf("Order.cs"), "// developer edits");
        var second = Write(Shop(), options).GetValueOrThrow();

        Assert.Empty(second.Scaffolded);
        Assert.Empty(second.Deleted);
        Assert.Equal("// developer edits", File.ReadAllText(PathOf("Order.cs")));
    }

    [Fact]
    public void WriteProject_CanBeTurnedOff()
    {
        var result = Write(Shop(), new CodeWriterOptions { WriteProject = false }).GetValueOrThrow();

        Assert.DoesNotContain("Acme.Shop.csproj", result.Written);
        Assert.False(File.Exists(PathOf("Acme.Shop.csproj")));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task WrittenProject_BuildsWithDotnet()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var assembly = Shop();
        assembly.SourceNameAttribute = CodeTypeRef.From<ColumnAttribute>();
        assembly.Classes[0].HasProperty(p => p.WithName("customer_name").WithType<string>().Nullable());
        assembly.HasReference(new CodeAssemblyReference(typeof(ColumnAttribute).Assembly.GetName().Name!, typeof(ColumnAttribute).Assembly.Location));
        Write(assembly, new CodeWriterOptions { ScaffoldPartials = true }).GetValueOrThrow();

        await DotnetCli.AssertBuildsAsync(_directory, cancellation);
        Assert.True(File.Exists(PathOf("bin/Debug/net10.0/Acme.Shop.dll")), "The build produced no assembly.");
    }
}
