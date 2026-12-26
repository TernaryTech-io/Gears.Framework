using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Gears.Data.Api;

/// <summary>
/// Round-trips <see cref="IRecord.TimeStamp"/>, which is typed <see cref="object"/>. Without it a
/// posted timestamp deserializes as a <see cref="JsonElement"/>, which no data source can use as
/// a concurrency token. Row versions (<see cref="byte"/>[]) are written as base64 by default, so
/// strings that are valid base64 read back as bytes; numbers read as <see cref="long"/>.
/// </summary>
public class TimeStampJsonConverter : JsonConverter<object>
{
    /// <inheritdoc/>
    public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.Number:
                return reader.GetInt64();
            case JsonTokenType.String:
                return reader.TryGetBytesFromBase64(out var bytes) ? bytes : reader.GetString();
            default:
                using (var document = JsonDocument.ParseValue(ref reader))
                    return document.RootElement.Clone();
        }
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, value, value.GetType(), options);

    /// <summary>
    /// A <see cref="JsonTypeInfo"/> modifier applying this converter to the
    /// <see cref="IRecord.TimeStamp"/> property of every record type.
    /// </summary>
    /// <param name="typeInfo">The type info being built.</param>
    public static void ApplyToRecords(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object || !typeInfo.Type.IsAssignableTo(typeof(IRecord)))
            return;
        foreach (var property in typeInfo.Properties)
        {
            if (property.PropertyType == typeof(object)
                && property.AttributeProvider is PropertyInfo { Name: nameof(IRecord.TimeStamp) })
                property.CustomConverter = new TimeStampJsonConverter();
        }
    }
}
