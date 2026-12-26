using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

public class ValidationTests
{
    private static CodeDiagnostic Single(CodeAssembly assembly, string id)
    {
        var result = SpecValidator.Validate(assembly);
        return Assert.Single(result.Diagnostics, d => d.Id == id);
    }

    [Fact]
    public void ValidSpecs_HaveNoDiagnostics()
    {
        Assert.Empty(SpecValidator.Validate(TestSpecs.CsvExample()).Diagnostics);
        Assert.Empty(SpecValidator.Validate(TestSpecs.CsvWithSourceNames()).Diagnostics);
        Assert.Empty(SpecValidator.Validate(TestSpecs.EntityWithInterface()).Diagnostics);
    }

    [Fact]
    public void ReportsEveryProblem_NotJustTheFirst()
    {
        var assembly = CodeAssembly.Create("Bad Name");
        assembly.TargetFrameworks.Clear();
        var thing = assembly.HasClass("Thing");
        thing.HasProperty(p => p.WithName("!!!").WithType<int>());
        thing.HasProperty(p => p.WithName("Size").WithType<int>().HasDefaultValue("1 +"));

        var result = SpecValidator.Validate(assembly);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, d => d.Id == CodeDiagnosticIds.InvalidNamespace && d.SpecPath == "Name");
        Assert.Contains(result.Errors, d => d.Id == CodeDiagnosticIds.InvalidTargetFramework);
        Assert.Contains(result.Errors, d => d.Id == CodeDiagnosticIds.InvalidIdentifier && d.SpecPath == "Classes[0].Properties[0].Name");
        Assert.Contains(result.Errors, d => d.Id == CodeDiagnosticIds.InvalidExpression && d.SpecPath == "Classes[0].Properties[1].DefaultValue");
    }

    [Fact]
    public void DuplicateMemberNames_AfterNormalization()
    {
        var assembly = CodeAssembly.Create("Dup");
        assembly.HasClass("Person")
            .HasProperty(p => p.WithName("first_name").WithType<string>())
            .HasProperty(p => p.WithName("FirstName").WithType<string>());

        var diagnostic = Single(assembly, CodeDiagnosticIds.DuplicateMemberName);

        Assert.Equal("Classes[0].Properties[1]", diagnostic.SpecPath);
        Assert.Contains("Classes[0].Properties[0]", diagnostic.Message);
    }

    [Fact]
    public void MethodOverloads_AreAllowed_ButNotPropertyMethodClashes()
    {
        var assembly = CodeAssembly.Create("Over");
        var order = assembly.HasClass("Order");
        order.HasMethod(m => m.WithName("Recalculate"));
        order.HasMethod(m => m.WithName("Recalculate").HasParameter<int>("times"));
        Assert.DoesNotContain(SpecValidator.Validate(assembly).Diagnostics, d => d.Id == CodeDiagnosticIds.DuplicateMemberName);

        order.HasProperty<int>("Recalculate");
        Assert.Contains(SpecValidator.Validate(assembly).Errors, d => d.Id == CodeDiagnosticIds.DuplicateMemberName);
    }

    [Fact]
    public void DuplicateTypes_InTheSameNamespace()
    {
        var assembly = CodeAssembly.Create("Dup");
        assembly.HasClass("order_line");
        assembly.HasClass("OrderLine");
        assembly.HasClass(c => { c.Name = "OrderLine"; c.Namespace = "Elsewhere"; });

        Assert.Equal("Classes[1]", Single(assembly, CodeDiagnosticIds.DuplicateTypeName).SpecPath);
    }

    [Fact]
    public void MemberNamedLikeItsType()
    {
        var assembly = CodeAssembly.Create("Same");
        assembly.HasClass("Status").HasProperty<string>("status");

        Assert.Equal("Classes[0].Properties[0]", Single(assembly, CodeDiagnosticIds.MemberNameMatchesType).SpecPath);
    }

    [Fact]
    public void BadArguments_PointAtTheArgument()
    {
        var assembly = CodeAssembly.Create("Args");
        var property = new CodeProperty().WithName("Size").WithType<int>();
        property.HasAttribute<ColumnAttribute>()
            .HasArgument(a => a.FormatWithNameEquals("Order").WithValue(1))
            .HasArgument(a => { a.ArgumentFormat = CodeArgumentFormat.NameEquals; a.Value = "x"; })
            .HasArgument(a => { a.Value = "abc"; a.Type = CodeTypeRef.Int; });
        assembly.HasClass("Thing").HasProperty(property);
        assembly.WithUsing("Gears.Code.Tests.Fixtures");

        var errors = SpecValidator.Validate(assembly).Errors.ToList();

        Assert.Equal(2, errors.Count);
        Assert.All(errors, e => Assert.Equal(CodeDiagnosticIds.InvalidArgument, e.Id));
        Assert.Equal("Classes[0].Properties[0].Attributes[0].Arguments[1]", errors[0].SpecPath);
        Assert.Equal("Classes[0].Properties[0].Attributes[0].Arguments[2]", errors[1].SpecPath);
    }

    [Fact]
    public void HookRules_MatchTheGenerator()
    {
        var assembly = CodeAssembly.Create("Hooks");
        assembly.HasClass("Order").HasMethod(m => m.WithName("Total").Returns<int>());

        Assert.Equal("Classes[0].Methods[0].RequiresImplementation", Single(assembly, CodeDiagnosticIds.InvalidMethod).SpecPath);
        var exception = Assert.Throws<CodeSpecException>(() => TestCompiler.GenerateCode(assembly));
        Assert.Equal(CodeDiagnosticIds.InvalidMethod, exception.Id);
    }

    [Fact]
    public void ConstructorParameters_MustMatchProperties()
    {
        var assembly = CodeAssembly.Create("Ctor");
        assembly.HasClass("Person")
            .HasProperty<string>("FirstName");
        assembly.Classes[0].HasConstructor(c => c.HasParameter(CodeParameter.Create<int>("age")));

        Assert.Equal("Classes[0].Constructors[0].Parameters[0]", Single(assembly, CodeDiagnosticIds.InvalidConstructor).SpecPath);
    }

    [Fact]
    public void ConstructorParameters_PassedToTheInitializer_NeedNoProperty()
    {
        var assembly = CodeAssembly.Create("Ctor");
        assembly.HasClass("Person").HasProperty<string>("FirstName");
        assembly.Classes[0].HasConstructor(c => c.HasParameter<int>("age").HasParameter<string>("unused").CallsBase("age.ToString()"));

        var diagnostic = Single(assembly, CodeDiagnosticIds.InvalidConstructor);
        Assert.Equal("Classes[0].Constructors[0].Parameters[1]", diagnostic.SpecPath);
    }

    [Fact]
    public void InitializerArguments_MustBeExpressions()
    {
        var assembly = CodeAssembly.Create("Ctor");
        assembly.HasClass("Person").HasConstructor(c => c.CallsBase("1 +"));

        Assert.Equal("Classes[0].Constructors[0].Initializer.Arguments[0]", Single(assembly, CodeDiagnosticIds.InvalidExpression).SpecPath);
    }

    [Fact]
    public void UnresolvedTypes_WarnOnlyWithoutUsings()
    {
        var assembly = CodeAssembly.Create("Types");
        assembly.HasClass("Thing").HasProperty(p => p.WithName("Items").WithType("List<Widget>"));
        assembly.HasClass("Widget");

        var warning = Single(assembly, CodeDiagnosticIds.UnresolvedTypeReference);
        Assert.Equal(CodeDiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("'List'", warning.Message);
        Assert.True(SpecValidator.Validate(assembly).Success);

        assembly.WithUsing("System.Collections.Generic");
        Assert.Empty(SpecValidator.Validate(assembly).Diagnostics);
    }

    [Fact]
    public void InterfaceOnlySettings_Warn()
    {
        var assembly = CodeAssembly.Create("Contracts");
        assembly.HasInterface("IThing").HasProperty(p => p.WithName("Size").WithType<int>().IsRequired().HasDefaultValue("1"));

        var warnings = SpecValidator.Validate(assembly).Warnings.ToList();

        Assert.Equal(2, warnings.Count);
        Assert.All(warnings, w => Assert.Equal(CodeDiagnosticIds.IgnoredOnInterface, w.Id));
    }

    [Fact]
    public void VoidProperty_IsAnError()
    {
        var assembly = CodeAssembly.Create("Void");
        assembly.HasClass("Thing").HasProperty(p => p.WithName("Nothing").WithType(CodeTypeRef.Void));

        Assert.Equal("Classes[0].Properties[0].Type", Single(assembly, CodeDiagnosticIds.InvalidTypeReference).SpecPath);
    }

    [Fact]
    public void ThrowIfFailed_ListsTheErrors()
    {
        var assembly = CodeAssembly.Create("Bad Name");

        var exception = Assert.Throws<CodeSpecException>(() => assembly.Validate().ThrowIfFailed());

        Assert.Equal(CodeDiagnosticIds.InvalidNamespace, exception.Id);
        Assert.Contains("TC1001", exception.Message);
    }
}
