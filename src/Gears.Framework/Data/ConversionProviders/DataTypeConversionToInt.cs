using System.Globalization;

namespace Gears.Data.Conversion.Providers;

public partial class DataTypeConversionProvider : IDataTypeConversionProvider
{
    /// <inheritdoc/>
    public virtual int? ToInt(object? value)
        => ToInt(value, null, null);

    /// <inheritdoc/>
    public virtual int? ToInt(object? value, IFormatProvider? formatProvider = null, NumberStyles? numberStyles = NumberStyles.None)
    {
        try
        {
            if (value == null)
                throw new ConversionException("The value passed to the provider was null");
            var numStyle = numberStyles ?? NumberStyles;
            var formatProv = formatProvider ?? OptionalFormatProvider ?? CultureInfo.CurrentCulture.NumberFormat;

            if (int.TryParse(value.ToString(), numStyle, formatProv, out int result))
                return result;
            return Convert.ToInt32(value, formatProv);
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("Failed to convert", ex);
        }
        return null;
    }
}
