using System.Security;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Gears.Code;

/// <summary>
/// Per-assembly state for code generation. Types are written with short names and the
/// namespaces they need are imported, except names that appear in more than one namespace in
/// the spec, which are written as <c>global::Namespace.Name</c>.
/// </summary>
/// <remarks>
/// Only collisions within the spec are detected. A short name that collides with a type the
/// spec doesn't mention (e.g. <c>Gears.Data.Version</c> and <c>System.Version</c> with both
/// namespaces imported) still surfaces as a compile error; Phase 4 diagnostics report it.
/// </remarks>
internal sealed class CodeGenerationContext
{
    private readonly HashSet<string> _ambiguousNames;

    private CodeGenerationContext(HashSet<string> ambiguousNames, CodeTypeRef? sourceNameAttribute)
    {
        _ambiguousNames = ambiguousNames;
        SourceNameAttribute = sourceNameAttribute;
    }

    /// <summary>A context with no ambiguous names, for generating fragments outside an assembly.</summary>
    internal static CodeGenerationContext Default { get; } = new([], null);

    /// <summary>The assembly's <see cref="CodeAssembly.SourceNameAttribute"/>.</summary>
    internal CodeTypeRef? SourceNameAttribute { get; }

    /// <summary>
    /// Builds the context for <paramref name="assembly"/>. Types whose names or namespaces are
    /// invalid are skipped here (the generator or validator reports them where they occur).
    /// </summary>
    internal static CodeGenerationContext For(CodeAssembly assembly)
    {
        var referenced = assembly.GetTypeReferences()
            .Where(t => !t.IsArray && t.Namespace is not null && t.Name is not null)
            .Select(t => (Name: t.Name!, Namespace: t.Namespace!));
        var ambiguous = referenced.Concat(DeclaredNames(assembly))
            .GroupBy(n => n.Name, StringComparer.Ordinal)
            .Where(g => g.Select(n => n.Namespace).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(g => g.Key);
        return new CodeGenerationContext(new HashSet<string>(ambiguous, StringComparer.Ordinal), assembly.SourceNameAttribute);
    }

    /// <summary>The generated name and namespace of every declared type that has valid ones.</summary>
    internal static IEnumerable<(string Name, string Namespace)> DeclaredNames(CodeAssembly assembly)
    {
        foreach (var definition in assembly.GetTypeDefinitions())
        {
            if (IdentifierRules.TryToPascalCase(definition.Name, out var name)
                && (definition.Namespace ?? assembly.GetRootNamespace()) is { Length: > 0 } ns)
                yield return (name, ns);
        }
    }

    /// <summary>
    /// The attributes a class property is generated with: its own, plus the
    /// <see cref="SourceNameAttribute"/> when its source name differs from its identifier and it
    /// doesn't already carry that attribute.
    /// </summary>
    /// <param name="property">The property.</param>
    /// <param name="identifier">Its generated identifier.</param>
    /// <param name="attributesPath">The spec path of its attributes list. The added attribute has no path of its own.</param>
    internal IReadOnlyList<(CodeAttribute Attribute, string? Path)> PropertyAttributes(CodeProperty property, string identifier, string? attributesPath = null)
    {
        List<(CodeAttribute, string?)> own = property.Attributes.Select((a, i) => (a, CodeSpecPath.Item(attributesPath, i))).ToList();
        if (!NeedsSourceNameAttribute(property, identifier))
            return own;

        var source = property.SourceName ?? property.Name;
        var attribute = new CodeAttribute { Type = SourceNameAttribute!.Clone() };
        attribute.Type.Nullable = false;
        attribute.Arguments.Add(new CodeArgument { Kind = CodeArgumentKind.Literal, Value = source, Type = CodeTypeRef.String });
        return [(attribute, null), .. own];
    }

    /// <summary>Whether a class property gets the <see cref="SourceNameAttribute"/> added.</summary>
    internal bool NeedsSourceNameAttribute(CodeProperty property, string identifier)
        => SourceNameAttribute is not null
            && !string.Equals(property.SourceName ?? property.Name, identifier.TrimStart('@'), StringComparison.Ordinal)
            && !property.Attributes.Any(a => a.Type.Name == SourceNameAttribute.Name);

    /// <summary>
    /// The namespaces one generated file needs: those of the types it references (except names
    /// written <c>global::</c>-qualified), those of spec types it names without a namespace that
    /// live in another namespace, and <see cref="CodeAssembly.Usings"/>. Never its own namespace.
    /// </summary>
    internal IReadOnlyList<string> UsingsFor(CodeAssembly assembly, IEnumerable<CodeTypeRef> references, string ownNamespace)
    {
        var declared = DeclaredNames(assembly)
            .GroupBy(d => d.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(d => d.Namespace).Distinct(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

        IEnumerable<string?> Needed()
        {
            foreach (var reference in references.Where(t => !t.IsArray && t.Name is not null))
            {
                if (reference.Namespace is not null)
                {
                    if (!ShouldQualify(reference))
                        yield return reference.Namespace;
                }
                else if (declared.TryGetValue(reference.Name!, out var namespaces) && !namespaces.Contains(ownNamespace) && namespaces.Count == 1)
                {
                    yield return namespaces[0];
                }
            }
        }

        return SortUsings(Needed().Concat(assembly.Usings).Where(n => n != ownNamespace));
    }

    private static List<string> SortUsings(IEnumerable<string?> namespaces)
        => namespaces
            .OfType<string>()
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n == "System" || n.StartsWith("System.", StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(n => n, StringComparer.Ordinal)
            .ToList();

    /// <summary>The syntax for a type reference.</summary>
    internal TypeSyntax Type(CodeTypeRef type)
        // ParseTypeName rejects 'void' (CS1547), since it is only valid as a return type.
        => type.IsKeyword && type.Name == "void" && !type.Nullable
            ? PredefinedType(Token(Microsoft.CodeAnalysis.CSharp.SyntaxKind.VoidKeyword))
            : ParseTypeName(type.ToString(ShouldQualify));

    /// <summary>The name an attribute is written with: its type minus the <c>Attribute</c> suffix.</summary>
    internal NameSyntax AttributeName(CodeTypeRef type)
    {
        if (type.IsArray)
            throw new CodeSpecException(CodeDiagnosticIds.InvalidAttributeType, $"'{type}' can't be an attribute type.");
        var qualify = ShouldQualify(type);
        var shortName = type.Clone();
        shortName.Nullable = false;
        const string suffix = "Attribute";
        if (shortName.Name!.Length > suffix.Length && shortName.Name.EndsWith(suffix, StringComparison.Ordinal))
            shortName.Name = shortName.Name[..^suffix.Length];
        return ParseName(shortName.ToString(t => ReferenceEquals(t, shortName) ? qualify : ShouldQualify(t)));
    }

    /// <summary>Whether <paramref name="type"/> is written <c>global::</c>-qualified because its name occurs in several namespaces.</summary>
    internal bool ShouldQualify(CodeTypeRef type)
        => type.Namespace is not null && type.Name is not null && _ambiguousNames.Contains(type.Name);

    /// <summary>
    /// Parses a C# expression from the spec.
    /// </summary>
    /// <param name="text">The expression.</param>
    /// <param name="what">What it is, for the error message.</param>
    /// <param name="id">The diagnostic code to throw with.</param>
    /// <exception cref="CodeSpecException">The text is missing or isn't a valid expression.</exception>
    internal static ExpressionSyntax ParseExpressionChecked(string? text, string what, string id = CodeDiagnosticIds.InvalidExpression)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new CodeSpecException(id, $"The {what} is empty.");
        var expression = ParseExpression(text);
        if (expression.ContainsDiagnostics || expression.FullSpan.Length != text.Length)
            throw new CodeSpecException(id, $"The {what} '{text}' is not a valid C# expression.");
        return expression;
    }
}

internal static class CodeDocumentationExtensions
{
    /// <summary>Adds a <c>/// &lt;summary&gt;</c> doc comment when <paramref name="description"/> has text.</summary>
    internal static TNode WithDocumentation<TNode>(this TNode node, string? description) where TNode : SyntaxNode
    {
        if (string.IsNullOrWhiteSpace(description))
            return node;
        var lines = description.Replace("\r\n", "\n").Split('\n')
            .Select(line => "/// " + SecurityElement.Escape(line.Trim()));
        var comment = "/// <summary>\n" + string.Join("\n", lines) + "\n/// </summary>\n";
        return node.WithLeadingTrivia(node.GetLeadingTrivia().AddRange(ParseLeadingTrivia(comment)));
    }

    /// <summary>The <c>public</c> token.</summary>
    internal static SyntaxToken Public => Token(SyntaxKind.PublicKeyword);
}
