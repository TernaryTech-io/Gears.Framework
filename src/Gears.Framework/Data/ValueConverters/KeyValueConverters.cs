using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.EntityFrameworkCore.ValueGeneration;
using System.Collections;
using Gears.Data.Conversion;

namespace Gears.Data;

/// <summary>
/// EF Core value generator for <see cref="IRecord.Version"/>: increments the version of
/// modified records, and creates a fresh version otherwise.
/// </summary>
public class VersionValueGenerator : ValueGenerator<Version>
{
    /// <inheritdoc/>
    public override bool GeneratesTemporaryValues => false;

    /// <inheritdoc/>
    public override Version Next(EntityEntry entry)
    {
        if (entry.State == EntityState.Modified && entry.Entity is IRecord r)
            return r.Version.Update();
        return new Version(DateTime.UtcNow);
    }
}

/// <summary>
/// EF Core value generator producing a new <see cref="Key"/> for each added record.
/// </summary>
public class KeyValueGenerator : ValueGenerator<Key>
{
    /// <inheritdoc/>
    public override bool GeneratesTemporaryValues => false;

    /// <inheritdoc/>
    public override Key Next(EntityEntry entry)
        => Key.NewKey();
}

/// <summary>
/// EF Core value converter storing <see cref="DateTime"/> values as UTC and reading them back as local time.
/// </summary>
public class DateTimeToUTC : DataTypeConverter<DateTime, DateTime>
{
    /// <summary>Initializes a new instance of the <see cref="DateTimeToUTC"/> class.</summary>
    public DateTimeToUTC() : base(x => x.ToUniversalTime(), x => x.ToLocalTime()) { }
}

/// <summary>
/// EF Core value converter storing a <see cref="Key"/> as its placeholder <see cref="long"/> value.
/// </summary>
public class KeyLongConverter : DataTypeConverter<Key, long>
{
    /// <summary>Initializes a new instance of the <see cref="KeyLongConverter"/> class.</summary>
    public KeyLongConverter() : base(v => v.LongValue, v => new Key(v))
    {
    }
}

/// <summary>
/// EF Core value converter storing a <see cref="long"/> as a placeholder <see cref="Key"/>.
/// </summary>
public class LongKeyConverter : DataTypeConverter<long, Key>
{
    /// <summary>Initializes a new instance of the <see cref="LongKeyConverter"/> class.</summary>
    public LongKeyConverter() : base(v => new Key(v), v => v.LongValue)
    {
    }
}

/// <summary>
/// EF Core value converter storing a <see cref="Key"/> as its placeholder <see cref="int"/> value.
/// </summary>
public class KeyIntConverter : DataTypeConverter<Key, int>
{
    /// <summary>Initializes a new instance of the <see cref="KeyIntConverter"/> class.</summary>
    public KeyIntConverter() : base(v => v.IntValue, v => new Key(v))
    {
    }
}

/// <summary>
/// EF Core value converter storing an <see cref="int"/> as a placeholder <see cref="Key"/>.
/// </summary>
public class IntKeyConverter : DataTypeConverter<int, Key>
{
    /// <summary>Initializes a new instance of the <see cref="IntKeyConverter"/> class.</summary>
    public IntKeyConverter() : base(v => new Key(v), v => v.IntValue)
    {
    }
}

/// <summary>
/// EF Core value converter storing a <see cref="Key"/> as its placeholder <see cref="Guid"/> value.
/// </summary>
public class KeyGuidConverter : DataTypeConverter<Key, Guid>
{
    /// <summary>Initializes a new instance of the <see cref="KeyGuidConverter"/> class.</summary>
    public KeyGuidConverter() : base(v => v.GuidValue, v => new Key(v))
    {
    }
}

/// <summary>
/// EF Core value converter storing a <see cref="Guid"/> as a placeholder <see cref="Key"/>.
/// </summary>
public class GuidKeyConverter : DataTypeConverter<Guid, Key>
{
    /// <summary>Initializes a new instance of the <see cref="GuidKeyConverter"/> class.</summary>
    public GuidKeyConverter() : base(v => new Key(v), v => v.GuidValue)
    {
    }
}

/// <summary>
/// EF Core value converter storing a <see cref="Key"/> as a <see cref="BitArray"/>.
/// </summary>
public class KeyBitArrayConverter : DataTypeConverter<Key, BitArray>
{
    /// <summary>Initializes a new instance of the <see cref="KeyBitArrayConverter"/> class.</summary>
    public KeyBitArrayConverter() : base(v => new BitArray(v.ToByteArray()), v => new Key(v))
    {
    }
}

