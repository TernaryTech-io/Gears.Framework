using System.Buffers.Binary;
using System.Collections;
using System.Globalization;
using System.Security.Cryptography;

namespace Gears.Data;

/// <summary>
/// A 12-byte, MongoDB ObjectId-compatible database key.
/// Layout: 4-byte unix timestamp (seconds, big-endian) + 5-byte random value + 3-byte incrementing counter.
/// Can be constructed from any 12-byte representation (byte[], BitArray, hex string) for
/// cross-database compatibility (MsSql, MongoDb, PgSql, Sqlite, etc.). Can also act as a
/// placeholder carrying a <see cref="long"/>, <see cref="int"/>, <see cref="Guid"/> or
/// <see cref="string"/> key, or a composite of several values, from an existing store
/// (see <see cref="Of(object)"/> and <see cref="ExternalRecord"/>).
/// </summary>
public class Key : IKey
{
    /// <summary>The length of a key, in bytes.</summary>
    public const int Length = 12;
    private static readonly byte[] s_processRandom = GenerateProcessRandom();
    private static int s_counter = GenerateSeedCounter();
    private readonly long? _longValue;
    private readonly Guid? _guidValue;
    private readonly int? _intValue;
    private readonly string? _stringValue;
    private readonly object[]? _values;
    private readonly byte[] _value;

    #region Constructors
    /// <summary>
    /// Creates an empty Key that holds an <see cref="int"/> value from its original source.
    /// </summary>
    /// <param name="value">The source key value.</param>
    public Key(int value)
    {
        _intValue = value;
        _value = Key.Empty;
    }

    /// <summary>
    /// Creates an empty Key that holds a <see cref="long"/> value from its original source.
    /// </summary>
    /// <param name="value">The source key value.</param>
    public Key(long value)
    {
        _longValue = value;
        _value = Key.Empty;
    }

    /// <summary>
    /// Creates an empty Key that holds a <see cref="Guid"/> value from its original source.
    /// </summary>
    /// <param name="value">The source key value.</param>
    public Key(Guid value)
    {
        _guidValue = value;
        _value = Key.Empty;
    }

    /// <summary>
    /// Creates a Key from a byte array. The array is copied.
    /// </summary>
    /// <param name="value">Exactly <see cref="Length"/> bytes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is not <see cref="Length"/> bytes long.</exception>
    public Key(byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length != Length)
            throw new ArgumentException($"Value must be exactly {Length} bytes.", nameof(value));

