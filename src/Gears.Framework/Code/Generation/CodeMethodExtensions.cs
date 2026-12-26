using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Gears.Code;

internal static class CodeMethodExtensions
{
    /// <summary>
    /// A partial method signature: <c>partial void Name(...);</c> for hooks, or
    /// <c>public partial T Name(...);</c> when <see cref="CodeMethod.RequiresImplementation"/>.
    /// </summary>
    /// <exception cref="CodeSpecException">A hook returns a value, is asynchronous or has <c>out</c> parameters.</exception>
    internal static MethodDeclarationSyntax GetMethodDeclaration(this CodeMethod method, CodeGenerationContext context, string? path = null)
    {
        if (!method.RequiresImplementation)
        {
            if (method.ReturnType is not null || method.Asynchronous)
                throw new CodeSpecException(CodeDiagnosticIds.InvalidMethod, $"Method '{method.Name}' returns a value, so it must set RequiresImplementation.");
            if (method.Parameters.Any(p => p.Modifier == CodeParameterModifier.Out))
                throw new CodeSpecException(CodeDiagnosticIds.InvalidMethod, $"Method '{method.Name}' has out parameters, so it must set RequiresImplementation.");
        }

        SyntaxToken[] modifiers = method.RequiresImplementation
            ? [CodeDocumentationExtensions.Public, Token(SyntaxKind.PartialKeyword)]
            : [Token(SyntaxKind.PartialKeyword)];

        var returnType = context.Type(method.GetEffectiveReturnType()).WithSpecPath(CodeSpecPath.Child(path, "ReturnType"));
        return MethodDeclaration(returnType, CodeIdentifier.Token(CodeIdentifier.ToPascalIdentifier(method.Name)))
            .AddAttributeLists(method.GetAttributeListSyntaxes(context, path))
            .AddModifiers(modifiers)
            .AddParameterListParameters(method.GetParameterSyntaxes(method.Parameters, context, path))
            .WithSemicolonToken(Token(SyntaxKind.SemicolonToken))
            .WithDocumentation(method.Description)
            .WithSpecPath(path);
    }

    /// <summary>
    /// The developer's implementation of a <see cref="CodeMethod.RequiresImplementation"/> method,
    /// for scaffolds: the signature without attributes or default values (an implementing
    /// declaration can't repeat them) and a body that throws <c>NotImplementedException</c>.
    /// </summary>
    internal static MethodDeclarationSyntax GetImplementationStub(this CodeMethod method, CodeGenerationContext context)
    {
        var declaration = method.GetMethodDeclaration(context);
        var parameters = declaration.ParameterList.Parameters
            .Select(p => p.WithAttributeLists(default).WithDefault(null));
        return declaration
            .WithAttributeLists(default)
            .WithLeadingTrivia()
            .WithParameterList(ParameterList(SeparatedList(parameters)))
            .WithExpressionBody(ArrowExpressionClause(ThrowExpression(
                ObjectCreationExpression(ParseTypeName("global::System.NotImplementedException")).WithArgumentList(ArgumentList()))))
            .WithSemicolonToken(Token(SyntaxKind.SemicolonToken));
    }

    /// <summary>The parameters in <see cref="CodeParameter.Order"/>, each annotated with its spec path.</summary>
    internal static ParameterSyntax[] GetParameterSyntaxes(this CodeBase owner, List<CodeParameter> parameters, CodeGenerationContext context, string? ownerPath)
        => parameters
            .Select((p, i) => (Parameter: p, Path: CodeSpecPath.Item(CodeSpecPath.Child(ownerPath, "Parameters"), i)))
            .OrderBy(p => p.Parameter.Order)
            .Select(p => p.Parameter.GetParameterSyntax(context, p.Path))
            .ToArray();

    internal static ParameterSyntax GetParameterSyntax(this CodeParameter parameter, CodeGenerationContext context, string? path = null)
    {
        var syntax = Parameter(CodeIdentifier.Token(CodeIdentifier.ToCamelIdentifier(parameter.Name)))
            .AddAttributeLists(parameter.GetAttributeListSyntaxes(context, path))
            .WithType(context.Type(parameter.Type).WithSpecPath(CodeSpecPath.Child(path, "Type")));

        SyntaxKind? modifier = parameter.Modifier switch
        {
            CodeParameterModifier.Ref => SyntaxKind.RefKeyword,
            CodeParameterModifier.Out => SyntaxKind.OutKeyword,
            CodeParameterModifier.In => SyntaxKind.InKeyword,
            CodeParameterModifier.Params => SyntaxKind.ParamsKeyword,
            _ => null
        };
        if (modifier is not null)
            syntax = syntax.AddModifiers(Token(modifier.Value));

        if (parameter.DefaultValue is not null)
            syntax = syntax.WithDefault(EqualsValueClause(
                CodeGenerationContext.ParseExpressionChecked(parameter.DefaultValue, $"default value of parameter '{parameter.Name}'")
                    .WithSpecPath(CodeSpecPath.Child(path, "DefaultValue"))));
        return syntax.WithSpecPath(path);
    }
}
