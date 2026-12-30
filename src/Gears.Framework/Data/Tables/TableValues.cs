using System.Globalization;

namespace Gears.Data.Tables;

/// <summary>Moves values between a table's cells and a record's properties.</summary>
public static class TableValues
{
    /// <summary>
    /// A cell's value as <paramref name="type"/>; <see langword="null"/> when the cell is empty or
    /// holds something that can't be one, as people can type anything into a sheet.
    /// </summary>
    /// <param name="value">The cell's value.</param>
    /// <param name="type">A property's type: text, a number, <see cref="bool"/>, a date or time, <see cref="Guid"/> or an enum, or a nullable one.</param>
    public static object? To(object? value, Type type)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;
        if (target == typeof(string))
            return value is null ? null : Text(value);
        if (TableSchema.IsEmpty(value))
            return null;
        if (target.IsInstanceOfType(value))
            return value;
        var text = value as string;
        try
        {
            if (target == typeof(bool))
                return text is not null ? Boolean(text) : value is decimal or double or long or int ? Convert.ToDecimal(value, CultureInfo.InvariantCulture) != 0 : null;
            if (target == typeof(Guid))
                return Guid.TryParse(text, out var guid) ? guid : null;
            if (target == typeof(DateTime) || target == typeof(DateOnly) || target == typeof(DateTimeOffset))
            {
                DateTime? date = value switch
                {
                    DateTime d => d,
                    DateTimeOffset d => d.DateTime,
                    DateOnly d => d.ToDateTime(TimeOnly.MinValue),
                    string => DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.RoundtripKind, out var d) ? d : null,
                    _ => null
                };
                if (date is not { } found)
                    return null;
                return target == typeof(DateOnly) ? DateOnly.FromDateTime(found)
                    : target == typeof(DateTimeOffset) ? new DateTimeOffset(DateTime.SpecifyKind(found, DateTimeKind.Unspecified), TimeSpan.Zero) : found;
            }
            if (target == typeof(TimeOnly) || target == typeof(TimeSpan))
            {
                TimeSpan? time = value switch
                {
                    DateTime d => d.TimeOfDay,
                    TimeOnly t => t.ToTimeSpan(),
                    TimeSpan t => t,
                    string => TimeOnly.TryParse(text, CultureInfo.InvariantCulture, out var t) ? t.ToTimeSpan() : null,
                    _ => null
                };
                if (time is not { } found)
                    return null;
                return target == typeof(TimeSpan) ? found : found >= TimeSpan.Zero && found < TimeSpan.FromDays(1) ? TimeOnly.FromTimeSpan(found) : null;
            }
            if (target.IsEnum)
                return text is not null ? Enum.TryParse(target, text, true, out var named) ? named : null
                    : Enum.ToObject(target, Convert.ToInt64(value, CultureInfo.InvariantCulture));
            if (text is not null)
            {
                if (!decimal.TryParse(text, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var parsed))
                    return null;
                value = parsed;
            }
            if (value is not IConvertible || value is DateTime or bool)
                return null;
            // 2.5 isn't a whole number: leaving it out is better than rounding someone's data.
            if (IsWhole(target) && Convert.ToDecimal(value, CultureInfo.InvariantCulture) is var number && decimal.Truncate(number) != number)
                return null;
            return Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// A property's value as a cell takes it: text, <see cref="decimal"/> or <see cref="double"/>,
    /// <see cref="bool"/>, <see cref="DateTime"/>, <see cref="TimeSpan"/> or <see langword="null"/>.
    /// </summary>
    public static object? From(object? value) => value switch
    {
        null => null,
        string or bool or decimal or double or DateTime or TimeSpan => value,
        DateOnly date => date.ToDateTime(TimeOnly.MinValue),
        TimeOnly time => time.ToTimeSpan(),
        DateTimeOffset date => date.UtcDateTime,
        Enum => value.ToString(),
        sbyte or byte or short or ushort or int or uint or long or ulong => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
        float number => (double)number,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)
    };

    /// <summary>A cell's value as text: numbers as they read (<c>1200</c>, not <c>1200.0</c>), dates in ISO form.</summary>
    public static string Text(object value) => value switch
    {
        string text => text,
        bool flag => flag ? "TRUE" : "FALSE",
        decimal number => number.ToString("0.############################", CultureInfo.InvariantCulture),
        DateTime date => date.ToString(date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
        TimeSpan time => time.ToString("c", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
    };

    private static readonly DateTime Epoch = new(1899, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

    /// <summary>
    /// A date as spreadsheets store it: days since 1899-12-30, the time as the day's fraction.
    /// Google Sheets, and Excel from March 1900, count alike.
    /// </summary>
    public static double ToSerial(DateTime date) => (date - Epoch).TotalDays;

    /// <summary>The date a spreadsheet's serial number is, to the millisecond; <see langword="null"/> when it's outside a <see cref="DateTime"/>'s range.</summary>
    public static DateTime? FromSerial(double serial)
        => serial is > -657434 and < 2958466 ? Epoch.AddMilliseconds(Math.Round(serial * 86_400_000)) : null;

    private static bool? Boolean(string text) => text.Trim().ToLowerInvariant() switch
    {
        "true" or "yes" or "y" or "1" => true,
        "false" or "no" or "n" or "0" => false,
        _ => null
    };

    private static bool IsWhole(Type type) => Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.UInt64;
}
