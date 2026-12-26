using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MimeTypes;

namespace Gears.Data;

/// <summary>
/// The file catalog over a file store's records and the storages it knows (see
/// <see cref="IFileCatalog"/>). The Database storage (<see cref="DatabaseStorageProvider"/> over
/// the same file store) is always there, under the empty name.
/// </summary>
/// <remarks>
/// <para>
/// Each call opens the file store and disposes it, as <see cref="IDataSourceProvider"/> calls
/// do. Content is written first and recorded after; when recording fails, the content just
/// written is deleted again. A rename or move is made in the storage first; when the catalog
/// can't be updated after it, the two differ until the next scan.
/// </para>
/// <para>
/// Listing filters by storage, folder and <see cref="IStorageRecord.DeletedAt"/> in the store,
/// and sorts and pages files there; a folder's subfolders are read whole.
/// </para>
/// </remarks>
public sealed class FileCatalog : IFileCatalog
{
    /// <summary>The longest file or folder name.</summary>
    public const int MaxNameLength = 255;

    private readonly Func<IFileStore> _open;
    private readonly Dictionary<string, CatalogStorage> _storages = new(StringComparer.OrdinalIgnoreCase);
    private readonly IFileRules _rules;
    private readonly ILogger _logger;

    /// <summary>A catalog over a file store.</summary>
    /// <param name="openFileStore">Opens the file store, such as <see cref="IDataSourceProvider.OpenFileStore"/>.</param>
    /// <param name="storages">The connected storages; the Database is added under the empty name unless one is given for it.</param>
    /// <param name="rules">The rules every change is checked against; none for <see cref="FileRules.None"/>.</param>
    /// <param name="logger">Where the catalog logs.</param>
    public FileCatalog(Func<IFileStore> openFileStore, IEnumerable<CatalogStorage>? storages = null, IFileRules? rules = null, ILogger? logger = null)
    {
        _open = openFileStore;
        foreach (var storage in storages ?? [])
            _storages[Normal(storage.Name)] = storage with { Name = Normal(storage.Name) };
        _storages.TryAdd("", new CatalogStorage("", new DatabaseStorageProvider(openFileStore)));
        _rules = rules ?? FileRules.None;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>A catalog over a data source provider's file store.</summary>
    /// <param name="provider">The data source provider.</param>
    /// <param name="storages">The connected storages.</param>
    /// <param name="rules">The rules.</param>
    /// <param name="logger">Where the catalog logs.</param>
    public static FileCatalog For(IDataSourceProvider provider, IEnumerable<CatalogStorage>? storages = null, IFileRules? rules = null, ILogger? logger = null)
        => new(provider.OpenFileStore, storages, rules, logger);

    /// <inheritdoc/>
    public IReadOnlyCollection<CatalogStorage> Storages => _storages.Values;

    /// <inheritdoc/>
    public bool Allows(FileChange change)
    {
        try
        {
            _rules.Check(change);
            return true;
        }
        catch (FileRuleException)
        {
            return false;
        }
    }

    /// <summary>Gives files that arrive with no type one, by where they are (uploads, and files a scan finds); none by default.</summary>
    public IFileTypeRules? TypeRules { get; init; }

    /// <summary>The type an arriving file gets: its own, else the type rules' for where it goes.</summary>
    private string? ArrivingType(string? given, string storage, FolderRecord? folder, string name)
        => Blank(given) ?? (TypeRules is { } rules ? Blank(rules.TypeFor(storage, (folder?.Path is { Length: > 0 } path ? path.TrimEnd('/') : "") + "/" + name)) : null);

    #region Reading
    /// <inheritdoc/>
    public Task<CatalogPage> ListAsync(string? storage, Key? folderId, bool includeDeleted = false, string? cursor = null,
        int pageSize = IStorageProvider.DefaultPageSize, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, IStorageProvider.MaxPageSize);
        var name = Storage(storage).Name;
        var skip = ContentCursor.Skip(cursor);
        using var store = _open();
        var db = Records(store);
        if (folderId is { } id)
            RequireFolderIn(db, id, name);
        var folders = db.Query<FolderRecord>(q => Folders(q, name, folderId, includeDeleted).OrderBy(f => f.Name).ToList()).ToList();
        List<CatalogItem> items = [.. folders.Skip(skip).Take(pageSize).Select(f => new CatalogItem(f, null))];
        var fileSkip = Math.Max(0, skip - folders.Count);
        var wanted = pageSize - items.Count + 1;
        var files = db.Query<FileRecord>(q => SeenIn(Files(q, name, folderId, includeDeleted), name).OrderBy(f => f.FileName).Skip(fileSkip).Take(wanted).ToList()).ToList();
        var more = items.Count + files.Count > pageSize;
        items.AddRange(files.Take(pageSize - items.Count).Select(f => new CatalogItem(null, f)));
        return Task.FromResult(new CatalogPage(items, more ? ContentCursor.Next(skip, items.Count) : null));
    }

    /// <inheritdoc/>
    public Task<FileRecord?> GetFileAsync(Key id, CancellationToken token = default)
    {
        using var store = _open();
        return Task.FromResult(FindFile(Records(store), id));
    }

    /// <inheritdoc/>
    public Task<FolderRecord?> GetFolderAsync(Key id, CancellationToken token = default)
    {
        using var store = _open();
        return Task.FromResult(FindFolder(Records(store), id));
    }

