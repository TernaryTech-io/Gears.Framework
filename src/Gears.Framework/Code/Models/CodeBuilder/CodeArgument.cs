using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// An attribute argument. <see cref="Kind"/> says how <see cref="Value"/> is written, so values
/// are never guessed from their text:
/// <list type="bullet">
/// <item><c>Literal</c>: <c>"id"</c>, <c>'x'</c>, <c>true</c>, <c>42</c>, by <see cref="Type"/> (default <c>string</c>).</item>
/// <item><c>Enum</c>: <c>RelationType.OneToMany</c>; <see cref="Type"/> is the enum.</item>
/// <item><c>TypeOf</c>/<c>NameOf</c>: <c>typeof(Value)</c>/<c>nameof(Value)</c>.</item>
/// <item><c>Expression</c>: <see cref="Value"/> verbatim. <c>Null</c>: <c>null</c>.</item>
/// <item><c>Array</c>: <c>new T[] { Items... }</c> with <see cref="Type"/> as <c>T</c>.</item>
/// </list>
/// </summary>
public class CodeArgument : ICodeArgument
{
    /// <summary>Positional, <c>name:</c> or <c>Name =</c>.</summary>
    [JsonPropertyOrder(0)]
    public CodeArgumentFormat ArgumentFormat { get; set; } = CodeArgumentFormat.ValueLiteral;

    /// <summary>How <see cref="Value"/> is interpreted.</summary>
    [JsonPropertyOrder(1)]
    public CodeArgumentKind Kind { get; set; } = CodeArgumentKind.Literal;

    /// <summary>
    /// The parameter or property name, used verbatim, so it must match the attribute's member
    /// (<c>Name</c>, <c>Order</c>). Required for named formats; ignored for positional ones.
    /// </summary>
    [JsonPropertyOrder(2)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    /// <summary>The position among arguments of the same format.</summary>
    [JsonPropertyOrder(3)]
    public long Order { get; set; }

    /// <summary>The value, as text. See <see cref="Kind"/>.</summary>
    [JsonPropertyOrder(4)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; set; }

    /// <summary>The literal's type, the enum type, or the array element type. <see langword="null"/> means <c>string</c> for literals.</summary>
    [JsonPropertyOrder(5)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeTypeRef? Type { get; set; }

    /// <summary>The elements of an <see cref="CodeArgumentKind.Array"/> argument.</summary>
    [JsonPropertyOrder(6)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CodeArgument>? Items { get; set; }

    IEnumerable<ICodeArgument> ICodeArgument.Items => Items ?? [];

    /// <summary>Sets <see cref="Type"/> to <typeparamref name="T"/>.</summary>
    public void SetType<T>() => Type = CodeTypeRef.From<T>();

    /// <summary>Creates an argument of type <typeparamref name="T"/>.</summary>
    public static CodeArgument Create<T>()
        => Create(arg => arg.SetType<T>());

    /// <summary>Creates a literal argument of type <typeparamref name="T"/>.</summary>
    public static CodeArgument Create<T>(string value)
        => Create(arg =>
        {
            arg.Value = value;
            arg.SetType<T>();
        });

    /// <summary>Creates and configures an argument.</summary>
    public static CodeArgument Create(Action<CodeArgument> action)
    {
        var arg = new CodeArgument();
        action(arg);
        return arg;
    }

    /// <summary>Creates a literal argument of type <typeparamref name="T"/> at a position.</summary>
    public static CodeArgument Create<T>(long order, string value, CodeArgumentFormat format = CodeArgumentFormat.ValueLiteral)
        => new()
        {
            Type = CodeTypeRef.From<T>(),
            Order = order,
            ArgumentFormat = format,
            Value = value
        };
}

/// <summary>An attribute argument declared by the spec.</summary>
public interface ICodeArgument
{
    /// <summary>Positional or named.</summary>
    CodeArgumentFormat ArgumentFormat { get; }

    /// <summary>How the value is interpreted.</summary>
    CodeArgumentKind Kind { get; }

    /// <summary>The parameter or property name, for named arguments.</summary>
    string? Name { get; }

    /// <summary>The position among arguments of the same format.</summary>
    long Order { get; }

    /// <summary>The value as text.</summary>
    string? Value { get; }

    /// <summary>The value's type.</summary>
    CodeTypeRef? Type { get; }

    /// <summary>Array elements.</summary>
    IEnumerable<ICodeArgument> Items { get; }
}
