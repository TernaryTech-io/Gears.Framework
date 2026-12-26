using System.Globalization;

namespace Gears.Data.Conversion.Providers;

/// <summary>
/// Converts loosely typed values (such as strings read from files) to strongly typed values.
/// Conversion methods return <see langword="null"/> on failure and record the reason in
/// <see cref="Exception"/>; <c>Parse</c> methods throw it instead.
/// </summary>
public interface IDataTypeConversionProvider
{
    /// <summary>
    /// The exception from the most recent failed conversion, if any.
    /// </summary>
    ConversionException? Exception { get; }

    /// <summary>
    /// Optional formatter helps understand and translate incoming values before being converted to the outgoing data type.
    /// <br/>See Microsoft's Documentation <a href="https://learn.microsoft.com/en-us/dotnet/api/system.iformatprovider"></a>
    /// </summary>
    IFormatProvider? OptionalFormatProvider { get; }

    /// <summary>
    /// Used specifically for ToString(value) operations to help correctly format the output string.
    /// <br/>See Microsoft's Documentation <a href="https://learn.microsoft.com/en-us/dotnet/standard/base-types/formatting-types"></a>
    /// </summary>
    string? ToStringFormat { get; }

    /// <summary>
    /// Used with DateTime, DateOnly and TimeOnly for TryParseExact.
    /// </summary>
    string[] DateFormatStrings { get; }

    /// <summary>
    /// The default number styles used when parsing numbers.
    /// </summary>
    NumberStyles NumberStyles { get; }

    /// <summary>
    /// The default date/time styles used when parsing dates and times.
    /// </summary>
    DateTimeStyles DateTimeStyles { get; }

    /// <summary>Attempts to convert <paramref name="value"/> to <see cref="object"/> (i.e. passes it through).</summary>
    bool TryParse(object? value, out object? result);

    /// <summary>Attempts to convert <paramref name="value"/> to <typeparamref name="TOut"/>.</summary>
    /// <typeparam name="TOut">The type to convert to.</typeparam>
    /// <param name="value">The value to convert.</param>
    /// <param name="result">The converted value, or <see langword="default"/> on failure.</param>
    /// <returns><see langword="true"/> if the value was converted.</returns>
    bool TryParse<TOut>(object? value, out TOut? result);

    /// <summary>Attempts to convert <paramref name="value"/> to <paramref name="outputType"/>.</summary>
    /// <param name="value">The value to convert.</param>
    /// <param name="outputType">The type to convert to. Nullable types convert to their underlying type.</param>
    /// <param name="result">The converted value, or <see langword="null"/> on failure.</param>
    /// <returns><see langword="true"/> if the value was converted.</returns>
    bool TryParse(object? value, Type outputType, out object? result);

    /// <summary>Converts <paramref name="value"/> to <see cref="object"/> (i.e. passes it through).</summary>
    /// <exception cref="ConversionException">The value could not be converted.</exception>
    object? Parse(object? value);

    /// <summary>Converts <paramref name="value"/> to <paramref name="outputType"/>.</summary>
    /// <exception cref="ConversionException">The value could not be converted.</exception>
    object? Parse(object? value, Type outputType);

    /// <summary>Converts <paramref name="value"/> to <typeparamref name="TOut"/>.</summary>
    /// <exception cref="ConversionException">The value could not be converted.</exception>
    TOut? Parse<TOut>(object? value);

    /// <summary>Formats <paramref name="value"/> as a string.</summary>
    /// <param name="value">The value to format.</param>
    /// <param name="toStringFormat">A composite format string (e.g. <c>"{0:C2}"</c>); defaults to <see cref="ToStringFormat"/>, then a format suited to the value's type.</param>
    string? ToString(object? value, string? toStringFormat = null);

    /// <summary>Converts <paramref name="value"/> to a <see cref="decimal"/>.</summary>
    /// <param name="value">The value to convert.</param>
    /// <param name="formatProvider">Culture-specific formatting; defaults to <see cref="OptionalFormatProvider"/>, then the current culture.</param>
    /// <param name="numberStyles">Allowed number styles; defaults to <see cref="NumberStyles"/>.</param>
    decimal? ToDecimal(object? value, IFormatProvider? formatProvider = null, NumberStyles? numberStyles = NumberStyles.None);

    /// <summary>Converts <paramref name="value"/> to a <see cref="double"/>.</summary>
    /// <inheritdoc cref="ToDecimal(object?, IFormatProvider?, NumberStyles?)"/>
    double? ToDouble(object? value, IFormatProvider? formatProvider = null, NumberStyles? numberStyles = NumberStyles.None);

