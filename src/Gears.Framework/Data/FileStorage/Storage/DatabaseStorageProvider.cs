using System.Globalization;

namespace Gears.Data;

/// <summary>
/// The Project Database's file content as an <see cref="IStorageProvider"/>: the content a
/// provider's file store keeps (chunk rows, or LiteDB's own file storage), through its
/// <see cref="IFileStore.Content"/>.
/// </summary>
/// <remarks>
/// <para>
/// It's a flat store: entries are content ids (a <see cref="FileRecord.StorageId"/>), with no
/// names or folders of their own. The file catalog (<see cref="FileRecord"/>,
/// <see cref="FolderRecord"/>) is where a Database file's name and folder live, so writing
/// ignores the name except in logs, and only the root can be listed.
/// </para>
/// <para>
/// Each call opens a file store and disposes it, as <see cref="IDataSourceProvider"/> calls do.
/// A stream from <see cref="OpenReadAsync"/> keeps its file store open until it's disposed.
/// </para>
/// </remarks>
/// <param name="openFileStore">Opens a file store, such as <see cref="IDataSourceProvider.OpenFileStore"/>.</param>
public sealed class DatabaseStorageProvider(Func<IFileStore> openFileStore) : IStorageProvider, IStorageUploads
{
    /// <summary>The <see cref="Kind"/> of the Project Database's storage.</summary>
    public const string StorageKind = "Database";

    /// <summary>The <see cref="StorageEntry.Properties"/> key for a chunked store's chunk size.</summary>
    public const string ChunkSizeProperty = "chunkSize";

    /// <summary>The <see cref="StorageEntry.Properties"/> key for a chunked store's chunk count.</summary>
    public const string ChunkCountProperty = "chunkCount";

    /// <summary>The provider over a data source provider's file store.</summary>
    /// <param name="provider">The data source provider.</param>
    public static DatabaseStorageProvider For(IDataSourceProvider provider) => new(provider.OpenFileStore);

    /// <inheritdoc/>
    public string Kind => StorageKind;

    /// <inheritdoc/>
    public StorageCapabilities Capabilities => StorageCapabilities.RangeReads | StorageCapabilities.Multipart;

