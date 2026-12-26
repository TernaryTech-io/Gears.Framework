namespace Gears.Data.Conversion.Providers;

/// <summary>
/// Strips every character that isn't a decimal digit before parsing numbers (e.g.
/// <c>"(555) 123-4567"</c> becomes <c>5551234567</c>).
/// </summary>
/// <remarks>
/// Decimal separators and signs are stripped too, so <c>"-1.5"</c> parses as <c>15</c>.
/// </remarks>
public class SanitizeNumericValues : DataTypeConversionProvider
{
    /// <inheritdoc/>
    public override decimal? ToDecimal(object? value)
        => base.ToDecimal(StripChars(value));

    /// <inheritdoc/>
    public override int? ToInt(object? value)
        => base.ToInt(StripChars(value));

    /// <inheritdoc/>
    public override long? ToLong(object? value)
        => base.ToLong(StripChars(value));

    /// <inheritdoc/>
    public override float? ToFloat(object? value)
        => base.ToFloat(StripChars(value));

    private string? StripChars(object? value)
    {
        if (value == null)
            return null;
        var strValue = ToString(value);
        if (strValue == null)
            return null;
        return new string(strValue.Where(char.IsDigit).ToArray());
    }
}
