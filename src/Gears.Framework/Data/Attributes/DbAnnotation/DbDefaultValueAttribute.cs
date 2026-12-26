namespace Gears.Data;

/// <summary>
/// The value the database stores for the column when an insert doesn't supply one
/// (<c>HasDefaultValue</c>). Relational providers only; MongoDB and LiteDB ignore it.
/// </summary>
/// <remarks>
/// It's a database default, not a C# initializer: a record created in code still holds its CLR
/// default until it is saved and read back. Give the property an initializer too when code needs
/// the value straight away.
/// </remarks>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DbDefaultValueAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DbDefaultValueAttribute"/> class.
    /// </summary>
    /// <param name="value">The default value; its type must match the property's.</param>
    public DbDefaultValueAttribute(object? value)
    {
        Value = value;
    }

    /// <summary>The default value, as given.</summary>
    public object? Value { get; }

    /// <summary>
    /// <see cref="Value"/> as <paramref name="propertyType"/>. Attributes can't hold every type
    /// (no <c>decimal</c>, <c>DateTime</c> or <c>Guid</c> constants), so a default may be given as
    /// text, <c>[DbDefaultValue("9.99")]</c>, or as another numeric type; it's converted with
    /// the invariant culture.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value can't be converted.</exception>
    public object? ValueFor(Type propertyType)
    {
        var type = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        if (Value is null || type.IsInstanceOfType(Value))
            return Value;
        try
        {
            if (Value is string text)
                return System.ComponentModel.TypeDescriptor.GetConverter(type).ConvertFromInvariantString(text);
            return Convert.ChangeType(Value, type, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or NotSupportedException or OverflowException or ArgumentException)
        {
            throw new InvalidOperationException($"The default value '{Value}' can't be converted to {type.Name}.", ex);
        }
    }
}
