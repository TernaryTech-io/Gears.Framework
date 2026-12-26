namespace Gears.Data;

/// <summary>
/// Where files' content is kept: the Project Database's chunks, a folder or share, a bucket, or a
/// file service. A provider knows nothing about the file catalog (<see cref="FileRecord"/>s); it
/// reads and writes entries in its own storage.
/// </summary>
/// <remarks>
/// <para>
/// Every provider lists, gets, reads, writes and deletes. What else it does is in
/// <see cref="Capabilities"/>; a member whose capability is missing throws
/// <see cref="StorageNotSupportedException"/>.
/// </para>
/// <para>
/// Content is always streamed: <see cref="WriteAsync"/> reads its stream once, and
/// <see cref="OpenReadAsync"/>'s stream reads the storage as it's read. Neither holds a whole
/// file in memory.
/// </para>
/// <para>
/// Deleting is idempotent (deleting what's already gone succeeds), since automation nodes can
/// run more than once.
/// </para>
/// </remarks>
public interface IStorageProvider
{
    /// <summary>The page size listings use when none is given.</summary>
    const int DefaultPageSize = 500;

    /// <summary>The largest page a listing returns.</summary>
    const int MaxPageSize = 10_000;

    /// <summary>The kind of storage, such as <c>Database</c> or <c>Path</c>.</summary>
    string Kind { get; }

    /// <summary>What the provider can do beyond the basic operations.</summary>
    StorageCapabilities Capabilities { get; }

    /// <summary>One page of a folder's entries.</summary>
    /// <param name="folder">The folder's <see cref="StorageEntry.Id"/>; null (or empty) for the root. Storages without <see cref="StorageCapabilities.Folders"/> only have the root.</param>
    /// <param name="cursor">The previous page's <see cref="StoragePage.Cursor"/>; null for the first page.</param>
    /// <param name="pageSize">How many entries at most, 1 to <see cref="MaxPageSize"/>.</param>
    /// <param name="token">A token to cancel the listing.</param>
    Task<StoragePage> ListAsync(string? folder = null, string? cursor = null, int pageSize = DefaultPageSize, CancellationToken token = default);

    /// <summary>The entry with the id, or null when there's none.</summary>
    /// <param name="id">The entry's <see cref="StorageEntry.Id"/>.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<StorageEntry?> GetAsync(string id, CancellationToken token = default);

    /// <summary>
    /// A stream over the entry's content, or the range of it. The caller disposes it. Reading
    /// the whole content from the start checks its hash where the storage keeps one, and throws
    /// <see cref="FileStorageException"/> on a mismatch.
    /// </summary>
    /// <param name="entry">A file entry.</param>
    /// <param name="range">The part to read; null for all of it. A range past the end is cut at the end.</param>
    /// <param name="token">A token to cancel opening the content.</param>
    /// <exception cref="FileStorageException">The content is gone.</exception>
    Task<Stream> OpenReadAsync(StorageEntry entry, ByteRange? range = null, CancellationToken token = default);

    /// <summary>Writes a file from the stream, read once from where it is.</summary>
    /// <param name="folder">The folder's <see cref="StorageEntry.Id"/>; null for the root.</param>
    /// <param name="name">The file's name.</param>
    /// <param name="content">The content.</param>
    /// <param name="options">How to write; null for the defaults.</param>
    /// <param name="token">A token to cancel the write; a cancelled write leaves nothing behind.</param>
    /// <returns>The new entry.</returns>
    Task<StorageEntry> WriteAsync(string? folder, string name, Stream content, StorageWriteOptions? options = null, CancellationToken token = default);

    /// <summary>Makes a folder (<see cref="StorageCapabilities.Folders"/>).</summary>
    /// <param name="folder">The parent folder's id; null for the root.</param>
    /// <param name="name">The new folder's name.</param>
    /// <param name="token">A token to cancel the call.</param>
    /// <returns>The folder's entry.</returns>
    Task<StorageEntry> CreateFolderAsync(string? folder, string name, CancellationToken token = default);

    /// <summary>Deletes the entry (a folder with everything in it). Deleting an entry that's already gone succeeds.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task DeleteAsync(StorageEntry entry, CancellationToken token = default);

    /// <summary>Moves or renames the entry (<see cref="StorageCapabilities.Rename"/> or <see cref="StorageCapabilities.ServerMove"/>).</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="folder">The folder to move it to; null for the root.</param>
    /// <param name="name">Its new name; null to keep it.</param>
    /// <param name="token">A token to cancel the call.</param>
    /// <returns>The entry where it is now.</returns>
    Task<StorageEntry> MoveAsync(StorageEntry entry, string? folder, string? name = null, CancellationToken token = default);

    /// <summary>Copies the entry inside this storage (<see cref="StorageCapabilities.ServerCopy"/>).</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="folder">The folder to copy it to; null for the root.</param>
    /// <param name="name">The copy's name; null for the same name.</param>
    /// <param name="token">A token to cancel the call.</param>
    /// <returns>The copy.</returns>
    Task<StorageEntry> CopyAsync(StorageEntry entry, string? folder, string? name = null, CancellationToken token = default);

    /// <summary>What changed since <paramref name="since"/> (<see cref="StorageCapabilities.Changes"/>).</summary>
    /// <param name="since">The last <see cref="StorageChangeSet.Token"/>; null to start, which returns a token for now and no changes.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<StorageChangeSet> ChangesAsync(string? since, CancellationToken token = default);
}
