using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

public class IdentifierRulesTests
{
    [Theory]
    [InlineData("first_name", "FirstName")]
    [InlineData("FIRST_NAME", "FirstName")]
    [InlineData("first name", "FirstName")]
    [InlineData("first-name", "FirstName")]
    [InlineData("firstName", "FirstName")]
    [InlineData("FirstName", "FirstName")]
    [InlineData("id", "Id")]
    [InlineData("ID", "Id")]
    [InlineData("ip_address", "IpAddress")]
    [InlineData("IPAddress", "IPAddress")]
    [InlineData("IPerson", "IPerson")]
    [InlineData("address2", "Address2")]
    [InlineData("2nd name", "_2ndName")]
    [InlineData("Customer #", "Customer")]
    [InlineData("Unit Price ($)", "UnitPrice")]
    [InlineData("café_au_lait", "CaféAuLait")]
    [InlineData("event", "Event")]
    public void ToPascalCase(string name, string expected)
        => Assert.Equal(expected, IdentifierRules.ToPascalCase(name));

    [Theory]
    [InlineData("FirstName", "firstName")]
    [InlineData("first_name", "firstName")]
    [InlineData("IPAddress", "ipAddress")]
    [InlineData("ID", "id")]
    [InlineData("class", "@class")]
    [InlineData("Event", "@event")]
    public void ToCamelCase(string name, string expected)
        => Assert.Equal(expected, IdentifierRules.ToCamelCase(name));

    [Theory]
    [InlineData("")]
    [InlineData("___")]
    [InlineData("!!!")]
    [InlineData(" ")]
    public void NamesWithoutLettersOrDigits_AreRejected(string name)
    {
        Assert.False(IdentifierRules.TryToPascalCase(name, out _));
        Assert.Equal(CodeDiagnosticIds.InvalidIdentifier, Assert.Throws<CodeSpecException>(() => IdentifierRules.ToPascalCase(name)).Id);
    }

    [Theory]
    [InlineData("Acme.Shop", true)]
    [InlineData("Acme", true)]
    [InlineData("Acme..Shop", false)]
    [InlineData("Acme.class", false)]
    [InlineData("Bad Name", false)]
    [InlineData("", false)]
    public void IsValidNamespace(string name, bool expected)
        => Assert.Equal(expected, IdentifierRules.IsValidNamespace(name));

    [Fact]
    public void RepairedNames_GenerateAndCompile()
    {
        var assembly = CodeAssembly.Create("Import");
        var row = assembly.HasClass("import row");
        foreach (var header in new[] { "2nd name", "Unit Price ($)", "class", "FIRST_NAME" })
            row.HasProperty(p => p.WithName(header).WithType<string>().Nullable());

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("public partial class ImportRow", code);
        Assert.Contains("public string? _2ndName { get; set; }", code);
        Assert.Contains("public string? UnitPrice { get; set; }", code);
        Assert.Contains("public string? Class { get; set; }", code);
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void SourceNameAttribute_IsAddedWhereTheIdentifierDiffers()
    {
        var assembly = TestSpecs.CsvWithSourceNames();
        var entity = assembly.Classes[0];
        entity.HasProperty(p => p.WithName("Gender2").WithType<string>().WithSourceName("Gender (2)"));
        entity.HasProperty(p => p.WithName("custom").WithType<int>()
            .HasAttribute<ColumnAttribute>().HasPositionalArgument(7));

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("[Column(\"first_name\")]\r\n    public string? FirstName", code.ReplaceLineEndings("\r\n"));
        Assert.Contains("[Column(\"Gender (2)\")]", code);
        Assert.DoesNotContain("[Column(\"Empty\")]", code);
        Assert.DoesNotContain("[Column(\"custom\")]", code);
        Assert.Contains("[Column(7)]", code);
        TestCompiler.AssertCompiles(assembly);
    }
}
