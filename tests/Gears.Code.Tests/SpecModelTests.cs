using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

public class SpecModelTests
{
    [Fact]
    public void Link_SetsParentPointers()
    {
        var loaded = CodeSpecJson.Deserialize(TestSpecs.EntityWithInterface().ToJson()).GetValueOrThrow();

        var person = loaded.Classes.Single();
        Assert.Same(loaded, person.Assembly);
        Assert.Same(person, person.Properties[0].DeclaringType);
        Assert.Same(loaded.Interfaces[0], loaded.Interfaces[0].Properties[0].DeclaringType);
        Assert.Equal("People", person.GetNamespace());
    }

    [Fact]
    public void References_DefaultToNone()
        => Assert.Empty(CodeAssembly.Create("X").References);

    [Fact]
    public void AddReference_DeduplicatesAssemblyReferencesByName()
    {
        var assembly = CodeAssembly.Create("X")
            .HasReference(new CodeAssemblyReference("Acme.Models"))
            .HasReference(new CodeAssemblyReference("acme.models", "C:/somewhere.dll"))
            .HasReference(new CodePackageReference("Newtonsoft.Json", "13.0.3"))
            .HasReference(new CodePackageReference("Newtonsoft.Json", "13.0.3"));

        Assert.Equal(2, assembly.References.Count);
    }

    [Fact]
    public void AddReferencesFromTypes_AddsNonRuntimeAssemblies()
    {
        var assembly = CodeAssembly.Create("X");
        assembly.HasClass("Thing")
            .HasProperty(p => p.WithName("Id").WithType<Key>())
            .HasProperty(p => p.WithName("When").WithType<DateTime>());

        assembly.AddReferencesFromTypes();

        var reference = Assert.IsType<CodeAssemblyReference>(Assert.Single(assembly.References));
        Assert.Equal(typeof(Key).Assembly.GetName().Name, reference.Name);
        Assert.Null(reference.Path);
    }

    [Fact]
    public void SetType_KeepsNullabilitySetEarlier()
    {
        var property = new CodeProperty().Nullable().WithType<string>();

        Assert.Equal("string?", property.Type.ToString());
    }

    [Fact]
    public void WithValue_ChoosesKindAndType()
    {
        Assert.Equal(CodeArgumentKind.Null, new CodeArgument().WithValue(null).Kind);

        var enumArgument = new CodeArgument().WithValue(Relation.ToMany);
        Assert.Equal(CodeArgumentKind.Enum, enumArgument.Kind);
        Assert.Equal("ToMany", enumArgument.Value);

        var typeArgument = new CodeArgument().WithValue(typeof(Key));
        Assert.Equal(CodeArgumentKind.TypeOf, typeArgument.Kind);
        Assert.Equal("global::Gears.Code.Tests.Fixtures.Key", typeArgument.Value);

        var number = new CodeArgument().WithValue(1.5m);
        Assert.Equal("decimal", number.Type!.ToString());
        Assert.Equal("1.5", number.Value);

        var array = new CodeArgument().WithValue(new[] { "a", "b" });
        Assert.Equal(CodeArgumentKind.Array, array.Kind);
        Assert.Equal(2, array.Items!.Count);
    }
}
