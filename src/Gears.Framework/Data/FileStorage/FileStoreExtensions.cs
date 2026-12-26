namespace Gears.Data;

/// <summary>
/// Working with a file store's records without their content: listing files, deleting
/// (hiding) and restoring them, and setting their tags. They work on every provider's file
/// store, through its records (<see cref="IDataSource{TRecord, TKey}"/> over
/// <see cref="IFileStorage"/>). Purging, which removes the content too, is
/// <see cref="IFileStore.DeleteFile"/>.
/// </summary>
public static class FileStoreExtensions
{
    /// <summary>The store's file records, without their content.</summary>
    /// <param name="store">The file store.</param>
    /// <param name="includeDeleted">Whether to include deleted (hidden) files.</param>
    public static List<FileRecord> ListFiles(this IFileStore store, bool includeDeleted = false)
    {
        var files = Records(store).Query<FileRecord>(q => q.ToList()).ToList();
        return includeDeleted ? files : [.. files.Where(f => !f.IsDeleted)];
    }

    /// <summary>The file record with <paramref name="id"/>, without its content.</summary>
    /// <exception cref="Exception">No file record has that id.</exception>
    public static FileRecord FetchFileRecord(this IFileStore store, Key id)
        => Records(store).Fetch<FileRecord>(id);

    /// <summary>
    /// Deletes the file: it's marked <see cref="StorageStatus.Deleted"/> and hidden, and its content
    /// and links are kept until it's purged (<see cref="IFileStore.DeleteFile"/>). Deleting a
    /// deleted file changes nothing.
    /// </summary>
    /// <param name="store">The file store.</param>
    /// <param name="id">The file record's id.</param>
    /// <param name="deletedBy">Who deleted it: an id the caller chooses.</param>
    /// <returns>The file record.</returns>
    public static FileRecord HideFile(this IFileStore store, Key id, string? deletedBy = null)
    {
        var record = store.FetchFileRecord(id);
        if (record.IsDeleted)
            return record;
        record.Status |= StorageStatus.Deleted;
        record.DeletedAt = DateTime.UtcNow;
        record.DeletedBy = deletedBy;
        return Records(store).Update(record);
    }

    /// <summary>Restores a deleted file, bringing back the status it had. Restoring a file that isn't deleted changes nothing.</summary>
    /// <returns>The file record.</returns>
    public static FileRecord RestoreFile(this IFileStore store, Key id)
    {
        var record = store.FetchFileRecord(id);
        if (!record.IsDeleted)
            return record;
        record.Status &= ~StorageStatus.Deleted;
        record.DeletedAt = null;
        record.DeletedBy = null;
        return Records(store).Update(record);
    }

    /// <summary>Replaces the file's tags (trimmed, without blanks or duplicates, ignoring case).</summary>
    /// <returns>The file record.</returns>
    public static FileRecord SetTags(this IFileStore store, Key id, IEnumerable<string> tags)
    {
        var record = store.FetchFileRecord(id);
        record.Tags = new StorageTags(tags);
        return Records(store).Update(record);
    }

    /// <summary>Saves changes to a file record's details (name, metadata, status, tags), leaving its content as it is.</summary>
    /// <returns>The saved record.</returns>
    public static FileRecord SaveFileRecord(this IFileStore store, FileRecord record)
        => Records(store).Update(record);

    private static IDataSource<IFileStorage, Key> Records(IFileStore store)
        => store as IDataSource<IFileStorage, Key>
           ?? throw new NotSupportedException($"{store.GetType().Name} doesn't keep its file records as a data source.");
}
