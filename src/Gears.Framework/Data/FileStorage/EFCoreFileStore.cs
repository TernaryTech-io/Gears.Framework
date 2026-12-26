using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gears.Data;

/// <summary>
/// A provider-agnostic EF Core file store that keeps files as chunked rows via
/// <see cref="EFCoreChunkedFileStorage"/>.
/// </summary>
/// <remarks>
/// Each provider has its own concrete file store (Sqlite, MsSql, PgSql, MySql and MongoDb over
/// this same engine; LiteDb over LiteDB's file storage), since a file store must derive from its
/// provider's data source. This base is for a provider that doesn't need one of its own.
/// </remarks>
public abstract class EFCoreFileStore : EFCoreDataSource<EFCoreFileStore, IFileStorage, Key>, IFileStore
{
    private readonly EFCoreChunkedFileStorage _storage;

    /// <summary>
    /// Initializes a new instance of the <see cref="EFCoreFileStore"/> class.
    /// </summary>
    /// <param name="settings">The database settings; <see cref="DataSourceSettings.FileStorage"/> controls chunking.</param>
    /// <param name="options">The EF Core context options.</param>
    /// <param name="logger">The logger used by the file store.</param>
    protected EFCoreFileStore(DatabaseSettings settings, DbContextOptions options, ILogger logger) : base(settings, options, logger)
    {
        _storage = new EFCoreChunkedFileStorage(this, settings.FileStorage, logger);
    }

    /// <inheritdoc/>
    public virtual FileRecord Upload(FileRecord fileRecord) => _storage.Upload(fileRecord);

    /// <inheritdoc/>
    public virtual FileRecord Download(Key id) => _storage.Download(id);

    /// <inheritdoc/>
    public virtual void DeleteFile(Key id) => _storage.DeleteFile(id);

    /// <inheritdoc/>
    public virtual FileRecord UpdateFile(FileRecord record, bool replaceExisting = true) => _storage.UpdateFile(record, replaceExisting);

    /// <inheritdoc/>
    public virtual Task<FileRecord> UploadAsync(FileRecord fileRecord, CancellationToken token = default) => _storage.UploadAsync(fileRecord, token);

    /// <inheritdoc/>
    public virtual Task<FileRecord> DownloadAsync(Key id, CancellationToken token = default) => _storage.DownloadAsync(id, token);

    /// <inheritdoc/>
    public virtual Task DeleteFileAsysnc(Key id, CancellationToken token = default) => _storage.DeleteFileAsync(id, token);

    /// <inheritdoc/>
    public virtual Task<FileRecord> UpdateFileAsync(FileRecord fileRecord, bool replaceExisting = true, CancellationToken token = default)
        => _storage.UpdateFileAsync(fileRecord, replaceExisting, token);

    /// <inheritdoc/>
    public IFileContentStore Content => _storage;
}