    /// <summary>Converts <paramref name="value"/> to a <see cref="long"/>.</summary>
    /// <inheritdoc cref="ToDecimal(object?, IFormatProvider?, NumberStyles?)"/>
    long? ToLong(object? value, IFormatProvider? formatProvider = null, NumberStyles? numberStyles = NumberStyles.None);

    /// <summary>Converts <paramref name="value"/> to an <see cref="int"/>.</summary>
    /// <inheritdoc cref="ToDecimal(object?, IFormatProvider?, NumberStyles?)"/>
    int? ToInt(object? value, IFormatProvider? formatProvider = null, NumberStyles? numberStyles = NumberStyles.None);

    /// <summary>Converts <paramref name="value"/> to a <see cref="float"/>.</summary>
    /// <inheritdoc cref="ToDecimal(object?, IFormatProvider?, NumberStyles?)"/>
    float? ToFloat(object? value, IFormatProvider? formatProvider = null, NumberStyles? numberStyles = NumberStyles.None);

    /// <summary>Converts <paramref name="value"/> (a name or number) to enum <typeparamref name="TEnum"/>.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="value">The value to convert.</param>
    /// <param name="ignoreCase">Ignore case when matching names.</param>
    TEnum? ToEnum<TEnum>(object? value, bool ignoreCase)
        where TEnum : struct;

    /// <summary>Converts <paramref name="value"/> (a name or number) to the enum type <paramref name="enumType"/>.</summary>
    /// <param name="value">The value to convert.</param>
    /// <param name="enumType">The enum type.</param>
    /// <param name="ignoreCase">Ignore case when matching names.</param>
    object? ToEnum(object? value, Type enumType, bool ignoreCase);

    /// <summary>Converts <paramref name="value"/> to a <see cref="DateOnly"/>.</summary>
    /// <param name="value">The value to convert.</param>
    /// <param name="formatProvider">Culture-specific formatting; defaults to <see cref="OptionalFormatProvider"/>, then the current culture.</param>
    /// <param name="dateTimeStyles">Allowed date styles; defaults to <see cref="DateTimeStyles"/>.</param>
    /// <param name="parseExactFormat">An exact format to try in addition to <see cref="DateFormatStrings"/>.</param>
    DateOnly? ToDateOnly(object? value, IFormatProvider? formatProvider = null,
        DateTimeStyles? dateTimeStyles = DateTimeStyles.None, string? parseExactFormat = null);

    /// <summary>Converts <paramref name="value"/> to a <see cref="DateTime"/>.</summary>
    /// <inheritdoc cref="ToDateOnly(object?, IFormatProvider?, DateTimeStyles?, string?)"/>
    DateTime? ToDateTime(object? value, IFormatProvider? formatProvider = null,
        DateTimeStyles? dateTimeStyles = DateTimeStyles.None, string? parseExactFormat = null);

    /// <inheritdoc cref="ToString(object?, string?)"/>
    string? ToString(object? value);

    /// <inheritdoc cref="ToDecimal(object?, IFormatProvider?, NumberStyles?)"/>
    decimal? ToDecimal(object? value);

    /// <inheritdoc cref="ToDouble(object?, IFormatProvider?, NumberStyles?)"/>
    double? ToDouble(object? value);

    /// <inheritdoc cref="ToLong(object?, IFormatProvider?, NumberStyles?)"/>
    long? ToLong(object? value);

    /// <inheritdoc cref="ToInt(object?, IFormatProvider?, NumberStyles?)"/>
    int? ToInt(object? value);

    /// <inheritdoc cref="ToFloat(object?, IFormatProvider?, NumberStyles?)"/>
    float? ToFloat(object? value);

    /// <summary>Converts <paramref name="value"/> (a name or number) to enum <typeparamref name="TEnum"/>, ignoring case.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="value">The value to convert.</param>
    TEnum? ToEnum<TEnum>(object? value)
        where TEnum : struct;

    /// <summary>Converts <paramref name="value"/> (a name or number) to the enum type <paramref name="enumType"/>, ignoring case.</summary>
    /// <param name="value">The value to convert.</param>
    /// <param name="enumType">The enum type.</param>
    object? ToEnum(object? value, Type enumType);

    /// <inheritdoc cref="ToDateOnly(object?, IFormatProvider?, DateTimeStyles?, string?)"/>
    DateOnly? ToDateOnly(object? value);

    /// <inheritdoc cref="ToDateTime(object?, IFormatProvider?, DateTimeStyles?, string?)"/>
    DateTime? ToDateTime(object? value);

    /// <summary>Converts <paramref name="value"/> to a <see cref="Guid"/>.</summary>
    Guid? ToGuid(object? value);

    /// <summary>Converts <paramref name="value"/> to a <see cref="bool"/>.</summary>
    bool? ToBool(object? value);
}
