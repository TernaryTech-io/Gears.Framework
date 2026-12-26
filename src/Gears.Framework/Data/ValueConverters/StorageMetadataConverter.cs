using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using System.Text.Json;
using Gears.Data.Conversion;

namespace Gears.Data;


/// <summary>
/// Stores <see cref="StorageMetadata"/> as a JSON object. Keys are stored verbatim so they
/// round-trip exactly (record ids and caller-chosen names are both used as keys).
/// </summary>
public class StorageMetadataConverter : DataTypeConverter<StorageMetadata, string>
{
    /// <summary>Initializes a new instance of the <see cref="StorageMetadataConverter"/> class.</summary>
    public StorageMetadataConverter()
        : base(v => JsonSerializer.Serialize(v, Options), v => JsonSerializer.Deserialize<StorageMetadata>(v, Options) ?? new())
    {

    }

    internal static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.General);
}