    /// <inheritdoc/>
    public async Task<StoragePage> ListAsync(string? folder = null, string? cursor = null, int pageSize = IStorageProvider.DefaultPageSize, CancellationToken token = default)
    {
        RequireRoot(folder);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, IStorageProvider.MaxPageSize);
        using var store = openFileStore();
        var page = await Content(store).ListContentAsync(cursor, pageSize, token);
        return new([.. page.Items.Select(Entry)], page.Cursor);
    }

    /// <inheritdoc/>
    public async Task<StorageEntry?> GetAsync(string id, CancellationToken token = default)
    {
        if (!TryKey(id, out var key))
            return null;
        using var store = openFileStore();
        return await Content(store).FindContentAsync(key, token) is { Pending: false } content ? Entry(content) : null;
    }

    /// <inheritdoc/>
    public async Task<Stream> OpenReadAsync(StorageEntry entry, ByteRange? range = null, CancellationToken token = default)
    {
        var key = RequireKey(entry);
        var store = openFileStore();
        try
        {
            var files = Content(store);
            var content = await files.FindContentAsync(key, token)
                ?? throw new FileStorageException($"The content {entry.Id} is gone.");
            var stream = files.OpenContent(content, range?.Offset ?? 0, range?.Length);
            return StorageStreams.OwnedBy(stream, store);
        }
        catch
        {
            store.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    /// <remarks>The name is only logged, and <paramref name="folder"/> must be the root: the catalog keeps names and folders.</remarks>
    public async Task<StorageEntry> WriteAsync(string? folder, string name, Stream content, StorageWriteOptions? options = null, CancellationToken token = default)
    {
        RequireRoot(folder);
        ArgumentNullException.ThrowIfNull(content);
        using var store = openFileStore();
        var files = Content(store);
        var stored = await files.WriteContentAsync(content, name, token);
        if (options?.Length is { } expected && expected != stored.Length)
        {
            await files.DeleteContentAsync(stored.Id, CancellationToken.None);
            throw new FileStorageException($"{name} was {stored.Length} bytes, not the {expected} it was said to be, so it wasn't kept.");
        }
        return Entry(stored) with { ContentType = options?.ContentType };
    }

    /// <inheritdoc/>
    public async Task DeleteAsync(StorageEntry entry, CancellationToken token = default)
    {
        if (!TryKey(entry.Id, out var key))
            return;
        using var store = openFileStore();
        await Content(store).DeleteContentAsync(key, token);
    }

    /// <inheritdoc/>
    public Task<StorageEntry> CreateFolderAsync(string? folder, string name, CancellationToken token = default)
        => throw NotSupported("make folders; a Database file's folder is kept in the catalog");

    /// <inheritdoc/>
    public Task<StorageEntry> MoveAsync(StorageEntry entry, string? folder, string? name = null, CancellationToken token = default)
        => throw NotSupported("move or rename content; a Database file's name and folder are kept in the catalog");

    /// <inheritdoc/>
    public Task<StorageEntry> CopyAsync(StorageEntry entry, string? folder, string? name = null, CancellationToken token = default)
        => throw NotSupported("copy content itself; read it and write it again");

    /// <inheritdoc/>
    public Task<StorageChangeSet> ChangesAsync(string? since, CancellationToken token = default)
        => throw NotSupported("report changes; only Gears writes to it, so the catalog is always current");

    /// <inheritdoc/>
    /// <remarks>The upload's id is its pending content's id; the name is only logged.</remarks>
    public long MinimumPartSize => 0;

    /// <inheritdoc/>
    public async Task<StorageUpload> StartUploadAsync(string? folder, string name, long? length = null, CancellationToken token = default)
    {
        RequireRoot(folder);
        using var store = openFileStore();
        var content = await Content(store).StartContentAsync(name, token);
        return new StorageUpload(content.Id.ToString(), 0);
    }

    /// <inheritdoc/>
    public async Task<StorageUpload> SendPartAsync(string uploadId, long offset, Stream part, CancellationToken token = default)
    {
        var key = RequireUpload(uploadId);
        using var store = openFileStore();
        var content = await Content(store).AppendContentAsync(key, offset, part, token);
        return new StorageUpload(uploadId, content.Length);
    }

    /// <inheritdoc/>
    public async Task<StorageUpload?> GetUploadAsync(string uploadId, CancellationToken token = default)
    {
        if (!TryKey(uploadId, out var key))
            return null;
        using var store = openFileStore();
        return await Content(store).FindContentAsync(key, token) is { Pending: true } content ? new StorageUpload(uploadId, content.Length) : null;
    }

    /// <inheritdoc/>
    public async Task<StorageEntry> CompleteUploadAsync(string uploadId, StorageWriteOptions? options = null, string? sha256 = null, CancellationToken token = default)
    {
        var key = RequireUpload(uploadId);
        using var store = openFileStore();
        var files = Content(store);
        var pending = await files.FindContentAsync(key, token);
        if (pending is not { Pending: true })
            throw new FileStorageException($"There's no upload {uploadId} to complete.");
        if (options?.Length is { } expected && expected != pending.Length)
            throw new FileStorageException($"The upload {uploadId} has received {pending.Length} bytes, not the {expected} it's for.");
        var content = await files.FinishContentAsync(key, sha256, token);
        return Entry(content) with { ContentType = options?.ContentType };
    }

    /// <inheritdoc/>
    public async Task AbortUploadAsync(string uploadId, CancellationToken token = default)
    {
        if (!TryKey(uploadId, out var key))
            return;
        using var store = openFileStore();
        var files = Content(store);
        if (await files.FindContentAsync(key, token) is { Pending: true })
            await files.DeleteContentAsync(key, token);
    }

    private static Key RequireUpload(string uploadId)
        => TryKey(uploadId, out var key) ? key : throw new FileStorageException($"'{uploadId}' isn't a Database upload.");

    private static IFileContentStore Content(IFileStore store) => store.Content;

    private static StorageEntry Entry(StoredContent content)
    {
        var id = content.Id.ToString();
        var properties = new Dictionary<string, string>();
        if (content.ChunkSize is { } size)
            properties[ChunkSizeProperty] = size.ToString(CultureInfo.InvariantCulture);
        if (content.ChunkCount is { } count)
            properties[ChunkCountProperty] = count.ToString(CultureInfo.InvariantCulture);
        return new StorageEntry
        {
            Id = id,
            Path = "/" + id,
            Name = id,
            Size = content.Length,
            CreatedAt = content.StoredAt,
            ModifiedAt = content.StoredAt,
            ETag = content.Sha256 ?? id,
            Hash = content.Sha256 is { } sha256 ? new StorageHash(StorageHash.Sha256, sha256) : null,
            Properties = properties
        };
    }

    private static bool TryKey(string? id, out Key key)
    {
        key = Key.Empty;
        if (string.IsNullOrEmpty(id))
            return false;
        try
        {
            return Key.TryParse(id.TrimStart('/'), out key);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static Key RequireKey(StorageEntry entry)
        => TryKey(entry.Id, out var key) ? key : throw new FileStorageException($"'{entry.Id}' isn't a Database content id.");

    private static void RequireRoot(string? folder)
    {
        if (!string.IsNullOrEmpty(folder) && folder != "/")
            throw NotSupported("keep folders; a Database file's folder is kept in the catalog");
    }

    private static StorageNotSupportedException NotSupported(string what)
        => new($"The Database storage doesn't {what}.");
}
