using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Gears.Code;

internal static class CodeAttributeExtensions
{
    /// <summary>One attribute list per attribute, each annotated with its spec path, optionally with a target (<c>[assembly: ...]</c>).</summary>
    internal static AttributeListSyntax[] GetAttributeListSyntaxes(this IEnumerable<(CodeAttribute Attribute, string? Path)> attributes, CodeGenerationContext context, SyntaxKind? target = null)
        => attributes.Select(a =>
            {
                var list = AttributeList(SingletonSeparatedList(a.Attribute.GetAttributeSyntax(context, a.Path))).WithSpecPath(a.Path);
                return target is null ? list : list.WithTarget(AttributeTargetSpecifier(Token(target.Value)));
            })
            .ToArray();

    /// <summary>Attribute lists for <paramref name="attributes"/>, whose spec path is <paramref name="path"/> (e.g. <c>Classes[0].Attributes</c>).</summary>
    internal static AttributeListSyntax[] GetAttributeListSyntaxes(this IEnumerable<CodeAttribute> attributes, CodeGenerationContext context, string? path, SyntaxKind? target = null)
        => attributes.Select((a, i) => (a, CodeSpecPath.Item(path, i))).GetAttributeListSyntaxes(context, target);

    /// <summary>Attribute lists for an element whose spec path is <paramref name="path"/>.</summary>
    internal static AttributeListSyntax[] GetAttributeListSyntaxes(this CodeBase element, CodeGenerationContext context, string? path)
        => element.Attributes.GetAttributeListSyntaxes(context, CodeSpecPath.Child(path, "Attributes"));

    internal static AttributeSyntax GetAttributeSyntax(this CodeAttribute attribute, CodeGenerationContext context, string? path = null)
    {
        var syntax = Attribute(context.AttributeName(attribute.Type).WithSpecPath(CodeSpecPath.Child(path, "Type")));
        var arguments = attribute.Arguments
            .Select((a, i) => (Argument: a, Path: CodeSpecPath.Item(CodeSpecPath.Child(path, "Arguments"), i)))
            .OrderBy(a => a.Argument.ArgumentFormat switch
            {
                // C# requires positional arguments first and property assignments last.
                CodeArgumentFormat.ValueLiteral => 0,
                CodeArgumentFormat.NameColon => 1,
                _ => 2
            })
            .ThenBy(a => a.Argument.Order)
            .Select(a => a.Argument.GetAttributeArgumentSyntax(context).WithSpecPath(a.Path))
            .ToList();
        return arguments.Count == 0 ? syntax : syntax.WithArgumentList(AttributeArgumentList(SeparatedList(arguments)));
    }

    internal static AttributeArgumentSyntax GetAttributeArgumentSyntax(this CodeArgument argument, CodeGenerationContext context)
    {
        var syntax = AttributeArgument(argument.GetValueExpression(context));
        return argument.ArgumentFormat switch
        {
            CodeArgumentFormat.NameEquals => syntax.WithNameEquals(NameEquals(IdentifierName(RequireName(argument)))),
            CodeArgumentFormat.NameColon => syntax.WithNameColon(NameColon(IdentifierName(RequireName(argument)))),
            _ => syntax
        };
    }

    private static string RequireName(CodeArgument argument)
        => string.IsNullOrWhiteSpace(argument.Name)
            ? throw new CodeSpecException(CodeDiagnosticIds.InvalidArgument, $"A {argument.ArgumentFormat} argument needs a Name.")
            : argument.Name;