/// <summary>
/// EF Core value converter storing a <see cref="BitArray"/> as a <see cref="Key"/>.
/// </summary>
public class BitArrayKeyConverter : DataTypeConverter<BitArray, Key>
{
    /// <summary>Initializes a new instance of the <see cref="BitArrayKeyConverter"/> class.</summary>
    public BitArrayKeyConverter() : base(v => new Key(v), v => new BitArray(v.ToByteArray()))
    {
    }
}

/// <summary>
/// EF Core value converter storing a <see cref="Key"/> as its 12-byte array.
/// </summary>
public class KeyByteConverter : DataTypeConverter<Key, byte[]>
{
    /// <summary>Initializes a new instance of the <see cref="KeyByteConverter"/> class.</summary>
    public KeyByteConverter() : base(v => v.ToByteArray(), v => new Key(v))
    {
    }
}

/// <summary>
/// EF Core value converter storing a <see cref="Key"/> as its hex string.
/// </summary>
public class KeyStringConverter : DataTypeConverter<Key, string>
{
    /// <summary>Initializes a new instance of the <see cref="KeyStringConverter"/> class.</summary>
    public KeyStringConverter() : base(v => v.ToString(), v => new Key(v))
    {
    }
}

/// <summary>
/// EF Core value converter storing a hex string as a <see cref="Key"/>.
/// </summary>
public class StringKeyConverter : DataTypeConverter<string, Key>
{
    /// <summary>Initializes a new instance of the <see cref="StringKeyConverter"/> class.</summary>
    public StringKeyConverter() : base(v => new Key(v), v => v.ToString())
    {
    }
}

/// <summary>
/// EF Core value converter storing a <see cref="Key"/> as <typeparamref name="T"/>
/// (<see cref="T:byte[]"/>, <see cref="string"/>, <see cref="long"/>, <see cref="int"/>,
/// <see cref="Guid"/> or <see cref="BitArray"/>).
/// </summary>
/// <typeparam name="T">The storage type.</typeparam>
public class KeyConverter<T> : DataTypeConverter<Key, T>
{
    /// <summary>Initializes a new instance of the <see cref="KeyConverter{T}"/> class.</summary>
    public KeyConverter() : base(v => Key.GetValue<T>(v), v => Key.DynamicCreate(v!))
    {
    }
}

/// <summary>
/// EF Core value converter storing a <see cref="Version"/> as a JSON string, for providers with no
/// native mapping for the struct.
/// </summary>
/// <remarks>
/// Reading is forgiving (<see cref="Read"/>): a row written outside Gears.Data (a hand-written
/// <c>INSERT</c>, an import) may hold <c>1</c>, a date or nothing in its version column, and one
/// such row must not fail every query of its table. The next save writes the JSON.
/// </remarks>
public class VersionJsonConverter : DataTypeConverter<Version, string>
{
    /// <summary>Initializes a new instance of the <see cref="VersionJsonConverter"/> class.</summary>
    public VersionJsonConverter()
        : base(v => System.Text.Json.JsonSerializer.Serialize(v, (System.Text.Json.JsonSerializerOptions?)null),
               v => Read(v))
    {
    }

    /// <summary>
    /// A stored version: Gears.Data's JSON object as it was written; otherwise a version made
    /// from what's there. A number is that version number, and a date is version 1 updated then.
    /// Anything else (empty, or text that doesn't read) is version 1. Those have no time or user
    /// (<see cref="DateTime.MinValue"/>, empty), so reading the same row twice gives equal versions.
    /// </summary>
    /// <param name="stored">The column's text.</param>
    public static Version Read(string? stored)
    {
        var text = stored?.Trim();
        if (string.IsNullOrEmpty(text))
            return Unstamped(1, null);
        if (text[0] == '{')
        {
            try
            {
                return System.Text.Json.JsonSerializer.Deserialize<Version>(text, (System.Text.Json.JsonSerializerOptions?)null);
            }
            catch (System.Text.Json.JsonException)
            {
                return Unstamped(1, null);
            }
        }
        // A JSON string ("1", "2026-01-31") holds the text to read.
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            try
            {
                text = System.Text.Json.JsonSerializer.Deserialize<string>(text)?.Trim() ?? string.Empty;
            }
            catch (System.Text.Json.JsonException)
            {
                text = text[1..^1].Trim();
            }
        }
        if (long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var number))
            return Unstamped(number, null);
        if (DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at))
            return Unstamped(1, DateTime.SpecifyKind(at, DateTimeKind.Utc));
        return Unstamped(1, null);
    }

    private static Version Unstamped(long number, DateTime? at)
    {
        var when = at ?? DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
        return new Version
        {
            VersionNum = number,
            CreatedAt = when,
            UpdatedAt = when,
            CreatedBy = string.Empty,
            UpdatedBy = string.Empty
        };
    }
}
