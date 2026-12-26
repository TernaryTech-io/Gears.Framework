using System.Reflection;
using Microsoft.Extensions.Logging;

namespace Gears.Code.Tests;

public sealed class DiagnosticsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "gears-code-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private static Dictionary<string, string> Constants()
        => typeof(CodeDiagnosticIds).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!);

    [Fact]
    public void Catalog_HasEveryConstant_OnceAndInOrder()
    {
        var constants = Constants();
        var catalog = CodeDiagnosticIds.All;

        Assert.Equal(constants.Count, catalog.Count);
        Assert.Equal(catalog.Count, catalog.Select(d => d.Id).Distinct().Count());
        foreach (var descriptor in catalog)
        {
            Assert.Matches(@"^TC\d{4}$", descriptor.Id);
            Assert.Equal(constants[descriptor.Name], descriptor.Id);
            Assert.Same(descriptor, CodeDiagnosticIds.Describe(descriptor.Id));
        }
        Assert.Equal(catalog.Select(d => d.Id).Order(StringComparer.Ordinal), catalog.Select(d => d.Id));
    }

    [Fact]
    public void Catalog_StagesMatchTheirRanges()
    {
        foreach (var descriptor in CodeDiagnosticIds.All)
            Assert.True(descriptor.Stage == CodeDiagnosticIds.StageFromRange(descriptor.Id), $"{descriptor.Id} is {descriptor.Stage}, but its range says {CodeDiagnosticIds.StageFromRange(descriptor.Id)}.");

        Assert.Equal(CodeDiagnosticStage.Parse, CodeDiagnosticIds.StageOf("TC4001"));
        Assert.Equal(CodeDiagnosticStage.Write, CodeDiagnosticIds.StageOf("TC2599"));
        Assert.Equal(CodeDiagnosticStage.Validate, CodeDiagnosticIds.StageOf("CS0246"));
    }

    [Fact]
    public void DocTable_MatchesTheCatalog()
    {
        var expected = string.Join("\n", CodeDiagnosticIds.All.Select(d => $"| {d.Id} | `{d.Name}` | {d.Stage} | {d.Title} |"));
        var doc = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "gears-code-diagnostics.md")).ReplaceLineEndings("\n");
        var actual = string.Join("\n", doc.Split('\n').Where(l => l.StartsWith("| TC", StringComparison.Ordinal)));

        Assert.True(expected == actual, $"docs/gears-code-diagnostics.md is out of date. Its code rows should be:\n{expected}");
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Gears.Framework.slnx")))
                return directory.FullName;
        throw new InvalidOperationException("Gears.Framework.slnx not found above the test output.");
    }

    [Fact]
    public void EveryDiagnostic_HasTheStageThatReportedIt()
    {
        var invalid = CodeAssembly.Create("2Bad");
        Assert.All(SpecValidator.Validate(invalid).Errors, d => Assert.Equal(CodeDiagnosticStage.Validate, d.Stage));

        var broken = CodeAssembly.Create("Broken");
        broken.HasClass("Thing").HasProperty(p => p.WithName("Part").WithType("Widget"));
        var compiled = CodeCompiler.Compile(broken);
        Assert.Equal(CodeDiagnosticStage.Compile, Assert.Single(compiled.Errors).Stage);
        Assert.Contains(compiled.Warnings, w => w.Stage == CodeDiagnosticStage.Validate);

        var unresolved = CodeCompiler.Compile(CodeAssembly.Create("X").HasReference(new CodePackageReference("No.Such.Package", "1.0.0")));
        Assert.Equal(CodeDiagnosticStage.Resolve, Assert.Single(unresolved.Errors).Stage);
    }

    [Fact]
    public void LoadFile_MissingFile_IsADiagnostic()
    {
        var path = Path.Combine(_directory, "missing.json");

        var result = CodeSpecJson.LoadFile(path);

        var error = Assert.Single(result.Errors);
        Assert.Equal(CodeDiagnosticIds.SpecFileUnreadable, error.Id);
        Assert.Equal(CodeDiagnosticStage.Load, error.Stage);
        Assert.Equal(path, error.FilePath);
    }

    [Fact]
    public void WriteTo_AFileThatCantBeWritten_IsADiagnostic_AndTheRestAreWritten()
    {
        var assembly = CodeAssembly.Create("Shop");
        assembly.HasClass("Order");
        assembly.HasClass("Customer");
        Directory.CreateDirectory(Path.Combine(_directory, "Order.g.cs"));

        var result = CodeWriter.WriteTo(_directory, TestCompiler.Generate(assembly));

        var error = Assert.Single(result.Errors);
        Assert.Equal(CodeDiagnosticIds.WriteFailed, error.Id);
        Assert.Equal(CodeDiagnosticStage.Write, error.Stage);
        Assert.Equal("Classes[0]", error.SpecPath);
        Assert.Contains("Customer.g.cs", result.Value!.Written);
        Assert.DoesNotContain("Order.g.cs", result.Value.Written);
    }

    [Fact]
    public void Compile_LogsEachStage_AndPassesItsLoggerOn()
    {
        var logger = new ListLogger();
        var options = TestCompiler.Options();
        options.Logger = logger;

        var result = CodeCompiler.Compile(TestSpecs.CsvExample(), options);

        Assert.True(result.Success, result.ToString());
        var summaries = logger.Entries.Where(e => e.Level == LogLevel.Debug && e.Message.Contains("succeeded")).Select(e => e.Message).ToList();
        Assert.Collection(summaries,
            s => Assert.StartsWith("Generate CsvParsing", s),
            s => Assert.StartsWith("Resolve CsvParsing", s),
            s => Assert.StartsWith("Compile CsvParsing", s));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Trace && e.Message.StartsWith("Generated ", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Trace && e.Message.StartsWith("Reference ", StringComparison.Ordinal));
    }

    [Fact]
    public void StageLoggers_TakePrecedence_AndDiagnosticsAreLogged()
    {
        var compileLogger = new ListLogger();
        var generationLogger = new ListLogger();
        var options = TestCompiler.Options();
        options.Logger = compileLogger;
        options.Generation.Logger = generationLogger;
        var broken = CodeAssembly.Create("Broken");
        broken.HasClass("Thing").HasProperty(p => p.WithName("Part").WithType("Widget"));

        CodeCompiler.Compile(broken, options);

        Assert.Contains(generationLogger.Entries, e => e.Message.StartsWith("Generate Broken", StringComparison.Ordinal));
        Assert.Contains(generationLogger.Entries, e => e.Message.Contains(CodeDiagnosticIds.UnresolvedTypeReference));
        Assert.DoesNotContain(compileLogger.Entries, e => e.Message.StartsWith("Generate", StringComparison.Ordinal));
        Assert.Contains(compileLogger.Entries, e => e.Message.StartsWith("Compile Broken: failed", StringComparison.Ordinal));
        Assert.Contains(compileLogger.Entries, e => e.Message.Contains("CompileError") || e.Message.Contains(CodeDiagnosticIds.CompileError));
    }

    [Fact]
    public void WriteTo_Logs()
    {
        var logger = new ListLogger();
        var assembly = CodeAssembly.Create("Shop");
        assembly.HasClass("Order");

        CodeWriter.WriteTo(_directory, TestCompiler.Generate(assembly), new CodeWriterOptions { Logger = logger });

        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Debug && e.Message.StartsWith("Write Shop: succeeded, 2 written", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Trace && e.Message == "Wrote Order.g.cs.");
    }

    private sealed class ListLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }
}
