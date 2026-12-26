using System.Globalization;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Gears.Code;

internal static class CodeEnumExtensions
{
    private static readonly HashSet<string> IntegralKeywords = ["byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong"];

    /// <summary>The enum declaration, with <c>[Flags]</c> when <see cref="CodeEnum.Flags"/> is set.</summary>
    /// <exception cref="CodeSpecException">The underlying type isn't an integral keyword type.</exception>
    internal static EnumDeclarationSyntax GetEnumDeclaration(this CodeEnum codeEnum, CodeGenerationContext context, string? path = null)
    {
        var attributes = codeEnum.GetAttributeListSyntaxes(context, path).ToList();
        if (codeEnum.Flags && !codeEnum.Attributes.Any(a => a.Type.Name is "Flags" or "FlagsAttribute"))
            attributes.Insert(0, AttributeList(SingletonSeparatedList(Attribute(ParseName("global::System.Flags")))).WithSpecPath(CodeSpecPath.Child(path, "Flags")));

        var declaration = EnumDeclaration(CodeIdentifier.Token(codeEnum.GetPascalName()))
            .AddAttributeLists(attributes.ToArray())
            .AddModifiers(CodeDocumentationExtensions.Public);

        ValidateUnderlyingType(codeEnum);
        if (codeEnum.UnderlyingType is not null)
            declaration = declaration.AddBaseListTypes(SimpleBaseType(context.Type(codeEnum.UnderlyingType)).WithSpecPath(CodeSpecPath.Child(path, "UnderlyingType")));

        var membersPath = CodeSpecPath.Child(path, "Members");
        return declaration
            .AddMembers(codeEnum.Members.Select((m, i) => m.GetEnumMemberSyntax(context, CodeSpecPath.Item(membersPath, i))).ToArray())
            .WithDocumentation(codeEnum.Description)
            .WithSpecPath(path);
    }

    /// <exception cref="CodeSpecException">The underlying type isn't an integral keyword type.</exception>
    internal static void ValidateUnderlyingType(CodeEnum codeEnum)
    {
        var underlying = codeEnum.UnderlyingType;
        if (underlying is not null && (!underlying.IsKeyword || underlying.Nullable || !IntegralKeywords.Contains(underlying.Name!)))
            throw new CodeSpecException(CodeDiagnosticIds.InvalidEnum, $"Enum '{codeEnum.Name}' has underlying type '{underlying}', which isn't an integral type.");
    }

    internal static EnumMemberDeclarationSyntax GetEnumMemberSyntax(this CodeEnumMember member, CodeGenerationContext context, string? path = null)
    {
        var syntax = EnumMemberDeclaration(CodeIdentifier.Token(CodeIdentifier.ToPascalIdentifier(member.Name)))
            .AddAttributeLists(member.GetAttributeListSyntaxes(context, path));
        // No 'L' suffix: a long literal doesn't convert implicitly to an int-backed enum.
        if (member.Value is long value)
            syntax = syntax.WithEqualsValue(EqualsValueClause(LiteralExpression(SyntaxKind.NumericLiteralExpression,
                Literal(value.ToString(CultureInfo.InvariantCulture), value))));
        return syntax.WithDocumentation(member.Description).WithSpecPath(path);
    }
}
