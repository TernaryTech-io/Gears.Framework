using System.Text.Json;

namespace Gears.Data;

/// <summary>A stored file's or folder's free-form metadata: text keys and text values, stored as JSON.</summary>
public class StorageMetadata : Dictionary<string, string>
{
    /// <summary>Adds an entry linking it to <paramref name="record"/> (its id → its type name).</summary>
    /// <returns>This metadata, for chaining.</returns>
    public StorageMetadata AddRecord<T>(T record) where T : IRecord
    {
        Add(record.Id, record.GetType().Name);
        return this;
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        return JsonSerializer.Serialize(this, StorageMetadataConverter.Options);
    }
}
