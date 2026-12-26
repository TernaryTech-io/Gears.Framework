using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using System.Text.Json;

namespace Gears.Data;

/// <summary>
/// Stores a collection of simple values (e.g. <c>List&lt;string&gt;</c>) as a JSON array in a
/// text column, for providers without native primitive collections.
/// </summary>
/// <typeparam name="TCollection">The collection type.</typeparam>
/// <typeparam name="TElement">The element type.</typeparam>
public class JsonCollectionConverter<TCollection, TElement> : ValueConverter<TCollection, string>
    where TCollection : IEnumerable<TElement>
{
    /// <summary>Initializes a new instance of the <see cref="JsonCollectionConverter{TCollection, TElement}"/> class.</summary>
    public JsonCollectionConverter()
        : base(v => Serialize(v), v => Deserialize(v))
    {
    }

    /// <summary>
    /// Compares collections by their elements, so adding to or removing from a tracked
    /// collection is detected as a change.
    /// </summary>
    public static ValueComparer<TCollection> Comparer { get; } = new(
        (a, b) => a == null ? b == null : b != null && a.SequenceEqual(b),
        v => v.Aggregate(0, (hash, e) => HashCode.Combine(hash, e)),
        v => Deserialize(Serialize(v)));

    private static string Serialize(TCollection value)
        => JsonSerializer.Serialize(value);

    private static TCollection Deserialize(string value)
        => JsonSerializer.Deserialize<TCollection>(value)!;
}

/// <summary>Creates <see cref="JsonCollectionConverter{TCollection, TElement}"/>s for a collection type known at runtime.</summary>
public static class JsonCollectionConverter
{
    /// <summary>The converter and comparer for <paramref name="collectionType"/>.</summary>
    /// <param name="collectionType">A collection type such as <c>List&lt;string&gt;</c>.</param>
    public static (ValueConverter Converter, ValueComparer Comparer) For(Type collectionType)
    {
        var elementType = collectionType.GetCollectionTypeVariable();
        var converterType = typeof(JsonCollectionConverter<,>).MakeGenericType(collectionType, elementType);
        var converter = (ValueConverter)Activator.CreateInstance(converterType)!;
        var comparer = (ValueComparer)converterType.GetProperty(nameof(JsonCollectionConverter<List<int>, int>.Comparer))!.GetValue(null)!;
        return (converter, comparer);
    }
}
