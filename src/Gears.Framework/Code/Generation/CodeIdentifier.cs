using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Gears.Code;

/// <summary>
/// Generator helpers over <see cref="IdentifierRules"/>.
/// </summary>
internal static class CodeIdentifier
{
    /// <summary>The PascalCase identifier for a type or member name. See <see cref="IdentifierRules"/>.</summary>
    /// <exception cref="CodeSpecException">The name has no letters or digits.</exception>
    internal static string ToPascalIdentifier(string name) => IdentifierRules.ToPascalCase(name);

    /// <summary>The camelCase identifier for a parameter name. See <see cref="IdentifierRules"/>.</summary>
    /// <exception cref="CodeSpecException">The name has no letters or digits.</exception>
    internal static string ToCamelIdentifier(string name) => IdentifierRules.ToCamelCase(name);

    /// <summary>An identifier token, verbatim (<c>@class</c>) when escaped.</summary>
    internal static SyntaxToken Token(string identifier)
        => identifier.StartsWith('@')
            ? SyntaxFactory.VerbatimIdentifier(SyntaxFactory.TriviaList(), identifier, identifier[1..], SyntaxFactory.TriviaList())
            : SyntaxFactory.Identifier(identifier);
}