    /// <inheritdoc/>
    public async Task<FileContent> OpenAsync(Key id, ByteRange? range = null, string? by = null, CancellationToken token = default)
    {
        FileRecord file;
        using (var store = _open())
            file = RequireFile(Records(store), id);
        var storage = Storage(file.Storage);
        Check(FileAction.Read, storage.Name, file, null, by);
        Stream content;
        try
        {
            content = await storage.Provider.OpenReadAsync(EntryOf(file), range, token);
        }
        catch (Exception e) when (file.Status.HasFlag(StorageStatus.Missing) && e is not OperationCanceledException)
        {
            // Tried anyway, in case it's back since the scan.
            throw new FileMissingException($"{file.FileName} is missing: {Label(storage.Name)} didn't have it at the last scan.", e);
        }
        if (range is null)
        {
            using var store = _open();
            Event(Records(store), file.Id, FileEventActions.Downloaded, by, null);
        }
        return new FileContent(file, content);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<FileLink>> LinksOfFileAsync(Key fileId, CancellationToken token = default)
    {
        using var store = _open();
        var db = Records(store);
        IReadOnlyList<FileLink> links = LoadFile(db, fileId) is { } file && !Seen(file) ? [] : [.. LinksOf(db, fileId).OrderBy(l => l.LinkedAt)];
        return Task.FromResult(links);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<FileLink>> LinksOfRecordAsync(string recordType, string recordKey, CancellationToken token = default)
    {
        using var store = _open();
        var db = Records(store);
        IReadOnlyList<FileLink> links = [.. db.Query<FileLink>(q => q.Where(l => l.RecordType == recordType && l.RecordKey == recordKey).ToList())
            .Where(l => LoadFile(db, l.FileId) is not { } file || Seen(file))
            .Select(Normalized).OrderBy(l => l.LinkedAt)];
        return Task.FromResult(links);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<FileEvent>> EventsAsync(Key id, CancellationToken token = default)
    {
        using var store = _open();
        var db = Records(store);
        if (LoadFile(db, id) is { } file && !Seen(file))
            return Task.FromResult<IReadOnlyList<FileEvent>>([]);
        IReadOnlyList<FileEvent> events = [.. db.Query<FileEvent>(q => q.Where(e => e.FileId == id).ToList())
            .OrderBy(e => e.At)];
        return Task.FromResult(events);
    }
    #endregion

    #region Writing content
    /// <inheritdoc/>
    public async Task<FileRecord> UploadAsync(FileUpload upload, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(upload.Content);
        var name = CheckName(upload.FileName);
        var storage = Storage(upload.Storage);
        FolderRecord? folder;
        using (var store = _open())
            folder = upload.FolderId is { } folderId ? RequireFolderIn(Records(store), folderId, storage.Name) : null;
        var fileType = ArrivingType(upload.FileType, storage.Name, folder, name);
        CheckTyped(FileAction.Upload, storage.Name, null, folder, upload.By, fileType);

        var mimeType = MimeTypeOf(name, upload.MimeType);
        var options = new StorageWriteOptions { ContentType = mimeType, Length = upload.Length };
        var entry = await storage.Provider.WriteAsync(ProviderFolder(storage, folder), name, upload.Content, options, token);
        var file = NewFile(name, mimeType, upload.Tags, upload.Metadata, fileType, upload.By, folder);
        return await Record(file, storage, entry, folder, upload.By);
    }

    /// <summary>A new file's record, before it's placed in its storage.</summary>
    private static FileRecord NewFile(string name, string mimeType, IEnumerable<string>? tags, IReadOnlyDictionary<string, string>? metadata,
        string? fileType, string? by, FolderRecord? folder)
    {
        var file = new FileRecord
        {
            FileName = name,
            MimeType = mimeType,
            UploadedAt = DateTime.UtcNow,
            UploadedBy = by,
            Tags = new StorageTags(tags ?? []),
            FileType = Blank(fileType),
            ParentFolderId = folder?.Id
        };
        foreach (var (key, value) in metadata ?? new Dictionary<string, string>())
            file.Metadata[key] = value;
        return file;
    }

    /// <summary>Records a file just written to its storage; when that fails, the content is deleted again.</summary>
    private async Task<FileRecord> Record(FileRecord file, CatalogStorage storage, StorageEntry entry, FolderRecord? folder, string? by)
    {
        Place(file, storage, entry, DateTime.UtcNow);
        try
        {
            using var store = _open();
            var db = Records(store);
            file = db.Insert(file);
            Raise(db, file.Id, FileEventActions.Uploaded, by, Where(folder, file.FileName));
        }
        catch
        {
            await Forget(storage, entry);
            throw;
        }
        _logger.LogInformation("Uploaded {FileName} ({Bytes} bytes) to {Storage} as {FileId}.", file.FileName, file.Size, Label(storage.Name), file.Id.ToString());
        return file;
    }

    private static string MimeTypeOf(string name, string? given)
        => string.IsNullOrWhiteSpace(given) ? MimeTypeMap.GetMimeType(System.IO.Path.GetExtension(name)) : given;
    #endregion

    #region Uploads in parts
    /// <summary>How long an upload session waits for its next part before it expires.</summary>
    public TimeSpan UploadLifetime { get; init; } = TimeSpan.FromHours(24);

    /// <inheritdoc/>
    public async Task<UploadSession> StartUploadAsync(UploadStart start, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start.Length);
        var name = CheckName(start.FileName);
        var storage = Storage(start.Storage);
        var uploads = UploadsOf(storage);
        FolderRecord? folder;
        using (var store = _open())
            folder = start.FolderId is { } folderId ? RequireFolderIn(Records(store), folderId, storage.Name) : null;
        var startType = ArrivingType(start.FileType, storage.Name, folder, name);
        CheckTyped(FileAction.Upload, storage.Name, null, folder, start.By, startType);

        var upload = await uploads.StartUploadAsync(ProviderFolder(storage, folder), name, start.Length, token);
        var now = DateTime.UtcNow;
        var session = new UploadSession
        {
            Storage = StoredName(storage.Name),
            FolderId = folder?.Id,
            FileName = name,
            MimeType = MimeTypeOf(name, start.MimeType),
            Length = start.Length,
            MinimumPartSize = uploads.MinimumPartSize,
            Sha256 = Blank(start.Sha256)?.ToLowerInvariant(),
            UploadId = upload.Id,
            StartedAt = now,
            ExpiresAt = now + UploadLifetime,
            By = start.By,
            FileType = startType,
            Tags = new StorageTags(start.Tags ?? [])
        };
        foreach (var (key, value) in start.Metadata ?? new Dictionary<string, string>())
            session.Metadata[key] = value;
        try
        {
            using var store = _open();
            return Records(store).Insert(session);
        }
        catch
        {
            await AbortQuietly(uploads, upload.Id);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<UploadSession> SendPartAsync(Key sessionId, long offset, Stream part, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(part);
        var session = await LiveSession(sessionId, token);
        var uploads = UploadsOf(Storage(session.Storage));
        // Refused before it's sent where its length is known: a part smaller than the storage takes, that isn't the last.
        if (session.MinimumPartSize > 0 && part.CanSeek && offset + (part.Length - part.Position) < session.Length
            && offset + (part.Length - part.Position) - session.Received < session.MinimumPartSize)
            throw new FileStorageException($"{Label(Normal(session.Storage))} takes parts of at least {session.MinimumPartSize} bytes, but for the last.");
        var upload = await uploads.SendPartAsync(session.UploadId, offset, part, token);
        if (upload.Received > session.Length)
        {
            await GiveUp(session, uploads);
            throw new FileStorageException($"More than the {session.Length} bytes of {session.FileName} arrived, so the upload was given up.");
        }
        session.Received = upload.Received;
        session.ExpiresAt = DateTime.UtcNow + UploadLifetime;
        using var store = _open();
        return Records(store).Update(session);
    }

    /// <inheritdoc/>
    public Task<UploadSession?> GetUploadAsync(Key sessionId, CancellationToken token = default)
    {
        using var store = _open();
        return Task.FromResult(FindSession(Records(store), sessionId));
    }

    /// <inheritdoc/>
    public async Task<FileRecord> FinishUploadAsync(Key sessionId, CancellationToken token = default)
    {
        var session = await LiveSession(sessionId, token);
        if (session.Received != session.Length)
            throw new FileStorageException($"{session.FileName} has {session.Received} of its {session.Length} bytes: send the rest first.");
        var storage = Storage(session.Storage);
        var uploads = UploadsOf(storage);
        FolderRecord? folder;
        using (var store = _open())
            folder = session.FolderId is { } folderId ? RequireFolderIn(Records(store), folderId, storage.Name) : null;
        CheckTyped(FileAction.Upload, storage.Name, null, folder, session.By, session.FileType);

        StorageEntry entry;
        try
        {
            entry = await uploads.CompleteUploadAsync(session.UploadId,
                new StorageWriteOptions { ContentType = session.MimeType, Length = session.Length }, session.Sha256, token);
        }
        catch (FileStorageException)
        {
            // Content that isn't what was sent (its hash) isn't kept.
            await GiveUp(session, uploads);
            throw;
        }
        using (var store = _open())
            Records(store).Delete(session);
        var file = NewFile(session.FileName, session.MimeType, session.Tags, session.Metadata, session.FileType, session.By, folder);
        return await Record(file, storage, entry, folder, session.By);
    }

    /// <inheritdoc/>
    public async Task CancelUploadAsync(Key sessionId, CancellationToken token = default)
    {
        UploadSession? session;
        using (var store = _open())
            session = FindSession(Records(store), sessionId);
        if (session != null)
            await GiveUp(session, UploadsOf(Storage(session.Storage)));
    }

    /// <inheritdoc/>
    public async Task<int> ExpireUploadsAsync(CancellationToken token = default)
    {
        var now = DateTime.UtcNow;
        List<UploadSession> expired;
        using (var store = _open())
            expired = [.. Records(store).Query<UploadSession>(q => q.Where(s => s.ExpiresAt < now).ToList())];
        foreach (var session in expired)
        {
            token.ThrowIfCancellationRequested();
            await GiveUp(session, UploadsOf(Storage(session.Storage)));
        }
        if (expired.Count > 0)
            _logger.LogInformation("Gave up {Count} expired uploads.", expired.Count);
        return expired.Count;
    }

    /// <summary>The session, refusing one that's gone or expired (an expired one is given up).</summary>
    private async Task<UploadSession> LiveSession(Key sessionId, CancellationToken token)
    {
        UploadSession? session;
        using (var store = _open())
            session = FindSession(Records(store), sessionId);
        if (session is null)
            throw new FileStorageException($"There's no upload {sessionId}: it was finished, cancelled or given up.");
        if (session.ExpiresAt <= DateTime.UtcNow)
        {
            await GiveUp(session, UploadsOf(Storage(session.Storage)));
            throw new FileStorageException($"The upload of {session.FileName} expired, so what it received was removed: start it again.");
        }
        return session;
    }

    /// <summary>Aborts a session's upload in its storage and removes the session.</summary>
    private async Task GiveUp(UploadSession session, IStorageUploads uploads)
    {
        await AbortQuietly(uploads, session.UploadId);
        using var store = _open();
        if (FindSession(Records(store), session.Id) is { } stored)
            Records(store).Delete(stored);
    }

    private async Task AbortQuietly(IStorageUploads uploads, string uploadId)
    {
        try
        {
            await uploads.AbortUploadAsync(uploadId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't abort the upload {UploadId}; what it received is left in its storage.", uploadId);
        }
    }

    private static UploadSession? FindSession(IDataSource<IFileStorage, Key> db, Key id)
        => db.Query<UploadSession>(q => q.FirstOrDefault(s => s.Id == id));

    private static IStorageUploads UploadsOf(CatalogStorage storage)
        => storage.Provider is IStorageUploads uploads && storage.Provider.Capabilities.HasFlag(StorageCapabilities.Multipart)
            ? uploads
            : throw new StorageNotSupportedException($"{Label(storage.Name)} doesn't take uploads in parts.");
    #endregion

    #region Replacing content

    /// <inheritdoc/>
    public async Task<FileRecord> ReplaceContentAsync(Key id, Stream content, string? by = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        FileRecord file;
        FolderRecord? folder;
        using (var store = _open())
        {
            var db = Records(store);
            file = RequireFile(db, id);
            folder = file.ParentFolderId is { } parent ? FindFolder(db, parent) : null;
        }
        var storage = Storage(file.Storage);
        Check(FileAction.Replace, storage.Name, file, folder, by);
        var old = EntryOf(file);
        var folders = HasFolders(storage);
        // Where the storage has folders, the new content takes the file's place (same name);
        // otherwise it's new content, and the old is deleted once the record points at the new.
        var entry = await storage.Provider.WriteAsync(ProviderFolder(storage, folder), file.FileName, content,
            new StorageWriteOptions { ContentType = file.MimeType, Overwrite = folders }, token);
        Place(file, storage, entry, DateTime.UtcNow);
        file.UploadedAt = DateTime.UtcNow;
        try
        {
            using var store = _open();
            var db = Records(store);
            file = db.Update(file);
            Raise(db, file.Id, FileEventActions.Replaced, by, $"{file.Size} bytes");
        }
        catch
        {
            if (!folders)
                await Forget(storage, entry);
            throw;
        }
        if (!folders && old.Id != entry.Id)
            await Forget(storage, old);
        return file;
    }
    #endregion

    #region Folders, names and places
    /// <inheritdoc/>
    public async Task<FolderRecord> CreateFolderAsync(string? storage, Key? parentId, string name, string? by = null, CancellationToken token = default)
    {
        name = CheckName(name);
        var target = Storage(storage);
        FolderRecord? parent;
        using (var store = _open())
            parent = parentId is { } id ? RequireFolderIn(Records(store), id, target.Name) : null;
        Check(FileAction.CreateFolder, target.Name, null, parent, by);
        var now = DateTime.UtcNow;
        var folder = new FolderRecord { Name = name, UploadedAt = now, UploadedBy = by, ParentFolderId = parent?.Id };
        StorageEntry? entry = null;
        if (HasFolders(target))
        {
            entry = await target.Provider.CreateFolderAsync(parent?.ExternalId, name, token);
            folder.ExternalId = entry.Id;
            folder.Path = entry.Path;
            folder.LastSeenAt = now;
        }
        folder.Storage = StoredName(target.Name);
        try
        {
            using var store = _open();
            var db = Records(store);
            folder = db.Insert(folder);
            Event(db, folder.Id, FileEventActions.Created, by, Where(parent, name));
        }
        catch
        {
            if (entry != null)
                await Forget(target, entry);
            throw;
        }
        return folder;
    }

    /// <inheritdoc/>
    public async Task<IStorageRecord> RenameAsync(Key id, string name, string? by = null, CancellationToken token = default)
    {
        name = CheckName(name);
        // Read and let go of the store first: the record is changed and saved in another session,
        // and a session still tracking it would save it again over the new version.
        IStorageRecord record;
        using (var store = _open())
            record = (IStorageRecord?)FindFile(Records(store), id) ?? FindFolder(Records(store), id) ?? throw NotFound(id);
        return await Relocate(record, record.ParentFolderId, name, FileAction.Rename, by, token);
    }

    /// <inheritdoc/>
    public async Task<IStorageRecord> MoveAsync(Key id, Key? folderId, string? by = null, CancellationToken token = default)
    {
        IStorageRecord record;
        using (var store = _open())
            record = (IStorageRecord?)FindFile(Records(store), id) ?? FindFolder(Records(store), id) ?? throw NotFound(id);
        return await Relocate(record, folderId, NameOf(record), FileAction.Move, by, token);
    }

    /// <summary>Renames or moves a file or folder: in its storage first (when it has folders), then in the catalog.</summary>
    private async Task<IStorageRecord> Relocate(IStorageRecord record, Key? folderId, string name, FileAction action, string? by, CancellationToken token)
    {
        var storage = Storage(record.Storage);
        FolderRecord? folder;
        using (var store = _open())
        {
            var db = Records(store);
            folder = folderId is { } target ? RequireFolderIn(db, target, storage.Name) : null;
            if (record is FolderRecord moving && folder != null && IsWithin(db, folder, moving.Id))
                throw new FileRuleException($"{moving.Name} can't go inside itself.", FileRuleRefusal.Conflict);
        }
        if (folder?.Id == record.ParentFolderId && name == NameOf(record))
            return record;
        Check(action, storage.Name, record, folder, by);

        StorageEntry? moved = null;
        if (HasFolders(storage))
        {
            var newName = name == NameOf(record) ? null : name;
            moved = await storage.Provider.MoveAsync(EntryOf(record), folder?.ExternalId, newName, token);
        }
        var detail = action == FileAction.Rename ? $"{NameOf(record)} → {name}" : Where(folder, name);
        using (var store = _open())
        {
            var db = Records(store);
            switch (record)
            {
                case FileRecord file:
                    file.FileName = name;
                    file.ParentFolderId = folder?.Id;
                    if (moved != null)
                        Place(file, storage, moved, DateTime.UtcNow);
                    record = db.Update(file);
                    break;
                case FolderRecord dir:
                    dir.Name = name;
                    dir.ParentFolderId = folder?.Id;
                    if (moved != null)
                    {
                        dir.ExternalId = moved.Id;
                        dir.Path = moved.Path;
                        dir.LastSeenAt = DateTime.UtcNow;
                    }
                    record = db.Update(dir);
                    break;
            }
            Event(db, record.Id, action == FileAction.Rename ? FileEventActions.Renamed : FileEventActions.Moved, by, detail);
        }
        if (moved != null && record is FolderRecord movedFolder)
            await Resync(storage, movedFolder, token);
        return record;
    }

    /// <summary>
    /// After a folder moved in its storage, its contents' ids and paths there may have changed
    /// (a path storage's ids are paths): they're read again from the storage, matched by name.
    /// </summary>
    private async Task Resync(CatalogStorage storage, FolderRecord folder, CancellationToken token)
    {
        var entries = new Dictionary<string, StorageEntry>(StringComparer.Ordinal);
        string? cursor = null;
        do
        {
            var page = await storage.Provider.ListAsync(folder.ExternalId, cursor, IStorageProvider.MaxPageSize, token);
            foreach (var entry in page.Entries)
                entries[entry.Name] = entry;
            cursor = page.Cursor;
        }
        while (cursor != null);

        List<FolderRecord> subfolders;
        using (var store = _open())
        {
            var db = Records(store);
            var now = DateTime.UtcNow;
            var id = folder.Id;
            foreach (var file in db.Query<FileRecord>(q => q.Where(f => f.ParentFolderId == id).ToList()).ToList())
                if (entries.TryGetValue(file.FileName, out var entry) && !entry.IsFolder)
                {
                    Place(file, storage, entry, now);
                    db.Update(file);
                }
            subfolders = db.Query<FolderRecord>(q => q.Where(f => f.ParentFolderId == id).ToList()).ToList();
            foreach (var sub in subfolders)
                if (entries.TryGetValue(sub.Name, out var entry) && entry.IsFolder)
                {
                    sub.ExternalId = entry.Id;
                    sub.Path = entry.Path;
                    sub.LastSeenAt = now;
                    db.Update(sub);
                }
        }
        foreach (var sub in subfolders)
            await Resync(storage, sub, token);
    }
    #endregion

    #region Copies, moves between storages, and verifying
    /// <summary>
    /// How long to wait before each retry of deleting what a move to another storage left behind
    /// (<see cref="CleanUpAsync"/>). The first try is the move's own; after the last retry fails,
    /// it's given up. A minute, ten, an hour, six hours and a day by default.
    /// </summary>
    public IReadOnlyList<TimeSpan> CleanupDelays { get; init; } =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(6), TimeSpan.FromDays(1)];

    /// <inheritdoc/>
    public async Task<FileRecord> CopyAsync(Key id, string? storage, Key? folderId, string? name = null, string? by = null, CancellationToken token = default)
    {
        var target = Storage(storage);
        FileRecord file;
        FolderRecord? folder;
        using (var store = _open())
        {
            var db = Records(store);
            file = RequireFile(db, id);
            folder = folderId is { } into ? RequireFolderIn(db, into, target.Name) : null;
        }
        var source = Storage(file.Storage);
        var copyName = CheckName(name ?? file.FileName);
        var type = Blank(file.FileType);
        Check(FileAction.Read, source.Name, file, null, by);
        _rules.Check(new FileChange(FileAction.Copy, source.Name, file, folder, by, type) { To = target.Name });

        var (entry, sha256) = await WriteCopy(file, source, target, folder, copyName, token);
        var metadata = file.Metadata.Where(m => !m.Key.StartsWith(SourcePrefix, StringComparison.Ordinal)).ToDictionary(m => m.Key, m => m.Value);
        var copy = NewFile(copyName, file.MimeType, file.Tags, metadata, type, by, folder);
        Place(copy, target, entry, DateTime.UtcNow);
        copy.Hash ??= sha256 is null ? file.Hash : $"{StorageHash.Sha256}:{sha256}";
        try
        {
            using var store = _open();
            var db = Records(store);
            copy = db.Insert(copy);
            Event(db, copy.Id, FileEventActions.Copied, by, $"from {file.FileName} in {Label(source.Name)} ({file.Id})");
            Event(db, file.Id, FileEventActions.Copied, by, $"to {Where(folder, copyName)} in {Label(target.Name)} ({copy.Id})");
        }
        catch
        {
            await Forget(target, entry);
            throw;
        }
        _logger.LogInformation("Copied {FileName} ({FileId}) from {From} to {To} as {CopyId}.", file.FileName, file.Id.ToString(), Label(source.Name), Label(target.Name), copy.Id.ToString());
        return copy;
    }

    /// <inheritdoc/>
    public async Task<FileRecord> TransferAsync(Key id, string? storage, Key? folderId, string? by = null, CancellationToken token = default)
    {
        var target = Storage(storage);
        FileRecord file;
        FolderRecord? folder;
        using (var store = _open())
        {
            var db = Records(store);
            file = RequireFile(db, id);
            folder = folderId is { } into ? RequireFolderIn(db, into, target.Name) : null;
        }
        var source = Storage(file.Storage);
        if (string.Equals(source.Name, target.Name, StringComparison.OrdinalIgnoreCase))
            return (FileRecord)await MoveAsync(id, folderId, by, token);
        if (file.IsDeleted)
            throw new FileRuleException($"{file.FileName} is deleted: restore it before moving it.", FileRuleRefusal.Conflict);
        _rules.Check(new FileChange(FileAction.Transfer, source.Name, file, folder, by, Blank(file.FileType)) { To = target.Name });

        var original = EntryOf(file);
        var (entry, sha256) = await WriteCopy(file, source, target, folder, file.FileName, token);
        // Outside the Database the content id names nothing; it's a fresh one, as a new file's is.
        if (target.Provider is not DatabaseStorageProvider)
            file.StorageId = Key.NewKey();
        Place(file, target, entry, DateTime.UtcNow);
        file.Hash ??= sha256 is null ? null : $"{StorageHash.Sha256}:{sha256}";
        file.ParentFolderId = folder?.Id;
        file.Status &= ~StorageStatus.Missing;
        // What the old storage said about it was the old storage's; the new one's next scan says its own.
        foreach (var key in file.Metadata.Keys.Where(k => k.StartsWith(SourcePrefix, StringComparison.Ordinal)).ToList())
            file.Metadata.Remove(key);
        try
        {
            using var store = _open();
            var db = Records(store);
            file = db.Update(file);
            Event(db, file.Id, FileEventActions.Moved, by, $"{Label(source.Name)} → {Where(folder, file.FileName)} in {Label(target.Name)}");
        }
        catch
        {
            await Forget(target, entry);
            throw;
        }
        _logger.LogInformation("Moved {FileName} ({FileId}) from {From} to {To}.", file.FileName, file.Id.ToString(), Label(source.Name), Label(target.Name));
        await RemoveOriginal(file, source, original, by);
        return file;
    }

    /// <inheritdoc/>
    public async Task<FileVerification> VerifyAsync(Key id, string? by = null, CancellationToken token = default)
    {
        FileRecord file;
        using (var store = _open())
            file = RequireFile(Records(store), id);
        var storage = Storage(file.Storage);
        Check(FileAction.Read, storage.Name, file, null, by);
        var expected = Sha256Of(file.Hash);
        string actual;
        long length;
        string? failure = null;
        try
        {
            await using var content = await storage.Provider.OpenReadAsync(EntryOf(file), null, token);
            await using var hashing = new Sha256ReadStream(content);
            await hashing.CopyToAsync(Stream.Null, token);
            actual = hashing.Sha256;
            length = hashing.BytesRead;
        }
        catch (FileStorageException e) when (e is not FileMissingException)
        {
            // The storage checks its own hash as it's read whole, and says so when it's wrong.
            failure = e.Message;
            actual = "";
            length = 0;
        }
        var matches = failure is null && (expected is null || string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase));
        using (var store = _open())
        {
            var db = Records(store);
            if (matches && expected is null)
            {
                file.Hash = $"{StorageHash.Sha256}:{actual}";
                file = db.Update(file);
            }
            Event(db, file.Id, matches ? FileEventActions.Verified : FileEventActions.VerifyFailed, by,
                failure ?? (matches ? $"sha256 {actual}" : $"sha256 {actual}, expected {expected}"));
        }
        if (!matches)
            _logger.LogWarning("{FileName} ({FileId}) in {Storage} failed its check: {Problem}", file.FileName, file.Id.ToString(), Label(storage.Name),
                failure ?? $"its SHA-256 is {actual}, not {expected}");
        return new FileVerification(file, matches, expected, actual, length);
    }

    /// <inheritdoc/>
    public async Task<int> CleanUpAsync(CancellationToken token = default)
    {
        var now = DateTime.UtcNow;
        List<StorageCleanup> due;
        using (var store = _open())
            due = [.. Records(store).Query<StorageCleanup>(q => q.Where(c => c.NextAt != null && c.NextAt <= now).ToList()).OrderBy(c => c.NextAt).Take(100)];
        var deleted = 0;
        foreach (var item in due)
        {
            token.ThrowIfCancellationRequested();
            string? error = null;
            // A storage this catalog can't open (it runs elsewhere) is left to the catalogs that can.
            if (!_storages.TryGetValue(Normal(item.Storage), out var storage))
                continue;
            if (storage.ReadOnly)
                error = $"{Label(storage.Name)} is read-only now.";
            else
                try
                {
                    await storage.Provider.DeleteAsync(new StorageEntry { Id = item.ExternalId, Path = item.Path, Name = item.Name }, token);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    error = e.Message;
                }
            using var store = _open();
            var db = Records(store);
            if (error is null)
            {
                db.Delete(item);
                deleted++;
                continue;
            }
            item.Attempts++;
            item.Error = Cut(error, StorageCleanup.ErrorLength);
            if (item.Attempts > CleanupDelays.Count)
            {
                item.NextAt = null;
                item.GaveUpAt = DateTime.UtcNow;
                Event(db, item.FileId, FileEventActions.LeftBehind, null,
                    $"{item.Path} in {Label(Normal(item.Storage))} couldn't be deleted after {item.Attempts} tries: {item.Error}");
                _logger.LogWarning("Gave up deleting {Path} from {Storage}, left by a move of {FileId}: {Problem}", item.Path, Label(Normal(item.Storage)), item.FileId.ToString(), error);
            }
            else
                item.NextAt = DateTime.UtcNow + CleanupDelays[item.Attempts - 1];
            db.Update(item);
        }
        return deleted;
    }

    /// <inheritdoc/>
    public Task<int> CleanupsDueAsync(CancellationToken token = default)
    {
        var now = DateTime.UtcNow;
        using var store = _open();
        return Task.FromResult(Records(store).Query<StorageCleanup>(q => q.Where(c => c.NextAt != null && c.NextAt <= now).ToList()).Count());
    }

    /// <summary>
    /// Writes a copy of a file's content into a folder of a storage: by the storage itself inside
    /// one that copies (no hash then), else streamed from one provider into the other with its
    /// SHA-256 worked out on the way and checked against the catalog's and the target's. A mismatch
    /// removes what was written.
    /// </summary>
    private async Task<(StorageEntry Entry, string? Sha256)> WriteCopy(FileRecord file, CatalogStorage source, CatalogStorage target, FolderRecord? folder,
        string name, CancellationToken token)
    {
        var at = ProviderFolder(target, folder);
        if (string.Equals(source.Name, target.Name, StringComparison.OrdinalIgnoreCase) && source.Provider.Capabilities.HasFlag(StorageCapabilities.ServerCopy))
            return (await source.Provider.CopyAsync(EntryOf(file), at, name == file.FileName ? null : name, token), null);
        StorageEntry entry;
        string actual;
        await using (var content = await source.Provider.OpenReadAsync(EntryOf(file), null, token))
        await using (var hashing = new Sha256ReadStream(content))
        {
            entry = await target.Provider.WriteAsync(at, name, hashing, new StorageWriteOptions { ContentType = file.MimeType, Length = file.Size }, token);
            actual = hashing.Sha256;
        }
        var expected = Sha256Of(file.Hash);
        var written = entry.Hash is { } hash && string.Equals(hash.Algorithm, StorageHash.Sha256, StringComparison.OrdinalIgnoreCase) ? hash.Value : null;
        if ((expected != null && !string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            || (written != null && !string.Equals(written, actual, StringComparison.OrdinalIgnoreCase)))
        {
            await Forget(target, entry);
            throw new FileStorageException($"{file.FileName} changed on its way to {Label(target.Name)}: its SHA-256 doesn't match, so nothing was kept there.");
        }
        return (entry, actual);
    }

    /// <summary>
    /// Deletes a moved file's original from the storage it left. A read-only storage's is left
    /// there at once; a delete that fails is retried by <see cref="CleanUpAsync"/>.
    /// </summary>
    private async Task RemoveOriginal(FileRecord file, CatalogStorage source, StorageEntry original, string? by)
    {
        if (source.ReadOnly)
        {
            using var store = _open();
            Event(Records(store), file.Id, FileEventActions.LeftBehind, by, $"{Label(source.Name)} is read-only, so the original is still there: {original.Path}");
            return;
        }
        try
        {
            await source.Provider.DeleteAsync(original, CancellationToken.None);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "Couldn't delete {Path} from {Storage} after moving {FileId}; it'll be tried again.", original.Path, Label(source.Name), file.Id.ToString());
            using var store = _open();
            var db = Records(store);
            if (CleanupDelays.Count == 0)
            {
                Event(db, file.Id, FileEventActions.LeftBehind, by, $"{original.Path} in {Label(source.Name)} couldn't be deleted: {e.Message}");
                return;
            }
            db.Insert(new StorageCleanup
            {
                FileId = file.Id, Storage = source.Name, ExternalId = original.Id, Path = original.Path, Name = original.Name,
                Attempts = 1, NextAt = DateTime.UtcNow + CleanupDelays[0], Error = Cut(e.Message, StorageCleanup.ErrorLength)
            });
        }
    }

    /// <summary>The SHA-256 in a file's <see cref="FileRecord.Hash"/> (<c>sha256:…</c>), as hex; null for none or another algorithm.</summary>
    private static string? Sha256Of(string? hash)
        => hash is { } h && h.StartsWith(StorageHash.Sha256 + ":", StringComparison.OrdinalIgnoreCase) ? h[(StorageHash.Sha256.Length + 1)..] : null;

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
    #endregion

    #region Deleting
    /// <inheritdoc/>
    public Task<IStorageRecord> DeleteAsync(Key id, string? by = null, CancellationToken token = default)
        => Task.FromResult(Change(id, FileAction.Delete, by, record =>
        {
            if (record.IsDeleted)
                return null;
            record.Status |= StorageStatus.Deleted;
            record.DeletedAt = DateTime.UtcNow;
            record.DeletedBy = by;
            return (FileEventActions.Deleted, null);
        }));

    /// <inheritdoc/>
    public Task<IStorageRecord> RestoreAsync(Key id, string? by = null, CancellationToken token = default)
        => Task.FromResult(Change(id, FileAction.Restore, by, record =>
        {
            if (!record.IsDeleted)
                return null;
            record.Status &= ~StorageStatus.Deleted;
            record.DeletedAt = null;
            record.DeletedBy = null;
            return (FileEventActions.Restored, null);
        }));

    /// <inheritdoc/>
    public async Task PurgeAsync(Key id, string? by = null, CancellationToken token = default)
    {
        IStorageRecord record;
        using (var store = _open())
        {
            var db = Records(store);
            record = (IStorageRecord?)FindFile(db, id) ?? FindFolder(db, id) ?? throw NotFound(id);
            if (record is FolderRecord && HasChildren(db, id))
                throw new FileRuleException($"{NameOf(record)} isn't empty: purge what's in it first.", FileRuleRefusal.Conflict);
        }
        var storage = Storage(record.Storage);
        Check(FileAction.Purge, storage.Name, record, null, by);
        // A file's content goes; so does a folder the storage itself has (catalog-only folders have no entry).
        var inStorage = record is FileRecord || (HasFolders(storage) && record.ExternalId != null);
        if (inStorage)
            await storage.Provider.DeleteAsync(EntryOf(record), token);
        using (var store = _open())
        {
            var db = Records(store);
            foreach (var link in db.Query<FileLink>(q => q.Where(l => l.FileId == id).ToList()).ToList())
                db.Delete(link);
            if (record is FileRecord file)
                db.Delete(file);
            else
                db.Delete((FolderRecord)record);
            Event(db, id, FileEventActions.Purged, by, NameOf(record));
        }
        _logger.LogInformation("Purged {Name} ({Id}) from {Storage}.", NameOf(record), id.ToString(), Label(storage.Name));
    }
    #endregion

    #region Details and links
    /// <inheritdoc/>
    public Task<IStorageRecord> SetTagsAsync(Key id, IEnumerable<string> tags, string? by = null, CancellationToken token = default)
        => Task.FromResult(Change(id, FileAction.ChangeDetails, by, record =>
        {
            record.Tags = new StorageTags(tags);
            return (FileEventActions.Changed, "tags: " + string.Join(", ", record.Tags));
        }));

    /// <inheritdoc/>
    public Task<IStorageRecord> SetMetadataAsync(Key id, IReadOnlyDictionary<string, string?> changes, string? by = null, CancellationToken token = default)
        => Task.FromResult(Change(id, FileAction.ChangeDetails, by, record =>
        {
            // A new dictionary, so the change is seen (the column has no value comparer).
            var metadata = new StorageMetadata();
            foreach (var (key, value) in record.Metadata)
                metadata[key] = value;
            foreach (var (key, value) in changes)
                if (value is null)
                    metadata.Remove(key);
                else
                    metadata[key] = value;
            record.Metadata = metadata;
            return (FileEventActions.Changed, "metadata: " + string.Join(", ", changes.Keys));
        }));

    /// <inheritdoc/>
    public Task<FileRecord> SetFileTypeAsync(Key id, string? fileType, string? by = null, CancellationToken token = default)
        => Task.FromResult((FileRecord)Change(id, FileAction.ChangeDetails, by, record =>
        {
            if (record is not FileRecord file)
                throw new FileStorageException($"{NameOf(record)} is a folder: only files have a file type.");
            file.FileType = Blank(fileType);
            return (FileEventActions.Changed, "file type: " + (file.FileType ?? "unclassified"));
        }, new Retype(fileType)));

    /// <inheritdoc/>
    public Task<FileLink> LinkAsync(Key fileId, string recordType, string recordKey, string? property = null, string? by = null, CancellationToken token = default)
    {
        var (type, key, prop) = CheckLink(recordType, recordKey, property);
        using var store = _open();
        var db = Records(store);
        var file = RequireFile(db, fileId);
        // Matched in memory: some stores keep an empty property as null (LiteDB's EmptyStringToNull).
        if (LinksOf(db, fileId).FirstOrDefault(l => Same(l, type, key, prop)) is { } existing)
            return Task.FromResult(existing);
        Check(FileAction.Link, Normal(file.Storage), file, null, by);
        var link = db.Insert(new FileLink { FileId = fileId, RecordType = type, RecordKey = key, RecordId = Key.TryParse(key, out var id) ? id : null, Property = prop, LinkedAt = DateTime.UtcNow, LinkedBy = by });
        if (!file.Status.HasFlag(StorageStatus.Attached))
        {
            file.Status = (file.Status & ~StorageStatus.Orphaned) | StorageStatus.Attached;
            db.Update(file);
        }
        Event(db, fileId, FileEventActions.Linked, by, Describe(type, key, prop));
        return Task.FromResult(link);
    }

    /// <inheritdoc/>
    public Task<bool> UnlinkAsync(Key fileId, string recordType, string recordKey, string? property = null, string? by = null, CancellationToken token = default)
    {
        var (type, key, prop) = CheckLink(recordType, recordKey, property);
        using var store = _open();
        var db = Records(store);
        var file = RequireFile(db, fileId);
        var links = LinksOf(db, fileId);
        var link = links.FirstOrDefault(l => Same(l, type, key, prop));
        if (link is null)
            return Task.FromResult(false);
        Check(FileAction.Unlink, Normal(file.Storage), file, null, by);
        db.Delete(link);
        if (links.Count == 1)
        {
            file.Status = (file.Status & ~StorageStatus.Attached) | StorageStatus.Orphaned;
            db.Update(file);
        }
        Event(db, fileId, FileEventActions.Unlinked, by, Describe(type, key, prop));
        return Task.FromResult(true);
    }
    #endregion

    #region Scans
    /// <summary>The prefix of the metadata a scan keeps from a file's storage and content (<c>source.hidden</c>, <c>source.exif.Model</c>): read-only, and replaced by each scan.</summary>
    public const string SourcePrefix = "source.";

    /// <inheritdoc/>
    public async Task<ScanResult> ScanAsync(string storage, ScanOptions? options = null, CancellationToken token = default)
    {
        options ??= new ScanOptions();
        var target = Storage(storage);
        if (target.Provider is DatabaseStorageProvider)
            throw new StorageNotSupportedException("The Database storage is the catalog's own: there's nothing in it to scan.");
        var name = target.Name;
        var started = DateTime.UtcNow;
        if (options.Preview)
            return await Scan(target, options, started, token);
        SaveScan(name, s =>
        {
            s.StartedAt = started;
            s.FinishedAt = null;
            s.Error = null;
        });
        try
        {
            var result = await Scan(target, options, started, token);
            SaveScan(name, s =>
            {
                s.FinishedAt = s.LastFinishedAt = result.FinishedAt;
                s.Seen = result.Seen;
                s.Added = result.Added;
                s.Changed = result.Changed;
                s.Removed = result.Removed + result.FoldersRemoved;
            });
            _logger.LogInformation("Scanned {Storage}: {Seen} seen, {Added} new, {Changed} changed, {Removed} gone.", name, result.Seen, result.Added,
                result.Changed, result.Removed + result.FoldersRemoved);
            return result;
        }
        catch (Exception e)
        {
            var why = e is OperationCanceledException ? "The scan was cancelled." : e.Message;
            try
            {
                SaveScan(name, s => s.Error = why.Length > StorageScan.ErrorLength ? why[..StorageScan.ErrorLength] : why);
            }
            catch (Exception saving)
            {
                _logger.LogError(saving, "Couldn't keep why the scan of {Storage} failed.", name);
            }
            throw;
        }
    }

    private async Task<ScanResult> Scan(CatalogStorage target, ScanOptions options, DateTime started, CancellationToken token)
    {
        var name = target.Name;
        var ignoreCase = target.Provider is PathStorageProvider { IgnoresCaseInNames: true };
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        string? scope = null;
        if (!string.IsNullOrEmpty(options.Folder))
        {
            var folder = await target.Provider.GetAsync(options.Folder, token);
            if (folder is not { IsFolder: true })
                throw new FileStorageException($"{name} has no folder {options.Folder}.");
            scope = folder.Path;
        }

        // The whole walk first: what's gone can only be told once everything there has been seen.
        List<StorageEntry> current = [];
        await foreach (var entry in StorageChanges.WalkAsync(target.Provider, options.Folder, options.Recursive, token))
            current.Add(entry);

        List<FileRecord> files;
        List<FolderRecord> folders;
        using (var store = _open())
        {
            var db = Records(store);
            files = db.Query<FileRecord>(q => q.Where(f => f.Storage == name).ToList()).ToList();
            folders = db.Query<FolderRecord>(q => q.Where(f => f.Storage == name).ToList()).ToList();
        }
        bool InScope(string? path)
        {
            if (path is null)
                return false;
            if (!options.Recursive)
                return string.Equals(ParentPath(path), scope ?? "", comparison);
            return scope is null || path.StartsWith(scope + "/", comparison);
        }
        var known = files.Where(f => f.ExternalId != null && !f.Status.HasFlag(StorageStatus.Missing) && InScope(f.Path))
            .Select(f => new KnownEntry(f.ExternalId!, f.ETag, f.Size, f.ExternalModifiedAt))
            .Concat(folders.Where(f => f.ExternalId != null && !f.Status.HasFlag(StorageStatus.Missing) && InScope(f.Path))
                .Select(f => new KnownEntry(f.ExternalId!, null, null, null)))
            .ToList();
        var folderIds = new HashSet<string>(folders.Where(f => f.ExternalId != null).Select(f => f.ExternalId!), comparer);
        var foldersById = new Dictionary<string, FolderRecord>(comparer);
        var foldersByPath = new Dictionary<string, FolderRecord>(comparer);
        foreach (var folder in folders)
        {
            if (folder.ExternalId != null)
                foldersById.TryAdd(folder.ExternalId, folder);
            if (folder.Path != null)
                foldersByPath.TryAdd(folder.Path, folder);
        }

        var changes = StorageChanges.Compare(current, known, ignoreCase);
        var excluded = new List<string>();
        bool Included(StorageEntry entry)
        {
            if (excluded.Any(path => entry.Path.StartsWith(path + "/", comparison)))
                return false;
            if (options.Include?.Invoke(entry) == false)
            {
                if (entry.IsFolder)
                    excluded.Add(entry.Path);
                return false;
            }
            return true;
        }
        // Excluded folders are worked out from the walk, which has every folder before what's in it.
        var included = new HashSet<string>(current.Where(Included).Select(e => e.Id), comparer);

        List<StorageChange> fileChanges = [];
        int foldersAdded = 0, foldersRemoved = 0;
        var now = DateTime.UtcNow;
        using (var store = _open())
        {
            var db = Records(store);
            foreach (var change in changes)
            {
                token.ThrowIfCancellationRequested();
                var isFolder = change.Entry?.IsFolder ?? folderIds.Contains(change.Id);
                if (!isFolder)
                {
                    if (change.Kind == StorageChangeKind.Removed || included.Contains(change.Id))
                        fileChanges.Add(change);
                    continue;
                }
                if (options.Preview)
                {
                    // What a scan would record, counted as it would count it.
                    if (change.Kind == StorageChangeKind.Removed)
                        foldersRemoved += foldersById.TryGetValue(change.Id, out var wasThere) && !wasThere.Status.HasFlag(StorageStatus.Missing) ? 1 : 0;
                    else if (included.Contains(change.Id))
                        foldersAdded += !foldersById.TryGetValue(change.Id, out var recorded) || recorded.Status.HasFlag(StorageStatus.Missing) ? 1 : 0;
                    continue;
                }
                if (change.Kind == StorageChangeKind.Removed)
                {
                    if (foldersById.TryGetValue(change.Id, out var gone) && !gone.Status.HasFlag(StorageStatus.Missing))
                    {
                        gone.Status |= StorageStatus.Missing;
                        db.Update(gone);
                        Event(db, gone.Id, FileEventActions.Missing, options.By, gone.Path);
                        foldersRemoved++;
                    }
                    continue;
                }
                var entry = change.Entry!;
                if (!included.Contains(entry.Id))
                    continue;
                if (foldersById.TryGetValue(entry.Id, out var back))
                {
                    var wasMissing = back.Status.HasFlag(StorageStatus.Missing);
                    back.Status &= ~StorageStatus.Missing;
                    back.Name = entry.Name;
                    back.Path = entry.Path;
                    back.LastSeenAt = now;
                    db.Update(back);
                    if (wasMissing)
                    {
                        Event(db, back.Id, FileEventActions.Returned, options.By, entry.Path);
                        foldersAdded++;
                    }
                    foldersByPath[entry.Path] = back;
                    continue;
                }
                var parentPath = ParentPath(entry.Path);
                FolderRecord? parent = null;
                if (parentPath.Length > 0 && !foldersByPath.TryGetValue(parentPath, out parent))
                    throw new FileStorageException($"{parentPath} isn't in the catalog: scan the folder it's in first.");
                var made = db.Insert(new FolderRecord
                {
                    Name = entry.Name,
                    Storage = name,
                    ExternalId = entry.Id,
                    Path = entry.Path,
                    LastSeenAt = now,
                    UploadedAt = entry.CreatedAt ?? now,
                    UploadedBy = options.By,
                    ParentFolderId = parent?.Id
                });
                Event(db, made.Id, FileEventActions.Found, options.By, entry.Path);
                foldersById[entry.Id] = made;
                foldersByPath[entry.Path] = made;
                folderIds.Add(entry.Id);
                foldersAdded++;
            }
        }
        return new ScanResult(name, fileChanges, current.Count, foldersAdded, foldersRemoved, started, DateTime.UtcNow);
    }

    /// <inheritdoc/>
    public Task<FileRecord?> RecordAsync(string storage, StorageChange change, ScanDetails? details = null, string? by = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        var target = Storage(storage);
        if (target.Provider is DatabaseStorageProvider)
            throw new StorageNotSupportedException("The Database storage is the catalog's own: its files are recorded as they're written.");
        if (change.Entry is { IsFolder: true })
            throw new FileStorageException($"{change.Id} is a folder: a scan records folders itself.");
        var name = target.Name;
        var ignoreCase = target.Provider is PathStorageProvider { IgnoresCaseInNames: true };
        using var store = _open();
        var db = Records(store);
        var id = change.Id;
        var existing = db.Query<FileRecord>(q => q.FirstOrDefault(f => f.Storage == name && f.ExternalId == id));
        if (change.Kind == StorageChangeKind.Removed)
        {
            if (existing is null || existing.Status.HasFlag(StorageStatus.Missing))
                return Task.FromResult(existing);
            existing.Status |= StorageStatus.Missing;
            existing = db.Update(existing);
            Raise(db, existing.Id, FileEventActions.Missing, by, existing.Path);
            return Task.FromResult<FileRecord?>(existing);
        }

        var entry = change.Entry ?? throw new FileStorageException($"The change to {change.Id} has no entry to record.");
        var now = DateTime.UtcNow;
        if (existing is null)
        {
            var parentPath = ParentPath(entry.Path);
            FolderRecord? parent = null;
            if (parentPath.Length > 0)
            {
                parent = db.Query<FolderRecord>(q => q.FirstOrDefault(f => f.Storage == name && f.Path == parentPath));
                if (parent is null && ignoreCase)
                    parent = db.Query<FolderRecord>(q => q.Where(f => f.Storage == name).ToList())
                        .FirstOrDefault(f => string.Equals(f.Path, parentPath, StringComparison.OrdinalIgnoreCase));
                if (parent is null)
                    throw new FileStorageException($"{parentPath} isn't in the catalog: scan the storage, which records folders first.");
            }
            var file = new FileRecord
            {
                FileName = entry.Name,
                MimeType = Blank(details?.MimeType) ?? MimeTypeOf(entry.Name, entry.ContentType),
                UploadedAt = entry.CreatedAt ?? entry.ModifiedAt ?? now,
                UploadedBy = by,
                ParentFolderId = parent?.Id,
                // A new file found: typed by where it is (the type rules), else Unclassified.
                FileType = TypeRules is { } rules ? Blank(rules.TypeFor(name, entry.Path)) : null
            };
            Place(file, target, entry, now);
            Describe(file, entry, details);
            file = db.Insert(file);
            Raise(db, file.Id, FileEventActions.Found, by, entry.Path);
            return Task.FromResult<FileRecord?>(file);
        }

        var returned = existing.Status.HasFlag(StorageStatus.Missing);
        // As a scan compares them (stores keep times at different precisions), so a retry adds no event.
        var modified = StorageChanges.Compare([entry], [new KnownEntry(entry.Id, existing.ETag, existing.Size, existing.ExternalModifiedAt)]).Count > 0;
        existing.Status &= ~StorageStatus.Missing;
        existing.FileName = entry.Name;
        if (Blank(details?.MimeType) is { } mimeType)
            existing.MimeType = mimeType;
        Place(existing, target, entry, now);
        Describe(existing, entry, details);
        existing = db.Update(existing);
        if (returned)
            Raise(db, existing.Id, FileEventActions.Returned, by, entry.Path);
        else if (modified)
            Raise(db, existing.Id, FileEventActions.Modified, by, $"{entry.Size} bytes");
        return Task.FromResult<FileRecord?>(existing);
    }

    /// <inheritdoc/>
    public Task<StorageScan?> ScanStateAsync(string storage, CancellationToken token = default)
    {
        var name = Storage(storage).Name;
        using var store = _open();
        return Task.FromResult(Records(store).Query<StorageScan>(q => q.FirstOrDefault(s => s.Storage == name)));
    }

    /// <summary>Changes the storage's scan state, made the first time.</summary>
    private void SaveScan(string storage, Action<StorageScan> change)
    {
        using var store = _open();
        var db = Records(store);
        var state = db.Query<StorageScan>(q => q.FirstOrDefault(s => s.Storage == storage));
        if (state is null)
        {
            state = new StorageScan { Storage = storage };
            change(state);
            db.Insert(state);
        }
        else
        {
            change(state);
            db.Update(state);
        }
    }

    /// <summary>
    /// Replaces a scanned file's source metadata with what its storage and content say now; the
    /// rest of its metadata (people's, developers') is kept. A hash read from the content is kept
    /// where the storage gave none.
    /// </summary>
    private static void Describe(FileRecord file, StorageEntry entry, ScanDetails? details)
    {
        var metadata = new StorageMetadata();
        foreach (var (key, value) in file.Metadata)
            if (!key.StartsWith(SourcePrefix, StringComparison.Ordinal))
                metadata[key] = value;
        foreach (var (key, value) in entry.Properties)
            metadata[SourcePrefix + key] = value;
        foreach (var (key, value) in details?.Source ?? new Dictionary<string, string>())
            metadata[key.StartsWith(SourcePrefix, StringComparison.Ordinal) ? key : SourcePrefix + key] = value;
        file.Metadata = metadata;
        if (entry.Hash is null && details?.Hash is { } hash)
            file.Hash = $"{hash.Algorithm}:{hash.Value}";
    }

    /// <summary>The path of the folder an entry is in; empty at the root.</summary>
    private static string ParentPath(string path)
    {
        var at = path.LastIndexOf('/');
        return at <= 0 ? "" : path[..at];
    }
    #endregion

    #region Outbox
    /// <inheritdoc/>
    public Task<IReadOnlyList<PendingFileEvent>> PendingEventsAsync(int max = 100, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        using var store = _open();
        var db = Records(store);
        var events = db.Query<FileEvent>(q => q.Where(e => e.Pending == true).OrderBy(e => e.At).Take(max).ToList());
        Dictionary<Key, FileRecord?> files = [];
        List<PendingFileEvent> pending = [];
        foreach (var e in events)
        {
            token.ThrowIfCancellationRequested();
            if (!files.TryGetValue(e.FileId, out var file))
                files[e.FileId] = file = LoadFile(db, e.FileId);
            pending.Add(new PendingFileEvent(e, file));
        }
        return Task.FromResult<IReadOnlyList<PendingFileEvent>>(pending);
    }

    /// <inheritdoc/>
    public Task MarkRaisedAsync(IEnumerable<Key> eventIds, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(eventIds);
        using var store = _open();
        var db = Records(store);
        foreach (var id in eventIds.Distinct())
        {
            token.ThrowIfCancellationRequested();
            var found = db.Query<FileEvent>(q => q.FirstOrDefault(e => e.Id == id));
            if (found is not { Pending: true })
                continue;
            found.Pending = null;
            db.Update(found);
        }
        return Task.CompletedTask;
    }
    #endregion

    #region Helpers
    private static IDataSource<IFileStorage, Key> Records(IFileStore store)
        => store as IDataSource<IFileStorage, Key>
           ?? throw new NotSupportedException($"{store.GetType().Name} doesn't keep its file records as a data source.");

    private static string Normal(string? storage) => storage?.Trim() ?? "";

    /// <summary>What <see cref="IStorageRecord.Storage"/> holds for a storage: null for the Database, as older records have.</summary>
    private static string? StoredName(string storage) => storage.Length == 0 ? null : storage;

    private static string Label(string storage) => storage.Length == 0 ? "the Database" : storage;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private CatalogStorage Storage(string? name)
        => _storages.TryGetValue(Normal(name), out var storage)
            ? storage
            : throw new FileStorageException($"The catalog has no storage named {name}.");

    private static bool HasFolders(CatalogStorage storage) => storage.Provider.Capabilities.HasFlag(StorageCapabilities.Folders);

    /// <summary>The storage's id for the folder to write in: its own folder where it has folders, else the root.</summary>
    private static string? ProviderFolder(CatalogStorage storage, FolderRecord? folder)
        => HasFolders(storage) ? folder?.ExternalId : null;

    private void Check(FileAction action, string storage, IStorageRecord? target, IFolderRecord? folder, string? by)
        => _rules.Check(new FileChange(action, storage, target, folder, by, Blank((target as FileRecord)?.FileType)));

    /// <summary>A check of a change that gives the file a type: an upload, or a classification.</summary>
    private void CheckTyped(FileAction action, string storage, IStorageRecord? target, IFolderRecord? folder, string? by, string? fileType)
        => _rules.Check(new FileChange(action, storage, target, folder, by, Blank(fileType)));

    /// <summary>Points a file record at where its storage keeps it.</summary>
    private static void Place(FileRecord file, CatalogStorage storage, StorageEntry entry, DateTime now)
    {
        var database = storage.Provider is DatabaseStorageProvider;
        file.Storage = StoredName(storage.Name);
        file.ExternalId = entry.Id;
        file.Path = database ? null : entry.Path;
        // Outside the Database the content id isn't used, but the column always holds a key.
        file.StorageId = database ? new Key(entry.Id) : file.StorageId is { IsNull: false } kept ? kept : Key.NewKey();
        file.Size = entry.Size ?? file.Size;
        file.ETag = entry.ETag;
        file.Hash = entry.Hash is { } hash ? $"{hash.Algorithm}:{hash.Value}" : null;
        file.ExternalModifiedAt = entry.ModifiedAt;
        file.LastSeenAt = now;
    }

    /// <summary>The storage entry a record points at, for the provider's calls.</summary>
    private static StorageEntry EntryOf(IStorageRecord record)
    {
        var name = NameOf(record);
        var id = record.ExternalId ?? (record is FileRecord file ? file.StorageId.ToString() : record.Id.ToString());
        return new StorageEntry
        {
            Id = id,
            Path = record.Path ?? "/" + id,
            Name = name,
            IsFolder = record is FolderRecord,
            Size = (record as FileRecord)?.Size
        };
    }

    /// <summary>Deletes content written for a change that then failed; a failure here is only logged.</summary>
    private async Task Forget(CatalogStorage storage, StorageEntry entry)
    {
        try
        {
            await storage.Provider.DeleteAsync(entry, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't delete {EntryId} from {Storage} after a failed change; it's left there unrecorded.", entry.Id, Label(storage.Name));
        }
    }

    /// <summary>Makes a catalog-only change to a file or folder and records it; a change that returns null changes nothing. A classification passes its new file type (<c>retype</c>) for the check.</summary>
    private IStorageRecord Change(Key id, FileAction action, string? by, Func<IStorageRecord, (string Action, string? Detail)?> change, Retype? retype = null)
    {
        using var store = _open();
        var db = Records(store);
        IStorageRecord record = (IStorageRecord?)FindFile(db, id) ?? FindFolder(db, id) ?? throw NotFound(id);
        if (retype is { } to && record is FileRecord)
            CheckTyped(action, Normal(record.Storage), record, null, by, to.Type);
        else
            Check(action, Normal(record.Storage), record, null, by);
        if (change(record) is not { } happened)
            return record;
        record = record is FileRecord file ? db.Update(file) : db.Update((FolderRecord)record);
        Event(db, id, happened.Action, by, happened.Detail);
        return record;
    }

    /// <summary>A file event that starts workflows: written <see cref="FileEvent.Pending"/>, for the outbox.</summary>
    private static void Raise(IDataSource<IFileStorage, Key> db, Key id, string action, string? by, string? detail)
        => db.Insert(new FileEvent { FileId = id, Action = action, At = DateTime.UtcNow, By = by, Detail = detail, Pending = true });

    private static void Event(IDataSource<IFileStorage, Key> db, Key id, string action, string? by, string? detail)
        => db.Insert(new FileEvent { FileId = id, Action = action, At = DateTime.UtcNow, By = by, Detail = detail });

    /// <summary>The file, if the rules let it be seen (<see cref="IFileRules.Visible"/>); else as if it weren't there.</summary>
    private FileRecord? FindFile(IDataSource<IFileStorage, Key> db, Key id)
        => LoadFile(db, id) is { } file && Seen(file) ? file : null;

    /// <summary>The file, seen or not: for the catalog's own work (the event outbox).</summary>
    private static FileRecord? LoadFile(IDataSource<IFileStorage, Key> db, Key id)
        => db.Query<FileRecord>(q => q.FirstOrDefault(f => f.Id == id));

    private bool Seen(FileRecord file) => _rules.Visible(Normal(file.Storage)).Sees(Blank(file.FileType));

    /// <summary>Files the rules let be seen in a storage, in the query, so pages stay full.</summary>
    private IQueryable<FileRecord> SeenIn(IQueryable<FileRecord> q, string storage)
    {
        var seen = _rules.Visible(storage);
        if (seen.IsAll)
            return seen.Unclassified ? q : q.Where(f => f.FileType != null && f.FileType != "");
        var types = seen.Types.ToList();
        return seen.Unclassified
            ? q.Where(f => f.FileType == null || f.FileType == "" || types.Contains(f.FileType))
            : q.Where(f => f.FileType != null && types.Contains(f.FileType));
    }

    private static FolderRecord? FindFolder(IDataSource<IFileStorage, Key> db, Key id)
        => db.Query<FolderRecord>(q => q.FirstOrDefault(f => f.Id == id));

    private FileRecord RequireFile(IDataSource<IFileStorage, Key> db, Key id)
        => FindFile(db, id) ?? throw NotFound(id);

    private static FolderRecord RequireFolderIn(IDataSource<IFileStorage, Key> db, Key id, string storage)
    {
        var folder = FindFolder(db, id) ?? throw NotFound(id);
        if (!string.Equals(Normal(folder.Storage), storage, StringComparison.OrdinalIgnoreCase))
            throw new FileStorageException($"The folder {folder.Name} is in {Label(Normal(folder.Storage))}, not {Label(storage)}.");
        return folder;
    }

    private static bool HasChildren(IDataSource<IFileStorage, Key> db, Key id)
        => db.Query<FileRecord>(q => q.FirstOrDefault(f => f.ParentFolderId == id)) != null
           || db.Query<FolderRecord>(q => q.FirstOrDefault(f => f.ParentFolderId == id)) != null;

    /// <summary>Whether <paramref name="folder"/> is the folder with <paramref name="ancestor"/>'s id or inside it.</summary>
    private static bool IsWithin(IDataSource<IFileStorage, Key> db, FolderRecord folder, Key ancestor)
    {
        for (var current = folder; current != null;)
        {
            if (current.Id == ancestor)
                return true;
            current = current.ParentFolderId is { } parent ? FindFolder(db, parent) : null;
        }
        return false;
    }

    private static IQueryable<FolderRecord> Folders(IQueryable<FolderRecord> q, string storage, Key? folderId, bool includeDeleted)
    {
        q = storage.Length == 0 ? q.Where(f => f.Storage == null || f.Storage == "") : q.Where(f => f.Storage == storage);
        q = folderId is { } id ? q.Where(f => f.ParentFolderId == id) : q.Where(f => f.ParentFolderId == null);
        return includeDeleted ? q : q.Where(f => f.DeletedAt == null);
    }

    private static IQueryable<FileRecord> Files(IQueryable<FileRecord> q, string storage, Key? folderId, bool includeDeleted)
    {
        q = storage.Length == 0 ? q.Where(f => f.Storage == null || f.Storage == "") : q.Where(f => f.Storage == storage);
        q = folderId is { } id ? q.Where(f => f.ParentFolderId == id) : q.Where(f => f.ParentFolderId == null);
        return includeDeleted ? q : q.Where(f => f.DeletedAt == null);
    }

    private static List<FileLink> LinksOf(IDataSource<IFileStorage, Key> db, Key fileId)
        => [.. db.Query<FileLink>(q => q.Where(l => l.FileId == fileId).ToList()).Select(Normalized)];

    /// <summary>A link with an empty property where its store kept null.</summary>
    private static FileLink Normalized(FileLink link)
    {
        link.Property ??= "";
        return link;
    }

    /// <summary>Whether the link is to that record through that property; a null property (as some stores keep an empty one) is none.</summary>
    private static bool Same(FileLink link, string type, string key, string property)
        => link.RecordType == type && link.RecordKey == key && (link.Property ?? "") == property;

    private static string NameOf(IStorageRecord record) => record switch
    {
        FileRecord file => file.FileName,
        FolderRecord folder => folder.Name,
        _ => record.Id.ToString()
    };

    private static string Where(FolderRecord? folder, string name) => folder is null ? name : $"{folder.Name}/{name}";

    private static string Describe(string type, string key, string property)
        => property.Length == 0 ? $"{type} {key}" : $"{type} {key} ({property})";

    private static string CheckName(string name)
    {
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0)
            throw new FileStorageException("A name can't be empty.");
        if (trimmed.Length > MaxNameLength)
            throw new FileStorageException($"A name can be at most {MaxNameLength} characters.");
        if (trimmed is "." or ".." || trimmed.IndexOfAny(['/', '\\']) >= 0 || trimmed.Any(char.IsControl))
            throw new FileStorageException($"'{trimmed}' isn't a name a file or folder can have: no slashes, control characters, '.' or '..'.");
        return trimmed;
    }

    private static (string Type, string Key, string Property) CheckLink(string recordType, string recordKey, string? property)
    {
        var type = recordType?.Trim() ?? "";
        var key = recordKey?.Trim() ?? "";
        var prop = property?.Trim() ?? "";
        if (type.Length == 0 || key.Length == 0)
            throw new FileStorageException("A link needs the record's type and key.");
        if (type.Length > FileLink.RecordTypeLength || key.Length > FileLink.RecordKeyLength || prop.Length > FileLink.PropertyLength)
            throw new FileStorageException($"A link's record type and key are at most {FileLink.RecordTypeLength} characters, and its property {FileLink.PropertyLength}.");
        return (type, key, prop);
    }

    /// <summary>A classification's new file type, for <see cref="Change"/>.</summary>
    private readonly record struct Retype(string? Type);

    private static FileStorageException NotFound(Key id) => new($"There's no file or folder {id} in the catalog.");
    #endregion
}
