using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// A generated enum, e.g. the options of a pick list in the app builder.
/// </summary>
public class CodeEnum : CodeTypeDefinition, ICodeEnum
{
    /// <summary>The underlying integral type (<c>long</c>, <c>byte</c>, ...). <see langword="null"/> for <c>int</c>.</summary>
    [JsonPropertyOrder(-5)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeTypeRef? UnderlyingType { get; set; }

    /// <summary>Whether the enum is a bit field, generated with <c>[Flags]</c>.</summary>
    [JsonPropertyOrder(-4)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Flags { get; set; }

    /// <summary>The enum members, in declaration order.</summary>
    [JsonPropertyOrder(0)]
    public List<CodeEnumMember> Members { get; set; } = [];

    CodeTypeRef? ICodeEnum.UnderlyingType => UnderlyingType;
    IEnumerable<ICodeEnumMember> ICodeEnum.Members => Members;

    /// <summary>Creates an enum named <paramref name="name"/>.</summary>
    public static CodeEnum Create(string name) => Create(e => e.Name = name);

    /// <summary>Creates and configures an enum.</summary>
    public static CodeEnum Create(Action<CodeEnum> action)
    {
        var codeEnum = new CodeEnum();
        action(codeEnum);
        return codeEnum;
    }
}

/// <summary>
/// A member of a <see cref="CodeEnum"/>.
/// </summary>
public class CodeEnumMember : CodeBase, ICodeEnumMember
{
    /// <summary>The member name. Converted to a PascalCase identifier when generated.</summary>
    [JsonPropertyOrder(-10)]
    public string Name { get; set; } = string.Empty;

    /// <summary>The explicit value. <see langword="null"/> lets the compiler number it.</summary>
    [JsonPropertyOrder(-9)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Value { get; set; }
}

/// <summary>An enum declared by the spec.</summary>
public interface ICodeEnum : ICodeTypeDefinition
{
    /// <summary>The underlying type, if not <c>int</c>.</summary>
    CodeTypeRef? UnderlyingType { get; }

    /// <summary>Whether the enum is a bit field.</summary>
    bool Flags { get; }

    /// <summary>The members.</summary>
    IEnumerable<ICodeEnumMember> Members { get; }
}

/// <summary>An enum member.</summary>
public interface ICodeEnumMember : ICodeBase
{
    /// <summary>The member name.</summary>
    string Name { get; }

    /// <summary>The explicit value, if any.</summary>
    long? Value { get; }
}
