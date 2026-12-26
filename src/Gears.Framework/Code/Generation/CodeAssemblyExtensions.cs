using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gears.Code;

internal static class CodeAssemblyExtensions
{
    /// <summary>
    /// The version attributes, as their own syntax tree, for compiling in memory. A generated
    /// project gets its version from the <c>.csproj</c> instead, because the SDK writes these
    /// attributes itself and duplicates are an error.
    /// </summary>
    internal static SyntaxTree GetVersion(this CodeAssembly assembly)
    {
        var version = $"{assembly.Major}.{assembly.Minor}.{assembly.Patch}";
        var code = $@"using System.Reflection;
[assembly: AssemblyVersion(""{version}"")]
[assembly: AssemblyFileVersion(""{version}"")]
[assembly: AssemblyInformationalVersion(""{version}"")]";
        return CSharpSyntaxTree.ParseText(code, path: "AssemblyVersion.g.cs", encoding: System.Text.Encoding.UTF8);
    }
}

internal static class CodeFormatting
{
    /// <summary><c>NormalizeWhitespace</c>, then fix the spacing it gets wrong. Annotations survive.</summary>
    internal static T Format<T>(T node, string endOfLine) where T : SyntaxNode
        => (T)new NullableArrayElementSpacing().Visit(node.NormalizeWhitespace(eol: endOfLine));

    /// <summary>
    /// <c>NormalizeWhitespace</c> writes <c>string?[]</c> as <c>string? []</c>. Valid, but not
    /// how anyone writes it.
    /// </summary>
    private sealed class NullableArrayElementSpacing : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitNullableType(NullableTypeSyntax node)
        {
            var visited = (NullableTypeSyntax)base.VisitNullableType(node)!;
            return node.Parent is ArrayTypeSyntax
                ? visited.WithQuestionToken(visited.QuestionToken.WithTrailingTrivia())
                : visited;
        }
    }
}
