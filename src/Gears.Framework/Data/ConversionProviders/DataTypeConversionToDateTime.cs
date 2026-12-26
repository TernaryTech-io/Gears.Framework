using System.Globalization;

namespace Gears.Data.Conversion.Providers;

public partial class DataTypeConversionProvider : IDataTypeConversionProvider
{
    /// <inheritdoc/>
    public virtual DateTime? ToDateTime(object? value)
        => ToDateTime(value, null, null, null);

    /// <inheritdoc/>
    /// <remarks>
    /// <see cref="long"/> tick counts are converted directly; other values are parsed using the
    /// exact formats first, then a general parse, then <see cref="Convert.ToDateTime(object?, IFormatProvider?)"/>.
    /// </remarks>
    public virtual DateTime? ToDateTime(object? value, IFormatProvider? formatProvider = null,
        DateTimeStyles? dateTimeStyles = null, string? parseExactFormat = null)
    {
        try
        {
            if (value == null)
                throw new ConversionException("The value passed to the provider was null");
            var dateStyle = dateTimeStyles ?? DateTimeStyles;
            var formatProv = formatProvider ?? OptionalFormatProvider ?? CultureInfo.CurrentCulture.NumberFormat;

            if (value is long ticks && ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks)
                return new DateTime(ticks);

            var exactFormats = ExactFormats(parseExactFormat);
            if (exactFormats.Length > 0
                && DateTime.TryParseExact(value.ToString(), exactFormats, formatProv, dateStyle, out DateTime exactResult))
                return exactResult;

            if (DateTime.TryParse(value.ToString(), formatProv, dateStyle, out DateTime result))
                return result;
            return Convert.ToDateTime(value, formatProv);
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("Failed to convert", ex);
        }
        return null;
    }
}
