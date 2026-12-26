using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// Base for spec elements that carry attributes and documentation.
/// </summary>
public abstract class CodeBase : ICodeBase
{
    /// <summary>
    /// The assembly this element belongs to. Not serialized: set by the fluent <c>Has*</c>
    /// methods and by <see cref="CodeAssembly.Link"/> after loading a spec.
    /// </summary>
    [JsonIgnore]
    public CodeAssembly? Assembly { get; set; }

    /// <summary>Text for the element's XML <c>&lt;summary&gt;</c> doc comment.</summary>
    [JsonPropertyOrder(80)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }

    /// <summary>The attributes applied to the element.</summary>
    [JsonPropertyOrder(90)]
    public List<CodeAttribute> Attributes { get; set; } = [];

    ICodeAssembly? ICodeBase.Assembly => Assembly;
    IEnumerable<ICodeAttribute> ICodeEntity.Attributes => Attributes;
}

/// <summary>
/// Base for members that have a type: properties and parameters.
/// </summary>
public abstract class CodeTypeBase : CodeBase, ICodeTypeBase
{
    private CodeTypeRef _type = CodeTypeRef.Object;

    /// <summary>The member's type.</summary>
    [JsonPropertyOrder(10)]
    public CodeTypeRef Type
    {
        get => _type;
        set => _type = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Shortcut for <c>Type.Nullable</c>.</summary>
    [JsonIgnore]
    public bool Nullable
    {
        get => Type.Nullable;
        set => Type.Nullable = value;
    }

    /// <summary>Sets <see cref="Type"/> to <typeparamref name="T"/>. See <see cref="SetType(CodeTypeRef)"/>.</summary>
    public void SetType<T>() => SetType(CodeTypeRef.From<T>());

    /// <summary>Sets <see cref="Type"/> by parsing a C# type such as <c>List&lt;string&gt;</c>. See <see cref="SetType(CodeTypeRef)"/>.</summary>
    /// <exception cref="CodeSpecException"><paramref name="typeName"/> is not a valid type.</exception>
    public void SetType(string typeName) => SetType(CodeTypeRef.Parse(typeName));

    /// <summary>
    /// Sets <see cref="Type"/> to a copy of <paramref name="type"/>. If the member was already
    /// marked nullable, it stays nullable, so <c>.Nullable().WithType&lt;string&gt;()</c> gives
    /// <c>string?</c>.
    /// </summary>
    public void SetType(CodeTypeRef type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var wasNullable = Type.Nullable;
        Type = type.Clone();
        if (wasNullable)
            Type.Nullable = true;
    }
}

/// <summary>A spec element with a type.</summary>
public interface ICodeTypeBase : ICodeBase
{
    /// <summary>The element's type.</summary>
    CodeTypeRef Type { get; }
}

/// <summary>A spec element that belongs to an assembly.</summary>
public interface ICodeBase : ICodeEntity
{
    /// <summary>The owning assembly, once linked.</summary>
    ICodeAssembly? Assembly { get; }

    /// <summary>Text for the XML doc comment.</summary>
    string? Description { get; }
}

/// <summary>A spec element that carries attributes.</summary>
public interface ICodeEntity
{
    /// <summary>The attributes applied to the element.</summary>
    IEnumerable<ICodeAttribute> Attributes { get; }
}
