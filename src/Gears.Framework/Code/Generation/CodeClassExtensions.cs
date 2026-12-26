using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Gears.Code;

internal static class CodeClassExtensions
{
    /// <summary>
    /// The class declaration: modifiers, base list, then constructors, properties and partial
    /// method signatures.
    /// </summary>
    /// <exception cref="CodeSpecException">The modifiers conflict, or methods are declared on a non-partial class.</exception>
    internal static ClassDeclarationSyntax GetClassDeclaration(this CodeClass codeClass, CodeGenerationContext context, string? path = null)
    {
        Validate(codeClass);

        var declaration = ClassDeclaration(CodeIdentifier.Token(codeClass.GetPascalName()))
            .AddAttributeLists(codeClass.GetAttributeListSyntaxes(context, path))
            .WithModifiers(Modifiers(codeClass.Modifiers));

        var baseTypes = codeClass.GetBaseTypeSyntax(context, path);
        if (baseTypes.Length > 0)
            declaration = declaration.AddBaseListTypes(baseTypes);

        return declaration
            .AddMembers(codeClass.Constructors.Select((c, i) => (MemberDeclarationSyntax)c.GetConstructorSyntax(codeClass, context, Member(path, "Constructors", i))).ToArray())
            .AddMembers(codeClass.Properties.Select((p, i) => (MemberDeclarationSyntax)p.GetPropertySyntax(context, inInterface: false, Member(path, "Properties", i))).ToArray())
            .AddMembers(codeClass.Methods.Select((m, i) => (MemberDeclarationSyntax)m.GetMethodDeclaration(context, Member(path, "Methods", i))).ToArray())
            .WithDocumentation(codeClass.Description)
            .WithSpecPath(path);
    }

    private static string? Member(string? path, string list, int index)
        => CodeSpecPath.Item(CodeSpecPath.Child(path, list), index);

    /// <summary>
    /// The base list: <see cref="CodeClass.BaseClass"/> first (C# requires the base class to
    /// precede interfaces), then each base interface. Empty when there are neither.
    /// </summary>
    internal static BaseTypeSyntax[] GetBaseTypeSyntax(this CodeClass codeClass, CodeGenerationContext context, string? path = null)
    {
        List<BaseTypeSyntax> list = [];
        if (codeClass.BaseClass is not null)
            list.Add(SimpleBaseType(context.Type(codeClass.BaseClass)).WithSpecPath(CodeSpecPath.Child(path, "BaseClass")));
        list.AddRange(codeClass.BaseInterfaces.GetBaseInterfaceSyntax(context, path));
        return list.ToArray();
    }

    /// <summary>Base list entries for interfaces, skipping duplicates.</summary>
    internal static IEnumerable<BaseTypeSyntax> GetBaseInterfaceSyntax(this IEnumerable<CodeTypeRef> interfaces, CodeGenerationContext context, string? ownerPath = null)
        => interfaces
            .Select((type, i) => (Type: type, Path: Member(ownerPath, "BaseInterfaces", i)))
            .DistinctBy(i => i.Type)
            .Select(i => (BaseTypeSyntax)SimpleBaseType(context.Type(i.Type)).WithSpecPath(i.Path));

