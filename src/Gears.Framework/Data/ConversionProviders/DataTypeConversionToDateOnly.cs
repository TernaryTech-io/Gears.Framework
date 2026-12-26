using System.Globalization;

namespace Gears.Data.Conversion.Providers;

public partial class DataTypeConversionProvider : IDataTypeConversionProvider
{
    /// <inheritdoc/>
    public virtual DateOnly? ToDateOnly(object? value)
        => ToDateOnly(value, null, null, null);

    /// <inheritdoc/>
    /// <remarks>
    /// <see cref="DateTime"/> values and <see cref="long"/> tick counts are converted directly;
    /// other values are parsed using the exact formats first, then a general parse.
    /// </remarks>
    public virtual DateOnly? ToDateOnly(object? value, IFormatProvider? formatProvider = null,
        DateTimeStyles? dateTimeStyles = null, string? parseExactFormat = null)
    {
        try
        {
            if (value == null)
                return null;
            var dateStyle = dateTimeStyles ?? DateTimeStyles;
            var formatProv = formatProvider ?? OptionalFormatProvider ?? CultureInfo.CurrentCulture.NumberFormat;

            if (value is DateTime dt)
                return DateOnly.FromDateTime(dt);
            if (value is long ticks)
                return DateOnly.FromDateTime(new DateTime(ticks));

            var exactFormats = ExactFormats(parseExactFormat);
            if (exactFormats.Length > 0
                && DateOnly.TryParseExact(value.ToString(), exactFormats, formatProv, dateStyle, out DateOnly exactResult))
                return exactResult;

            if (DateOnly.TryParse(value.ToString(), formatProv, dateStyle, out DateOnly result))
                return result;
            return DateOnly.FromDateTime(Convert.ToDateTime(value, formatProv));
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("Failed to convert", ex);
        }
        return null;
    }

    /// <summary>
    /// Returns <see cref="DateFormatStrings"/> plus <paramref name="parseExactFormat"/>, if given.
    /// </summary>
    private string[] ExactFormats(string? parseExactFormat)
        => parseExactFormat == null ? DateFormatStrings : [.. DateFormatStrings, parseExactFormat];
}
