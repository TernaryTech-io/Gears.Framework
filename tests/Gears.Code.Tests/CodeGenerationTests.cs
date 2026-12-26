using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

public class CodeGenerationTests
{
    [Fact]
    public void CsvExample_BuildsOnePropertyPerHeader()
    {
        var assembly = TestSpecs.CsvExample();

        var entity = Assert.Single(assembly.Classes);
        Assert.Equal("ParsedEntity", entity.Name);
        Assert.Equal(TestSpecs.CsvHeaders, entity.Properties.Select(p => p.Name));
        Assert.All(entity.Properties, p =>
        {
            Assert.Equal("string?", p.Type.ToString());
            var attribute = Assert.Single(p.Attributes);
            Assert.Equal(CodeTypeRef.From<ColumnAttribute>(), attribute.Type);
            Assert.Equal(p.Name, Assert.Single(attribute.Arguments).Value);
        });
    }

    [Fact]
    public void CsvExample_GeneratesPascalCasePropertiesWithColumn()
    {
        var code = TestCompiler.GenerateCode(TestSpecs.CsvExample());

        Assert.Contains("using Gears.Code.Tests.Fixtures;", code);
        Assert.Contains("namespace CsvParsing", code);
        Assert.Contains("public partial class ParsedEntity", code);
        Assert.Contains("[Column(\"first_name\")]", code);
        Assert.Contains("public string? FirstName { get; set; }", code);
    }

    [Fact]
    public void CsvExample_Compiles()
        => TestCompiler.AssertCompiles(TestSpecs.CsvExample());

    [Fact]
    public void Class_WithoutBaseTypes_HasNoBaseList()
    {
        var assembly = CodeAssembly.Create("Plain").HasClass(c => c.Name = "Thing");

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("public partial class Thing", code);
        Assert.DoesNotContain("Thing :", code);
    }

    [Fact]
    public void Class_ListsBaseClassBeforeInterfaces()
    {
        var code = TestCompiler.GenerateCode(TestSpecs.EntityWithInterface());

        Assert.Contains("public interface IPerson : IEntity", code);
        Assert.Contains("public partial class Person : EntityBase, IPerson", code);
    }

    [Fact]
    public void EntityWithInterface_Compiles()
        => TestCompiler.AssertCompiles(TestSpecs.EntityWithInterface());

    [Fact]
    public void AddBaseInterface_RejectsNonInterfaces()
    {
        var codeClass = CodeClass.Create("Thing");

        Assert.Throws<ArgumentException>(() => codeClass.AddBaseInterface<EntityBase>());
    }

    /// <summary>
    /// Aspect frameworks (Metalama) and developers' partials need classes they can extend, so a
    /// class is partial and never sealed unless the spec says so.
    /// </summary>
    [Fact]
    public void Classes_ArePartialAndUnsealedByDefault()
    {
        var assembly = CodeAssembly.Create("Defaults");
        assembly.HasClass("Order");

        Assert.Equal(CodeClassModifiers.Partial, assembly.Classes[0].Modifiers);
        var code = TestCompiler.GenerateCode(assembly);
        Assert.Contains("public partial class Order", code);
        Assert.DoesNotContain("sealed", code);
    }

