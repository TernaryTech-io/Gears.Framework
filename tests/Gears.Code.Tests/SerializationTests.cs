using System.Text.Json.Nodes;

namespace Gears.Code.Tests;

public class SerializationTests
{
    [Fact]
    public void Serialize_HasNoBackReferences()
    {
        var json = TestSpecs.EntityWithInterface().ToJson();

        Assert.DoesNotContain("\"Assembly\":", json);
        Assert.DoesNotContain("\"DeclaringType\"", json);
        Assert.Contains("\"SpecVersion\": 1", json);
    }

    [Fact]
    public void Serialize_UsesStringEnumsAndOmitsEmptyAndDefaultValues()
    {
        var json = TestSpecs.CsvExample().ToJson();

        Assert.Contains("\"ArgumentFormat\": \"ValueLiteral\"", json);
        Assert.Contains("\"Modifiers\": \"Partial\"", json);
        Assert.DoesNotContain("\"TypeArguments\"", json);
        Assert.DoesNotContain("\"ArrayRank\"", json);
        Assert.DoesNotContain("\"Constructors\"", json);
        Assert.DoesNotContain("\"Interfaces\"", json);
        Assert.DoesNotContain("[]", json);
        Assert.DoesNotContain("null", json);
    }

    [Fact]
    public void RoundTrip_PreservesTheSpecAndItsGeneratedCode()
    {
        var original = TestSpecs.CsvWithSourceNames();
        original.HasEnum("Gender").HasMember("Unknown", 0).HasMember("Female").HasMember("Male");
        original.Classes[0].HasMethod("OnLoaded");
        original.Classes[0].HasConstructor();
        original.HasReference(new CodePackageReference("Acme.Models", "1.2.3"));

        var json = original.ToJson();
        var loaded = CodeSpecJson.Deserialize(json).GetValueOrThrow();

        Assert.Equal(json, loaded.ToJson());
        Assert.Equal(TestCompiler.GenerateCode(original), TestCompiler.GenerateCode(loaded));
    }

    [Fact]
    public void Deserialize_AcceptsCommentsTrailingCommasAndCamelCase()
    {
        const string json = """
            {
              // written by hand
              "specVersion": 1,
              "name": "Hand",
              "classes": [ { "name": "Thing", "properties": [ { "name": "Size", "type": { "name": "int" } }, ] } ],
            }
            """;

        var result = CodeSpecJson.Deserialize(json);

        Assert.True(result.Success, result.ToString());
        Assert.Equal("int", result.Value!.Classes[0].Properties[0].Type.ToString());
        Assert.Same(result.Value, result.Value.Classes[0].Assembly);
    }

    [Fact]
    public void Deserialize_ReportsMalformedJsonWithItsPath()
    {
        var result = CodeSpecJson.Deserialize("""{ "SpecVersion": 1, "Name": "X", "Classes": [ { "Name": 5 } ] }""");

        Assert.False(result.Success);
        Assert.Null(result.Value);
        var error = Assert.Single(result.Errors);
        Assert.Equal(CodeDiagnosticIds.InvalidJson, error.Id);
        Assert.Equal("Classes[0].Name", error.SpecPath);
    }

    [Fact]
    public void Deserialize_RejectsNewerSpecVersions()
    {
        var result = CodeSpecJson.Deserialize("""{ "SpecVersion": 99, "Name": "X" }""");

        Assert.Equal(CodeDiagnosticIds.UnsupportedSpecVersion, Assert.Single(result.Errors).Id);
    }

    [Fact]
    public void Deserialize_MigratesVersion0()
    {
        var result = CodeSpecJson.Deserialize(TestSpecs.Version0Example);

        Assert.True(result.Success, result.ToString());
        Assert.Contains(result.Diagnostics, d => d.Id == CodeDiagnosticIds.SpecMigrated);

        var assembly = result.Value!;
        Assert.Equal(CodeAssembly.CurrentSpecVersion, assembly.SpecVersion);
        var entity = assembly.Classes.Single();
        Assert.Equal("EntityBase", entity.BaseClass!.Name);
        Assert.Equal("IEntity", Assert.Single(entity.BaseInterfaces).Name);
        Assert.Equal("string?", entity.Properties[0].Type.ToString());
        Assert.Equal("List<string>?", entity.Properties[1].Type.ToString());
        Assert.Equal("CsvColumnAttribute", entity.Properties[0].Attributes[0].Type.Name);
        Assert.Equal("int", entity.Methods[0].ReturnType!.ToString());
        Assert.True(entity.Methods[0].RequiresImplementation);

        assembly.WithUsing("Gears.Code.Tests.Fixtures").WithUsing("System.Collections.Generic");
        var code = TestCompiler.GenerateCode(assembly);
        Assert.Contains("[CsvColumn(\"first_name\")]", code);
        Assert.Contains("public string? FirstName { get; set; }", code);
        TestCompiler.AssertCompiles(assembly, """
            namespace CsvParsing;
            public partial class ParsedEntity { public partial int Total() => 0; }
            """);
    }

    [Fact]
    public void JsonSchema_DescribesTheSpec()
    {
        var schema = CodeSpecJson.GetJsonSchema().AsObject();

        Assert.Equal("https://json-schema.org/draft/2020-12/schema", schema["$schema"]!.GetValue<string>());
        var properties = schema["properties"]!.AsObject();
        Assert.True(properties.ContainsKey("SpecVersion"));
        Assert.True(properties.ContainsKey("Classes"));
        Assert.True(properties.ContainsKey("SourceNameAttribute"));
        Assert.Contains("ValueLiteral", schema.ToJsonString());
    }

    [Fact]
    public void SaveFile_ThenLoadFile_RoundTrips()
    {
        var path = Path.Combine(Path.GetTempPath(), $"spec-{Guid.NewGuid():N}.json");
        try
        {
            CodeSpecJson.SaveFile(TestSpecs.CsvExample(), path);
            var loaded = CodeSpecJson.LoadFile(path).GetValueOrThrow();
            Assert.Equal(TestSpecs.CsvExample().ToJson(), loaded.ToJson());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Deserialize_RejectsNonObjects()
        => Assert.Equal(CodeDiagnosticIds.InvalidJson, Assert.Single(CodeSpecJson.Deserialize("[]").Errors).Id);

    [Fact]
    public void ArrayTypes_RoundTripWithoutAName()
    {
        var spec = CodeAssembly.Create("Arrays");
        spec.HasClass("Bag").HasProperty(p => p.WithName("Grid").WithType("string?[,][]?"));

        var json = spec.ToJson();
        var reloaded = CodeSpecJson.Deserialize(json).GetValueOrThrow();

        var type = reloaded.Classes[0].Properties[0].Type;
        Assert.Null(type.Name);
        Assert.Null(type.ElementType!.Name);
        Assert.Equal("string?[,][]?", type.ToString());
        Assert.Equal(json, reloaded.ToJson());
    }

    [Fact]
    public void Serialize_WritesValidJson()
        => Assert.NotNull(JsonNode.Parse(TestSpecs.CsvWithSourceNames().ToJson()));
}
