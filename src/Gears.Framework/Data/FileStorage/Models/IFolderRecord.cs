namespace Gears.Data;

/// <summary>
/// A folder in file storage: its name, and what it shares with files (<see cref="IStorageRecord"/>:
/// metadata, tags, status, who uploaded and deleted it, and the folder it's in).
/// </summary>
public interface IFolderRecord : IStorageRecord
{
    /// <summary>The folder's name.</summary>
    string Name { get; set; }
}

/// <summary>
/// A folder in file storage. Files (<see cref="FileRecord"/>) and folders say which folder
/// they're in by <see cref="IStorageRecord.ParentFolderId"/>.
/// </summary>
[DbTable(nameof(FolderRecord), Schema = "storage")]
public class FolderRecord : RecordBase, IFolderRecord
{
    private IFolderRecord? _parentFolder;

    /// <inheritdoc/>
    public string Name { get; set; } = string.Empty;

    /// <inheritdoc/>
    [DbHasConversion<string, StorageMetadataConverter>]
    public StorageMetadata Metadata { get; set; } = [];

    /// <inheritdoc/>
    [DbHasConversion<string, StorageTagsConverter>]
    public StorageTags Tags { get; set; } = [];

    /// <inheritdoc/>
    public StorageStatus Status { get; set; }

    /// <inheritdoc/>
    public DateTime? UploadedAt { get; set; }

    /// <inheritdoc/>
    public string? UploadedBy { get; set; }

    /// <inheritdoc/>
    public DateTime? DeletedAt { get; set; }

    /// <inheritdoc/>
    public string? DeletedBy { get; set; }

    /// <inheritdoc/>
    [DbIgnore]
    public bool IsDeleted => Status.HasFlag(StorageStatus.Deleted);

    /// <inheritdoc/>
    public Key? ParentFolderId { get; set; }

    /// <inheritdoc/>
    public string? Storage { get; set; }

    /// <inheritdoc/>
    public string? ExternalId { get; set; }

    /// <inheritdoc/>
    public string? Path { get; set; }

    /// <inheritdoc/>
    public DateTime? LastSeenAt { get; set; }

    /// <inheritdoc/>
    [DbIgnore]
    public IFolderRecord? ParentFolder
    {
        get => _parentFolder;
        set
        {
            _parentFolder = value;
            ParentFolderId = value?.Id;
        }
    }

    /// <summary>Adds an entry linking the folder to <paramref name="record"/> (its id → its type name).</summary>
    /// <returns>This record, for chaining.</returns>
    public FolderRecord AddMetaData<T>(T record) where T : IRecord
    {
        Metadata.Add(record.Id, record.GetType().Name);
        return this;
    }

    /// <summary>Adds a metadata entry.</summary>
    /// <returns>This record, for chaining.</returns>
    public FolderRecord AddMetadata(string key, string value)
    {
        Metadata.Add(key, value);
        return this;
    }
}
