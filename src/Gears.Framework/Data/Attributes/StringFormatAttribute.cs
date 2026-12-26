namespace Gears.Data.Types.Attributes;

/// <summary>
/// Associates a composite format string (e.g. <c>"{0:N}"</c>) with a member, typically an enum value.
/// </summary>
[AttributeUsage(AttributeTargets.All, Inherited = false)]
public class StringFormatAttribute : Attribute
{
    private readonly string _format;

    /// <summary>
    /// Initializes a new instance of the <see cref="StringFormatAttribute"/> class.
    /// </summary>
    /// <param name="format">The composite format string.</param>
    public StringFormatAttribute(string format = "{0}")
    {
        _format = format;
    }

    /// <summary>
    /// The composite format string.
    /// </summary>
    public string Format => _format;
}
