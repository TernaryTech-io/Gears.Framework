using System.Globalization;

namespace Gears.Data.Conversion.Providers;

/// <summary>
/// Converts currency values in the current culture: parses with <see cref="NumberStyles.Currency"/>
/// and formats as <c>{0:C2}</c>.
/// </summary>
public class LocalCurrencyDataTypeConverter : DataTypeConversionProvider
{
    /// <summary>
    /// Initializes a new instance of the <see cref="LocalCurrencyDataTypeConverter"/> class.
    /// </summary>
    public LocalCurrencyDataTypeConverter() : base("{0:C2}", CultureInfo.CurrentCulture.NumberFormat, NumberStyles.Currency)
    {
    }
}
