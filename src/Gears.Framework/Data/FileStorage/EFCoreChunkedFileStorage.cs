using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Security.Cryptography;

namespace Gears.Data;

/// <summary>
/// Stores files in an Entity Framework Core context as a <see cref="FileRecord"/>, a
/// <see cref="StorageItem"/> and its <see cref="DataChunk"/>s, for providers with no native file
/// storage. Provider file stores hold one of these and delegate their <see cref="IFileStore"/>
/// members to it, since they must already derive from their provider's data source.
/// </summary>
/// <remarks>
/// The context's model must include the three file-storage types (any data source serving
/// <see cref="IFileStorage"/> does). Content is streamed in
/// <see cref="FileStorageSettings.ChunkSize"/> slices and written
/// <see cref="FileStorageSettings.ChunksPerSave"/> chunks at a time, so memory use stays flat for
/// large files. Unlike most data source operations, every operation here <b>saves immediately</b>
/// and, on relational providers without an ambient transaction, runs in its own transaction, so a
/// failure never leaves a partial file behind.
/// <para>
/// It's also the store's <see cref="IFileContentStore"/>: content without a file record, which
/// <see cref="DatabaseStorageProvider"/> reads and writes. Its <see cref="OpenContent"/> streams
/// chunks as they're read, unlike <see cref="Download"/>, which loads the whole file.
/// </para>
/// </remarks>
public class EFCoreChunkedFileStorage : IFileContentStore
{
    private readonly DbContext _db;
    private readonly FileStorageSettings _settings;
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="EFCoreChunkedFileStorage"/> class.
    /// </summary>
    /// <param name="db">The context the files are stored through.</param>
    /// <param name="settings">How content is chunked.</param>
    /// <param name="logger">The logger used for storage and performance messages.</param>
    public EFCoreChunkedFileStorage(DbContext db, FileStorageSettings settings, ILogger logger)
    {
        _db = db;
        _settings = settings;
        _logger = logger;
    }

    #region Upload
    /// <summary>
    /// Stores <see cref="FileRecord.Stream"/> and saves the record, setting its
    /// <see cref="FileRecord.StorageId"/> and <see cref="FileRecord.Size"/>. A record with no id
    /// is inserted; one with an id is updated.
    /// </summary>
    /// <param name="fileRecord">The file to store; its stream is read from the start when seekable.</param>
    /// <returns>The saved record.</returns>
    /// <exception cref="FileStorageException">The record has no content stream.</exception>
    public FileRecord Upload(FileRecord fileRecord)
    {
        var stream = RequireStream(fileRecord);
        var sw = Stopwatch.StartNew();
        using var transaction = BeginTransaction();
        var item = WriteChunks(stream, fileRecord.FileName);
        SaveRecord(fileRecord, item);
        _db.SaveChanges(true);
        transaction?.Commit();
        LogUploaded(fileRecord, item, sw.Elapsed);
        return fileRecord;
    }

    /// <inheritdoc cref="Upload"/>
    /// <param name="fileRecord">The file to store; its stream is read from the start when seekable.</param>
    /// <param name="token">A token to cancel the upload; a cancelled upload is rolled back.</param>
    public async Task<FileRecord> UploadAsync(FileRecord fileRecord, CancellationToken token = default)
    {
        var stream = RequireStream(fileRecord);
        var sw = Stopwatch.StartNew();
        await using var transaction = await BeginTransactionAsync(token);
        var item = await WriteChunksAsync(stream, fileRecord.FileName, token);
        SaveRecord(fileRecord, item);
        await _db.SaveChangesAsync(true, token);
        if (transaction != null)
            await transaction.CommitAsync(token);
        LogUploaded(fileRecord, item, sw.Elapsed);
        return fileRecord;
    }

