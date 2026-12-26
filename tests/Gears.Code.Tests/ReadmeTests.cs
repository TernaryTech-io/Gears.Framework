using System.Text.RegularExpressions;

namespace Gears.Code.Tests;

/// <summary>Keeps docs/gears-code.md honest: its quick start runs, and its sample output is what the generator writes.</summary>
public sealed partial class ReadmeTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "gears-code-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [GeneratedRegex(@"```csharp\n(?<code>.*?)```", RegexOptions.Singleline)]
    private static partial Regex CodeBlock();

    /// <summary>The quick start from docs/gears-code.md, with its output folder moved under a temp directory.</summary>
    [Fact]
    public void QuickStart_Runs()
    {
        var spec = CodeAssembly.Create("Contacts").WithVersion(1, 0, 0);
        spec.SourceNameAttribute = CodeTypeRef.Parse("System.ComponentModel.DataAnnotations.Schema.ColumnAttribute");
        spec.HasClass("Person")
            .HasProperty(p => p.WithName("first_name").WithType<string>())
            .HasProperty(p => p.WithName("age").WithType<int>().Nullable())
            .HasMethod(m => m.WithName("Greeting").Returns<string>().RequiresImplementation());

        var validation = spec.Validate();
        var code = CSharpGenerator.Generate(spec).GetValueOrThrow();
        var written = CodeWriter.WriteTo(Path.Combine(_directory, "Contacts"), code, new CodeWriterOptions { ScaffoldPartials = true });
        var compiled = CodeCompiler.Compile(spec).GetValueOrThrow();
        using var context = compiled.LoadCollectible();
        var person = Activator.CreateInstance(context.GetType("Contacts.Person"));
        var json = spec.ToJson();
        var parsed = CSharpParser.ParseProject(Path.Combine(_directory, "Contacts", "Contacts.csproj")).GetValueOrThrow();

        Assert.True(validation.Success, validation.ToString());
        Assert.True(written.Success, written.ToString());
        Assert.NotNull(person);
        Assert.Contains("\"first_name\"", json);
        Assert.Equal(["FirstName", "Age"], parsed.Classes[0].Properties.Select(p => p.Name));

        var readme = ReadReadme();
        var sample = CodeBlock().Matches(readme)[1].Groups["code"].Value;
        var actual = code.Find("Person.g.cs")!.Content.ReplaceLineEndings("\n");
        Assert.True(sample == actual, $"docs/gears-code.md's Person.g.cs sample is out of date. It should be:\n{actual}");
    }

    private static string ReadReadme()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, "docs", "gears-code.md");
            if (File.Exists(Path.Combine(directory.FullName, "Gears.Framework.slnx")))
                return File.ReadAllText(path).ReplaceLineEndings("\n");
        }
        throw new InvalidOperationException("docs/gears-code.md not found above the test output.");
    }
}
