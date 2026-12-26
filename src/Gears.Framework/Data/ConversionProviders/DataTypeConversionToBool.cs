namespace Gears.Data.Conversion.Providers;

public partial class DataTypeConversionProvider : IDataTypeConversionProvider
{
    /// <inheritdoc/>
    /// <remarks>Parses <c>"true"</c>/<c>"false"</c> (case-insensitive), otherwise falls back to <see cref="Convert.ToBoolean(object?)"/>.</remarks>
    public virtual bool? ToBool(object? value)
    {
        try
        {
            if (value == null)
                return null;
            if (bool.TryParse(value.ToString(), out bool result))
                return result;
            return Convert.ToBoolean(value);
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("Failed to convert", ex);
        }
        return null;
    }
}