    [Fact]
    public void Modifiers_PutPartialLast()
    {
        var assembly = CodeAssembly.Create("Mods")
            .HasClass(c => c.WithModifiers(CodeClassModifiers.Abstract | CodeClassModifiers.Partial).Name = "Shape");

        Assert.Contains("public abstract partial class Shape", TestCompiler.GenerateCode(assembly));
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void Types_UseTheirOwnNamespaceOrTheRoot()
    {
        var assembly = CodeAssembly.Create("Shop").WithRootNamespace("Acme.Shop");
        assembly.HasClass("Order");
        assembly.HasClass("Invoice").Namespace = "Acme.Billing";
        assembly.HasClass("Customer").HasProperty(p => p.WithName("LastOrder").WithType("Order"));

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("namespace Acme.Shop", code);
        Assert.Contains("namespace Acme.Billing", code);
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void SameNameInTwoNamespaces_IsQualified()
    {
        var assembly = CodeAssembly.Create("Clash");
        assembly.HasClass("Holder")
            .HasProperty(p => p.WithName("A").WithType(new CodeTypeRef("Item", "One")))
            .HasProperty(p => p.WithName("B").WithType(new CodeTypeRef("Item", "Two")));
        assembly.HasClass(c => { c.Name = "Item"; c.Namespace = "One"; });
        assembly.HasClass(c => { c.Name = "Item"; c.Namespace = "Two"; });

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("public global::One.Item A { get; set; }", code);
        Assert.Contains("public global::Two.Item B { get; set; }", code);
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void Properties_SupportGenericsArraysDefaultsAndAccessors()
    {
        var assembly = CodeAssembly.Create("Shapes");
        assembly.HasClass("Bag")
            .HasProperty(p => p.WithName("Keys").WithType<Key>().IsList())
            .HasProperty(p => p.WithName("Lookup").WithType("Dictionary<string, List<int?>>?"))
            .HasProperty(p => p.WithName("Tags").WithType<string>().Nullable().IsArray(nullable: true))
            .HasProperty(p => p.WithName("Status").WithType<string>().HasDefaultValue("\"new\""))
            .HasProperty(p => p.WithName("Code").WithType<string>().IsRequired().WithAccessors(CodePropertyAccessors.GetInit))
            .HasProperty(p => p.WithName("Total").WithType<decimal>().WithAccessors(CodePropertyAccessors.GetOnly));
        assembly.WithUsing("System.Collections.Generic");

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("public List<Key> Keys { get; set; }", code);
        Assert.Contains("public Dictionary<string, List<int?>>? Lookup { get; set; }", code);
        Assert.Contains("public string?[]? Tags { get; set; }", code);
        Assert.Contains("public string Status { get; set; } = \"new\";", code);
        Assert.Contains("public required string Code { get; init; }", code);
        Assert.Contains("public decimal Total { get; }", code);
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void InvalidDefaultValue_Throws()
    {
        var assembly = CodeAssembly.Create("Bad");
        assembly.HasClass("Thing").HasProperty(p => p.WithName("X").WithType<int>().HasDefaultValue("1 +"));

        Assert.Throws<CodeSpecException>(() => TestCompiler.GenerateCode(assembly));
    }

    [Fact]
    public void Description_BecomesXmlDoc()
    {
        var assembly = CodeAssembly.Create("Docs");
        assembly.HasClass("Thing").WithDescription("A thing & more.")
            .HasProperty(p => p.WithName("Size").WithType<int>().WithDescription("How big."));

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("/// A thing &amp; more.", code);
        Assert.Contains("/// How big.", code);
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void Enum_GeneratesMembersFlagsAndUnderlyingType()
    {
        var assembly = CodeAssembly.Create("Enums");
        assembly.HasEnum("Access").IsFlags().WithUnderlyingType<long>()
            .HasMember("None", 0)
            .HasMember("Read", 1)
            .HasMember("Write", 2);
        assembly.HasEnum("Color").HasMember("Red", 1).HasMember("Green");

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("[global::System.Flags]", code);
        Assert.Contains("public enum Access : long", code);
        Assert.Matches(@"Write = 2\s", code);
        Assert.Contains("Red = 1,", code);
        Assert.Contains("public enum Color", code);
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void Constructor_AssignsMatchingProperties()
    {
        var assembly = CodeAssembly.Create("Ctors");
        assembly.HasClass("Person")
            .HasProperty(p => p.WithName("FirstName").WithType<string>())
            .HasProperty(p => p.WithName("Age").WithType<int>())
            .HasConstructor()
            .HasConstructor("FirstName", "Age");

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("public Person(string firstName, int age)", code);
        Assert.Contains("this.FirstName = firstName;", code);
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void Constructor_CallsBase_PassesItsParametersAndAssignsTheRest()
    {
        var assembly = CodeAssembly.Create("Ctors");
        assembly.HasClass("Db")
            .HasBaseClass<SourceBase>()
            .HasProperty(p => p.WithName("Label").WithType<string>())
            .HasConstructor(c => c
                .HasParameter<string>("name")
                .HasParameter<int>("size")
                .HasParameter<string>("label")
                .CallsBase("name", "size * 2"));

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("public Db(string name, int size, string label) : base(name, size * 2)", code);
        Assert.Contains("this.Label = label;", code);
        Assert.DoesNotContain("this.Name", code);
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void Constructor_CallsThis_ChainsToAnotherConstructor()
    {
        var assembly = CodeAssembly.Create("Ctors");
        assembly.HasClass("Person")
            .HasProperty(p => p.WithName("FirstName").WithType<string>())
            .HasProperty(p => p.WithName("Age").WithType<int>())
            .HasConstructor("FirstName", "Age")
            .HasConstructor(c => c.HasParameter<string>("firstName").CallsThis("firstName", "0"));

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("public Person(string firstName) : this(firstName, 0)", code);
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void HeaderNote_ReplacesTheDefaultLine()
    {
        var assembly = CodeAssembly.Create("Notes");
        assembly.HasClass("Person").HasProperty(p => p.WithName("Name").WithType<string>());

        var custom = CSharpGenerator.Generate(assembly, new CodeGenerationOptions { HeaderNote = "Edit declarations here; gears push reads them back." })
            .GetValueOrThrow().Sources.Single(f => f.Path == "Person.g.cs").Content;
        var none = CSharpGenerator.Generate(assembly, new CodeGenerationOptions { HeaderNote = "" })
            .GetValueOrThrow().Sources.Single(f => f.Path == "Person.g.cs").Content;

        Assert.Contains("//     Edit declarations here; gears push reads them back.", custom);
        Assert.DoesNotContain(CodeGenerationOptions.DefaultHeaderNote, custom);
        Assert.Contains(GeneratedFile.Marker, none);
        Assert.DoesNotContain(CodeGenerationOptions.DefaultHeaderNote, none);
        Assert.True(GeneratedFile.IsGenerated(custom));
    }

    [Fact]
    public void Constructor_WithUnknownParameter_Throws()
    {
        var assembly = CodeAssembly.Create("Ctors");
        assembly.HasClass("Person").HasConstructor(c => c.HasParameter(CodeParameter.Create<int>("Missing")));

        Assert.Throws<CodeSpecException>(() => TestCompiler.GenerateCode(assembly));
    }

    [Fact]
    public void Methods_ArePartialSignaturesImplementedByDevelopers()
    {
        var assembly = CodeAssembly.Create("Hooks");
        var order = assembly.HasClass("Order");
        order.HasMethod("OnSaving");
        order.HasMethod(m => m.WithName("CalculateTotal").Returns<decimal>().RequiresImplementation()
            .HasParameter<bool>("includeTax"));
        order.HasMethod(m => m.WithName("LoadAsync").Returns<int>().Asynchronous());

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("partial void OnSaving();", code);
        Assert.Contains("public partial decimal CalculateTotal(bool includeTax);", code);
        Assert.Contains("public partial Task<int> LoadAsync();", code);

        const string developerFile = """
            using System.Threading.Tasks;
            namespace Hooks;
            public partial class Order
            {
                public partial decimal CalculateTotal(bool includeTax) => includeTax ? 1.1m : 1m;
                public partial Task<int> LoadAsync() => Task.FromResult(1);
            }
            """;
        TestCompiler.AssertCompiles(assembly, developerFile);
    }

    [Fact]
    public void HookReturningValue_Throws()
    {
        var assembly = CodeAssembly.Create("Hooks");
        assembly.HasClass("Order").HasMethod(m => m.WithName("Total").Returns<int>());

        Assert.Throws<CodeSpecException>(() => TestCompiler.GenerateCode(assembly));
    }

    [Fact]
    public void AttributeArguments_AreWrittenByKind()
    {
        var assembly = CodeAssembly.Create("Attrs");
        var person = assembly.HasClass("Person");
        person.HasAttribute<TableAttribute>().HasPositionalArgument("people").HasNamedArgument("Schema", "crm");
        person.HasProperty(p => p.WithName("Email").WithType<string>())
            .Properties[0].HasAttribute<IndexedAttribute>()
                .HasNamedArgument("Unique", true)
                .HasNamedArgument("GroupId", 2L);
        person.HasProperty(p => p.WithName("Order").WithType<int>())
            .Properties[1].HasAttribute<ColumnAttribute>().HasPositionalArgument(3);
        person.HasProperty(p => p.WithName("Kind").WithType<string>())
            .Properties[2].HasAttribute<System.ComponentModel.DefaultValueAttribute>().HasPositionalArgument(typeof(Key));

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("[Table(\"people\", Schema = \"crm\")]", code);
        Assert.Contains("[Indexed(Unique = true, GroupId = 2L)]", code);
        Assert.Contains("[Column(3)]", code);
        Assert.Contains("[DefaultValue(typeof(Key))]", code);
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void EnumAndArrayArguments_Compile()
    {
        var assembly = CodeAssembly.Create("Attrs");
        assembly.HasClass("Thing")
            .HasAttribute<AttributeUsageAttribute>()
            .HasPositionalArgument(AttributeTargets.Class | AttributeTargets.Property)
            .HasNamedArgument("AllowMultiple", false);
        assembly.Classes[0].WithModifiers(CodeClassModifiers.None).HasBaseClass<Attribute>();
        assembly.HasClass("Tagged")
            .HasAttribute(a => a.SetType("Thing"));

        var code = TestCompiler.GenerateCode(assembly);

        Assert.Contains("[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property, AllowMultiple = false)]", code);
        TestCompiler.AssertCompiles(assembly);
    }

    [Fact]
    public void AssemblyAttributes_TargetTheAssembly()
    {
        var assembly = CodeAssembly.Create("Asm");
        assembly.HasAttribute<System.Reflection.AssemblyCompanyAttribute>().HasPositionalArgument("Ternary");

        Assert.Contains("[assembly: AssemblyCompany(\"Ternary\")]", TestCompiler.GenerateCode(assembly));
        TestCompiler.AssertCompiles(assembly);
    }

    // The target-output snapshot is GeneratorTests.CsvExample_MatchesTargetSnapshot.
}
