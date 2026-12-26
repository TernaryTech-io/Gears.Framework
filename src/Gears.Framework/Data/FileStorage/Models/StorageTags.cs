using System.Text.Json;
using Gears.Data.Conversion;

namespace Gears.Data;

/// <summary>A stored file's or folder's tags: labels for finding and grouping them. Kept trimmed, without blanks or duplicates (ignoring case).</summary>
public class StorageTags : List<string>
{
    /// <summary>Creates an empty set of tags.</summary>
    public StorageTags() { }

    /// <summary>Creates tags from <paramref name="tags"/>, trimmed, without blanks or duplicates (ignoring case).</summary>
    public StorageTags(IEnumerable<string> tags) => AddRange(Normalize(tags));

    /// <summary>The tags trimmed, without blanks or duplicates (ignoring case), in their first order.</summary>
    public static IEnumerable<string> Normalize(IEnumerable<string> tags)
        => tags.Select(t => t?.Trim() ?? "").Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether it has <paramref name="tag"/>, ignoring case.</summary>
    public bool Has(string tag) => this.Any(t => string.Equals(t, tag?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc/>
    public override string ToString() => JsonSerializer.Serialize(this, StorageMetadataConverter.Options);
}

/// <summary>Stores <see cref="StorageTags"/> as a JSON array.</summary>
public class StorageTagsConverter : DataTypeConverter<StorageTags, string>
{
    /// <summary>Initializes a new instance of the <see cref="StorageTagsConverter"/> class.</summary>
    public StorageTagsConverter()
        : base(v => JsonSerializer.Serialize(v, StorageMetadataConverter.Options),
               v => string.IsNullOrWhiteSpace(v) ? new() : JsonSerializer.Deserialize<StorageTags>(v, StorageMetadataConverter.Options) ?? new())
    {
    }
}
