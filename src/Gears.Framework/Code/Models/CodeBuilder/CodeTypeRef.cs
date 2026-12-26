using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gears.Code;

/// <summary>
/// A reference to a type, as written in the spec. It is a description, not a resolved type: it
/// can name types that don't exist yet (other generated classes) or live in assemblies that
/// aren't loaded. Resolution happens only at compile time.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Keyword types (<c>string</c>, <c>int</c>, ...) are stored as the keyword, with no namespace.</item>
/// <item>Generic types carry any number of <see cref="TypeArguments"/>.</item>
/// <item>An array is a reference with an <see cref="ElementType"/> and an <see cref="ArrayRank"/>
/// (its number of dimensions) and no <see cref="Name"/>. Nesting element types expresses jagged
/// arrays and keeps nullability per level, e.g. <c>string?[]?</c>.</item>
/// </list>
/// </remarks>
public sealed class CodeTypeRef : IEquatable<CodeTypeRef>, IJsonOnDeserialized
{
    private static readonly Dictionary<Type, string> ClrKeywords = new()
    {
        { typeof(bool), "bool" }, { typeof(byte), "byte" }, { typeof(sbyte), "sbyte" },
        { typeof(char), "char" }, { typeof(decimal), "decimal" }, { typeof(double), "double" },
        { typeof(float), "float" }, { typeof(int), "int" }, { typeof(uint), "uint" },
        { typeof(nint), "nint" }, { typeof(nuint), "nuint" }, { typeof(long), "long" },
        { typeof(ulong), "ulong" }, { typeof(short), "short" }, { typeof(ushort), "ushort" },
        { typeof(object), "object" }, { typeof(string), "string" }, { typeof(void), "void" },
    };

