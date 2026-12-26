namespace Gears.Data;

/// <summary>
/// The stored content of one file, for stores with no native file storage. The bytes live in
/// <see cref="DataChunk"/> rows whose <see cref="DataChunk.StorageId"/> is this item's
/// <see cref="IRecord.Id"/>.
/// </summary>
[DbTable(nameof(StorageItem), Schema = "storage")]
public class StorageItem : RecordBase, IStorageItem
{
    /// <inheritdoc/>
    public long Length { get; set; }

    /// <inheritdoc/>
    public int ChunkSize { get; set; }

    /// <inheritdoc/>
    public long ChunkCount { get; set; }

    /// <inheritdoc/>
    public string? Sha256 { get; set; }

    /// <inheritdoc/>
    public bool Pending { get; set; }
}

/// <summary>
/// The stored content of one file.
/// </summary>
public interface IStorageItem : IFileStorage
{
    /// <summary>The content's length in bytes.</summary>
    long Length { get; set; }

    /// <summary>The size, in bytes, of every chunk but the last.</summary>
    int ChunkSize { get; set; }

    /// <summary>The number of <see cref="DataChunk"/>s holding the content.</summary>
    long ChunkCount { get; set; }

    /// <summary>The lowercase hex SHA-256 of the content, or <see langword="null"/> when not computed.</summary>
    string? Sha256 { get; set; }

    /// <summary>
    /// Whether it's still being uploaded in parts (an upload session): it isn't listed, and it
    /// has no hash until it's finished.
    /// </summary>
    bool Pending { get; set; }
}
