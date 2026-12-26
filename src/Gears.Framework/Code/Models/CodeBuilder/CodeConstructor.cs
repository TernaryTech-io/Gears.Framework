using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gears.Code;

/// <summary>
/// A public constructor whose body assigns each parameter to the property with the same name
/// (<c>firstName</c> → <c>FirstName</c>), optionally after calling <c>base(...)</c> or
/// <c>this(...)</c> through an <see cref="Initializer"/>. Every parameter must match a property
/// or be passed to the initializer. A constructor with no parameters gives the class an explicit
/// parameterless constructor, which you need alongside any parameterized one.
/// </summary>
public class CodeConstructor : CodeBase, ICodeConstructor
{
    /// <summary>The parameters, each matched to a property by name or passed to the initializer.</summary>
    [JsonPropertyOrder(0)]
    public List<CodeParameter> Parameters { get; set; } = [];

    /// <summary>The <c>base(...)</c> or <c>this(...)</c> call, if any.</summary>
    [JsonPropertyOrder(1)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeConstructorInitializer? Initializer { get; set; }

    /// <summary>The declaring class. Not serialized; see <see cref="CodeAssembly.Link"/>.</summary>
    [JsonIgnore]
    public CodeClass? DeclaringType { get; set; }

    IEnumerable<ICodeParameter> ICodeConstructor.Parameters => Parameters;
    ICodeConstructorInitializer? ICodeConstructor.Initializer => Initializer;

    /// <summary>
    /// Whether <paramref name="parameter"/> is passed to the <see cref="Initializer"/>: its
    /// camelCase identifier appears in one of the initializer's arguments. Passed parameters
    /// aren't assigned to a property.
    /// </summary>
    public bool IsPassedToInitializer(CodeParameter parameter)
    {
        if (Initializer is null || Initializer.Arguments.Count == 0)
            return false;
        if (!IdentifierRules.TryToCamelCase(parameter.Name, out var identifier))
            return false;
        var name = identifier.TrimStart('@');
        return Initializer.Arguments.Any(argument => CodeConstructorInitializer.ReferencedIdentifiers(argument).Contains(name));
    }

    /// <summary>Creates and configures a constructor.</summary>
    public static CodeConstructor Create(Action<CodeConstructor> action)
    {
        var constructor = new CodeConstructor();
        action(constructor);
        return constructor;
    }
}

/// <summary>A constructor declared by the spec.</summary>
public interface ICodeConstructor : ICodeBase
{
    /// <summary>The parameters.</summary>
    IEnumerable<ICodeParameter> Parameters { get; }

    /// <summary>The <c>base(...)</c> or <c>this(...)</c> call, if any.</summary>
    ICodeConstructorInitializer? Initializer { get; }
}

/// <summary>
/// A constructor's <c>: base(...)</c> or <c>: this(...)</c> call. Arguments are C# expressions,
/// usually the constructor's parameters by their camelCase names
/// (<c>base(settings, options, logger)</c>).
/// </summary>
public class CodeConstructorInitializer : ICodeConstructorInitializer
{
    /// <summary>Which constructor is called.</summary>
    [JsonPropertyOrder(0)]
    public CodeConstructorInitializerKind Kind { get; set; } = CodeConstructorInitializerKind.Base;

    /// <summary>The argument expressions, in order.</summary>
    [JsonPropertyOrder(1)]
    public List<string> Arguments { get; set; } = [];

    IEnumerable<string> ICodeConstructorInitializer.Arguments => Arguments;

    /// <summary>A <c>base(...)</c> call with <paramref name="arguments"/>.</summary>
    public static CodeConstructorInitializer Base(params string[] arguments) => new() { Kind = CodeConstructorInitializerKind.Base, Arguments = [.. arguments] };

    /// <summary>A <c>this(...)</c> call with <paramref name="arguments"/>.</summary>
    public static CodeConstructorInitializer This(params string[] arguments) => new() { Kind = CodeConstructorInitializerKind.This, Arguments = [.. arguments] };

    /// <summary>The simple identifiers used in <paramref name="argument"/>, or none when it doesn't parse.</summary>
    internal static HashSet<string> ReferencedIdentifiers(string argument)
    {
        if (string.IsNullOrWhiteSpace(argument))
            return [];
        var expression = SyntaxFactory.ParseExpression(argument);
        if (expression.ContainsDiagnostics)
            return [];
        return expression.DescendantNodesAndSelf()
            .OfType<IdentifierNameSyntax>()
            // In a.b only 'a' can be a parameter.
            .Where(n => n.Parent is not MemberAccessExpressionSyntax access || access.Expression == n)
            .Select(n => n.Identifier.ValueText)
            .ToHashSet(StringComparer.Ordinal);
    }
}

/// <summary>A constructor initializer declared by the spec.</summary>
public interface ICodeConstructorInitializer
{
    /// <summary>Which constructor is called.</summary>
    CodeConstructorInitializerKind Kind { get; }

    /// <summary>The argument expressions.</summary>
    IEnumerable<string> Arguments { get; }
}