    private static readonly Dictionary<string, Type> KeywordTypes =
        ClrKeywords.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);

    /// <summary>Creates a reference to <c>object</c>.</summary>
    public CodeTypeRef()
    {
    }

    /// <summary>Creates a reference to a named type.</summary>
    /// <param name="name">The type name without namespace or generic arity, or a keyword such as <c>string</c>.</param>
    /// <param name="namespace">The type's namespace, if any.</param>
    /// <param name="typeArguments">The generic type arguments, if any.</param>
    public CodeTypeRef(string name, string? @namespace = null, params CodeTypeRef[] typeArguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Namespace = @namespace;
        TypeArguments = [.. typeArguments];
    }

    /// <summary>
    /// The type name without namespace or generic arity (<c>List</c>, <c>Key</c>), or a keyword
    /// (<c>string</c>). Nested types are dotted (<c>Outer.Inner</c>). <see langword="null"/> for arrays.
    /// </summary>
    [JsonPropertyOrder(0)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; } = "object";

    /// <summary>The namespace (<c>System.Collections.Generic</c>), or <see langword="null"/> for keywords, generic parameters and types resolved through usings.</summary>
    [JsonPropertyOrder(1)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Namespace { get; set; }

    /// <summary>The generic type arguments, in order.</summary>
    [JsonIgnore]
    public List<CodeTypeRef> TypeArguments { get; set; } = [];

    /// <summary>Whether the type is annotated nullable (<c>T?</c>).</summary>
    [JsonPropertyOrder(3)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Nullable { get; set; }

    /// <summary>For arrays, the element type; otherwise <see langword="null"/>.</summary>
    [JsonPropertyOrder(4)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeTypeRef? ElementType { get; set; }

    /// <summary>For arrays, the number of dimensions (1 for <c>T[]</c>, 2 for <c>T[,]</c>); otherwise 0.</summary>
    [JsonPropertyOrder(5)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ArrayRank { get; set; }

    /// <summary><see cref="TypeArguments"/> as serialized: omitted when empty.</summary>
    [JsonInclude]
    [JsonPropertyName(nameof(TypeArguments))]
    [JsonPropertyOrder(2)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal List<CodeTypeRef>? SerializedTypeArguments
    {
        get => TypeArguments.Count == 0 ? null : TypeArguments;
        set => TypeArguments = value ?? [];
    }

    /// <summary>
    /// The CLR type this reference was created from by <see cref="From(Type)"/>, if any. Not
    /// serialized; used to collect assembly references for types added through the fluent API.
    /// </summary>
    [JsonIgnore]
    internal Type? RuntimeType { get; set; }

    /// <summary>
    /// An array has no <see cref="Name"/>, which JSON omits, so reading one back would leave the
    /// <c>object</c> default in place.
    /// </summary>
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (ElementType is not null)
            Name = null;
    }

    /// <summary>Whether this is an array.</summary>
    [JsonIgnore]
    public bool IsArray => ElementType is not null;

    /// <summary>Whether this is a keyword type such as <c>string</c> or <c>int</c>.</summary>
    [JsonIgnore]
    public bool IsKeyword => !IsArray && Namespace is null && Name is not null && KeywordTypes.ContainsKey(Name);

    /// <summary>Whether this is a constructed generic type.</summary>
    [JsonIgnore]
    public bool IsGeneric => TypeArguments.Count > 0;

    #region Well-known types
    /// <summary><c>string</c></summary>
    public static CodeTypeRef String => new("string");
    /// <summary><c>bool</c></summary>
    public static CodeTypeRef Bool => new("bool");
    /// <summary><c>int</c></summary>
    public static CodeTypeRef Int => new("int");
    /// <summary><c>long</c></summary>
    public static CodeTypeRef Long => new("long");
    /// <summary><c>decimal</c></summary>
    public static CodeTypeRef Decimal => new("decimal");
    /// <summary><c>double</c></summary>
    public static CodeTypeRef Double => new("double");
    /// <summary><c>object</c></summary>
    public static CodeTypeRef Object => new("object");
    /// <summary><c>void</c></summary>
    public static CodeTypeRef Void => new("void");
    /// <summary><c>System.Guid</c></summary>
    public static CodeTypeRef Guid => new("Guid", "System");
    /// <summary><c>System.DateTime</c></summary>
    public static CodeTypeRef DateTime => new("DateTime", "System");
    /// <summary><c>System.DateOnly</c></summary>
    public static CodeTypeRef DateOnly => new("DateOnly", "System");
    /// <summary><c>System.TimeOnly</c></summary>
    public static CodeTypeRef TimeOnly => new("TimeOnly", "System");

    /// <summary><c>List&lt;<paramref name="item"/>&gt;</c></summary>
    public static CodeTypeRef ListOf(CodeTypeRef item)
        => new("List", "System.Collections.Generic", item);

    /// <summary>An array of <paramref name="element"/> with <paramref name="rank"/> dimensions.</summary>
    public static CodeTypeRef ArrayOf(CodeTypeRef element, int rank = 1)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentOutOfRangeException.ThrowIfLessThan(rank, 1);
        return new CodeTypeRef { Name = null, ElementType = element, ArrayRank = rank };
    }
    #endregion

    #region From CLR types
    /// <summary>Creates a reference to <typeparamref name="T"/>.</summary>
    public static CodeTypeRef From<T>() => From(typeof(T));

    /// <summary>
    /// Creates a reference to <paramref name="type"/>: keywords for built-in types,
    /// <see cref="Nullable"/> for <see cref="Nullable{T}"/>, arrays, and generic arguments.
    /// Reference-type nullability can't be read from a <see cref="Type"/>; set
    /// <see cref="Nullable"/> yourself.
    /// </summary>
    public static CodeTypeRef From(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.IsByRef)
            type = type.GetElementType()!;

        var underlying = System.Nullable.GetUnderlyingType(type);
        if (underlying is not null)
        {
            var nullable = From(underlying);
            nullable.Nullable = true;
            return nullable;
        }

        if (type.IsArray)
            return new CodeTypeRef { Name = null, ElementType = From(type.GetElementType()!), ArrayRank = type.GetArrayRank(), RuntimeType = type };

        if (ClrKeywords.TryGetValue(type, out var keyword))
            return new CodeTypeRef(keyword) { RuntimeType = type };

        if (type.IsGenericParameter)
            return new CodeTypeRef(type.Name);

        var reference = new CodeTypeRef(NestedName(type), type.Namespace) { RuntimeType = type };
        if (type.IsGenericType)
            reference.TypeArguments = type.GetGenericArguments().Select(From).ToList();
        return reference;
    }

    private static string NestedName(Type type)
    {
        static string WithoutArity(string name)
        {
            var tick = name.IndexOf('`');
            return tick < 0 ? name : name[..tick];
        }

        var name = WithoutArity(type.Name);
        for (var declaring = type.DeclaringType; declaring is not null; declaring = declaring.DeclaringType)
            name = $"{WithoutArity(declaring.Name)}.{name}";
        return name;
    }
    #endregion

    #region Parsing
    /// <summary>
    /// Parses a C# type, e.g. <c>Dictionary&lt;string, List&lt;int?&gt;&gt;?</c> or
    /// <c>System.Guid[]</c>. Tuples become <c>System.ValueTuple</c> (element names are dropped).
    /// </summary>
    /// <exception cref="CodeSpecException"><paramref name="text"/> is not a supported type.</exception>
    public static CodeTypeRef Parse(string text)
    {
        if (!TryParse(text, out var result, out var error))
            throw new CodeSpecException(CodeDiagnosticIds.InvalidTypeReference, $"'{text}' is not a valid type: {error}");
        return result;
    }

    /// <summary>Attempts to parse a C# type. See <see cref="Parse"/>.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out CodeTypeRef? result)
        => TryParse(text, out result, out _);

    internal static bool TryParse(string? text, [NotNullWhen(true)] out CodeTypeRef? result, out string? error)
    {
        result = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "the type name is empty";
            return false;
        }

        var syntax = SyntaxFactory.ParseTypeName(text.Trim(), consumeFullText: true);
        if (syntax.ContainsDiagnostics)
        {
            error = syntax.GetDiagnostics().First().GetMessage();
            return false;
        }

        try
        {
            result = FromSyntax(syntax);
            return true;
        }
        catch (CodeSpecException e)
        {
            error = e.Message;
            return false;
        }
    }

    internal static CodeTypeRef FromSyntax(TypeSyntax syntax)
    {
        switch (syntax)
        {
            case NullableTypeSyntax nullable:
                var inner = FromSyntax(nullable.ElementType);
                inner.Nullable = true;
                return inner;
            case ArrayTypeSyntax array:
                // C# writes the outermost dimension first: int[][,] is a 1-D array of 2-D arrays.
                var element = FromSyntax(array.ElementType);
                for (var i = array.RankSpecifiers.Count - 1; i >= 0; i--)
                    element = ArrayOf(element, array.RankSpecifiers[i].Rank);
                return element;
            case PredefinedTypeSyntax predefined:
                return new CodeTypeRef(predefined.Keyword.ValueText);
            case IdentifierNameSyntax identifier:
                return new CodeTypeRef(identifier.Identifier.ValueText);
            case GenericNameSyntax generic:
                if (generic.IsUnboundGenericName)
                    throw new CodeSpecException(CodeDiagnosticIds.InvalidTypeReference, $"'{generic}' is an unbound generic type.");
                return new CodeTypeRef(generic.Identifier.ValueText, null,
                    generic.TypeArgumentList.Arguments.Select(FromSyntax).ToArray());
            case QualifiedNameSyntax qualified:
                if (qualified.Left.DescendantNodesAndSelf().OfType<GenericNameSyntax>().Any())
                    throw new CodeSpecException(CodeDiagnosticIds.InvalidTypeReference, $"'{qualified}': types nested in generic types aren't supported.");
                var right = FromSyntax(qualified.Right);
                right.Namespace = StripGlobal(qualified.Left.ToString());
                return right;
            case AliasQualifiedNameSyntax alias when alias.Alias.Identifier.IsKind(SyntaxKind.GlobalKeyword):
                return FromSyntax(alias.Name);
            case TupleTypeSyntax tuple:
                return new CodeTypeRef("ValueTuple", "System", tuple.Elements.Select(e => FromSyntax(e.Type)).ToArray());
            default:
                throw new CodeSpecException(CodeDiagnosticIds.InvalidTypeReference, $"'{syntax}' ({syntax.Kind()}) is not a supported type.");
        }
    }

    private static string StripGlobal(string name)
        => name.StartsWith("global::", StringComparison.Ordinal) ? name["global::".Length..] : name;
    #endregion

    #region Printing
    /// <summary>The type as C#, without namespaces (<c>List&lt;string?&gt;</c>).</summary>
    public override string ToString() => ToString(qualified: false);

    /// <summary>The type as C#.</summary>
    /// <param name="qualified">Prefix namespaced types with <c>global::Namespace.</c>.</param>
    /// <exception cref="CodeSpecException">The reference is incomplete, or nests a nullable array inside an array.</exception>
    public string ToString(bool qualified)
    {
        var builder = new StringBuilder();
        Write(builder, _ => qualified);
        return builder.ToString();
    }

    /// <summary>The type as C#, qualifying each namespaced type for which <paramref name="qualify"/> returns <see langword="true"/>.</summary>
    internal string ToString(Func<CodeTypeRef, bool> qualify)
    {
        var builder = new StringBuilder();
        Write(builder, qualify);
        return builder.ToString();
    }

    /// <summary>The type as Roslyn syntax. See <see cref="ToString(bool)"/>.</summary>
    public TypeSyntax ToTypeSyntax(bool qualified = false)
        => SyntaxFactory.ParseTypeName(ToString(qualified));

    private void Write(StringBuilder builder, Func<CodeTypeRef, bool> qualify)
    {
        if (IsArray)
        {
            List<CodeTypeRef> levels = [];
            var current = this;
            for (; current.IsArray; current = current.ElementType!)
            {
                if (levels.Count > 0 && current.Nullable)
                    throw new CodeSpecException(CodeDiagnosticIds.InvalidTypeReference, "Nullable arrays nested inside arrays aren't supported.");
                if (current.ArrayRank < 1)
                    throw new CodeSpecException(CodeDiagnosticIds.InvalidTypeReference, "An array type needs an ArrayRank of at least 1.");
                levels.Add(current);
            }
            current.Write(builder, qualify);
            foreach (var level in levels)
                builder.Append('[').Append(',', level.ArrayRank - 1).Append(']');
        }
        else
        {
            if (string.IsNullOrWhiteSpace(Name))
                throw new CodeSpecException(CodeDiagnosticIds.InvalidTypeReference, "A type reference has no Name.");
            if (Namespace is not null && qualify(this))
                builder.Append("global::").Append(Namespace).Append('.');
            builder.Append(EscapeName(Name));
            if (TypeArguments.Count > 0)
            {
                builder.Append('<');
                for (var i = 0; i < TypeArguments.Count; i++)
                {
                    if (i > 0)
                        builder.Append(", ");
                    TypeArguments[i].Write(builder, qualify);
                }
                builder.Append('>');
            }
        }
        if (Nullable)
            builder.Append('?');
    }

    private static string EscapeName(string name)
    {
        if (KeywordTypes.ContainsKey(name) || name.Contains('.'))
            return name;
        return SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;
    }
    #endregion

    #region Helpers
    /// <summary>A deep copy.</summary>
    public CodeTypeRef Clone()
        => new()
        {
            Name = Name,
            Namespace = Namespace,
            TypeArguments = TypeArguments.Select(t => t.Clone()).ToList(),
            Nullable = Nullable,
            ElementType = ElementType?.Clone(),
            ArrayRank = ArrayRank,
            RuntimeType = RuntimeType
        };

    /// <summary>This reference, its type arguments and element types, recursively.</summary>
    public IEnumerable<CodeTypeRef> SelfAndDescendants()
    {
        yield return this;
        if (ElementType is not null)
            foreach (var t in ElementType.SelfAndDescendants())
                yield return t;
        foreach (var argument in TypeArguments)
            foreach (var t in argument.SelfAndDescendants())
                yield return t;
    }

    /// <summary>The CLR type for a keyword such as <c>string</c>, if <see cref="IsKeyword"/>.</summary>
    public bool TryGetKeywordType([NotNullWhen(true)] out Type? type)
    {
        type = null;
        return IsKeyword && KeywordTypes.TryGetValue(Name!, out type);
    }
    #endregion

    #region Equality
    /// <summary>Structural equality: name, namespace, nullability, array shape and type arguments.</summary>
    public bool Equals(CodeTypeRef? other)
    {
        if (other is null)
            return false;
        if (ReferenceEquals(this, other))
            return true;
        return string.Equals(Name, other.Name, StringComparison.Ordinal)
            && string.Equals(Namespace, other.Namespace, StringComparison.Ordinal)
            && Nullable == other.Nullable
            && ArrayRank == other.ArrayRank
            && Equals(ElementType, other.ElementType)
            && TypeArguments.SequenceEqual(other.TypeArguments);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is CodeTypeRef other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(Namespace, StringComparer.Ordinal);
        hash.Add(Nullable);
        hash.Add(ArrayRank);
        hash.Add(ElementType);
        foreach (var argument in TypeArguments)
            hash.Add(argument);
        return hash.ToHashCode();
    }

    /// <summary>Structural equality.</summary>
    public static bool operator ==(CodeTypeRef? left, CodeTypeRef? right)
        => left is null ? right is null : left.Equals(right);

    /// <summary>Structural inequality.</summary>
    public static bool operator !=(CodeTypeRef? left, CodeTypeRef? right) => !(left == right);
    #endregion
}
