using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

public sealed class ParserTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "gears-code-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    /// <summary>Parse options that resolve the fixtures, like <see cref="TestCompiler.Options"/>.</summary>
    internal static CodeParseOptions Options(CodeTypeRef? sourceNameAttribute = null, CodeParseScope scope = CodeParseScope.Auto)
        => new()
        {
            Scope = scope,
            SourceNameAttribute = sourceNameAttribute,
            References = { AdditionalAssemblyPaths = { typeof(ColumnAttribute).Assembly.Location } }
        };

    private static CodeAssembly ParseSources(CodeParseOptions options, params string[] sources)
    {
        var result = CSharpParser.Parse(sources.Select((s, i) => new CodeSourceFile($"File{i}.cs", s)), options: options);
        Assert.True(result.Success, result.ToString());
        return result.Value!;
    }

    #region Round trips
    public static TheoryData<string> Specs => ["Shop", "Shapes", "Docs", "Enums", "Ctors", "BaseCtors", "Hooks", "Attrs", "AttrKinds", "Asm", "Csv", "CsvSourceNames", "People"];

    internal static CodeAssembly Spec(string name)
    {
        switch (name)
        {
            case "Shop":
            {
                var assembly = CodeAssembly.Create("Acme.Shop").WithVersion(0, 1, 0);
                assembly.HasInterface("IOrder").HasProperty(p => p.WithName("Total").WithType<decimal>());
                assembly.HasEnum("Status").HasMember("Open").HasMember("Closed");
                assembly.HasClass("Order")
                    .HasBaseInterface("IOrder")
                    .HasProperty(p => p.WithName("Total").WithType<decimal>())
                    .HasProperty(p => p.WithName("Status").WithType("Status"))
                    .HasProperty(p => p.WithName("Invoice").WithType("Invoice"));
                assembly.HasClass(c => { c.Name = "Invoice"; c.Namespace = "Acme.Shop.Billing"; });
                assembly.HasClass(c => { c.Name = "Audit"; c.Namespace = "Other.Logging"; c.HasProperty(p => p.WithName("Id").WithType<Key>()); });
                return assembly;
            }
            case "Shapes":
            {
                var assembly = CodeAssembly.Create("Shapes");
                assembly.HasClass("Bag")
                    .HasProperty(p => p.WithName("Keys").WithType<Key>().IsList())
                    .HasProperty(p => p.WithName("Lookup").WithType("Dictionary<string, List<int?>>?"))
                    .HasProperty(p => p.WithName("Tags").WithType<string>().Nullable().IsArray(nullable: true))
                    .HasProperty(p => p.WithName("Grid").WithType("int[,][]"))
                    .HasProperty(p => p.WithName("Status").WithType<string>().HasDefaultValue("\"new\""))
                    .HasProperty(p => p.WithName("Code").WithType<string>().IsRequired().WithAccessors(CodePropertyAccessors.GetInit))
                    .HasProperty(p => p.WithName("Total").WithType<decimal>().WithAccessors(CodePropertyAccessors.GetOnly))
                    .HasProperty(p => p.WithName("When").WithType<DateTime?>());
                assembly.Classes[0].WithModifiers(CodeClassModifiers.Abstract | CodeClassModifiers.Partial);
                assembly.WithUsing("System.Collections.Generic");
                return assembly;
            }
            case "Docs":
            {
                var assembly = CodeAssembly.Create("Docs");
                assembly.HasClass("Thing").WithDescription("A thing & more.\nSee <this> too.")
                    .HasProperty(p => p.WithName("Size").WithType<int>().WithDescription("How big."));
                return assembly;
            }
            case "Enums":
            {
                var assembly = CodeAssembly.Create("Enums");
                assembly.HasEnum("Access").IsFlags().WithUnderlyingType<long>()
                    .HasMember("None", 0)
                    .HasMember("Read", 1)
                    .HasMember("Write", 2);
                assembly.HasEnum("Color").HasMember("Red", 1).HasMember("Green").HasMember("Ultra", -5);
                return assembly;
            }
            case "Ctors":
            {
                var assembly = CodeAssembly.Create("Ctors");
                assembly.HasClass("Person")
                    .HasProperty(p => p.WithName("FirstName").WithType<string>())
                    .HasProperty(p => p.WithName("Age").WithType<int>())
                    .HasConstructor()
                    .HasConstructor("FirstName", "Age");
                return assembly;
            }
            case "BaseCtors":
            {
                var assembly = CodeAssembly.Create("Ctors");
                assembly.HasClass("Db")
                    .HasBaseClass<SourceBase>()
                    .HasProperty(p => p.WithName("Label").WithType<string>())
                    .HasConstructor(c => c
                        .HasParameter<string>("name")
                        .HasParameter<int>("size")
                        .HasParameter<string>("label")
                        .CallsBase("name", "size * 2"))
                    .HasConstructor(c => c.HasParameter<string>("name").CallsThis("name", "1", "\"none\""));
                return assembly;
            }
            case "Hooks":
            {
                var assembly = CodeAssembly.Create("Hooks");
                var order = assembly.HasClass("Order");
                order.HasMethod("OnSaving");
                order.HasMethod(m => m.WithName("CalculateTotal").Returns<decimal>().RequiresImplementation()
                    .HasParameter<bool>("includeTax"));
                order.HasMethod(m => m.WithName("LoadAsync").Returns<int>().Asynchronous());
                order.HasMethod(m => m.WithName("SaveAsync").Asynchronous().RequiresImplementation());
                order.HasMethod(m => m.WithName("TryGet").Returns<bool>().RequiresImplementation()
                    .HasParameter(new CodeParameter { Name = "value", Type = CodeTypeRef.String, Modifier = CodeParameterModifier.Out, Order = 0 })
                    .HasParameter(new CodeParameter { Name = "retries", Type = CodeTypeRef.Int, DefaultValue = "3", Order = 1 }));
                return assembly;
            }
            case "Attrs":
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
                return assembly;
            }
            case "AttrKinds":
            {
                var assembly = CodeAssembly.Create("Attrs");
                assembly.HasClass("Thing")
                    .HasAttribute<AttributeUsageAttribute>()
                    .HasPositionalArgument(AttributeTargets.Class | AttributeTargets.Property)
                    .HasNamedArgument("AllowMultiple", false);
                assembly.Classes[0].WithModifiers(CodeClassModifiers.None).HasBaseClass<Attribute>();
                assembly.HasClass("Tagged").HasAttribute(a => a.SetType("Thing"));
                var other = assembly.HasClass("Other");
                other.HasProperty(p => p.WithName("Value").WithType<object>().Nullable());
                other.Properties[0].Attributes.Add(new CodeAttribute
                {
                    Type = CodeTypeRef.From<System.ComponentModel.DefaultValueAttribute>(),
                    Arguments = [new CodeArgument { Kind = CodeArgumentKind.Null }]
                });
                other.Properties[0].Attributes.Add(new CodeAttribute
                {
                    Type = CodeTypeRef.From<System.ComponentModel.CategoryAttribute>(),
                    Arguments = [new CodeArgument { Kind = CodeArgumentKind.NameOf, Value = "Value" }]
                });
                other.Properties[0].Attributes.Add(new CodeAttribute
                {
                    Type = CodeTypeRef.From<System.ComponentModel.DescriptionAttribute>(),
                    Arguments = [new CodeArgument { Kind = CodeArgumentKind.Expression, Value = "\"a\" + \"b\"" }]
                });
                other.Properties[0].Attributes.Add(new CodeAttribute
                {
                    Type = CodeTypeRef.From<ColumnAttribute>(),
                    Arguments = [new CodeArgument { Kind = CodeArgumentKind.Literal, Type = CodeTypeRef.Int, Value = "-1" }]
                });
                return assembly;
            }
            case "Asm":
            {
                var assembly = CodeAssembly.Create("Asm");
                assembly.HasAttribute<System.Reflection.AssemblyCompanyAttribute>().HasPositionalArgument("Ternary");
                assembly.HasClass("Thing");
                return assembly;
            }
            case "Csv":
                return TestSpecs.CsvExample();
            case "CsvSourceNames":
                return TestSpecs.CsvWithSourceNames();
            case "People":
                return TestSpecs.EntityWithInterface();
            default:
                throw new ArgumentOutOfRangeException(nameof(name));
        }
    }

    [Theory]
    [MemberData(nameof(Specs))]
    public void GeneratedCode_ParsesBackToASpecThatRegeneratesTheSameFiles(string name)
    {
        var spec = Spec(name);
        var options = TestCompiler.Options();
        options.IncludeScaffolds = true;
        CodeCompiler.Compile(spec, options).ThrowIfFailed();
        var first = TestCompiler.Generate(spec);

        var parsed = CSharpParser.Parse(first, Options(spec.SourceNameAttribute));

        Assert.True(parsed.Success, parsed.ToString());
        Assert.Empty(parsed.Diagnostics);
        Assert.True(parsed.Value!.Validate().Success, parsed.Value.Validate().ToString());
        // Scaffolds are left out: they are the developer's once written, and they print the spec's
        // Usings verbatim, which can't be told apart from usings the generated types need anyway.
        var second = TestCompiler.Generate(parsed.Value);
        static List<GeneratedFile> Owned(GeneratedCode code) => code.Files.Where(f => f.Kind != GeneratedFileKind.Scaffold).ToList();
        Assert.Equal(Owned(first).Select(f => f.Path), Owned(second).Select(f => f.Path));
        foreach (var (before, after) in Owned(first).Zip(Owned(second)))
            Assert.Equal(before.Content, after.Content);
    }

    [Fact]
    public void WrittenProject_ParsesBackFromDisk()
    {
        var spec = Spec("Hooks").WithVersion(2, 3, 4);
        spec.Released = true;
        spec.TargetFrameworks = ["net9.0", "net10.0"];
        var first = TestCompiler.Generate(spec);
        CodeWriter.WriteTo(_directory, first, new CodeWriterOptions { ScaffoldPartials = true }).ThrowIfFailed();

        var parsed = CSharpParser.ParseProject(Path.Combine(_directory, "Hooks.csproj"), Options());

        Assert.True(parsed.Success, parsed.ToString());
        Assert.Empty(parsed.Diagnostics);
        var assembly = parsed.Value!;
        Assert.Equal(("Hooks", 2L, 3L, 4L, true), (assembly.Name, assembly.Major, assembly.Minor, assembly.Patch, assembly.Released));
        Assert.Equal(["net9.0", "net10.0"], assembly.TargetFrameworks);
        // The scaffold implements the required methods, but its members aren't the spec's.
        Assert.Equal(5, Assert.Single(assembly.Classes).Methods.Count);
        Assert.Equal(first.Sources.Select(f => f.Content), TestCompiler.Generate(assembly).Sources.Select(f => f.Content));
    }
    #endregion

    #region What the generator adds is taken back out
    [Fact]
    public void GeneratorAdditions_BecomeSpecSettings()
    {
        var code = TestCompiler.Generate(Spec("Enums"));
        var enums = CSharpParser.Parse(code, Options()).GetValueOrThrow();
        var access = enums.Enums[0];
        Assert.True(access.Flags);
        Assert.Empty(access.Attributes);
        Assert.Equal("long", access.UnderlyingType!.Name);
        Assert.Equal([0L, 1L, 2L], access.Members.Select(m => m.Value!.Value));
        Assert.Null(enums.Enums[1].Members[1].Value);
        Assert.Equal(-5L, enums.Enums[1].Members[2].Value);

        var hooks = CSharpParser.Parse(TestCompiler.Generate(Spec("Hooks")), Options()).GetValueOrThrow().Classes[0];
        Assert.Empty(hooks.Attributes);
        Assert.Equal(CodeClassModifiers.Partial, hooks.Modifiers);
        Assert.False(hooks.Methods[0].RequiresImplementation);
        Assert.True(hooks.Methods[1].RequiresImplementation);
        Assert.True(hooks.Methods[2].Asynchronous);
        Assert.Equal("int", hooks.Methods[2].ReturnType!.Name);
        Assert.Null(hooks.Methods[3].ReturnType);
        Assert.Equal(CodeParameterModifier.Out, hooks.Methods[4].Parameters[0].Modifier);
        Assert.Equal("3", hooks.Methods[4].Parameters[1].DefaultValue);

        var docs = CSharpParser.Parse(TestCompiler.Generate(Spec("Docs")), Options()).GetValueOrThrow().Classes[0];
        Assert.Equal("A thing & more.\nSee <this> too.", docs.Description);
        Assert.Equal("How big.", docs.Properties[0].Description);
    }

    [Fact]
    public void SourceNameAttribute_BecomesSourceName_OnlyWhenTheGeneratorWouldAddItBack()
    {
        var spec = TestSpecs.CsvWithSourceNames();
        var code = TestCompiler.Generate(spec);

        var parsed = CSharpParser.Parse(code, Options(spec.SourceNameAttribute)).GetValueOrThrow();
        var entity = parsed.Classes[0];
        Assert.Equal("FirstName", entity.Properties[0].Name);
        Assert.Equal("first_name", entity.Properties[0].SourceName);
        Assert.Empty(entity.Properties[0].Attributes);
        Assert.Equal("ColumnAttribute", parsed.SourceNameAttribute!.Name);
        Assert.Equal("EntityBase", entity.BaseClass!.Name);

        // Without the option, the attribute stays an attribute, which regenerates the same code too.
        var plain = CSharpParser.Parse(code, Options()).GetValueOrThrow().Classes[0];
        Assert.Null(plain.Properties[0].SourceName);
        Assert.Equal("ColumnAttribute", Assert.Single(plain.Properties[0].Attributes).Type.Name);
    }

    [Fact]
    public void TypesAndArguments_BindToNamespacesAndKinds()
    {
        var shop = CSharpParser.Parse(TestCompiler.Generate(Spec("Shop")), Options()).GetValueOrThrow();
        var order = shop.Classes.Single(c => c.Name == "Order");
        Assert.Null(order.Namespace);
        Assert.Equal("Acme.Shop.Billing", order.Properties[2].Type.Namespace);
        Assert.Equal("Other.Logging", shop.Classes.Single(c => c.Name == "Audit").Namespace);
        Assert.Equal("Gears.Code.Tests.Fixtures", shop.Classes.Single(c => c.Name == "Audit").Properties[0].Type.Namespace);

        var attrs = CSharpParser.Parse(TestCompiler.Generate(Spec("AttrKinds")), Options()).GetValueOrThrow();
        var usage = attrs.Classes[0].Attributes[0];
        Assert.Equal((CodeArgumentKind.Enum, "Class | Property"), (usage.Arguments[0].Kind, usage.Arguments[0].Value));
        Assert.Equal((CodeArgumentFormat.NameEquals, "AllowMultiple", "false"), (usage.Arguments[1].ArgumentFormat, usage.Arguments[1].Name, usage.Arguments[1].Value));
        Assert.Equal([CodeArgumentKind.Null, CodeArgumentKind.NameOf, CodeArgumentKind.Expression, CodeArgumentKind.Literal],
            attrs.Classes[2].Properties[0].Attributes.Select(a => a.Arguments[0].Kind));
        Assert.Equal("Attribute", attrs.Classes[0].BaseClass!.Name);
        Assert.Equal("Thing", attrs.Classes[1].Attributes[0].Type.Name);
    }

    [Fact]
    public void ArrayArguments_ReadEveryArrayForm()
    {
        const string source = """
            namespace Arrays;
            [System.AttributeUsage(System.AttributeTargets.All)]
            public sealed class TagsAttribute(params string[] tags) : System.Attribute { public int[]? Numbers { get; set; } }
            public partial class Thing
            {
                [Tags(new string[] { "a", "b" }, Numbers = new[] { 1, 2 })]
                public int One { get; set; }
                [Tags(["c"], Numbers = [3])]
                public int Two { get; set; }
            }
            """;

        var thing = ParseSources(Options(scope: CodeParseScope.All), source).Classes.Single(c => c.Name == "Thing");

        foreach (var attribute in thing.Properties.Select(p => p.Attributes[0]))
        {
            Assert.All(attribute.Arguments, a => Assert.Equal(CodeArgumentKind.Array, a.Kind));
            Assert.Equal("string", attribute.Arguments[0].Type!.Name);
            Assert.Equal("int", attribute.Arguments[1].Type!.Name);
            Assert.All(attribute.Arguments.SelectMany(a => a.Items!), i => Assert.Null(i.Type));
        }
        Assert.Equal(["a", "b"], thing.Properties[0].Attributes[0].Arguments[0].Items!.Select(i => i.Value));
    }
    #endregion

    #region What a spec can't express
    [Fact]
    public void ConstructorInitializers_AreReadOnlyWhenTheGeneratorWouldWriteTheSame()
    {
        const string source = """
            namespace Inits;
            public abstract class Base(string name) { }
            public class Thing : Base
            {
                public string Label { get; set; } = "";
                public Thing(string name, string label) : base(name) { Label = label; }
                public Thing(string name, int unused) : base(name) { }
                public Thing(string label) : base(label) { Label = label; }
                public Thing(int size) : base(name: size.ToString()) { }
            }
            """;

        var result = CSharpParser.Parse([new CodeSourceFile("Inits.cs", source)], options: Options(scope: CodeParseScope.All));

        Assert.True(result.Success, result.ToString());
        var constructor = Assert.Single(result.Value!.Classes.Single(c => c.Name == "Thing").Constructors);
        Assert.Equal(CodeConstructorInitializerKind.Base, constructor.Initializer!.Kind);
        Assert.Equal(["name"], constructor.Initializer.Arguments);
        var skipped = result.Warnings.Where(w => w.Id == CodeDiagnosticIds.UnsupportedMember).Select(w => w.Message).ToList();
        Assert.Contains(skipped, m => m.Contains("neither assigns nor passes"));
        Assert.Contains(skipped, m => m.Contains("also passes to its initializer"));
        Assert.Contains(skipped, m => m.Contains("named or ref arguments"));
    }

    [Fact]
    public void UnsupportedCode_IsSkippedWithWarningsThatPointAtIt()
    {
        const string source = """
            namespace Mixed;
            public struct Point { public int X; }
            public record Money(decimal Amount);
            public class Box<T> { }
            public delegate void Changed();
            internal class Hidden { }
            public partial class Thing
            {
                private int _count;
                public event System.EventHandler? Changed;
                public int this[int i] => i;
                public string Name { get; set; } = "";
                public string Upper => Name.ToUpperInvariant();
                private string Secret { get; set; } = "";
                public static int Shared { get; set; }
                public int Guarded { get; private set; }
                public Thing() { }
                public Thing(string name) { Name = name.Trim(); }
                public void Run() { }
                partial void OnRun();
                partial void OnRun() { }
                public class Nested { }
            }
            """;

        var result = CSharpParser.Parse([new CodeSourceFile("Mixed.cs", source)], options: Options(scope: CodeParseScope.All));

        Assert.True(result.Success, result.ToString());
        var thing = result.Value!.Classes.Single(c => c.Name == "Thing");
        Assert.Equal(["Name"], thing.Properties.Select(p => p.Name));
        Assert.Single(thing.Constructors);
        Assert.Equal("OnRun", Assert.Single(thing.Methods).Name);
        Assert.Contains(result.Value.Classes, c => c.Name == "Hidden");

        var skippedTypes = result.Warnings.Where(w => w.Id == CodeDiagnosticIds.UnsupportedType).Select(w => w.Message).ToList();
        Assert.Equal(5, skippedTypes.Count);
        Assert.Contains(skippedTypes, m => m.StartsWith("Struct 'Point'", StringComparison.Ordinal));
        Assert.Contains(skippedTypes, m => m.StartsWith("Nested type 'Thing.Nested'", StringComparison.Ordinal));
        Assert.Equal(9, result.Warnings.Count(w => w.Id == CodeDiagnosticIds.UnsupportedMember));
        Assert.Equal(CodeDiagnosticIds.AccessibilityChanged, Assert.Single(result.Warnings, w => w.Message.Contains("Hidden")).Id);

        var field = Assert.Single(result.Warnings, w => w.Message.StartsWith("Field 'Thing._count'", StringComparison.Ordinal));
        Assert.Equal(("Mixed.cs", 9), (field.FilePath, field.Line));
        Assert.Equal(CodeDiagnosticStage.Parse, field.Stage);
    }

    [Fact]
    public void HandWrittenNames_ThatTheGeneratorWouldChange_AreReported()
    {
        const string source = """
            namespace Names;
            public class order_line { public int line_no { get; set; } }
            """;

        var result = CSharpParser.Parse([new CodeSourceFile("Names.cs", source)], options: Options());

        Assert.Equal(["OrderLine", "LineNo"], result.Warnings.Where(w => w.Id == CodeDiagnosticIds.NameChanged).Select(w => w.Message.Split('\'')[3]));
        Assert.Equal(CodeDiagnosticIds.NoGeneratedFiles, Assert.Single(result.Diagnostics, d => d.Severity == CodeDiagnosticSeverity.Info).Id);
    }

    [Fact]
    public void UnresolvedTypes_AreKeptAsWritten_WithTheFileUsings()
    {
        var code = TestCompiler.Generate(Spec("Attrs"));

        // No reference to the fixtures: Table, Indexed, Column and Key can't be resolved.
        var parsed = CSharpParser.Parse(code);

        Assert.True(parsed.Success, parsed.ToString());
        var unresolved = parsed.Warnings.Where(w => w.Id == CodeDiagnosticIds.UnresolvedSourceType).ToList();
        Assert.Equal(["Table", "Indexed", "Column", "Key"], unresolved.Select(w => w.Message.Split('\'')[1]));
        Assert.Equal("Classes[0].Attributes[0].Type", unresolved[0].SpecPath);
        var person = parsed.Value!.Classes[0];
        Assert.Equal(("Table", null), (person.Attributes[0].Type.Name, person.Attributes[0].Type.Namespace));
        Assert.Contains("Gears.Code.Tests.Fixtures", parsed.Value.Usings);

        // The usings make the as-written names resolve again, so it still compiles.
        TestCompiler.AssertCompiles(parsed.Value);
    }

    [Fact]
    public void GeneratedScope_LeavesDevelopersPartialsOut()
    {
        var code = TestCompiler.Generate(Spec("Ctors"));
        const string developer = """
            namespace Ctors;
            public partial class Person
            {
                public string Display => FirstName;
                public int Years { get; set; }
            }
            public class Helper { }
            """;
        var sources = code.Sources.Select(f => new CodeSourceFile(f.Path, f.Content)).Append(new CodeSourceFile("Person.cs", developer)).ToList();

        var generated = CSharpParser.Parse(sources, options: Options());
        var all = CSharpParser.Parse(sources, options: Options(scope: CodeParseScope.All));

        Assert.Empty(generated.Diagnostics);
        Assert.Equal(["FirstName", "Age"], Assert.Single(generated.Value!.Classes).Properties.Select(p => p.Name));
        Assert.Equal(["FirstName", "Age", "Years"], all.Value!.Classes.Single(c => c.Name == "Person").Properties.Select(p => p.Name));
        Assert.Contains(all.Value.Classes, c => c.Name == "Helper");
        Assert.Equal("Ctors", generated.Value.Name);
    }
    #endregion

    #region Project files
    private string Write(string relativePath, string content)
    {
        var path = Path.Combine(_directory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Csproj_ReadsPropertiesVersionsAndReferences()
    {
        Write("Directory.Build.props", """
            <Project>
              <PropertyGroup><TargetFrameworks>net9.0;net10.0</TargetFrameworks><Company>Acme</Company></PropertyGroup>
            </Project>
            """);
        Write("Directory.Packages.props", """
            <Project>
              <ItemGroup><PackageVersion Include="Acme.Models" Version="1.2.3" /></ItemGroup>
            </Project>
            """);
        var path = Write("src/Shop/Shop.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <AssemblyName>$(Company).Shop</AssemblyName>
                <RootNamespace>Acme.Store</RootNamespace>
                <VersionPrefix>1.4.2</VersionPrefix>
                <VersionSuffix>beta</VersionSuffix>
                <Nullable>enable</Nullable>
                <ImplicitUsings>disable</ImplicitUsings>
                <Product>$(Unknown)</Product>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Acme.Models" />
                <PackageReference Include="Pinned" Version="2.0.0" />
                <PackageReference Include="Floating" />
                <ProjectReference Include="..\Core\Core.csproj" />
                <Reference Include="Legacy, Version=1.0.0.0, Culture=neutral"><HintPath>lib\Legacy.dll</HintPath></Reference>
                <FrameworkReference Include="Microsoft.AspNetCore.App" />
                <Using Include="Acme.Common" />
              </ItemGroup>
            </Project>
            """);

        var result = CsprojReader.Read(path);

        var project = result.GetValueOrThrow();
        var assembly = project.Assembly;
        Assert.Equal(("Acme.Shop", "Acme.Store"), (assembly.Name, assembly.RootNamespace));
        Assert.Equal(["net9.0", "net10.0"], assembly.TargetFrameworks);
        Assert.Equal((1L, 4L, 2L, false), (assembly.Major, assembly.Minor, assembly.Patch, assembly.Released));
        Assert.True(project.Nullable);
        Assert.False(project.ImplicitUsings);
        Assert.Equal(["Acme.Common"], project.GlobalUsings);
        Assert.Equal<CodeReference>(
            [
                new CodePackageReference("Acme.Models", "1.2.3"),
                new CodePackageReference("Pinned", "2.0.0"),
                new CodePackageReference("Floating", "*"),
                new CodeProjectReference(@"..\Core\Core.csproj"),
                new CodeAssemblyReference("Legacy", @"lib\Legacy.dll"),
                new CodeFrameworkReference("Microsoft.AspNetCore.App")
            ],
            assembly.References);
        Assert.Equal([CodeDiagnosticIds.UnevaluatedProperty, CodeDiagnosticIds.PackageVersionMissing], result.Warnings.Select(w => w.Id));
        Assert.Equal("References[2]", result.Warnings.Last().SpecPath);
    }

    [Fact]
    public void Csproj_FindsDefaultCompileItems_MinusRemoves()
    {
        Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <Compile Remove="Legacy/**" />
                <Compile Remove="Skip.cs" />
              </ItemGroup>
            </Project>
            """);
        foreach (var file in new[] { "Program.cs", "Skip.cs", "Models/Order.g.cs", "Models/Deep/Line.cs", "Legacy/Old.cs", "bin/Debug/X.cs", "obj/Y.cs", ".hidden/Z.cs" })
            Write(Path.Combine("App", file), "// code");

        var project = CsprojReader.Read(Path.Combine(_directory, "App/App.csproj")).GetValueOrThrow();

        Assert.Equal(["Models/Deep/Line.cs", "Models/Order.g.cs", "Program.cs"], project.SourceFiles);
        Assert.Equal("App", project.Assembly.Name);
        Assert.Null(project.Assembly.RootNamespace);
    }

    [Fact]
    public void Csproj_Problems_AreDiagnostics()
    {
        Assert.Equal(CodeDiagnosticIds.ProjectUnreadable, Assert.Single(CsprojReader.Read(Path.Combine(_directory, "Missing.csproj")).Errors).Id);
        Assert.Equal(CodeDiagnosticIds.ProjectUnreadable, Assert.Single(CsprojReader.Parse("<Project>", "Broken.csproj").Errors).Id);
        Assert.Equal(CodeDiagnosticIds.ProjectUnreadable, Assert.Single(CSharpParser.ParseProject(Path.Combine(_directory, "Missing.csproj")).Errors).Id);
    }

    [Theory]
    [InlineData("**/*.cs", "a/b/c.cs", true)]
    [InlineData("**/*.cs", "c.cs", true)]
    [InlineData("Models/*.cs", "Models/a.cs", true)]
    [InlineData("Models/*.cs", "Models/x/a.cs", false)]
    [InlineData("Legacy/**", "Legacy/a/b.cs", true)]
    [InlineData("File?.cs", "File1.cs", true)]
    [InlineData("./Program.cs", "Program.cs", true)]
    public void Glob_MatchesLikeMSBuild(string pattern, string path, bool matches)
        => Assert.Equal(matches, CsprojReader.Glob(pattern).IsMatch(path));
    #endregion
}
