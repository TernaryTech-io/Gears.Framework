using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

public class CodeTypeRefTests
{
    [Theory]
    [InlineData("string")]
    [InlineData("string?")]
    [InlineData("int?")]
    [InlineData("Key")]
    [InlineData("List<string>")]
    [InlineData("Dictionary<string, List<int?>>?")]
    [InlineData("Func<int, string, bool, Task<long>>")]
    [InlineData("string?[]")]
    [InlineData("int[]?")]
    [InlineData("string?[]?")]
    [InlineData("int[][,]")]
    [InlineData("List<int?>[]")]
    [InlineData("@class")]
    public void Parse_ThenToString_RoundTrips(string text)
    {
        var parsed = CodeTypeRef.Parse(text);

        Assert.Equal(text, parsed.ToString());
        Assert.Equal(parsed, CodeTypeRef.Parse(parsed.ToString()));
    }

    [Fact]
    public void Parse_SplitsNamespaceAndTypeArguments()
    {
        var parsed = CodeTypeRef.Parse("System.Collections.Generic.Dictionary<string, global::Acme.Models.Key?>");

        Assert.Equal("Dictionary", parsed.Name);
        Assert.Equal("System.Collections.Generic", parsed.Namespace);
        Assert.Equal(2, parsed.TypeArguments.Count);
        Assert.True(parsed.TypeArguments[0].IsKeyword);
        Assert.Equal("Acme.Models", parsed.TypeArguments[1].Namespace);
        Assert.True(parsed.TypeArguments[1].Nullable);
        Assert.Equal("Dictionary<string, Key?>", parsed.ToString());
        Assert.Equal("global::System.Collections.Generic.Dictionary<string, global::Acme.Models.Key?>", parsed.ToString(qualified: true));
    }

    [Fact]
    public void Parse_KeepsJaggedArrayOrder()
    {
        // int[][,] is a one-dimensional array of two-dimensional arrays.
        var parsed = CodeTypeRef.Parse("int[][,]");

        Assert.Equal(1, parsed.ArrayRank);
        Assert.Equal(2, parsed.ElementType!.ArrayRank);
        Assert.Equal("int", parsed.ElementType.ElementType!.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("List<>")]
    [InlineData("List<string")]
    [InlineData("1abc")]
    [InlineData("int*")]
    public void Parse_RejectsInvalidTypes(string text)
    {
        Assert.False(CodeTypeRef.TryParse(text, out _));
        Assert.Throws<CodeSpecException>(() => CodeTypeRef.Parse(text));
    }

    [Fact]
    public void From_MapsKeywordsNullablesArraysAndGenerics()
    {
        Assert.Equal("string", CodeTypeRef.From<string>().ToString());
        Assert.Equal("int?", CodeTypeRef.From<int?>().ToString());
        Assert.Equal("byte[]", CodeTypeRef.From<byte[]>().ToString());
        Assert.Equal("Dictionary<string, List<Guid?>>", CodeTypeRef.From<Dictionary<string, List<Guid?>>>().ToString());

        var key = CodeTypeRef.From<Key>();
        Assert.Equal("Key", key.Name);
        Assert.Equal("Gears.Code.Tests.Fixtures", key.Namespace);
    }

    [Fact]
    public void From_NestedType_UsesDottedName()
        => Assert.Equal("Environment.SpecialFolder", CodeTypeRef.From<Environment.SpecialFolder>().ToString());

    [Fact]
    public void Equality_IsStructural()
    {
        Assert.Equal(CodeTypeRef.Parse("System.Collections.Generic.List<string?>"), CodeTypeRef.ListOf(new CodeTypeRef("string") { Nullable = true }));
        Assert.NotEqual(CodeTypeRef.Parse("List<string>"), CodeTypeRef.Parse("List<string?>"));
        Assert.True(CodeTypeRef.Parse("int[]") == CodeTypeRef.ArrayOf(CodeTypeRef.Int));
        Assert.False(CodeTypeRef.Parse("int[]") != CodeTypeRef.ArrayOf(CodeTypeRef.Int));
        Assert.Equal(CodeTypeRef.Parse("Dictionary<int, string>").GetHashCode(), CodeTypeRef.Parse("Dictionary<int, string>").GetHashCode());
    }

    [Fact]
    public void Clone_IsDeep()
    {
        var original = CodeTypeRef.Parse("List<string>");
        var clone = original.Clone();

        clone.TypeArguments[0].Nullable = true;

        Assert.Equal("List<string>", original.ToString());
        Assert.Equal("List<string?>", clone.ToString());
    }
}
