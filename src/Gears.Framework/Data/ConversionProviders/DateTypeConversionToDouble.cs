using System.Globalization;

namespace Gears.Data.Conversion.Providers;

public partial class DataTypeConversionProvider : IDataTypeConversionProvider
{
    /// <inheritdoc/>
    public virtual double? ToDouble(object? value)
        => ToDouble(value, null, null);

    /// <inheritdoc/>
    public virtual double? ToDouble(object? value, IFormatProvider? formatProvider = null, NumberStyles? numberStyles = NumberStyles.AllowDecimalPoint)
    {
        try
        {
            if (value == null)
                throw new ConversionException("The value passed to the provider was null");
            var numStyle = numberStyles ?? NumberStyles;
            var formatProv = formatProvider ?? OptionalFormatProvider ?? CultureInfo.CurrentCulture;

            if (double.TryParse(value.ToString(), numStyle, formatProv, out double result))
                return result;
            return Convert.ToDouble(value, formatProv);
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("Failed to convert", ex);
        }
        return null;
    }
}
