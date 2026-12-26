using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// An attribute applied to a spec element, e.g. <c>[Column("first_name")]</c>.
/// </summary>
public class CodeAttribute : ICodeAttribute
{
    private CodeTypeRef _type = new("Attribute", "System");

    /// <summary>The attribute class, e.g. <c>ColumnAttribute</c>. The <c>Attribute</c> suffix is dropped when generated.</summary>
    [JsonPropertyOrder(0)]
    public CodeTypeRef Type
    {
        get => _type;
        set => _type = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The arguments. Positional ones are generated first, then named ones, each by <see cref="CodeArgument.Order"/>.</summary>
    [JsonPropertyOrder(1)]
    public List<CodeArgument> Arguments { get; set; } = [];

    IEnumerable<ICodeArgument> ICodeAttribute.Arguments => Arguments;

    /// <summary>Sets <see cref="Type"/> to <typeparamref name="T"/>.</summary>
    public void SetType<T>() where T : Attribute => Type = CodeTypeRef.From<T>();

    /// <summary>Sets <see cref="Type"/> by C# name, e.g. <c>ColumnAttribute</c> or <c>Column</c>.</summary>
    /// <exception cref="CodeSpecException"><paramref name="typeName"/> is not a valid type.</exception>
    public void SetType(string typeName) => Type = CodeTypeRef.Parse(typeName);

    /// <summary>Creates an attribute of type <typeparamref name="T"/>.</summary>
    public static CodeAttribute Create<T>() where T : Attribute
        => Create(att => att.SetType<T>());

    /// <summary>Creates an attribute by C# type name.</summary>
    public static CodeAttribute Create(string typeName)
        => Create(att => att.SetType(typeName));

    /// <summary>Creates and configures an attribute.</summary>
    public static CodeAttribute Create(Action<CodeAttribute> action)
    {
        var att = new CodeAttribute();
        action(att);
        return att;
    }
}

/// <summary>An attribute declared by the spec.</summary>
public interface ICodeAttribute
{
    /// <summary>The attribute class.</summary>
    CodeTypeRef Type { get; }

    /// <summary>The arguments.</summary>
    IEnumerable<ICodeArgument> Arguments { get; }
}
