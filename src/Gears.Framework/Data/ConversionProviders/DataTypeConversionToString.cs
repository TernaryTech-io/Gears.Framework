using System.Globalization;

namespace Gears.Data.Conversion.Providers;

public partial class DataTypeConversionProvider : IDataTypeConversionProvider
{
    /// <inheritdoc/>
    public virtual string? ToString(object? value)
        => ToString(value, null);

    /// <inheritdoc/>
    public virtual string? ToString(object? value, string? toStringFormat = null)
    {
        try
        {
            if (value == null)
                throw new ConversionException("The value passed to the provider was null");

            string format = toStringFormat ?? ToStringFormat ?? DefaultFormatString(value);
            return string.Format(OptionalFormatProvider ?? CultureInfo.CurrentCulture, format, value);
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("Failed to convert", ex);
        }
        return null;

        static string DefaultFormatString(object value)
            => value switch
            {
                DateTime => "{0:G}",
                DateOnly => "{0:D}",
                long or int or decimal or double => "{0:G}",
                _ => "{0}"
            };
    }
}
