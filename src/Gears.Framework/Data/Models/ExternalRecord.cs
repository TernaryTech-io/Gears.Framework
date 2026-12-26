using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Serialization;

namespace Gears.Data;

/// <summary>
/// The base class for a record in a table Gears.Data doesn't own: an existing database's, read
/// with <see cref="DatabaseSettings.Mode"/> <see cref="DataSourceMode.ExistingDatabase"/>.
/// </summary>
/// <remarks>
/// <para>
/// The table's key columns are the record's own properties, typed as they're stored and marked
/// <see cref="KeyAttribute"/>: <c>[Key] public int CustomerId { get; set; }</c>, or several for a
/// composite key. <see cref="Id"/> isn't a column: it's those values as a placeholder
/// <see cref="Key"/> (<see cref="Key.Of(object[])"/>), so the record works with every
/// <see cref="IDataSource{TRecord, TKey}"/> call; setting it sets them.
/// </para>
/// <para>
/// <see cref="Version"/> and <see cref="TimeStamp"/> aren't columns either: an existing table has
/// neither. None of the three is in its JSON: its key columns are, and <see cref="KeyText"/> as <c>id</c>. A table with a row version of its own maps it on a property with
/// <see cref="DbVersionAttribute"/>.
/// </para>
/// <para>
/// A record with no <see cref="KeyAttribute"/> property (most views) has no key: it can be queried
/// but not fetched by key or written.
/// </para>
/// </remarks>
public abstract class ExternalRecord : IRecord
{
    /// <summary>The record's key: its <see cref="KeyAttribute"/> properties' values. Empty until they're set.</summary>
    [DbIgnore, JsonIgnore]
    public Key Id
    {
        get => ExternalKeys.Get(this);
        set => ExternalKeys.Set(this, value);
    }

    /// <summary>
    /// The record's key as text, as JSON's <c>id</c>: one key column's value, or a composite's
    /// separated by commas in key order (<c>7,2</c>), as Gears.Data.Api's routes take it.
    /// <see langword="null"/> without a key. Read only: the key columns are what's written.
    /// </summary>
    [DbIgnore, JsonPropertyName("id"), JsonPropertyOrder(-1)]
    public string? KeyText => Id is { IsNull: false } key ? key.ToString() : null;

    /// <summary>Not stored: an existing table has no <see cref="Data.Version"/> column.</summary>
    [DbIgnore, JsonIgnore]
    public Version Version { get; set; }

    /// <summary>Not stored: an existing table has no Gears.Data concurrency column.</summary>
    [DbIgnore, JsonIgnore]
    public object TimeStamp { get; set; } = null!;
}

/// <summary>An <see cref="ExternalRecord"/>'s key properties, and its key as a <see cref="Key"/>.</summary>
public static class ExternalKeys
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> s_properties = new();

    /// <summary>Whether <paramref name="type"/> is an <see cref="ExternalRecord"/>.</summary>
    public static bool IsExternal(Type type) => type.IsAssignableTo(typeof(ExternalRecord));

    /// <summary>
    /// The record type's key properties (<see cref="KeyAttribute"/>), in key order. Empty for a
    /// record without a key.
    /// </summary>
    /// <param name="type">An <see cref="ExternalRecord"/> type.</param>
    public static IReadOnlyList<PropertyInfo> Properties(Type type)
        => s_properties.GetOrAdd(type, static t => [.. t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.DeclaringType != typeof(ExternalRecord) && p.GetCustomAttribute<KeyAttribute>(true) is not null)
            .OrderBy(p => p.GetCustomAttribute<KeyAttribute>(true)!.Order)
            .ThenBy(p => p.MetadataToken)]);

    /// <summary>Whether the record type has no key properties, so it can only be read.</summary>
    /// <param name="type">An <see cref="ExternalRecord"/> type.</param>
    public static bool IsKeyless(Type type) => Properties(type).Count == 0;

    /// <summary>
    /// The record's key: its key properties' values as a placeholder <see cref="Key"/>, or an empty
    /// Key while they all have their type's default value (a new record, before its insert).
    /// </summary>
    /// <param name="record">The record.</param>
    public static Key Get(ExternalRecord record)
    {
        var properties = Properties(record.GetType());
        if (properties.Count == 0)
            return Key.Empty;
        var values = new object?[properties.Count];
        var set = false;
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = properties[i].GetValue(record);
            set |= !IsDefault(values[i]);
        }
        if (!set || values.Any(v => v is null))
            return Key.Empty;
        return Key.Of(values!);
    }

    /// <summary>Sets the record's key properties from <paramref name="key"/>'s values. An empty key changes nothing.</summary>
    /// <param name="record">The record.</param>
    /// <param name="key">The key.</param>
    /// <exception cref="ArgumentException">The key has a different number of values than the record's key, or one can't be its property's type.</exception>
    /// <exception cref="InvalidOperationException">The record has no key.</exception>
    public static void Set(ExternalRecord record, Key? key)
    {
        if (key is null || key.IsNull)
            return;
        var properties = Properties(record.GetType());
        if (properties.Count == 0)
            throw new InvalidOperationException($"{record.GetType().Name} has no key, so its Id can't be set.");
        var values = Values(record.GetType(), key);
        for (var i = 0; i < values.Length; i++)
            properties[i].SetValue(record, values[i]);
    }

    /// <summary>
    /// <paramref name="key"/>'s values as the record type's key properties' types, in key order:
    /// what EF's <c>Find</c> takes.
    /// </summary>
    /// <param name="type">An <see cref="ExternalRecord"/> type.</param>
    /// <param name="key">The key.</param>
    /// <exception cref="ArgumentException">The key has a different number of values than the record's key, or one can't be its property's type.</exception>
    public static object[] Values(Type type, IKey key)
    {
        var properties = Properties(type);
        var values = key is Key k ? k.Values : [key];
        if (values.Count != properties.Count)
            throw new ArgumentException(properties.Count == 0
                ? $"{type.Name} has no key."
                : $"{type.Name}'s key has {properties.Count} value(s) ({string.Join(", ", properties.Select(p => p.Name))}); the key given has {values.Count}.", nameof(key));
        var result = new object[values.Count];
        for (var i = 0; i < result.Length; i++)
            result[i] = ConvertTo(values[i], properties[i].PropertyType, properties[i].Name);
        return result;
    }

    private static bool IsDefault(object? value)
        => value switch
        {
            null => true,
            string s => s.Length == 0,
            Guid g => g == Guid.Empty,
            _ when value.GetType().IsValueType => value.Equals(Activator.CreateInstance(value.GetType())),
            _ => false
        };

    private static object ConvertTo(object value, Type type, string property)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;
        if (target.IsInstanceOfType(value))
            return value;
        try
        {
            if (target == typeof(Guid))
                return value is string s ? Guid.Parse(s) : throw new InvalidCastException();
            if (target == typeof(string))
                return Convert.ToString(value, CultureInfo.InvariantCulture)!;
            return Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException)
        {
            throw new ArgumentException($"The key value '{value}' can't be {property}'s type, {target.Name}.", nameof(value), e);
        }
    }
}
