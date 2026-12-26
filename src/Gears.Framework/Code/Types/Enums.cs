using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// How an attribute argument is written.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<CodeArgumentFormat>))]
public enum CodeArgumentFormat
{
    /// <summary>A named constructor argument: <c>name: value</c>.</summary>
    NameColon,
    /// <summary>A property or field assignment: <c>Name = value</c>.</summary>
    NameEquals,
    /// <summary>A positional constructor argument: <c>value</c>. Positional arguments are written first, by <see cref="CodeArgument.Order"/>.</summary>
    ValueLiteral
}

/// <summary>
/// How <see cref="CodeArgument.Value"/> is interpreted.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<CodeArgumentKind>))]
public enum CodeArgumentKind
{
    /// <summary>A literal of <see cref="CodeArgument.Type"/>: a string (the default), char, bool or number.</summary>
    Literal,
    /// <summary>An enum member: <see cref="CodeArgument.Type"/> is the enum and <see cref="CodeArgument.Value"/> the member name. Flags combine with <c>|</c> or <c>,</c>.</summary>
    Enum,
    /// <summary><c>typeof(Value)</c>, where <see cref="CodeArgument.Value"/> is a type name.</summary>
    TypeOf,
    /// <summary><c>nameof(Value)</c>.</summary>
    NameOf,
    /// <summary>A C# expression written verbatim. It must be a compile-time constant.</summary>
    Expression,
    /// <summary><c>null</c>.</summary>
    Null,
    /// <summary>An array of <see cref="CodeArgument.Items"/>, with <see cref="CodeArgument.Type"/> as the element type.</summary>
    Array
}

/// <summary>
/// The constructor a <see cref="CodeConstructorInitializer"/> calls.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<CodeConstructorInitializerKind>))]
public enum CodeConstructorInitializerKind
{
    /// <summary><c>: base(...)</c>.</summary>
    Base,
    /// <summary><c>: this(...)</c>.</summary>
    This
}

/// <summary>
/// The modifier on a method or constructor parameter.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<CodeParameterModifier>))]
public enum CodeParameterModifier
{
    /// <summary>Passed by value.</summary>
    None,
    /// <summary><c>ref</c>.</summary>
    Ref,
    /// <summary><c>out</c>.</summary>
    Out,
    /// <summary><c>in</c>.</summary>
    In,
    /// <summary><c>params</c>.</summary>
    Params
}

/// <summary>
/// Modifiers on a generated class.
/// </summary>
[Flags]
[JsonConverter(typeof(JsonStringEnumConverter<CodeClassModifiers>))]
public enum CodeClassModifiers
{
    /// <summary>No modifiers.</summary>
    None = 0,
    /// <summary><c>partial</c>: developers extend the class in their own file. Required for partial methods.</summary>
    Partial = 1,
    /// <summary><c>abstract</c>.</summary>
    Abstract = 2,
    /// <summary><c>sealed</c>.</summary>
    Sealed = 4,
    /// <summary><c>static</c>.</summary>
    Static = 8
}

/// <summary>
/// The accessors of a generated property.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<CodePropertyAccessors>))]
public enum CodePropertyAccessors
{
    /// <summary><c>{ get; set; }</c></summary>
    GetSet,
    /// <summary><c>{ get; init; }</c></summary>
    GetInit,
    /// <summary><c>{ get; }</c></summary>
    GetOnly
}

public enum CodeTaskStatus : long
{
    Success = 0,
    Failure = 16,
    Faulted = 32,
    Cancelled = 8,
    NotStarted = -8,
    InProgress = -16
}
