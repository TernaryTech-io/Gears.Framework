using System.Globalization;

namespace Gears.Data.Conversion.Providers;

/// <summary>
/// Converts percentage values in the current culture: strips <c>%</c> before parsing numbers
/// and formats as <c>{0:P}</c>.
/// </summary>
public class PercentDataTypeConverter : DataTypeConversionProvider
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PercentDataTypeConverter"/> class.
    /// </summary>
    public PercentDataTypeConverter() : base("{0:P}", CultureInfo.CurrentCulture.NumberFormat, NumberStyles.Any)
    {
    }

    /// <inheritdoc/>
    public override int? ToInt(object? value)
        => base.ToInt(RemovePercentSymbol(value));

    /// <inheritdoc/>
    public override long? ToLong(object? value)
        => base.ToLong(RemovePercentSymbol(value));

    /// <inheritdoc/>
    public override float? ToFloat(object? value)
        => base.ToFloat(RemovePercentSymbol(value));

    /// <inheritdoc/>
    public override double? ToDouble(object? value)
        => base.ToDouble(RemovePercentSymbol(value));

    /// <inheritdoc/>
    public override decimal? ToDecimal(object? value)
        => base.ToDecimal(RemovePercentSymbol(value));

    private static object? RemovePercentSymbol(object? value)
        => value is string strValue ? strValue.Replace("%", "") : value;
}
