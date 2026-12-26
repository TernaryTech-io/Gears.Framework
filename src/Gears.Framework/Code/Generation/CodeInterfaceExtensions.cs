using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Gears.Code;

internal static class CodeInterfaceExtensions
{
    /// <summary>
    /// The interface declaration: attributes, base interfaces and property signatures.
    /// Interface members are implicitly public, so properties carry no modifiers.
    /// </summary>
    internal static InterfaceDeclarationSyntax GetInterfaceDeclaration(this CodeInterface codeInterface, CodeGenerationContext context, string? path = null)
    {
        var declaration = InterfaceDeclaration(CodeIdentifier.Token(codeInterface.GetPascalName()))
            .AddAttributeLists(codeInterface.GetAttributeListSyntaxes(context, path))
            .AddModifiers(CodeDocumentationExtensions.Public);

        var baseTypes = codeInterface.BaseInterfaces.GetBaseInterfaceSyntax(context, path).ToArray();
        if (baseTypes.Length > 0)
            declaration = declaration.AddBaseListTypes(baseTypes);

        var propertiesPath = CodeSpecPath.Child(path, "Properties");
        return declaration
            .AddMembers(codeInterface.Properties
                .Select((p, i) => (MemberDeclarationSyntax)p.GetPropertySyntax(context, inInterface: true, CodeSpecPath.Item(propertiesPath, i)))
                .ToArray())
            .WithDocumentation(codeInterface.Description)
            .WithSpecPath(path);
    }
}