    /// <summary>The argument's value as an expression, by <see cref="CodeArgument.Kind"/>.</summary>
    internal static ExpressionSyntax GetValueExpression(this CodeArgument argument, CodeGenerationContext context, CodeTypeRef? defaultType = null)
    {
        var type = argument.Type ?? defaultType;
        switch (argument.Kind)
        {
            case CodeArgumentKind.Null:
                return LiteralExpression(SyntaxKind.NullLiteralExpression);
            case CodeArgumentKind.Literal:
                return argument.Value is null
                    ? LiteralExpression(SyntaxKind.NullLiteralExpression)
                    : LiteralValue(argument.Value, type);
            case CodeArgumentKind.Enum:
                return EnumValue(argument.Value, type ?? throw new CodeSpecException(CodeDiagnosticIds.InvalidArgument, $"Enum argument '{argument.Value}' needs a Type."), context);
            case CodeArgumentKind.TypeOf:
                return TypeOfExpression(context.Type(CodeTypeRef.Parse(argument.Value ?? string.Empty)));
            case CodeArgumentKind.NameOf:
                return InvocationExpression(IdentifierName("nameof"))
                    .AddArgumentListArguments(Argument(CodeGenerationContext.ParseExpressionChecked(argument.Value, "nameof argument", CodeDiagnosticIds.InvalidArgument)));
            case CodeArgumentKind.Expression:
                return CodeGenerationContext.ParseExpressionChecked(argument.Value, "argument expression", CodeDiagnosticIds.InvalidArgument);
            case CodeArgumentKind.Array:
                var element = type ?? throw new CodeSpecException(CodeDiagnosticIds.InvalidArgument, "An Array argument needs a Type (the element type).");
                var items = (argument.Items ?? []).Select(i => i.GetValueExpression(context, element));
                return ArrayCreationExpression(
                        ArrayType(context.Type(element))
                            .AddRankSpecifiers(ArrayRankSpecifier(SingletonSeparatedList<ExpressionSyntax>(OmittedArraySizeExpression()))))
                    .WithInitializer(InitializerExpression(SyntaxKind.ArrayInitializerExpression, SeparatedList(items)));
            default:
                throw new CodeSpecException(CodeDiagnosticIds.InvalidArgument, $"Unknown argument kind '{argument.Kind}'.");
        }
    }

    private static ExpressionSyntax LiteralValue(string value, CodeTypeRef? type)
    {
        if (type is null || type.Name == "string" && type.IsKeyword)
            return LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(value));
        if (!type.TryGetKeywordType(out var clrType))
            throw new CodeSpecException(CodeDiagnosticIds.InvalidArgument, $"A Literal argument of type '{type}' isn't supported. Use Kind Enum, TypeOf or Expression.");

        if (clrType == typeof(char))
            return value.Length == 1
                ? LiteralExpression(SyntaxKind.CharacterLiteralExpression, Literal(value[0]))
                : throw new CodeSpecException(CodeDiagnosticIds.InvalidArgument, $"'{value}' is not a single char.");
        if (clrType == typeof(bool))
            return bool.TryParse(value, out var flag)
                ? LiteralExpression(flag ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression)
                : throw new CodeSpecException(CodeDiagnosticIds.InvalidArgument, $"'{value}' is not a bool.");

        object parsed;
        try
        {
            parsed = Convert.ChangeType(value, clrType, CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is FormatException or OverflowException or InvalidCastException)
        {
            throw new CodeSpecException(CodeDiagnosticIds.InvalidArgument, $"'{value}' is not a valid {type}.", e);
        }

        var token = parsed switch
        {
            byte or sbyte or short or ushort or int => Literal(Convert.ToInt32(parsed, CultureInfo.InvariantCulture)),
            uint u => Literal(u),
            long l => Literal(l),
            ulong ul => Literal(ul),
            float f => Literal(f),
            double d => Literal(d),
            decimal m => Literal(m),
            _ => throw new CodeSpecException(CodeDiagnosticIds.InvalidArgument, $"A Literal argument of type '{type}' isn't supported. Use Kind Expression.")
        };
        return LiteralExpression(SyntaxKind.NumericLiteralExpression, token);
    }

    private static ExpressionSyntax EnumValue(string? value, CodeTypeRef type, CodeGenerationContext context)
    {
        var members = (value ?? string.Empty).Split(['|', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (members.Length == 0)
            throw new CodeSpecException(CodeDiagnosticIds.InvalidArgument, $"Enum argument of type '{type}' has no member names.");
        var enumType = type.Clone();
        enumType.Nullable = false;
        var enumSyntax = context.Type(enumType);
        return members
            .Select(m => (ExpressionSyntax)MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, enumSyntax, IdentifierName(m)))
            .Aggregate((left, right) => BinaryExpression(SyntaxKind.BitwiseOrExpression, left, right));
    }
}