        _value = new byte[Length];
        Array.Copy(value, _value, Length);
    }

    /// <summary>
    /// Creates a Key from a hex string.
    /// </summary>
    /// <param name="hexString">Exactly <c>2 * <see cref="Length"/></c> hex characters.</param>
    /// <exception cref="ArgumentException"><paramref name="hexString"/> is the wrong length.</exception>
    public Key(string hexString)
    {
        _value = Parse(hexString).ToByteArray();
    }

    /// <summary>
    /// Creates an empty Key.
    /// </summary>
    public Key()
    {
        _value = [];
    }

    /// <summary>
    /// Creates a Key from a BitArray, most commonly used in Sqlite.
    /// </summary>
    /// <param name="bits">Exactly <c>8 * <see cref="Length"/></c> bits.</param>
    /// <exception cref="Exception"><paramref name="bits"/> is the wrong length.</exception>
    public Key(BitArray bits)
    {
        if (bits.Length != Length * 8)
            throw new Exception("The BitArray is not long enough to be a Key");

        _value = new byte[Length];
        bits.CopyTo(_value, 0);
    }

    private Key(byte[] value, bool _)
    {
        // Trusted internal constructor: takes ownership of the array without copying or validating length.
        _value = value;
    }

    private Key(string? text, object[]? values)
    {
        // A string or composite placeholder; Key(string) is the hex constructor, so these go through Of().
        _stringValue = text;
        _values = values;
        _value = Key.Empty;
    }
    #endregion

    /// <summary>
    /// Indicates if the byte[] holding the ObjectId is empty.
    /// </summary>
    public bool IsEmpty => _value is null || _value.Length == 0;

    /// <summary>
    /// Indicates this Key is a placeholder for a Guid value.
    /// </summary>
    public bool IsGuid => _guidValue.HasValue;

    /// <summary>
    /// Indicates this Key is a placeholder for a long value.
    /// </summary>
    public bool IsLong => _longValue.HasValue;

    /// <summary>
    /// Indicates this Key is a placeholder for an int value.
    /// </summary>
    public bool IsInt => _intValue.HasValue;

    /// <summary>
    /// Indicates this Key is a placeholder for a <see cref="string"/> value (a text key such as a
    /// country code).
    /// </summary>
    public bool IsString => _stringValue is not null;

    /// <summary>
    /// Indicates this Key is a composite of several values, in key order (an existing table's
    /// primary key over more than one column).
    /// </summary>
    public bool IsComposite => _values is not null;

    /// <summary>
    /// Whether this Key is a placeholder for a value from an existing store, rather than 12 bytes:
    /// an <see cref="int"/>, <see cref="long"/>, <see cref="Guid"/>, <see cref="string"/> or a composite.
    /// </summary>
    public bool IsPlaceholder => IsLong || IsInt || IsGuid || IsString || IsComposite;

    /// <summary>
    /// Returns the long value that was used to create the Key if it exists (an <see cref="int"/>
    /// placeholder widened), otherwise -1.
    /// </summary>
    public long LongValue => _longValue ?? _intValue ?? -1;

    /// <summary>The string value that was used to create the Key, or <see langword="null"/>.</summary>
    public string? StringValue => _stringValue;

    /// <summary>
    /// The key's values, in key order: a composite's values, a placeholder's one value, or the
    /// 12 bytes. Empty for an empty key.
    /// </summary>
    public IReadOnlyList<object> Values
        => _values is not null ? _values
            : IsPlaceholder ? [Value]
            : IsEmpty ? [] : [ToByteArray()];

    /// <summary>
    /// Returns the int value that was used to create the Key if it exists, otherwise -1.
    /// </summary>
    public int IntValue => _intValue ?? -1;

    /// <summary>
    /// Returns the guid that was used to create the Key if it exists, otherwise an empty guid.
    /// </summary>
    public Guid GuidValue => _guidValue ?? Guid.Empty;

    /// <inheritdoc/>
    public object Value
    {
        get
        {
            if (IsLong) return _longValue!.Value;
            if (IsInt) return _intValue!.Value;
            if (IsGuid) return _guidValue!.Value;
            if (IsString) return _stringValue!;
            if (IsComposite) return _values!;
            return _value;
        }
    }

    /// <summary>
    /// Gets the key's value as <typeparamref name="T"/>: <see cref="T:byte[]"/>, <see cref="string"/>
    /// (hex), <see cref="long"/>, <see cref="int"/>, <see cref="Guid"/> or <see cref="BitArray"/>.
    /// </summary>
    /// <typeparam name="T">The type to read the key as.</typeparam>
    /// <param name="key">The key.</param>
    /// <exception cref="InvalidCastException"><typeparamref name="T"/> is not one of the supported types.</exception>
    public static T GetValue<T>(Key key)
    {
        object value = new();
        if (typeof(T) == typeof(byte[]))
            value = key.ToByteArray();
        if (typeof(T) == typeof(string))
            value = key.ToString();
        if (typeof(T) == typeof(long))
            value = key.LongValue;
        if (typeof(T) == typeof(int))
            value = key.IntValue;
        if (typeof(T) == typeof(Guid))
            value = key.GuidValue;
        if (typeof(T) == typeof(BitArray))
            value = new BitArray(key.ToByteArray());
        return (T)value;
    }

    #region Private Helpers
    private static byte[] GenerateProcessRandom() => RandomNumberGenerator.GetBytes(5);

    private static int GenerateSeedCounter()
    {
        Span<byte> seed = stackalloc byte[4];
        RandomNumberGenerator.Fill(seed);
        return BinaryPrimitives.ReadInt32BigEndian(seed) & 0x00FFFFFF;
    }
    #endregion

    #region Static Creation Methods
    /// <summary>
    /// Creates a Key from a stored value of any supported representation. Unrecognized values
    /// produce a new key.
    /// </summary>
    internal static Key DynamicCreate(object value)
        => value switch
        {
            byte[] b => new Key(b),
            string s => new Key(s),
            long l => new Key(l),
            int i => new Key(i),
            Guid g => new Key(g),
            BitArray a => new Key(a),
            _ => NewKey()
        };

    /// <summary>
    /// A placeholder Key for an existing store's key value: an <see cref="int"/>, <see cref="long"/>
    /// (other whole numbers are widened to it), <see cref="Guid"/> or <see cref="string"/>. A Key
    /// is returned as it is, and 12 bytes make a byte key.
    /// </summary>
    /// <param name="value">The key value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> isn't a type a key can hold.</exception>
    public static Key Of(object value)
        => value switch
        {
            null => throw new ArgumentNullException(nameof(value)),
            Key k => k,
            int i => new Key(i),
            long l => new Key(l),
            short or byte or sbyte or ushort or uint => new Key(Convert.ToInt64(value, CultureInfo.InvariantCulture)),
            Guid g => new Key(g),
            string s => new Key(s, null),
            byte[] { Length: Length } b => new Key(b),
            _ => throw new ArgumentException($"A key can't hold a {value.GetType().Name}: use a whole number, a Guid or text.", nameof(value))
        };

    /// <summary>
    /// A Key for a key over several values, in key order (a composite key). One value makes the
    /// same Key as <see cref="Of(object)"/>.
    /// </summary>
    /// <param name="values">The key's values: whole numbers, Guids or text.</param>
    /// <exception cref="ArgumentException">There are no values, or one is <see langword="null"/> or a type a key can't hold.</exception>
    public static Key Of(params object[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length == 0)
            throw new ArgumentException("A key needs at least one value.", nameof(values));
        if (values.Length == 1)
            return Of(values[0]);
        // Each part must be one a single key could hold; keep the values as given.
        foreach (var value in values)
        {
            if (value is null or Key or byte[])
                throw new ArgumentException("A composite key's values are whole numbers, Guids or text, none of them null.", nameof(values));
            _ = Of(value);
        }
        return new Key(null, [.. values]);
    }

    /// <summary>
    /// Generates a new, time-ordered, globally-unique Key (ObjectId style).
    /// </summary>
    public static Key NewKey()
    {
        var bytes = new byte[Length];

        var secondsSinceEpoch = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0, 4), secondsSinceEpoch);

        Array.Copy(s_processRandom, 0, bytes, 4, 5);

        int count = Interlocked.Increment(ref s_counter) & 0x00FFFFFF;
        bytes[9] = (byte)(count >> 16);
        bytes[10] = (byte)(count >> 8);
        bytes[11] = (byte)count;

        return new Key(bytes, true);
    }

    /// <summary>
    /// A new empty Key.
    /// </summary>
    public static Key Empty => new();

    /// <summary>
    /// Whether the key holds no value: neither a placeholder value nor any bytes.
    /// </summary>
    public bool IsNull => !IsPlaceholder && IsEmpty;

    /// <summary>
    /// Creates a Key holding a new <see cref="Guid"/>.
    /// </summary>
    public static Key CreateGuidKey()
        => new(Guid.NewGuid());

    /// <summary>
    /// Parses a hex string into a Key.
    /// </summary>
    /// <param name="hexString">Exactly <c>2 * <see cref="Length"/></c> hex characters.</param>
    /// <exception cref="ArgumentNullException"><paramref name="hexString"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="hexString"/> is the wrong length.</exception>
    /// <exception cref="FormatException"><paramref name="hexString"/> contains non-hex characters.</exception>
    public static Key Parse(string hexString)
    {
        ArgumentNullException.ThrowIfNull(hexString);
        if (hexString.Length != Length * 2)
            throw new ArgumentException($"Hex string must be exactly {Length * 2} characters.", nameof(hexString));

        if (TryParse(hexString, out Key key))
            return key;
        else
            throw new Exception("Failed to parse hexstring.");
    }

    /// <summary>
    /// Attempts to parse a hex string into a Key.
    /// </summary>
    /// <param name="hexString">The hex string to parse.</param>
    /// <param name="value">The parsed key, or <see cref="Empty"/> if parsing failed.</param>
    /// <returns><see langword="true"/> if <paramref name="hexString"/> was the right length.</returns>
    /// <exception cref="FormatException"><paramref name="hexString"/> contains non-hex characters.</exception>
    public static bool TryParse(string hexString, out Key value)
    {
        value = Key.Empty;
        if (string.IsNullOrEmpty(hexString))
            return false;
        if (hexString.Length != Length * 2)
            return false;
        byte[] bytes = new byte[Length];
        for (int i = 0; i < Length; i++)
            bytes[i] = byte.Parse(hexString.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        value = new Key(bytes);
        return true;
    }
    #endregion

    #region Comparables
    /// <inheritdoc/>
    public byte[] ToByteArray() => IsEmpty ? [] : (byte[])_value.Clone();

    /// <inheritdoc/>
    public string ToHexString() => Convert.ToHexString(_value ?? []).ToLowerInvariant();

    /// <summary>
    /// Returns the key's bytes as a lowercase hex string, or a placeholder's value as text (a
    /// composite's values separated by commas).
    /// </summary>
    public override string ToString()
        => IsPlaceholder
            ? string.Join(",", Values.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)))
            : ToHexString();

    /// <summary>
    /// Whether both keys hold the same bytes, or the same placeholder values (an <see cref="int"/>
    /// and a <see cref="long"/> of the same number are equal). Keys that hold nothing are never
    /// equal to anything.
    /// </summary>
    public bool Equals(Key? other)
    {
        if (other is null)
            return false;
        if (IsPlaceholder || other.IsPlaceholder)
        {
            if (!IsPlaceholder || !other.IsPlaceholder)
                return false;
            var mine = Values;
            var theirs = other.Values;
            if (mine.Count != theirs.Count)
                return false;
            for (var i = 0; i < mine.Count; i++)
                if (!Normalize(mine[i]).Equals(Normalize(theirs[i])))
                    return false;
            return true;
        }
        if (IsEmpty || other.IsEmpty)
            return false;
        return _value.AsSpan().SequenceEqual(other._value);
    }

    /// <summary>A placeholder value as it's compared: whole numbers as <see cref="long"/>.</summary>
    private static object Normalize(object value)
        => value is int or short or byte or sbyte or ushort or uint ? Convert.ToInt64(value, CultureInfo.InvariantCulture) : value;

    /// <inheritdoc/>
    public override bool Equals(object? obj)
        => obj is Key other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        if (IsPlaceholder)
        {
            var values = new HashCode();
            foreach (var value in Values)
                values.Add(Normalize(value));
            return values.ToHashCode();
        }
        if (IsEmpty)
            return 0;

        var hash = new HashCode();
        hash.AddBytes(_value);
        return hash.ToHashCode();
    }

    /// <summary>
    /// Compares keys by their bytes. Empty (or <see langword="null"/>) keys sort before
    /// non-empty ones.
    /// </summary>
    public int CompareTo(Key? other)
    {
        var otherEmpty = other is null || other.IsEmpty;
        if (IsEmpty || otherEmpty)
            return otherEmpty.CompareTo(IsEmpty);

        return _value.AsSpan().SequenceCompareTo(other!._value);
    }

    /// <summary>
    /// Compares the placeholder <see cref="long"/> value. Returns <c>-1</c> if this key isn't a long placeholder.
    /// </summary>
    public int CompareTo(long other)
        => IsLong ? LongValue.CompareTo(other) : -1;

    /// <summary>
    /// Whether this key is a <see cref="long"/> placeholder for <paramref name="other"/>.
    /// </summary>
    public bool Equals(long other)
        => IsLong && LongValue == other;

    /// <summary>
    /// Whether this key is a <see cref="Guid"/> placeholder for <paramref name="other"/>.
    /// </summary>
    public bool Equals(Guid other)
        => IsGuid && GuidValue == other;

    /// <summary>
    /// Compares the placeholder <see cref="Guid"/> value. Returns <c>-1</c> if this key isn't a Guid placeholder.
    /// </summary>
    public int CompareTo(Guid other)
        => IsGuid ? GuidValue.CompareTo(other) : -1;

    /// <summary>
    /// Compares the placeholder <see cref="int"/> value. Returns <c>-1</c> if this key isn't an int placeholder.
    /// </summary>
    public int CompareTo(int other)
        => IsInt ? IntValue.CompareTo(other) : -1;

    /// <summary>
    /// Whether this key is an <see cref="int"/> placeholder for <paramref name="other"/>.
    /// </summary>
    public bool Equals(int other)
        => IsInt && IntValue == other;

    /// <summary>Equality by <see cref="Equals(Key)"/>. A <see langword="null"/> left operand is never equal.</summary>
    public static bool operator ==(Key? left, Key? right) => left is not null && left.Equals(right);

    /// <summary>Inequality. Two <see langword="null"/> keys are considered equal.</summary>
    public static bool operator !=(Key? left, Key? right)
    {
        if (left is null && right is null) return true;
        if (left is null) return !right!.Equals(left);
        return !left.Equals(right);
    }

    /// <summary>Whether <paramref name="left"/> sorts before <paramref name="right"/>.</summary>
    public static bool operator <(Key? left, Key? right) => left!.CompareTo(right) < 0;

    /// <summary>Whether <paramref name="left"/> sorts before or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(Key? left, Key? right) => left!.CompareTo(right) <= 0;

    /// <summary>Whether <paramref name="left"/> sorts after <paramref name="right"/>.</summary>
    public static bool operator >(Key? left, Key? right) => left!.CompareTo(right) > 0;

    /// <summary>Whether <paramref name="left"/> sorts after or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(Key? left, Key? right) => left!.CompareTo(right) >= 0;
    #endregion

    #region Implicit operators
    /// <summary>Creates a Key from a byte array.</summary>
    public static implicit operator Key(byte[] value) => new(value);
    /// <summary>Gets a copy of the key's bytes.</summary>
    public static implicit operator byte[](Key key) => key.ToByteArray();
    /// <summary>Creates a Key from a hex string.</summary>
    public static implicit operator Key(string hexString) => new(hexString);
    /// <summary>Gets the key's bytes as a hex string.</summary>
    public static implicit operator string(Key key) => key.ToHexString();
    /// <summary>Creates a Key from a BitArray.</summary>
    public static implicit operator Key(BitArray bits) => new(bits);
    /// <summary>Gets the key's bytes as a BitArray.</summary>
    public static implicit operator BitArray(Key key) => new(key.ToByteArray());
    /// <summary>Creates a placeholder Key for a Guid.</summary>
    public static implicit operator Key(Guid guid) => new(guid);
    /// <summary>Gets the placeholder Guid value.</summary>
    public static implicit operator Guid(Key key) => key.GuidValue;
    /// <summary>Creates a placeholder Key for a long.</summary>
    public static implicit operator Key(long value) => new(value);
    /// <summary>Gets the placeholder long value.</summary>
    public static implicit operator long(Key key) => key.LongValue;
    /// <summary>Creates a placeholder Key for an int.</summary>
    public static implicit operator Key(int value) => new(value);
    /// <summary>Gets the placeholder int value.</summary>
    public static implicit operator int(Key key) => key.IntValue;
    #endregion
}