    /// <summary>
    /// Writes the stream as chunks plus a tracked (unsaved) <see cref="StorageItem"/> describing them.
    /// </summary>
    private StorageItem WriteChunks(Stream stream, string fileName)
    {
        var chunkSize = _settings.ChunkSize;
        var item = new StorageItem { Id = Key.NewKey(), ChunkSize = chunkSize };
        using var hash = _settings.VerifyHash ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        var buffer = new byte[chunkSize];
        List<DataChunk> batch = new(_settings.ChunksPerSave);
        var autoDetect = _db.ChangeTracker.AutoDetectChangesEnabled;
        _db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            int read;
            while ((read = stream.ReadAtLeast(buffer, chunkSize, throwOnEndOfStream: false)) > 0)
            {
                hash?.AppendData(buffer, 0, read);
                batch.Add(AddChunk(item, buffer, read, fileName));
                if (batch.Count >= _settings.ChunksPerSave)
                    SaveBatch(batch, fileName);
            }
            SaveBatch(batch, fileName);
        }
        finally
        {
            _db.ChangeTracker.AutoDetectChangesEnabled = autoDetect;
        }
        FinishItem(item, hash);
        return item;
    }

    /// <inheritdoc cref="WriteChunks"/>
    private async Task<StorageItem> WriteChunksAsync(Stream stream, string fileName, CancellationToken token)
    {
        var chunkSize = _settings.ChunkSize;
        var item = new StorageItem { Id = Key.NewKey(), ChunkSize = chunkSize };
        using var hash = _settings.VerifyHash ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        var buffer = new byte[chunkSize];
        List<DataChunk> batch = new(_settings.ChunksPerSave);
        var autoDetect = _db.ChangeTracker.AutoDetectChangesEnabled;
        _db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            int read;
            while ((read = await stream.ReadAtLeastAsync(buffer, chunkSize, throwOnEndOfStream: false, token)) > 0)
            {
                hash?.AppendData(buffer, 0, read);
                batch.Add(AddChunk(item, buffer, read, fileName));
                if (batch.Count >= _settings.ChunksPerSave)
                    await SaveBatchAsync(batch, fileName, token);
            }
            await SaveBatchAsync(batch, fileName, token);
        }
        finally
        {
            _db.ChangeTracker.AutoDetectChangesEnabled = autoDetect;
        }
        FinishItem(item, hash);
        return item;
    }

    private DataChunk AddChunk(StorageItem item, byte[] buffer, int length, string fileName)
    {
        var chunk = new DataChunk
        {
            StorageId = item.Id,
            Order = (int)item.ChunkCount,
            Data = buffer.AsSpan(0, length).ToArray()
        };
        item.ChunkCount++;
        item.Length += length;
        _db.Set<DataChunk>().Add(chunk);
        if (_logger.IsEnabled(LogLevel.Trace))
            _logger.LogTrace("Chunk {Order} of {FileName}: {Length} bytes.", chunk.Order, fileName, length);
        return chunk;
    }

    private void FinishItem(StorageItem item, IncrementalHash? hash)
    {
        if (hash != null)
            item.Sha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        _db.Set<StorageItem>().Add(item);
    }

    /// <summary>
    /// Saves the batch's chunks, then detaches them so they can be collected.
    /// </summary>
    private void SaveBatch(List<DataChunk> batch, string fileName)
    {
        if (batch.Count == 0)
            return;
        var sw = Stopwatch.StartNew();
        _db.SaveChanges(true);
        DetachBatch(batch, fileName, sw.Elapsed);
    }

    /// <inheritdoc cref="SaveBatch"/>
    private async Task SaveBatchAsync(List<DataChunk> batch, string fileName, CancellationToken token)
    {
        if (batch.Count == 0)
            return;
        var sw = Stopwatch.StartNew();
        await _db.SaveChangesAsync(true, token);
        DetachBatch(batch, fileName, sw.Elapsed);
    }

    private void DetachBatch(List<DataChunk> batch, string fileName, TimeSpan elapsed)
    {
        _logger.LogDebug("Saved chunks {First}-{Last} of {FileName} in {ElapsedMs:F1} ms.",
            batch[0].Order, batch[^1].Order, fileName, elapsed.TotalMilliseconds);
        foreach (var chunk in batch)
            _db.Entry(chunk).State = EntityState.Detached;
        batch.Clear();
    }

    private void SaveRecord(FileRecord fileRecord, StorageItem item)
    {
        fileRecord.StorageId = item.Id;
        fileRecord.Size = item.Length;
        // The content was just written: an upload, or a replacement of the content.
        fileRecord.UploadedAt = DateTime.UtcNow;
        if (fileRecord.IdIsNull())
            _db.Set<FileRecord>().Add(fileRecord);
        else
            _db.Set<FileRecord>().Update(fileRecord);
    }

    private static Stream RequireStream(FileRecord fileRecord)
    {
        var stream = fileRecord.Stream
            ?? throw new FileStorageException($"The file record '{fileRecord.FileName}' has no content stream to upload.");
        if (stream.CanSeek)
            stream.Position = 0;
        return stream;
    }

    private void LogUploaded(FileRecord fileRecord, StorageItem item, TimeSpan elapsed)
        => _logger.LogInformation("Uploaded {FileName} ({Bytes} bytes, {Chunks} chunks of {ChunkSize}) in {ElapsedMs:F1} ms ({MBps:F2} MB/s).",
            fileRecord.FileName, item.Length, item.ChunkCount, item.ChunkSize, elapsed.TotalMilliseconds, MegabytesPerSecond(item.Length, elapsed));
    #endregion

    #region Download
    /// <summary>
    /// Loads the file record with <paramref name="id"/> and its content into
    /// <see cref="FileRecord.Stream"/> (positioned at the start).
    /// </summary>
    /// <param name="id">The <see cref="FileRecord"/>'s id.</param>
    /// <exception cref="FileStorageException">
    /// The record or its content is missing, or the content's length, chunk sequence or hash
    /// doesn't match what was stored.
    /// </exception>
    public FileRecord Download(Key id)
    {
        var sw = Stopwatch.StartNew();
        var fileRecord = FindRecord(id);
        var item = FindItem(fileRecord);
        var reader = new ContentReader(item, fileRecord, _settings.VerifyHash);
        foreach (var chunk in ChunkQuery(item.Id))
            reader.Append(chunk);
        fileRecord.Stream = reader.Finish();
        LogDownloaded(fileRecord, item, sw.Elapsed);
        return fileRecord;
    }

    /// <inheritdoc cref="Download"/>
    /// <param name="id">The <see cref="FileRecord"/>'s id.</param>
    /// <param name="token">A token to cancel the download.</param>
    public async Task<FileRecord> DownloadAsync(Key id, CancellationToken token = default)
    {
        var sw = Stopwatch.StartNew();
        var fileRecord = await FindRecordAsync(id, token);
        var item = await FindItemAsync(fileRecord, token);
        var reader = new ContentReader(item, fileRecord, _settings.VerifyHash);
        await foreach (var chunk in ChunkQuery(item.Id).AsAsyncEnumerable().WithCancellation(token))
            reader.Append(chunk);
        fileRecord.Stream = reader.Finish();
        LogDownloaded(fileRecord, item, sw.Elapsed);
        return fileRecord;
    }

    private IQueryable<DataChunk> ChunkQuery(Key storageId)
        => _db.Set<DataChunk>()
            .AsNoTracking()
            .Where(c => c.StorageId == storageId)
            .OrderBy(c => c.Order);

    private void LogDownloaded(FileRecord fileRecord, StorageItem item, TimeSpan elapsed)
        => _logger.LogInformation("Downloaded {FileName} ({Bytes} bytes, {Chunks} chunks) in {ElapsedMs:F1} ms ({MBps:F2} MB/s).",
            fileRecord.FileName, item.Length, item.ChunkCount, elapsed.TotalMilliseconds, MegabytesPerSecond(item.Length, elapsed));

    /// <summary>
    /// Reassembles chunks into a stream, checking their sequence, total length and hash.
    /// </summary>
    private sealed class ContentReader : IDisposable
    {
        private readonly StorageItem _item;
        private readonly FileRecord _record;
        private readonly MemoryStream _content;
        private readonly IncrementalHash? _hash;
        private int _next;

        public ContentReader(StorageItem item, FileRecord record, bool verifyHash)
        {
            _item = item;
            _record = record;
            _content = new MemoryStream((int)Math.Min(item.Length, int.MaxValue));
            _hash = verifyHash && item.Sha256 != null ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        }

        public void Append(DataChunk chunk)
        {
            if (chunk.Order != _next)
                throw new FileStorageException($"The content of '{_record.FileName}' is corrupt: expected chunk {_next} but found chunk {chunk.Order}.");
            _next++;
            _content.Write(chunk.Data);
            _hash?.AppendData(chunk.Data);
        }

        public MemoryStream Finish()
        {
            if (_next != _item.ChunkCount || _content.Length != _item.Length)
                throw new FileStorageException($"The content of '{_record.FileName}' is incomplete: read {_next} of {_item.ChunkCount} chunks ({_content.Length} of {_item.Length} bytes).");
            if (_hash != null)
            {
                var actual = Convert.ToHexString(_hash.GetHashAndReset()).ToLowerInvariant();
                if (!string.Equals(actual, _item.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new FileStorageException($"The content of '{_record.FileName}' failed hash verification.");
            }
            Dispose();
            _content.Position = 0;
            return _content;
        }

        public void Dispose() => _hash?.Dispose();
    }
    #endregion

    #region Delete / update
    /// <summary>
    /// Deletes the file record with <paramref name="id"/> and all of its stored content.
    /// </summary>
    /// <param name="id">The <see cref="FileRecord"/>'s id.</param>
    /// <exception cref="FileStorageException">No file record has that id.</exception>
    public void DeleteFile(Key id)
    {
        var sw = Stopwatch.StartNew();
        using var transaction = BeginTransaction();
        var fileRecord = FindRecord(id);
        var chunks = RemoveContent(fileRecord.StorageId);
        _db.Set<FileRecord>().Remove(fileRecord);
        _db.SaveChanges(true);
        transaction?.Commit();
        _logger.LogInformation("Deleted {FileName} ({Chunks} chunks) in {ElapsedMs:F1} ms.", fileRecord.FileName, chunks, sw.Elapsed.TotalMilliseconds);
    }

    /// <inheritdoc cref="DeleteFile"/>
    /// <param name="id">The <see cref="FileRecord"/>'s id.</param>
    /// <param name="token">A token to cancel the delete.</param>
    public async Task DeleteFileAsync(Key id, CancellationToken token = default)
    {
        var sw = Stopwatch.StartNew();
        await using var transaction = await BeginTransactionAsync(token);
        var fileRecord = await FindRecordAsync(id, token);
        var chunks = await RemoveContentAsync(fileRecord.StorageId, token);
        _db.Set<FileRecord>().Remove(fileRecord);
        await _db.SaveChangesAsync(true, token);
        if (transaction != null)
            await transaction.CommitAsync(token);
        _logger.LogInformation("Deleted {FileName} ({Chunks} chunks) in {ElapsedMs:F1} ms.", fileRecord.FileName, chunks, sw.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// Replaces the stored content of an existing file record with <see cref="FileRecord.Stream"/>.
    /// </summary>
    /// <param name="record">The record to update; its stream holds the new content.</param>
    /// <param name="replaceExisting">
    /// <see langword="true"/> to update the record in place and delete its old content;
    /// <see langword="false"/> to keep the original file untouched and store the new content as a
    /// new file record (a copy with a new id).
    /// </param>
    /// <returns>The updated (or newly created) record.</returns>
    /// <exception cref="FileStorageException">The record has no content stream, or no stored record has its id.</exception>
    public FileRecord UpdateFile(FileRecord record, bool replaceExisting = true)
    {
        var stream = RequireStream(record);
        var sw = Stopwatch.StartNew();
        using var transaction = BeginTransaction();
        var oldStorageId = PrepareUpdate(record, replaceExisting);
        var item = WriteChunks(stream, record.FileName);
        SaveRecord(record, item);
        if (oldStorageId is not null)
            RemoveContent(oldStorageId);
        _db.SaveChanges(true);
        transaction?.Commit();
        LogUploaded(record, item, sw.Elapsed);
        return record;
    }

    /// <inheritdoc cref="UpdateFile"/>
    /// <param name="record">The record to update; its stream holds the new content.</param>
    /// <param name="replaceExisting">Update in place (and delete the old content), or store the new content as a new record.</param>
    /// <param name="token">A token to cancel the update; a cancelled update is rolled back.</param>
    public async Task<FileRecord> UpdateFileAsync(FileRecord record, bool replaceExisting = true, CancellationToken token = default)
    {
        var stream = RequireStream(record);
        var sw = Stopwatch.StartNew();
        await using var transaction = await BeginTransactionAsync(token);
        var oldStorageId = PrepareUpdate(record, replaceExisting);
        var item = await WriteChunksAsync(stream, record.FileName, token);
        SaveRecord(record, item);
        if (oldStorageId is not null)
            await RemoveContentAsync(oldStorageId, token);
        await _db.SaveChangesAsync(true, token);
        if (transaction != null)
            await transaction.CommitAsync(token);
        LogUploaded(record, item, sw.Elapsed);
        return record;
    }

    /// <summary>
    /// Returns the storage id to delete after the new content is written (when replacing), and
    /// clears the record's id when it should be stored as a new copy.
    /// </summary>
    private Key? PrepareUpdate(FileRecord record, bool replaceExisting)
    {
        if (record.IdIsNull())
            throw new FileStorageException($"The file record '{record.FileName}' has not been uploaded yet; use Upload instead.");
        var stored = _db.Set<FileRecord>().AsNoTracking().FirstOrDefault(r => r.Id == record.Id)
            ?? throw new FileStorageException($"No file record with id {record.Id} exists.");
        if (replaceExisting)
            return stored.StorageId;
        record.Id = null!;
        return null;
    }

    /// <summary>
    /// Removes a storage item and its chunks, returning the number of chunks removed.
    /// </summary>
    private int RemoveContent(Key storageId)
    {
        int count;
        if (_db.Database.IsRelational())
            count = _db.Set<DataChunk>().Where(c => c.StorageId == storageId).ExecuteDelete();
        else
        {
            var chunks = _db.Set<DataChunk>().Where(c => c.StorageId == storageId).ToList();
            _db.Set<DataChunk>().RemoveRange(chunks);
            count = chunks.Count;
        }
        var item = _db.Set<StorageItem>().Find(storageId);
        if (item != null)
            _db.Set<StorageItem>().Remove(item);
        else
            _logger.LogWarning("Storage item {StorageId} was already missing while deleting its content.", storageId);
        _logger.LogDebug("Removed {Chunks} chunks of storage item {StorageId}.", count, storageId);
        return count;
    }

    /// <inheritdoc cref="RemoveContent"/>
    private async Task<int> RemoveContentAsync(Key storageId, CancellationToken token)
    {
        int count;
        if (_db.Database.IsRelational())
            count = await _db.Set<DataChunk>().Where(c => c.StorageId == storageId).ExecuteDeleteAsync(token);
        else
        {
            var chunks = await _db.Set<DataChunk>().Where(c => c.StorageId == storageId).ToListAsync(token);
            _db.Set<DataChunk>().RemoveRange(chunks);
            count = chunks.Count;
        }
        var item = await _db.Set<StorageItem>().FindAsync([storageId], token);
        if (item != null)
            _db.Set<StorageItem>().Remove(item);
        else
            _logger.LogWarning("Storage item {StorageId} was already missing while deleting its content.", storageId);
        _logger.LogDebug("Removed {Chunks} chunks of storage item {StorageId}.", count, storageId);
        return count;
    }
    #endregion

    #region Content (IFileContentStore)
    /// <inheritdoc/>
    public async Task<StoredContent> WriteContentAsync(Stream content, string name, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var sw = Stopwatch.StartNew();
        await using var transaction = await BeginTransactionAsync(token);
        var item = await WriteChunksAsync(content, name, token);
        await _db.SaveChangesAsync(true, token);
        if (transaction != null)
            await transaction.CommitAsync(token);
        _db.Entry(item).State = EntityState.Detached;
        _logger.LogInformation("Stored {Name} as content {ContentId} ({Bytes} bytes, {Chunks} chunks of {ChunkSize}) in {ElapsedMs:F1} ms ({MBps:F2} MB/s).",
            name, item.Id.ToString(), item.Length, item.ChunkCount, item.ChunkSize, sw.Elapsed.TotalMilliseconds, MegabytesPerSecond(item.Length, sw.Elapsed));
        return ToContent(item);
    }

    /// <inheritdoc/>
    public async Task<StoredContent?> FindContentAsync(Key id, CancellationToken token = default)
    {
        var item = await _db.Set<StorageItem>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, token);
        return item is null ? null : ToContent(item);
    }

    /// <inheritdoc/>
    public async Task<StoredContentPage> ListContentAsync(string? cursor, int pageSize, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        var skip = ContentCursor.Skip(cursor);
        var items = await _db.Set<StorageItem>().AsNoTracking()
            .Where(s => !s.Pending)
            .OrderBy(s => s.Id)
            .Skip(skip)
            .Take(pageSize + 1)
            .ToListAsync(token);
        var more = items.Count > pageSize;
        return new([.. items.Take(pageSize).Select(ToContent)], more ? ContentCursor.Next(skip, pageSize) : null);
    }

    /// <inheritdoc/>
    public Stream OpenContent(StoredContent content, long offset = 0, long? length = null)
    {
        var (start, count) = StorageStreams.Clamp(content.Length, offset, length);
        var stream = new ChunkReadStream(_db, content, start, count, _settings.ChunksPerSave, _logger);
        var whole = start == 0 && count == content.Length;
        return whole && _settings.VerifyHash && content.Sha256 is { } sha256
            ? StorageStreams.VerifySha256(stream, sha256, content.Length, content.Id.ToString())
            : stream;
    }

    /// <inheritdoc/>
    public async Task<bool> DeleteContentAsync(Key id, CancellationToken token = default)
    {
        await using var transaction = await BeginTransactionAsync(token);
        if (!await _db.Set<StorageItem>().AsNoTracking().AnyAsync(s => s.Id == id, token))
            return false;
        var chunks = await RemoveContentAsync(id, token);
        await _db.SaveChangesAsync(true, token);
        if (transaction != null)
            await transaction.CommitAsync(token);
        _logger.LogInformation("Deleted content {ContentId} ({Chunks} chunks).", id.ToString(), chunks);
        return true;
    }

    /// <inheritdoc/>
    public async Task<StoredContent> StartContentAsync(string name, CancellationToken token = default)
    {
        var item = new StorageItem { Id = Key.NewKey(), ChunkSize = _settings.ChunkSize, Pending = true };
        _db.Set<StorageItem>().Add(item);
        await _db.SaveChangesAsync(true, token);
        _db.Entry(item).State = EntityState.Detached;
        _logger.LogInformation("Started content {ContentId} for {Name}, to be uploaded in parts.", item.Id.ToString(), name);
        return ToContent(item);
    }

    /// <inheritdoc/>
    public async Task<StoredContent> AppendContentAsync(Key id, long offset, Stream part, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        await using var transaction = await BeginTransactionAsync(token);
        var item = await _db.Set<StorageItem>().FirstOrDefaultAsync(s => s.Id == id, token)
            ?? throw new FileStorageException($"There's no content {id}.");
        if (!item.Pending)
            throw new FileStorageException($"The content {id} is finished: no more parts can be added.");
        if (offset > item.Length)
            throw new FileStorageException($"The part starts at {offset}, but only {item.Length} bytes of {id} have been received.");
        var name = id.ToString();
        if (!await SkipAsync(part, item.Length - offset, token))
            return ToContent(item);

        var chunkSize = item.ChunkSize;
        var autoDetect = _db.ChangeTracker.AutoDetectChangesEnabled;
        _db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            // Top up the last chunk when it isn't full, so every chunk but the last stays whole.
            var partial = (int)(item.Length % chunkSize);
            if (partial != 0)
            {
                var last = await _db.Set<DataChunk>().FirstOrDefaultAsync(c => c.StorageId == id && c.Order == item.ChunkCount - 1, token)
                    ?? throw new FileStorageException($"The content {id} is incomplete: its last chunk is missing.");
                var top = new byte[chunkSize - partial];
                var read = await part.ReadAtLeastAsync(top, top.Length, throwOnEndOfStream: false, token);
                if (read > 0)
                {
                    last.Data = [.. last.Data, .. top.AsSpan(0, read)];
                    _db.Entry(last).Property(c => c.Data).IsModified = true;
                    item.Length += read;
                }
            }
            var buffer = new byte[chunkSize];
            List<DataChunk> batch = new(_settings.ChunksPerSave);
            int count;
            while ((count = await part.ReadAtLeastAsync(buffer, chunkSize, throwOnEndOfStream: false, token)) > 0)
            {
                batch.Add(AddChunk(item, buffer, count, name));
                if (batch.Count >= _settings.ChunksPerSave)
                    await SaveBatchAsync(batch, name, token);
            }
            _db.ChangeTracker.DetectChanges();
            await SaveBatchAsync(batch, name, token);
        }
        finally
        {
            _db.ChangeTracker.AutoDetectChangesEnabled = autoDetect;
        }
        await _db.SaveChangesAsync(true, token);
        if (transaction != null)
            await transaction.CommitAsync(token);
        _db.Entry(item).State = EntityState.Detached;
        return ToContent(item);
    }

    /// <inheritdoc/>
    public async Task<StoredContent> FinishContentAsync(Key id, string? sha256, CancellationToken token = default)
    {
        var item = await _db.Set<StorageItem>().FirstOrDefaultAsync(s => s.Id == id, token)
            ?? throw new FileStorageException($"There's no content {id}.");
        if (!item.Pending)
            throw new FileStorageException($"The content {id} is already finished.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var stream = new ChunkReadStream(_db, ToContent(item), 0, item.Length, _settings.ChunksPerSave, _logger))
        {
            var buffer = new byte[Math.Max(item.ChunkSize, 1)];
            int read;
            while ((read = await stream.ReadAsync(buffer, token)) > 0)
                hash.AppendData(buffer, 0, read);
        }
        var actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        if (sha256 != null && !string.Equals(actual, sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new FileStorageException($"The content {id} doesn't have the SHA-256 it was sent with, so it wasn't kept as it is.");
        item.Sha256 = actual;
        item.Pending = false;
        await _db.SaveChangesAsync(true, token);
        _db.Entry(item).State = EntityState.Detached;
        _logger.LogInformation("Finished content {ContentId} ({Bytes} bytes, {Chunks} chunks).", id.ToString(), item.Length, item.ChunkCount);
        return ToContent(item);
    }

    /// <summary>Reads and drops <paramref name="count"/> bytes; false when the stream ended first.</summary>
    private static async Task<bool> SkipAsync(Stream stream, long count, CancellationToken token)
    {
        if (count == 0)
            return true;
        var buffer = new byte[(int)Math.Min(count, 81920)];
        while (count > 0)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(count, buffer.Length)), token);
            if (read == 0)
                return false;
            count -= read;
        }
        return true;
    }

    private static StoredContent ToContent(StorageItem item)
        => new(item.Id, item.Length, item.Sha256, item.Version.CreatedAt == default ? null : item.Version.CreatedAt, item.ChunkSize, item.ChunkCount, item.Pending);
    #endregion

    #region Helpers
    private FileRecord FindRecord(Key id)
        => _db.Set<FileRecord>().Find(id)
            ?? throw new FileStorageException($"No file record with id {id} exists.");

    private async Task<FileRecord> FindRecordAsync(Key id, CancellationToken token)
        => await _db.Set<FileRecord>().FindAsync([id], token)
            ?? throw new FileStorageException($"No file record with id {id} exists.");

    private StorageItem FindItem(FileRecord fileRecord)
        => _db.Set<StorageItem>().AsNoTracking().FirstOrDefault(s => s.Id == fileRecord.StorageId)
            ?? throw new FileStorageException($"The content of '{fileRecord.FileName}' (storage item {fileRecord.StorageId}) is missing.");

    private async Task<StorageItem> FindItemAsync(FileRecord fileRecord, CancellationToken token)
        => await _db.Set<StorageItem>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == fileRecord.StorageId, token)
            ?? throw new FileStorageException($"The content of '{fileRecord.FileName}' (storage item {fileRecord.StorageId}) is missing.");

    /// <summary>
    /// Starts a transaction on relational providers when none is active; otherwise returns
    /// <see langword="null"/> and the caller's transaction (if any) applies.
    /// </summary>
    private IDbContextTransaction? BeginTransaction()
        => _db.Database.IsRelational() && _db.Database.CurrentTransaction == null
            ? _db.Database.BeginTransaction()
            : null;

    /// <inheritdoc cref="BeginTransaction"/>
    private async Task<IDbContextTransaction?> BeginTransactionAsync(CancellationToken token)
        => _db.Database.IsRelational() && _db.Database.CurrentTransaction == null
            ? await _db.Database.BeginTransactionAsync(token)
            : null;

    private static double MegabytesPerSecond(long bytes, TimeSpan elapsed)
        => elapsed.TotalSeconds > 0 ? bytes / 1_048_576d / elapsed.TotalSeconds : 0;
    #endregion
}
