namespace Gears.Data;

/// <summary>
/// One fixed-size slice of a file's content, for stores with no native file storage. Chunks
/// reference their <see cref="StorageItem"/> by a plain key rather than a navigation, so the
/// model maps the same way on every provider (including document stores that can't join).
/// </summary>
[DbTable(nameof(DataChunk), Schema = "storage")]
public class DataChunk : RecordBase, IDataChunk
{
    /// <inheritdoc/>
    [DbIndex(GroupId = 0, Unique = true)]
    public Key StorageId { get; set; } = null!;

    /// <inheritdoc/>
    [DbIndex(GroupId = 0, Unique = true)]
    public int Order { get; set; }

    /// <inheritdoc/>
    public byte[] Data { get; set; } = [];
}

/// <summary>
/// One slice of a stored file's content.
/// </summary>
public interface IDataChunk : IFileStorage
{
    /// <summary>The <see cref="IRecord.Id"/> of the <see cref="StorageItem"/> the chunk belongs to.</summary>
    Key StorageId { get; set; }

    /// <summary>The chunk's zero-based position within the file.</summary>
    int Order { get; set; }

    /// <summary>The chunk's bytes; every chunk but the last is <see cref="StorageItem.ChunkSize"/> long.</summary>
    byte[] Data { get; set; }
}
