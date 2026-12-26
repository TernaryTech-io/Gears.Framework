using System.Globalization;
using Gears.Data.Conversion.Providers;

namespace Gears.Data.Conversion;

/// <summary>
/// Specify a standard or custom implementation of a <see cref="IDataTypeConversionProvider"/> to enable
/// advanced conversion of datatypes to other formats.
/// </summary>
public class ConversionProviderAttribute : Attribute
{
    private Type? _conversionProviderType;

    /// <summary>
    /// Optional IFormatProvider to provide cultural context for converting to and from strings.
    /// </summary>
    public IFormatProvider? FormatProvider { get; set; }

    /// <summary>
    /// Optional format string used for specific formatting to string, used with
    /// <see cref="DataTypeConversionProvider.ToString(object?, string?)"/>.
    /// </summary>
    public string? FormatString { get; set; }

    /// <summary>
    /// Optional number styles for when converting strings to int, long, decimal, and double formats.
    /// Example: <see cref="DataTypeConversionProvider.ToInt(object?)"/>.
    /// Also: <seealso cref="DataTypeConversionProvider.ToDecimal(object?)"/>.
    /// </summary>
    public NumberStyles NumberStyles { get; set; } = NumberStyles.None;

    /// <summary>
    /// Optional DateTimeStyles for converting strings to DateTime, DateOnly.
    /// <see cref="DataTypeConversionProvider.ToDateTime(object?)"/> and <seealso cref="DataTypeConversionProvider.ToDateOnly(object?)"/>.
    /// </summary>
    public DateTimeStyles DateTimeStyles { get; set; } = DateTimeStyles.None;

    /// <summary>
    /// Optional exact date format strings for converting strings to DateTime, DateOnly and TimeOnly
    /// (see <see cref="DateTime.TryParseExact(string?, string?[], IFormatProvider?, DateTimeStyles, out DateTime)"/>).
    /// </summary>
    public string[]? DateFormatStrings { get; set; }

    /// <summary>
    /// A standard or custom implementation of <see cref="IDataTypeConversionProvider"/> which
    /// provides advanced conversion abilities. Defaults to <see cref="DataTypeConversionProvider"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
    public Type ConversionProviderType
    {
        get => _conversionProviderType ?? typeof(DataTypeConversionProvider);
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _conversionProviderType = value;
        }
    }

    /// <summary>
    /// Creates the assigned conversion provider, passing it this attribute's format settings when
    /// it has a (format string, format provider, number styles, date styles, date formats)
    /// constructor, or a default <see cref="DataTypeConversionProvider"/> when none is assigned.
    /// Providers with fixed formats, such as <see cref="PercentDataTypeConverter"/>, only need a
    /// parameterless constructor.
    /// </summary>
    /// <returns>The conversion provider.</returns>
    public IDataTypeConversionProvider GetConversionProvider()
    {
        if (_conversionProviderType == null)
            return new DataTypeConversionProvider();
        var formatted = _conversionProviderType.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 5);
        var provider = formatted != null
            ? formatted.Invoke([FormatString, FormatProvider, NumberStyles, DateTimeStyles, DateFormatStrings])
            : Activator.CreateInstance(_conversionProviderType);
        return (IDataTypeConversionProvider?)provider ?? new DataTypeConversionProvider();
    }
}
