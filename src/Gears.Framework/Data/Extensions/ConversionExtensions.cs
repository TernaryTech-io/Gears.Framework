using Gears.Data.Conversion.Providers;

namespace Gears.Data.Conversion.Extensions;

/// <summary>
/// Shorthand conversions using a default <see cref="DataTypeConversionProvider"/>.
/// </summary>
public static class ConversionExtensions
{



    /// <summary>
    /// Gets the underlining type from a possible nullable type, if the type is not nullable, the original type is returned.
    /// </summary>
    public static Type FromNullableType(this Type type)
    {
        var t = Nullable.GetUnderlyingType(type);
        if (t == null)
            return type;
        else
            return t;
    }

    /// <summary>
    /// Whether the type is a <see cref="Nullable{T}"/> value type.
    /// </summary>
    public static bool IsNullable(this Type _this)
        => Nullable.GetUnderlyingType(_this) != null;

    /// <summary>
    /// Returns a non-nullable version of an object that could be nullable
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="value"></param>
    /// <returns></returns>
    public static T Sanitize<T>(this object value)
    {
        var unwrappedType = typeof(T).FromNullableType();

        if (unwrappedType.IsInstanceOfType(value))
        {
            return (T)value;
        }
        if (unwrappedType.IsEnum)
        {
            return (T)Enum.ToObject(unwrappedType, value);
        }
        return (T)Convert.ChangeType(value, unwrappedType);
    }

    /// <summary>
    /// A new default provider. A new instance is created per call because providers record the
    /// last failure on themselves.
    /// </summary>
    internal static DataTypeConversionProvider Provider => new();

    /// <summary>Converts the value to <typeparamref name="T"/>, or returns <see langword="default"/> on failure.</summary>
    public static T? ConvertTo<T>(this string? value)
        => Provider.TryParse(value, out T? result) ? result : default;

    /// <summary>Converts the value to <paramref name="targetType"/>, or returns <see langword="null"/> on failure.</summary>
    public static object? ConvertTo(this string? value, Type targetType)
        => Provider.TryParse(value, targetType, out object? result) ? result : null;

    /// <inheritdoc cref="ConvertTo{T}(string?)"/>
    public static T? ConvertTo<T>(this decimal? value)
        => Provider.TryParse(value, out T? result) ? result : default;

    /// <inheritdoc cref="ConvertTo(string?, Type)"/>
    public static object? ConvertTo(this decimal? value, Type targetType)
        => Provider.TryParse(value, targetType, out object? result) ? result : null;

    /// <inheritdoc cref="ConvertTo{T}(string?)"/>
    public static T? ConvertTo<T>(this int? value)
        => Provider.TryParse(value, out T? result) ? result : default;

    /// <inheritdoc cref="ConvertTo(string?, Type)"/>
    public static object? ConvertTo(this int? value, Type targetType)
        => Provider.TryParse(value, targetType, out object? result) ? result : null;

    /// <inheritdoc cref="ConvertTo{T}(string?)"/>
    public static T? ConvertTo<T>(this long? value)
        => Provider.TryParse(value, out T? result) ? result : default;

    /// <inheritdoc cref="ConvertTo(string?, Type)"/>
    public static object? ConvertTo(this long? value, Type targetType)
        => Provider.TryParse(value, targetType, out object? result) ? result : null;

    /// <inheritdoc cref="ConvertTo{T}(string?)"/>
    public static T? ConvertTo<T>(this double? value)
        => Provider.TryParse(value, out T? result) ? result : default;

    /// <inheritdoc cref="ConvertTo(string?, Type)"/>
    public static object? ConvertTo(this double? value, Type targetType)
        => Provider.TryParse(value, targetType, out object? result) ? result : null;

    /// <inheritdoc cref="ConvertTo{T}(string?)"/>
    public static T? ConvertTo<T>(this Guid? value)
        => Provider.TryParse(value, out T? result) ? result : default;

    /// <inheritdoc cref="ConvertTo(string?, Type)"/>
    public static object? ConvertTo(this Guid? value, Type targetType)
        => Provider.TryParse(value, targetType, out object? result) ? result : null;

    /// <inheritdoc cref="ConvertTo{T}(string?)"/>
    public static T? ConvertTo<T>(this DateTime? value)
        => Provider.TryParse(value, out T? result) ? result : default;

    /// <inheritdoc cref="ConvertTo(string?, Type)"/>
    public static object? ConvertTo(this DateTime? value, Type targetType)
        => Provider.TryParse(value, targetType, out object? result) ? result : null;

    /// <inheritdoc cref="ConvertTo{T}(string?)"/>
    public static T? ConvertTo<T>(this DateOnly? value)
        => Provider.TryParse(value, out T? result) ? result : default;

    /// <inheritdoc cref="ConvertTo(string?, Type)"/>
    public static object? ConvertTo(this DateOnly? value, Type targetType)
        => Provider.TryParse(value, targetType, out object? result) ? result : null;

    /// <inheritdoc cref="ConvertTo{T}(string?)"/>
    public static T? ConvertTo<T>(this float? value)
        => Provider.TryParse(value, out T? result) ? result : default;

    /// <inheritdoc cref="ConvertTo(string?, Type)"/>
    public static object? ConvertTo(this float? value, Type targetType)
        => Provider.TryParse(value, targetType, out object? result) ? result : null;
}
