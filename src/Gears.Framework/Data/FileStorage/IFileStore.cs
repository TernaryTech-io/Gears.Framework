using Microsoft.Extensions.Logging;

namespace Gears.Data;

/// <summary>An early base for file stores, unused: each provider's file store derives from its own data source instead.</summary>
[Obsolete("Unused: a provider's file store derives from its own data source and implements IFileStore. To be removed.")]
public abstract class FileStore : DatabaseSource<FileRecord,Key>, IFileStore
{    
    public FileStore(ILogger logger) : base(logger)
    {
        
    }
    #region FileStorage 
    public abstract FileRecord Upload(FileRecord fileRecord);
    public abstract FileRecord Download(Key id);
    public abstract void DeleteFile(Key id);
    public abstract FileRecord UpdateFile(FileRecord record, bool replaceExisting = true);
    public virtual Task<FileRecord> UploadAsync(FileRecord fileRecord, CancellationToken token = default)
        => Task.Run(() => Upload(fileRecord), token);
    public virtual Task<FileRecord> DownloadAsync(Key id, CancellationToken token = default)
        => Task.Run(() => Download(id), token);
    public virtual Task DeleteFileAsysnc(Key id, CancellationToken token = default)
            => Task.Run(() => DeleteFile(id), token);
    public virtual Task<FileRecord> UpdateFileAsync(FileRecord fileRecord, bool replaceExisting = true, CancellationToken token = default)
        => Task.Run(() => UpdateFile(fileRecord, replaceExisting), token);
    #endregion
}
public interface IFileStore : IDatabaseSource
{
    #region File Storage
    FileRecord Upload(FileRecord fileRecord);
    FileRecord Download(Key id);
    void DeleteFile(Key id);
    FileRecord UpdateFile(FileRecord record, bool replaceExisting = true);
    Task<FileRecord> UploadAsync(FileRecord fileRecord, CancellationToken token = default);
    Task<FileRecord> DownloadAsync(Key id, CancellationToken token = default);
    Task DeleteFileAsysnc(Key id, CancellationToken token = default);
    Task<FileRecord> UpdateFileAsync(FileRecord fileRecord, bool replaceExisting = true, CancellationToken token = default);
    #endregion

    /// <summary>
    /// The store's content, apart from its file records, streamed (see
    /// <see cref="DatabaseStorageProvider"/>). Every provider's file store has it; a store that
    /// doesn't throws <see cref="StorageNotSupportedException"/>.
    /// </summary>
    IFileContentStore Content
        => throw new StorageNotSupportedException($"{GetType().Name} doesn't give its content apart from its file records.");
}
