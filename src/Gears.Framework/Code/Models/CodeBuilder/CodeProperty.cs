using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// A property of a class or interface.
/// </summary>
public class CodeProperty : CodeTypeBase, ICodeProperty
{
    /// <summary>The property name. Converted to a PascalCase identifier when generated (<c>first_name</c> → <c>FirstName</c>).</summary>
    [JsonPropertyOrder(-10)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The name in the source the property came from (a CSV header, a column name).
    /// <see langword="null"/> means <see cref="Name"/>. When it differs from the generated
    /// identifier and <see cref="CodeAssembly.SourceNameAttribute"/> is set, that attribute is
    /// added with the source name as its argument.
    /// </summary>
    [JsonPropertyOrder(-9)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceName { get; set; }

    /// <summary>Whether the property is <c>required</c>. Ignored on interfaces.</summary>
    [JsonPropertyOrder(11)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Required { get; set; }

    /// <summary>
    /// A C# expression used as the property initializer, e.g. <c>"\"n/a\""</c>, <c>0</c> or
    /// <c>new()</c>. Ignored on interfaces.
    /// </summary>
    [JsonPropertyOrder(12)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DefaultValue { get; set; }

    /// <summary>The accessors. Defaults to <see cref="CodePropertyAccessors.GetSet"/>.</summary>
    [JsonPropertyOrder(13)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CodePropertyAccessors Accessors { get; set; } = CodePropertyAccessors.GetSet;

    /// <summary>The class or interface that declares the property. Not serialized; see <see cref="CodeAssembly.Link"/>.</summary>
    [JsonIgnore]
    public CodeStructuredType? DeclaringType { get; set; }

    ICodeStructuredType? ICodeProperty.DeclaringType => DeclaringType;

    /// <summary>Creates a property named <paramref name="name"/> of type <typeparamref name="T"/>.</summary>
    public static CodeProperty Create<T>(string name, CodeStructuredType? declaringType = null)
        => Create(prop =>
        {
            prop.Name = name;
            prop.SetType<T>();
            if (declaringType != null)
            {
                prop.DeclaringType = declaringType;
                prop.Assembly = declaringType.Assembly;
            }
        });

    /// <summary>Creates a property of type <typeparamref name="T"/> with an initializer.</summary>
    public static CodeProperty Create<T>(string name, bool required, string? defaultValue)
        => Create(prop =>
        {
            prop.Name = name;
            prop.Required = required;
            prop.SetType<T>();
            prop.DefaultValue = defaultValue;
        });

    /// <summary>Creates and configures a property.</summary>
    public static CodeProperty Create(Action<CodeProperty> action)
    {
        var prop = new CodeProperty();
        action(prop);
        return prop;
    }
}

/// <summary>A property declared by the spec.</summary>
public interface ICodeProperty : ICodeTypeBase
{
    /// <summary>The property name.</summary>
    string Name { get; }

    /// <summary>The original source name, if it differs from the identifier.</summary>
    string? SourceName { get; }

    /// <summary>The declaring class or interface, once linked.</summary>
    ICodeStructuredType? DeclaringType { get; }

    /// <summary>Whether the property is <c>required</c>.</summary>
    bool Required { get; }

    /// <summary>The initializer expression, if any.</summary>
    string? DefaultValue { get; }

    /// <summary>The accessors.</summary>
    CodePropertyAccessors Accessors { get; }
}
