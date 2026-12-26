using System.ComponentModel;

namespace Gears.Data.Conversion.Providers;

public partial class DataTypeConversionProvider : IDataTypeConversionProvider
{
    /// <inheritdoc/>
    public virtual Guid? ToGuid(object? value)
    {
        try
        {
            
            if (value == null)
                throw new ConversionException("The value passed to the provider was null");
            if (Guid.TryParse(value.ToString(), out Guid guid))
                return guid;
            return (Guid)Convert.ChangeType(value, typeof(Guid));
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("Failed to convert", ex);
        }
        return null;
    }
}
