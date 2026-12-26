using System.Globalization;

namespace Gears.Data.Conversion.Providers;

public partial class DataTypeConversionProvider : IDataTypeConversionProvider
{
    /// <summary>Converts <paramref name="value"/> to a <see cref="TimeOnly"/>.</summary>
    /// <param name="value">The value to convert.</param>
    public virtual TimeOnly? ToTimeOnly(object? value)
        => ToTimeOnly(value, null, null, null);

    /// <summary>Converts <paramref name="value"/> to a <see cref="TimeOnly"/>.</summary>
    /// <param name="value">The value to convert.</param>
    /// <param name="formatProvider">Culture-specific formatting; defaults to <see cref="OptionalFormatProvider"/>, then the current culture.</param>
    /// <param name="dateTimeStyles">Allowed date styles; defaults to <see cref="DateTimeStyles"/>.</param>
    /// <param name="parseExactFormat">An exact format to try in addition to <see cref="DateFormatStrings"/>.</param>
    /// <remarks>
    /// <see cref="DateTime"/> values and <see cref="long"/> tick counts are converted directly;
    /// other values are parsed using the exact formats first, then a general parse.
    /// </remarks>
    public virtual TimeOnly? ToTimeOnly(object? value, IFormatProvider? formatProvider = null,
        DateTimeStyles? dateTimeStyles = null, string? parseExactFormat = null)
    {
        try
        {
            if (value == null)
                return null;
            var dateStyle = dateTimeStyles ?? DateTimeStyles;
            var formatProv = formatProvider ?? OptionalFormatProvider ?? CultureInfo.CurrentCulture.NumberFormat;

            if (value is DateTime dt)
                return TimeOnly.FromDateTime(dt);
            if (value is long ticks)
                return TimeOnly.FromDateTime(new DateTime(ticks));

            var exactFormats = ExactFormats(parseExactFormat);
            if (exactFormats.Length > 0
                && TimeOnly.TryParseExact(value.ToString(), exactFormats, formatProv, dateStyle, out TimeOnly exactResult))
                return exactResult;

            if (TimeOnly.TryParse(value.ToString(), formatProv, dateStyle, out TimeOnly result))
                return result;
            return TimeOnly.FromDateTime(Convert.ToDateTime(value, formatProv));
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("Failed to convert", ex);
        }
        return null;
    }
}
