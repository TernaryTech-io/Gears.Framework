namespace Gears.Data.Conversion.Providers;

public partial class DataTypeConversionProvider : IDataTypeConversionProvider
{
    /// <inheritdoc/>
    public virtual TEnum? ToEnum<TEnum>(object? value)
        where TEnum : struct
        => (TEnum?)ToEnum(value, typeof(TEnum), true);

    /// <inheritdoc/>
    public virtual TEnum? ToEnum<TEnum>(object? value, bool ignoreCase = true)
        where TEnum : struct
    {
        try
        {
            if (value == null)
                throw new ConversionException("The value passed to the provider was null");
            if (!typeof(TEnum).IsEnum)
                throw new ConversionException($"The type {typeof(TEnum).Name} is not an enumerable.");
            if (value is int or long)
                return (TEnum)value;

            if (Enum.TryParse(value.ToString(), ignoreCase, out TEnum result))
                return result;
            return (TEnum)Convert.ChangeType(value, typeof(TEnum));
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("Failed to convert", ex);
        }
        return null;
    }

    /// <inheritdoc/>
    public virtual object? ToEnum(object? value, Type typeofEnum)
        => ToEnum(value, typeofEnum, true);

    /// <inheritdoc/>
    public virtual object? ToEnum(object? value, Type typeofEnum, bool ignoreCase = true)
    {
        try
        {
            if (value == null)
                throw new ConversionException("The value passed to the provider was null");
            if (!typeofEnum.IsEnum)
                throw new ConversionException($"The type {typeofEnum.Name} is not an enumerable.");

            if (Enum.TryParse(typeofEnum, value.ToString(), ignoreCase, out object? result) && result != null)
                return result;
            return Convert.ChangeType(value, typeofEnum);
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("Failed to convert", ex);
        }
        return null;
    }
}
