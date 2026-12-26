using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Gears.Code;

internal static class CodePropertyExtensions
{
    /// <summary>
    /// An auto-property. On interfaces it has no modifiers, <see cref="CodeProperty.Required"/>
    /// and <see cref="CodeProperty.DefaultValue"/> are ignored, and no source-name attribute is
    /// added (attributes on interface members aren't inherited by implementations).
    /// </summary>
    internal static PropertyDeclarationSyntax GetPropertySyntax(this CodeProperty property, CodeGenerationContext context, bool inInterface = false, string? path = null)
    {
        var name = CodeIdentifier.ToPascalIdentifier(property.Name);
        var attributesPath = CodeSpecPath.Child(path, "Attributes");
        var attributes = inInterface
            ? property.Attributes.Select((a, i) => (a, CodeSpecPath.Item(attributesPath, i)))
            : context.PropertyAttributes(property, name, attributesPath);
        var declaration = PropertyDeclaration(context.Type(property.Type).WithSpecPath(CodeSpecPath.Child(path, "Type")), CodeIdentifier.Token(name))
            .AddAttributeLists(attributes.GetAttributeListSyntaxes(context))
            .AddAccessorListAccessors(Accessors(property.Accessors));

        if (inInterface)
            return declaration.WithDocumentation(property.Description).WithSpecPath(path);

        if (property.Required && property.Accessors == CodePropertyAccessors.GetOnly)
            throw new CodeSpecException(CodeDiagnosticIds.RequiredWithoutSetter, $"Property '{property.Name}' is required, so it needs a set or init accessor.");

        List<SyntaxToken> modifiers = [CodeDocumentationExtensions.Public];
        if (property.Required)
            modifiers.Add(Token(SyntaxKind.RequiredKeyword));
        declaration = declaration.AddModifiers(modifiers.ToArray());

        if (property.DefaultValue is not null)
            declaration = declaration
                .WithInitializer(EqualsValueClause(CodeGenerationContext.ParseExpressionChecked(property.DefaultValue, $"default value of '{property.Name}'")
                    .WithSpecPath(CodeSpecPath.Child(path, "DefaultValue"))))
                .WithSemicolonToken(Token(SyntaxKind.SemicolonToken));

        return declaration.WithDocumentation(property.Description).WithSpecPath(path);
    }

    private static AccessorDeclarationSyntax[] Accessors(CodePropertyAccessors accessors)
    {
        static AccessorDeclarationSyntax Accessor(SyntaxKind kind)
            => AccessorDeclaration(kind).WithSemicolonToken(Token(SyntaxKind.SemicolonToken));

        return accessors switch
        {
            CodePropertyAccessors.GetInit => [Accessor(SyntaxKind.GetAccessorDeclaration), Accessor(SyntaxKind.InitAccessorDeclaration)],
            CodePropertyAccessors.GetOnly => [Accessor(SyntaxKind.GetAccessorDeclaration)],
            _ => [Accessor(SyntaxKind.GetAccessorDeclaration), Accessor(SyntaxKind.SetAccessorDeclaration)]
        };
    }
}
