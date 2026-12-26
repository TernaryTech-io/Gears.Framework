namespace Gears.Data;

/// <summary>
/// What stored files (<see cref="IFileRecord"/>) and folders (<see cref="IFolderRecord"/>) have
/// in common: metadata and tags, a status, who uploaded and deleted them and when (who created
/// them and when is the record's <see cref="IRecord.Version"/>), and the folder they're in.
/// </summary>
public interface IStorageRecord : IFileStorage
{
    /// <summary>Free-form key/value metadata, stored as JSON.</summary>
    StorageMetadata Metadata { get; set; }

    /// <summary>Labels for finding and grouping, stored as JSON.</summary>
    StorageTags Tags { get; set; }

    /// <summary>Whether it's attached to records, orphaned, or deleted (hidden until purged).</summary>
    StorageStatus Status { get; set; }

    /// <summary>When it was uploaded (UTC).</summary>
    DateTime? UploadedAt { get; set; }

    /// <summary>Who uploaded it: an id the caller chooses (Gears.Data has no users of its own).</summary>
    string? UploadedBy { get; set; }

    /// <summary>When it was deleted (UTC), while <see cref="Status"/> has <see cref="StorageStatus.Deleted"/>.</summary>
    DateTime? DeletedAt { get; set; }

    /// <summary>Who deleted it: an id the caller chooses.</summary>
    string? DeletedBy { get; set; }

    /// <summary>Whether it's deleted: hidden, but kept until it's purged.</summary>
    bool IsDeleted { get; }

    /// <summary>
    /// The <see cref="IRecord.Id"/> of the folder it's in; <see langword="null"/> at the top. A
    /// plain key rather than a navigation, so every store maps it the same way (document stores
    /// can't join).
    /// </summary>
    Key? ParentFolderId { get; set; }

    /// <summary>
    /// The folder it's in, when it's been loaded; <see langword="null"/> at the top or when it
    /// hasn't. Not stored: setting it sets <see cref="ParentFolderId"/>.
    /// </summary>
    IFolderRecord? ParentFolder { get; set; }

    /// <summary>
    /// The name of the storage it's in (a connected storage); <see langword="null"/> or empty for
    /// the Project Database's own (<see cref="DatabaseStorageProvider"/>).
    /// </summary>
    string? Storage { get; set; }

    /// <summary>
    /// Its <see cref="StorageEntry.Id"/> in that storage. For a Database file, its content id
    /// (<see cref="IFileRecord.StorageId"/> as text); for a Database folder, none (its folders are
    /// the catalog's own).
    /// </summary>
    string? ExternalId { get; set; }

    /// <summary>Its <see cref="StorageEntry.Path"/> in a storage that has folders; <see langword="null"/> in the Database.</summary>
    string? Path { get; set; }

    /// <summary>When its storage was last seen to have it (UTC), by a scan or a write.</summary>
    DateTime? LastSeenAt { get; set; }
}