    /// <summary>
    /// A public constructor that calls its initializer, if any, then assigns each parameter not
    /// passed to the initializer to the property of the same name.
    /// </summary>
    /// <exception cref="CodeSpecException">A parameter matches no property and isn't passed, or an initializer argument isn't an expression.</exception>
    internal static ConstructorDeclarationSyntax GetConstructorSyntax(this CodeConstructor constructor, CodeClass owner, CodeGenerationContext context, string? path = null)
    {
        var assignments = constructor.Parameters.OrderBy(p => p.Order)
            .Where(parameter => !constructor.IsPassedToInitializer(parameter))
            .Select(parameter =>
            {
                var parameterName = CodeIdentifier.ToPascalIdentifier(parameter.Name);
                var property = owner.Properties.FirstOrDefault(p =>
                        string.Equals(CodeIdentifier.ToPascalIdentifier(p.Name), parameterName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new CodeSpecException(CodeDiagnosticIds.InvalidConstructor, $"Constructor parameter '{parameter.Name}' of '{owner.Name}' matches no property and isn't passed to the initializer.");
                return (StatementSyntax)ExpressionStatement(AssignmentExpression(
                    SyntaxKind.SimpleAssignmentExpression,
                    MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, ThisExpression(), IdentifierName(CodeIdentifier.Token(CodeIdentifier.ToPascalIdentifier(property.Name)))),
                    IdentifierName(CodeIdentifier.Token(CodeIdentifier.ToCamelIdentifier(parameter.Name)))));
            });

        var declaration = ConstructorDeclaration(CodeIdentifier.Token(owner.GetPascalName()))
            .AddAttributeLists(constructor.GetAttributeListSyntaxes(context, path))
            .AddModifiers(CodeDocumentationExtensions.Public)
            .AddParameterListParameters(constructor.GetParameterSyntaxes(constructor.Parameters, context, path))
            .WithBody(Block(assignments))
            .WithDocumentation(constructor.Description)
            .WithSpecPath(path);
        return constructor.Initializer is { } initializer
            ? declaration.WithInitializer(initializer.GetInitializerSyntax(path is null ? null : $"{path}.Initializer"))
            : declaration;
    }

    /// <summary><c>: base(a, b)</c> or <c>: this(a, b)</c>.</summary>
    /// <exception cref="CodeSpecException">An argument isn't a valid C# expression.</exception>
    internal static ConstructorInitializerSyntax GetInitializerSyntax(this CodeConstructorInitializer initializer, string? path = null)
    {
        var arguments = initializer.Arguments.Select((argument, i) =>
            Argument(CodeGenerationContext.ParseExpressionChecked(argument, $"initializer argument {i}")));
        var kind = initializer.Kind == CodeConstructorInitializerKind.This
            ? SyntaxKind.ThisConstructorInitializer
            : SyntaxKind.BaseConstructorInitializer;
        return ConstructorInitializer(kind, ArgumentList(SeparatedList(arguments))).WithSpecPath(path);
    }

    private static SyntaxTokenList Modifiers(CodeClassModifiers modifiers)
    {
        List<SyntaxToken> tokens = [CodeDocumentationExtensions.Public];
        if (modifiers.HasFlag(CodeClassModifiers.Static))
            tokens.Add(Token(SyntaxKind.StaticKeyword));
        if (modifiers.HasFlag(CodeClassModifiers.Abstract))
            tokens.Add(Token(SyntaxKind.AbstractKeyword));
        if (modifiers.HasFlag(CodeClassModifiers.Sealed))
            tokens.Add(Token(SyntaxKind.SealedKeyword));
        // partial must come last, directly before 'class'.
        if (modifiers.HasFlag(CodeClassModifiers.Partial))
            tokens.Add(Token(SyntaxKind.PartialKeyword));
        return TokenList(tokens);
    }

    internal static void Validate(CodeClass codeClass)
    {
        if (codeClass.Is(CodeClassModifiers.Abstract) && (codeClass.Is(CodeClassModifiers.Sealed) || codeClass.Is(CodeClassModifiers.Static)))
            throw new CodeSpecException(CodeDiagnosticIds.InvalidModifiers, $"Class '{codeClass.Name}' can't be abstract and also sealed or static.");
        if (codeClass.Is(CodeClassModifiers.Static) && (codeClass.BaseClass is not null || codeClass.BaseInterfaces.Count > 0))
            throw new CodeSpecException(CodeDiagnosticIds.InvalidModifiers, $"Static class '{codeClass.Name}' can't have a base class or interfaces.");
        if (codeClass.Methods.Count > 0 && !codeClass.Is(CodeClassModifiers.Partial))
            throw new CodeSpecException(CodeDiagnosticIds.InvalidModifiers, $"Class '{codeClass.Name}' declares partial methods, so it must be Partial.");
    }
}
