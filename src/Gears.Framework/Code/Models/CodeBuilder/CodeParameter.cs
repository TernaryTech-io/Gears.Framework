using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// A method or constructor parameter.
/// </summary>
public class CodeParameter : CodeTypeBase, ICodeParameter
{
    /// <summary>The parameter name. Converted to a camelCase identifier when generated.</summary>
    [JsonPropertyOrder(-10)]
    public string Name { get; set; } = string.Empty;

    /// <summary>The position in the parameter list. Parameters are generated sorted by it.</summary>
    [JsonPropertyOrder(-9)]
    public long Order { get; set; }

    /// <summary>The <c>ref</c>/<c>out</c>/<c>in</c>/<c>params</c> modifier.</summary>
    [JsonPropertyOrder(11)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CodeParameterModifier Modifier { get; set; } = CodeParameterModifier.None;

    /// <summary>A C# constant expression used as the default value, making the parameter optional.</summary>
    [JsonPropertyOrder(12)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DefaultValue { get; set; }

    /// <summary>Creates and configures a parameter.</summary>
    public static CodeParameter Create(Action<CodeParameter> action)
    {
        var p = new CodeParameter();
        action(p);
        return p;
    }

    /// <summary>Creates a parameter of type <typeparamref name="T"/>.</summary>
    public static CodeParameter Create<T>(string? name = null)
    {
        var p = new CodeParameter { Name = name ?? string.Empty };
        p.SetType<T>();
        return p;
    }
}

/// <summary>A parameter declared by the spec.</summary>
public interface ICodeParameter : ICodeTypeBase
{
    /// <summary>The parameter name.</summary>
    string Name { get; }

    /// <summary>The position in the parameter list.</summary>
    long Order { get; }

    /// <summary>The parameter modifier.</summary>
    CodeParameterModifier Modifier { get; }

    /// <summary>The default value expression, if any.</summary>
    string? DefaultValue { get; }
}
