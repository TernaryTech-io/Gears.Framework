using System.Data.SqlTypes;

namespace Gears.Data;

/// <summary>
/// A record key. Either a 12-byte ObjectId-style value, or a placeholder carrying a
/// <see cref="long"/>, <see cref="int"/> or <see cref="Guid"/> key from the underlying source.
/// </summary>
public interface IKey : IEquatable<Key>, IComparable<Key>,
    IEquatable<long>, IComparable<long>,
    IEquatable<int>, IComparable<int>,
    IEquatable<Guid>, IComparable<Guid>,
    INullable
{
    /// <summary>Returns a copy of the key's 12 bytes, or an empty array for placeholder/empty keys.</summary>
    byte[] ToByteArray();

    /// <summary>Returns the key's bytes as a lowercase hex string.</summary>
    string ToHexString();

    /// <summary>Whether the key is a placeholder for a <see cref="long"/> value.</summary>
    bool IsLong { get; }

    /// <summary>The placeholder <see cref="long"/> value, or <c>-1</c> if there is none.</summary>
    long LongValue { get; }

    /// <summary>Whether the key is a placeholder for an <see cref="int"/> value.</summary>
    bool IsInt { get; }

    /// <summary>The placeholder <see cref="int"/> value, or <c>-1</c> if there is none.</summary>
    int IntValue { get; }

    /// <summary>Whether the key is a placeholder for a <see cref="Guid"/> value.</summary>
    bool IsGuid { get; }

    /// <summary>The placeholder <see cref="Guid"/> value, or <see cref="Guid.Empty"/> if there is none.</summary>
    Guid GuidValue { get; }

    /// <summary>Whether the key holds no bytes.</summary>
    bool IsEmpty { get; }

    /// <summary>The underlying value: the placeholder value if there is one, otherwise the key's bytes.</summary>
    object Value { get; }
}
