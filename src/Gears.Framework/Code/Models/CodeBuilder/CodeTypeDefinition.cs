using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// Base for types the spec declares: classes, interfaces and enums.
/// </summary>
public abstract class CodeTypeDefinition : CodeBase, ICodeTypeDefinition
{
    /// <summary>The type name. Converted to a PascalCase identifier when generated.</summary>
    [JsonPropertyOrder(-10)]
    public string Name { get; set; } = string.Empty;

    /// <summary>The type's namespace. <see langword="null"/> uses the assembly's root namespace.</summary>
    [JsonPropertyOrder(-9)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Namespace { get; set; }

    /// <summary>The namespace the type is generated in: <see cref="Namespace"/>, else the assembly's root namespace.</summary>
    /// <exception cref="CodeSpecException">Neither is available.</exception>
    public string GetNamespace()
        => Namespace
            ?? Assembly?.GetRootNamespace()
            ?? throw new CodeSpecException($"Type '{Name}' has no Namespace and isn't linked to an assembly.");

    /// <summary>The generated identifier for <see cref="Name"/>.</summary>
    public string GetPascalName() => CodeIdentifier.ToPascalIdentifier(Name);

    /// <summary>A reference to this type, for use as a base type, property type or type argument.</summary>
    public CodeTypeRef ToTypeRef() => new(GetPascalName(), Namespace ?? Assembly?.GetRootNamespace());
}

/// <summary>
/// Base for classes and interfaces: types with properties and base interfaces.
/// </summary>
public abstract class CodeStructuredType : CodeTypeDefinition, ICodeStructuredType
{
    /// <summary>The interfaces the type implements (classes) or extends (interfaces).</summary>
    [JsonPropertyOrder(-5)]
    public List<CodeTypeRef> BaseInterfaces { get; set; } = [];

    /// <summary>The type's properties.</summary>
    [JsonPropertyOrder(0)]
    public List<CodeProperty> Properties { get; set; } = [];

    IEnumerable<CodeTypeRef> ICodeStructuredType.BaseInterfaces => BaseInterfaces;
    IEnumerable<ICodeProperty> ICodeStructuredType.Properties => Properties;

    /// <summary>Adds a base interface by C# name, e.g. <c>IPerson</c> or <c>IRepository&lt;Person&gt;</c>.</summary>
    /// <exception cref="CodeSpecException"><paramref name="interfaceName"/> is not a valid type.</exception>
    public void AddBaseInterface(string interfaceName)
        => AddBaseInterface(CodeTypeRef.Parse(interfaceName));

    /// <summary>Adds a base interface.</summary>
    public void AddBaseInterface(CodeTypeRef interfaceType)
    {
        ArgumentNullException.ThrowIfNull(interfaceType);
        if (!BaseInterfaces.Contains(interfaceType))
            BaseInterfaces.Add(interfaceType.Clone());
    }

    /// <summary>Adds <typeparamref name="T"/> (e.g. a domain interface) as a base interface.</summary>
    /// <exception cref="ArgumentException"><typeparamref name="T"/> is not an interface.</exception>
    public void AddBaseInterface<T>()
    {
        if (!typeof(T).IsInterface)
            throw new ArgumentException($"{typeof(T).Name} is not an interface.", nameof(T));
        AddBaseInterface(CodeTypeRef.From<T>());
    }
}

/// <summary>A type declared by the spec.</summary>
public interface ICodeTypeDefinition : ICodeBase
{
    /// <summary>The type name.</summary>
    string Name { get; }

    /// <summary>The type's namespace, if set explicitly.</summary>
    string? Namespace { get; }
}

/// <summary>A class or interface declared by the spec.</summary>
public interface ICodeStructuredType : ICodeTypeDefinition
{
    /// <summary>The interfaces the type implements or extends.</summary>
    IEnumerable<CodeTypeRef> BaseInterfaces { get; }

    /// <summary>The type's properties.</summary>
    IEnumerable<ICodeProperty> Properties { get; }
}
