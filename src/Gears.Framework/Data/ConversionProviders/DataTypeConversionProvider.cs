using System.Globalization;
using Gears.Data.Conversion.Extensions;

namespace Gears.Data.Conversion.Providers;

/// <summary>
/// The standard <see cref="IDataTypeConversionProvider"/>. Converts values to <see cref="string"/>,
/// numeric types, <see cref="bool"/>, <see cref="Guid"/>, enums, <see cref="DateTime"/>,
/// <see cref="DateOnly"/> and <see cref="TimeOnly"/>, trying a type-specific parse first and
/// falling back to <see cref="Convert"/>. Derive from it to pre-process values (see
/// <see cref="PercentDataTypeConverter"/>).
/// </summary>
/// <remarks>
/// Conversion methods catch failures, store them in <see cref="Exception"/> and return
/// <see langword="null"/>. Instances are therefore stateful and shouldn't be shared across threads.
/// </remarks>
public partial class DataTypeConversionProvider : IDataTypeConversionProvider
{
    private readonly IFormatProvider? _optionalProvider;
    private readonly string? _formatString;
    private readonly NumberStyles _numberStyles;
    private readonly DateTimeStyles _dateTimeStyles;
    private readonly string[] _dateFormatStrings = [];

    /// <summary>
    /// Creates a provider using the current culture and default styles.
    /// </summary>
    public DataTypeConversionProvider() { }

    /// <summary>
    /// Create a DataTypeConversion provider. Supply an optional formatString for output to string, or IFormatProvider for additional options.
    /// </summary>
    /// <param name="formatString">Provided in the format {0} or {0:G}. See Microsoft's documentation for more info:
    /// <br/>https://learn.microsoft.com/en-us/dotnet/standard/base-types/standard-numeric-format-strings</param>
    /// <param name="optionalProvider">Culture-specific formatting used when parsing and formatting.</param>
    /// <param name="numberStyles">The default number styles used when parsing numbers.</param>
    /// <param name="dateTimeStyles">The default date/time styles used when parsing dates and times.</param>
    /// <param name="dateFormatStrings">Exact formats tried first when parsing dates and times.</param>
    public DataTypeConversionProvider(string? formatString = null,
        IFormatProvider? optionalProvider = null,
        NumberStyles numberStyles = NumberStyles.None,
        DateTimeStyles dateTimeStyles = DateTimeStyles.None,
        string[]? dateFormatStrings = null)
    {
        _formatString = formatString;
        _dateFormatStrings = dateFormatStrings ?? [];
        _optionalProvider = optionalProvider;
        _numberStyles = numberStyles;
        _dateTimeStyles = dateTimeStyles;
    }

    /// <inheritdoc/>
    public NumberStyles NumberStyles => _numberStyles;

    /// <inheritdoc/>
    public DateTimeStyles DateTimeStyles => _dateTimeStyles;

    /// <inheritdoc/>
    public string? ToStringFormat => _formatString;

    /// <inheritdoc/>
    public string[] DateFormatStrings => _dateFormatStrings;

    /// <inheritdoc/>
    public IFormatProvider? OptionalFormatProvider => _optionalProvider;

    /// <inheritdoc/>
    public ConversionException? Exception { get; protected set; }

    /// <inheritdoc/>
    public virtual bool TryParse(object? value, Type outputType, out object? result)
    {
        result = null;
        if (outputType.IsNullable())
            outputType = outputType.FromNullableType();
        try
        {
            if (value == null)
                throw new ConversionException("The value passed to the TryParse method was null.");
            if (outputType == typeof(string))
                result = ToString(value);
            else if (outputType == typeof(decimal))
                result = ToDecimal(value);
            else if (outputType == typeof(double))
                result = ToDouble(value);
            else if (outputType == typeof(long))
                result = ToLong(value);
            else if (outputType == typeof(int))
                result = ToInt(value);
            else if (outputType == typeof(DateTime))
                result = ToDateTime(value);
            else if (outputType == typeof(DateOnly))
                result = ToDateOnly(value);
            else if (outputType == typeof(TimeOnly))
                result = ToTimeOnly(value);
            else if (outputType == typeof(Guid))
                result = ToGuid(value);
            else if (outputType.IsEnum)
                result = ToEnum(value, outputType);
            else if (outputType == typeof(float))
                result = ToFloat(value);
            else if (outputType == typeof(bool))
                result = ToBool(value);
            else if (outputType == typeof(object))
            {
                result = value;
                return true;
            }
            else
                throw new ConversionException($"The value type '{outputType.Name}' is not currently supported");
            return result != null;
        }
        catch (ConversionException cx)
        {
            Exception = cx;
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("There was an unhandled exception", ex.InnerException ?? ex);
        }
        return false;
    }

    /// <inheritdoc/>
    public virtual bool TryParse<TOut>(object? value, out TOut? result)
    {
        result = default;
        try
        {
            if (TryParse(value, typeof(TOut), out object? oresult))
            {
                if (oresult is TOut o)
                    result = o;
                return true;
            }
            return false;
        }
        catch (ConversionException cx)
        {
            Exception = cx;
        }
        catch (Exception ex)
        {
            Exception = new ConversionException("There was an unhandled exception", ex.InnerException ?? ex);
        }
        return false;
    }

    /// <inheritdoc/>
    public virtual object? Parse(object? value)
    {
        if (TryParse(value, out object? result))
            return result;
        throw Exception ?? new ConversionException("There was an unhandled exception");
    }

    /// <inheritdoc/>
    public virtual TOut? Parse<TOut>(object? value)
    {
        if (TryParse(value, out TOut? result))
            return result;
        throw Exception ?? new ConversionException("There was an unhandled exception");
    }

    /// <inheritdoc/>
    public virtual object? Parse(object? value, Type outputType)
    {
        if (TryParse(value, outputType, out object? result))
            return result;
        throw Exception ?? new ConversionException("There was an unhandled exception");
    }

    bool IDataTypeConversionProvider.TryParse(object? value, out object? result)
        => TryParse(value, out result);
}
