using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gears.Data.Api;

/// <summary>
/// Serializes a <see cref="Key"/> as the text the dynamic API accepts in routes: a 24-character
/// hex string for an ObjectId key, a number for a <see cref="long"/>/<see cref="int"/>
/// placeholder, a GUID string for a <see cref="Guid"/> placeholder, and <see langword="null"/>
/// for a null key.
/// </summary>
public class KeyJsonConverter : JsonConverter<Key>
{
    /// <inheritdoc/>
    public override Key? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.Number => new Key(reader.GetInt64()),
            JsonTokenType.String => TryParse(reader.GetString(), out var key)
                ? key
                : throw new JsonException($"'{reader.GetString()}' is not a valid key."),
            _ => throw new JsonException($"Unexpected token {reader.TokenType} reading a key.")
        };

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, Key value, JsonSerializerOptions options)
    {
        if (value.IsNull)
            writer.WriteNullValue();
        else if (value.IsLong || value.IsInt)
            writer.WriteNumberValue(value.LongValue);
        else if (value.IsGuid)
            writer.WriteStringValue(value.GuidValue);
        else if (value.IsPlaceholder)
            // A text key's value, or a composite's values separated by commas (as routes take them).
            writer.WriteStringValue(value.ToString());
        else
            writer.WriteStringValue(value.ToHexString());
    }

    /// <summary>
    /// Parses key text: 24 hex characters as an ObjectId key, otherwise a GUID or an integer as a
    /// placeholder key.
    /// </summary>
    /// <param name="text">The text to parse.</param>
    /// <param name="key">The parsed key, or <see langword="null"/>.</param>
    /// <returns>Whether <paramref name="text"/> was a valid key.</returns>
    public static bool TryParse(string? text, out Key key)
    {
        key = null!;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        if (text.Length == Key.Length * 2 && text.All(char.IsAsciiHexDigit))
            key = Key.Parse(text);
        else if (Guid.TryParse(text, out var guid))
            key = new Key(guid);
        else if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            key = new Key(number);
        return key is not null;
    }
}
