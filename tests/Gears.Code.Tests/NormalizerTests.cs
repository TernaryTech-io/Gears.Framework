using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

public sealed class NormalizerTests
{
    public static TheoryData<string> Specs => ParserTests.Specs;

    private static List<(string Path, string Content)> Files(CodeAssembly spec)
        => TestCompiler.Generate(spec).Files.Select(f => (f.Path, f.Content)).ToList();

    [Theory]
    [MemberData(nameof(Specs))]
    public void Normalizing_KeepsTheGeneratedCode_AndIsIdempotent(string name)
    {
        var spec = ParserTests.Spec(name);

        var normalized = spec.Normalize();

        Assert.Equal(Files(spec), Files(normalized));
        Assert.Equal(normalized.ToJson(), normalized.Normalize().ToJson());
        Assert.True(CodeSpecNormalizer.AreEquivalent(spec, normalized));
    }

    [Theory]
    [MemberData(nameof(Specs))]
    public void SpecToCodeToSpec_GivesTheNormalForm(string name)
    {
        var spec = ParserTests.Spec(name);

        var parsed = CSharpParser.Parse(TestCompiler.Generate(spec), ParserTests.Options(spec.SourceNameAttribute)).GetValueOrThrow();

        // The parser's output is already canonical.
        Assert.Equal(parsed.ToJson(), parsed.Normalize().ToJson());
        if (name == "Shapes")
        {
            // The one difference only binding finds: List and Dictionary get their namespace,
            // which makes the spec's "using System.Collections.Generic" redundant.
            Assert.Equal(["System.Collections.Generic"], spec.Usings);
            Assert.Empty(parsed.Usings);
            Assert.Equal("System.Collections.Generic", parsed.Classes[0].Properties[0].Type.Namespace);
            return;
        }
        Assert.Equal(spec.Normalize().ToJson(), parsed.ToJson());
    }

    [Fact]
    public void Names_BecomeIdentifiers_AndKeepTheirSourceNameOnlyWhereItIsWritten()
    {
        var spec = CodeAssembly.Create("Csv");
        spec.SourceNameAttribute = CodeTypeRef.From<ColumnAttribute>();
        var row = spec.HasClass("csv_row");
        row.HasProperty(p => p.WithName("first_name").WithType<string>());
        row.HasProperty(p => p.WithName("Id").WithType<int>().WithSourceName("Id"));
        row.HasProperty(p => p.WithName("ip").WithType<string>().HasAttribute<ColumnAttribute>().HasPositionalArgument("IP"));
        row.HasConstructor("first_name");
        spec.HasInterface("i_row").HasProperty(p => p.WithName("row_no").WithType<int>().WithSourceName("row no"));

        var normalized = spec.Normalize();

        var properties = normalized.Classes[0].Properties;
        Assert.Equal("CsvRow", normalized.Classes[0].Name);
        Assert.Equal([("FirstName", "first_name"), ("Id", null), ("Ip", null)], properties.Select(p => (p.Name, p.SourceName)));
        Assert.Equal("firstName", normalized.Classes[0].Constructors[0].Parameters[0].Name);
        Assert.Null(normalized.Interfaces[0].Properties[0].SourceName);
        Assert.Equal("first_name", spec.Classes[0].Properties[0].Name);
    }

    [Fact]
    public void Arguments_AreOrderedAsWritten_WithCanonicalValues()
    {
        var spec = CodeAssembly.Create("Args");
        var attribute = spec.HasClass("Thing").HasAttribute<AttributeUsageAttribute>();
        attribute.Arguments.Add(new CodeArgument { ArgumentFormat = CodeArgumentFormat.NameEquals, Name = "AllowMultiple", Value = "True", Type = CodeTypeRef.Bool, Order = 0 });
        attribute.Arguments.Add(new CodeArgument { Kind = CodeArgumentKind.Enum, Type = CodeTypeRef.From<AttributeTargets>(), Value = "Class,Property", Order = 5 });
        spec.Classes[0].HasProperty(p => p.WithName("Total").WithType<int>().HasDefaultValue("1+2"));
        spec.Classes[0].Properties[0].Attributes.Add(new CodeAttribute
        {
            Type = CodeTypeRef.From<ColumnAttribute>(),
            Arguments = [new CodeArgument { Value = "total" }]
        });

        var normalized = spec.Normalize();

        var arguments = normalized.Classes[0].Attributes[0].Arguments;
        Assert.Equal([(0L, "Class | Property"), (1L, "true")], arguments.Select(a => (a.Order, a.Value)));
        Assert.Equal("1 + 2", normalized.Classes[0].Properties[0].DefaultValue);
        Assert.Equal("string", normalized.Classes[0].Properties[0].Attributes[0].Arguments[0].Type!.Name);
        Assert.Equal(Files(spec), Files(normalized));
    }

    [Fact]
    public void TaskReturns_BecomeAsync_AndDeclaredTypesGetTheirNamespace()
    {
        var spec = CodeAssembly.Create("Shop");
        spec.HasClass(c => { c.Name = "Invoice"; c.Namespace = "Shop.Billing"; });
        spec.HasClass("Order")
            .HasProperty(p => p.WithName("Invoice").WithType("List<Invoice>"))
            .HasMethod(m => m.WithName("LoadAsync").RequiresImplementation())
            .Methods[0].ReturnType = CodeTypeRef.Parse("System.Threading.Tasks.Task<int>");
        spec.Classes[1].WithDescription("  An order.  \n\n");

        var normalized = spec.Normalize();

        var order = normalized.Classes[1];
        Assert.Equal((true, "int"), (order.Methods[0].Asynchronous, order.Methods[0].ReturnType!.Name));
        Assert.Equal("Shop.Billing", order.Properties[0].Type.TypeArguments[0].Namespace);
        Assert.Null(order.Properties[0].Type.Namespace);
        Assert.Equal("An order.", order.Description);
    }

    [Fact]
    public void AreEquivalent_ComparesDesigns_NotSpellings()
    {
        var authored = CodeAssembly.Create("Csv");
        authored.SourceNameAttribute = CodeTypeRef.From<ColumnAttribute>();
        authored.HasClass("row").HasProperty(p => p.WithName("first_name").WithType<string>());

        var canonical = CodeAssembly.Create("Csv");
        canonical.SourceNameAttribute = CodeTypeRef.From<ColumnAttribute>();
        canonical.HasClass("Row").HasProperty(p => p.WithName("FirstName").WithType<string>().WithSourceName("first_name"));

        var different = CodeAssembly.Create("Csv");
        different.SourceNameAttribute = CodeTypeRef.From<ColumnAttribute>();
        different.HasClass("Row").HasProperty(p => p.WithName("FirstName").WithType<string>());

        Assert.True(CodeSpecNormalizer.AreEquivalent(authored, canonical));
        Assert.False(CodeSpecNormalizer.AreEquivalent(authored, different));
    }
}
