namespace Gears.Data;

/// <summary>A storage the catalog knows by name.</summary>
/// <param name="Name">Its name, as <see cref="IStorageRecord.Storage"/> holds it; empty for the Database.</param>
/// <param name="Provider">Where its content is.</param>
public sealed record CatalogStorage(string Name, IStorageProvider Provider)
{
    /// <summary>
    /// Whether it's read-only for the catalog, whatever the provider could do. The rules refuse
    /// what would write to it (<see cref="FileRules.ReadOnly"/>); this tells the catalog itself, so a
    /// move to another storage (<see cref="IFileCatalog.TransferAsync"/>) leaves the original there.
    /// </summary>
    public bool ReadOnly { get; init; }
}

/// <summary>What <see cref="IFileCatalog.VerifyAsync"/> found.</summary>
/// <param name="File">The file.</param>
/// <param name="Matches">Whether the content's hash is the one the catalog has; true when the catalog had none (it has now).</param>
/// <param name="Expected">The SHA-256 the catalog had, as hex; null when it had none.</param>
/// <param name="Actual">The SHA-256 of the content read, as hex.</param>
/// <param name="Length">How many bytes were read.</param>
public sealed record FileVerification(FileRecord File, bool Matches, string? Expected, string Actual, long Length);

/// <summary>A file to upload through the catalog.</summary>
public sealed record FileUpload
{
    /// <summary>The storage to write it to; null or empty for the Database.</summary>
    public string? Storage { get; init; }

    /// <summary>The folder (a <see cref="FolderRecord"/> in that storage) to put it in; null for the top.</summary>
    public Key? FolderId { get; init; }

    /// <summary>Its name, with its extension.</summary>
    public required string FileName { get; init; }

    /// <summary>The content, read once from where it is.</summary>
    public required Stream Content { get; init; }

    /// <summary>Its MIME type; null to take it from the extension.</summary>
    public string? MimeType { get; init; }

    /// <summary>Its length, when known: a write of another length is refused.</summary>
    public long? Length { get; init; }

    /// <summary>Its tags.</summary>
    public IEnumerable<string>? Tags { get; init; }

    /// <summary>Its metadata.</summary>
    public IReadOnlyDictionary<string, string>? Metadata { get; init; }

    /// <summary>Its file type's name; null for unclassified.</summary>
    public string? FileType { get; init; }

    /// <summary>Who's uploading it: an id the caller chooses.</summary>
    public string? By { get; init; }
}

/// <summary>A file to upload in parts through the catalog (an upload session).</summary>
public sealed record UploadStart
{
    /// <summary>The storage to write it to; null or empty for the Database.</summary>
    public string? Storage { get; init; }

    /// <summary>The folder to put it in; null for the top.</summary>
    public Key? FolderId { get; init; }

    /// <summary>Its name, with its extension.</summary>
    public required string FileName { get; init; }

    /// <summary>Its whole length, in bytes.</summary>
    public required long Length { get; init; }

    /// <summary>Its SHA-256 as hex, when the sender knows it: checked when the upload finishes.</summary>
    public string? Sha256 { get; init; }

    /// <summary>Its MIME type; null to take it from the extension.</summary>
    public string? MimeType { get; init; }

    /// <summary>Its tags.</summary>
    public IEnumerable<string>? Tags { get; init; }

    /// <summary>Its metadata.</summary>
    public IReadOnlyDictionary<string, string>? Metadata { get; init; }

    /// <summary>Its file type's name; null for unclassified.</summary>
    public string? FileType { get; init; }

    /// <summary>Who's uploading it.</summary>
    public string? By { get; init; }
}

/// <summary>A folder or file in a listing; exactly one of the two is set.</summary>
/// <param name="Folder">The folder.</param>
/// <param name="File">The file.</param>
public sealed record CatalogItem(FolderRecord? Folder, FileRecord? File)
{
    /// <summary>The item's id.</summary>
    public Key Id => Folder?.Id ?? File!.Id;

    /// <summary>The item's name.</summary>
    public string Name => Folder?.Name ?? File!.FileName;
}

/// <summary>One page of a folder's listing: its folders first, then its files, each by name.</summary>
/// <param name="Items">The page's folders and files.</param>
/// <param name="Cursor">What to pass for the next page; null on the last page.</param>
public sealed record CatalogPage(IReadOnlyList<CatalogItem> Items, string? Cursor);

/// <summary>A file's content, opened through the catalog. The caller disposes <see cref="Content"/>.</summary>
/// <param name="File">The file.</param>
/// <param name="Content">Its content, or the range asked for.</param>
public sealed record FileContent(FileRecord File, Stream Content);

/// <summary>What <see cref="IFileCatalog.ScanAsync"/> looks at.</summary>
public sealed record ScanOptions
{
    /// <summary>The folder to scan (its <see cref="StorageEntry.Id"/>); null for the whole storage. It must be in the catalog already.</summary>
    public string? Folder { get; init; }

    /// <summary>Whether to go into subfolders.</summary>
    public bool Recursive { get; init; } = true;

    /// <summary>
    /// Which entries to take in; all when null. A folder left out leaves out everything in it.
    /// Only new and changed entries are filtered: an entry the storage no longer has is Missing,
    /// whatever the filter says.
    /// </summary>
    public Func<StorageEntry, bool>? Include { get; init; }

    /// <summary>Who's scanning, for the events: an id the caller chooses.</summary>
    public string? By { get; init; }

    /// <summary>
    /// Only compares: nothing is recorded (no folders, no events, no scan state), so what it
    /// returns is what a scan would find now. The folders' counts are what a scan would record.
    /// </summary>
    public bool Preview { get; init; }
}

/// <summary>
/// What a scan found. Folders were recorded by the scan itself (new ones, Missing ones, and ones
/// found again); <see cref="Files"/> are for <see cref="IFileCatalog.RecordAsync"/>, in the order
/// found, so each can be looked at first (its properties read) and recorded on its own.
/// </summary>
/// <param name="Storage">The storage's name.</param>
/// <param name="Files">The files that are new (or were Missing), changed, or gone.</param>
/// <param name="Seen">How many files and folders the storage has where it was scanned.</param>
/// <param name="FoldersAdded">How many folders were new, or found again.</param>
/// <param name="FoldersRemoved">How many folders are now Missing.</param>
/// <param name="StartedAt">When the scan started (UTC).</param>
/// <param name="FinishedAt">When it finished (UTC).</param>
public sealed record ScanResult(string Storage, IReadOnlyList<StorageChange> Files, int Seen, int FoldersAdded, int FoldersRemoved,
    DateTime StartedAt, DateTime FinishedAt)
{
    /// <summary>How many files are new, or were Missing.</summary>
    public int Added => Files.Count(f => f.Kind == StorageChangeKind.Added);

    /// <summary>How many files changed.</summary>
    public int Changed => Files.Count(f => f.Kind == StorageChangeKind.Changed);

    /// <summary>How many files are gone.</summary>
    public int Removed => Files.Count(f => f.Kind == StorageChangeKind.Removed);
}

/// <summary>An event waiting in the outbox, with its file as it is now.</summary>
/// <param name="Event">The event.</param>
/// <param name="File">Its file; null when it's been purged since.</param>
public sealed record PendingFileEvent(FileEvent Event, FileRecord? File);

/// <summary>What was read from a scanned file before it's recorded (by reading its content).</summary>
public sealed record ScanDetails
{
    /// <summary>
    /// The file's own properties (its EXIF, PDF or Office details), kept as <see cref="FileCatalog.SourcePrefix"/>
    /// metadata beside the storage's; a key without the prefix gets it.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Source { get; init; }

    /// <summary>A hash of its content, when the storage gave none.</summary>
    public StorageHash? Hash { get; init; }

    /// <summary>Its MIME type, when it was worked out from the content.</summary>
    public string? MimeType { get; init; }
}

/// <summary>
/// The file catalog: every file and folder in every storage the environment uses, kept as
/// <see cref="FileRecord"/>s and <see cref="FolderRecord"/>s in its file store, with their links
/// (<see cref="FileLink"/>) and history (<see cref="FileEvent"/>). Content goes to and comes from
/// each file's storage (an <see cref="IStorageProvider"/>).
/// </summary>
/// <remarks>
/// <para>
/// A file's catalog id is its identity: renaming or moving it keeps it, so its links and
/// metadata follow it. Every change is checked by the catalog's <see cref="IFileRules"/> first,
/// and refused with <see cref="FileRuleException"/>.
/// </para>
/// <para>
/// In a storage with folders of its own (<see cref="StorageCapabilities.Folders"/>), the catalog's
/// folders mirror the storage's. In one without (the Database), the folders are the catalog's
/// only, and names needn't be unique in a folder.
/// </para>
/// </remarks>
public interface IFileCatalog
{
    /// <summary>The storages the catalog knows, by name.</summary>
    IReadOnlyCollection<CatalogStorage> Storages { get; }

    /// <summary>
    /// Whether the catalog's rules would allow a change, without making it: for a file explorer
    /// to show what can be done (rename, move, delete, a new folder in a read-only storage).
    /// </summary>
    bool Allows(FileChange change) => true;

    /// <summary>One page of a folder's folders and files.</summary>
    /// <param name="storage">The storage; null or empty for the Database.</param>
    /// <param name="folderId">The folder; null for the top.</param>
    /// <param name="includeDeleted">Whether to list deleted (hidden) ones too.</param>
    /// <param name="cursor">The previous page's cursor; null for the first.</param>
    /// <param name="pageSize">How many at most, 1 to <see cref="IStorageProvider.MaxPageSize"/>.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<CatalogPage> ListAsync(string? storage, Key? folderId, bool includeDeleted = false, string? cursor = null,
        int pageSize = IStorageProvider.DefaultPageSize, CancellationToken token = default);

    /// <summary>The file with the id, or null.</summary>
    Task<FileRecord?> GetFileAsync(Key id, CancellationToken token = default);

    /// <summary>The folder with the id, or null.</summary>
    Task<FolderRecord?> GetFolderAsync(Key id, CancellationToken token = default);

    /// <summary>Writes the content to its storage and records the file.</summary>
    /// <returns>The new file.</returns>
    Task<FileRecord> UploadAsync(FileUpload upload, CancellationToken token = default);

    /// <summary>Opens the file's content, or a range of it. A whole read is recorded as downloaded.</summary>
    /// <param name="id">The file.</param>
    /// <param name="range">The part to read; null for all of it.</param>
    /// <param name="by">Who's reading it.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<FileContent> OpenAsync(Key id, ByteRange? range = null, string? by = null, CancellationToken token = default);

    /// <summary>Replaces the file's content, keeping its id, name, folder, links and details.</summary>
    Task<FileRecord> ReplaceContentAsync(Key id, Stream content, string? by = null, CancellationToken token = default);

    /// <summary>Makes a folder.</summary>
    /// <param name="storage">The storage; null or empty for the Database.</param>
    /// <param name="parentId">The folder to make it in; null for the top.</param>
    /// <param name="name">Its name.</param>
    /// <param name="by">Who's making it.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<FolderRecord> CreateFolderAsync(string? storage, Key? parentId, string name, string? by = null, CancellationToken token = default);

    /// <summary>Renames a file or folder.</summary>
    Task<IStorageRecord> RenameAsync(Key id, string name, string? by = null, CancellationToken token = default);

    /// <summary>Moves a file or folder to another folder in the same storage (null for the top).</summary>
    Task<IStorageRecord> MoveAsync(Key id, Key? folderId, string? by = null, CancellationToken token = default);

    /// <summary>
    /// Copies a file into a folder of a storage, its own or another, as a new file with an id of
    /// its own. It keeps the file type, the tags and the metadata (not <see cref="FileCatalog.SourcePrefix"/>
    /// metadata, which is the original storage's); it isn't linked to anything. The content is
    /// streamed from one storage into the other (or copied by the storage, inside one that can),
    /// and its SHA-256 checked on the way.
    /// </summary>
    /// <param name="id">The file.</param>
    /// <param name="storage">The storage to copy it to; null or empty for the Database.</param>
    /// <param name="folderId">The folder of that storage; null for its top.</param>
    /// <param name="name">The copy's name; null for the original's.</param>
    /// <param name="by">Who's copying it.</param>
    /// <param name="token">A token to cancel the call; a cancelled copy leaves nothing behind.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="FileStorageException">The content changed on the way (its hash doesn't match), or the storage refused it.</exception>
    Task<FileRecord> CopyAsync(Key id, string? storage, Key? folderId, string? name = null, string? by = null, CancellationToken token = default)
        => throw new NotSupportedException("This catalog doesn't copy files.");

    /// <summary>
    /// Moves a file into a folder of another storage, keeping its id, links and details. The
    /// content is written to the new storage and its SHA-256 checked, then the file is recorded
    /// there, then the original is deleted. When that delete fails, the move still stands: it's
    /// retried by <see cref="CleanUpAsync"/>, and when it never succeeds the file gets a
    /// <see cref="FileEventActions.LeftBehind"/> event. A read-only storage's original is left at
    /// once. A failure before the file is recorded there removes what was written, and the file
    /// stays where it was. Into its own storage, it's <see cref="MoveAsync"/>.
    /// </summary>
    /// <param name="id">The file.</param>
    /// <param name="storage">The storage to move it to; null or empty for the Database.</param>
    /// <param name="folderId">The folder of that storage; null for its top.</param>
    /// <param name="by">Who's moving it.</param>
    /// <param name="token">A token to cancel the call.</param>
    /// <returns>The file where it is now.</returns>
    Task<FileRecord> TransferAsync(Key id, string? storage, Key? folderId, string? by = null, CancellationToken token = default)
        => throw new NotSupportedException("This catalog doesn't move files between storages.");

    /// <summary>
    /// Reads a file's content whole and compares its SHA-256 with the one the catalog has. A
    /// mismatch is a <see cref="FileEventActions.VerifyFailed"/> event; a match, or a file that had
    /// no hash (which then gets this one), is <see cref="FileEventActions.Verified"/>.
    /// </summary>
    Task<FileVerification> VerifyAsync(Key id, string? by = null, CancellationToken token = default)
        => throw new NotSupportedException("This catalog doesn't verify files.");

    /// <summary>
    /// Retries deleting what moves to other storages left behind (<see cref="StorageCleanup"/>),
    /// those that are due, and returns how many it deleted. One that fails its last try gets a
    /// <see cref="FileEventActions.LeftBehind"/> event on its file, and isn't tried again.
    /// </summary>
    Task<int> CleanUpAsync(CancellationToken token = default) => Task.FromResult(0);

    /// <summary>
    /// How many of what moves left behind are due to be tried again (<see cref="CleanUpAsync"/>),
    /// in any storage: so a host can tell whether to open the storages at all. A storage the catalog
    /// doesn't have is skipped by <see cref="CleanUpAsync"/>, neither tried nor counted as a try.
    /// </summary>
    Task<int> CleanupsDueAsync(CancellationToken token = default) => Task.FromResult(0);

    /// <summary>Deletes (hides) a file or folder in the catalog; its content stays until it's purged. Deleting what's deleted changes nothing.</summary>
    Task<IStorageRecord> DeleteAsync(Key id, string? by = null, CancellationToken token = default);

    /// <summary>Restores a deleted file or folder.</summary>
    Task<IStorageRecord> RestoreAsync(Key id, string? by = null, CancellationToken token = default);

    /// <summary>Removes a file (its content and links) or an empty folder for good. Its events are kept.</summary>
    Task PurgeAsync(Key id, string? by = null, CancellationToken token = default);

    /// <summary>Replaces a file's or folder's tags.</summary>
    Task<IStorageRecord> SetTagsAsync(Key id, IEnumerable<string> tags, string? by = null, CancellationToken token = default);

    /// <summary>Changes a file's or folder's metadata: each value is set, or removed when it's null.</summary>
    Task<IStorageRecord> SetMetadataAsync(Key id, IReadOnlyDictionary<string, string?> changes, string? by = null, CancellationToken token = default);

    /// <summary>Sets a file's file type; null makes it unclassified.</summary>
    Task<FileRecord> SetFileTypeAsync(Key id, string? fileType, string? by = null, CancellationToken token = default);

    /// <summary>
    /// Links a file to a record, marking it <see cref="StorageStatus.Attached"/>. Linking what's
    /// linked returns the link there is.
    /// </summary>
    /// <param name="fileId">The file.</param>
    /// <param name="recordType">The record's type (a model's name).</param>
    /// <param name="recordKey">The record's key, as text.</param>
    /// <param name="property">The File or Files property it's linked through; null for none.</param>
    /// <param name="by">Who's linking it.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<FileLink> LinkAsync(Key fileId, string recordType, string recordKey, string? property = null, string? by = null, CancellationToken token = default);

    /// <summary>
    /// Removes a file's link to a record. When it was the file's last link, the file becomes
    /// <see cref="StorageStatus.Orphaned"/>. Returns false when there was no such link.
    /// </summary>
    Task<bool> UnlinkAsync(Key fileId, string recordType, string recordKey, string? property = null, string? by = null, CancellationToken token = default);

    /// <summary>A file's links.</summary>
    Task<IReadOnlyList<FileLink>> LinksOfFileAsync(Key fileId, CancellationToken token = default);

    /// <summary>A record's links, any property's.</summary>
    Task<IReadOnlyList<FileLink>> LinksOfRecordAsync(string recordType, string recordKey, CancellationToken token = default);

    /// <summary>A file's or folder's events, oldest first.</summary>
    Task<IReadOnlyList<FileEvent>> EventsAsync(Key id, CancellationToken token = default);

    /// <summary>
    /// Starts an upload in parts (for storages with <see cref="StorageCapabilities.Multipart"/>):
    /// the parts are sent with <see cref="SendPartAsync"/>, in order, and the file is made by
    /// <see cref="FinishUploadAsync"/>. A session nothing arrives for expires.
    /// </summary>
    Task<UploadSession> StartUploadAsync(UploadStart start, CancellationToken token = default);

    /// <summary>
    /// Sends a part, starting at <paramref name="offset"/>: at most what's been received, so a part
    /// sent again after its answer was lost is harmless. Ask with <see cref="GetUploadAsync"/>
    /// where to carry on from after a break.
    /// </summary>
    /// <returns>The session, with what's been received now.</returns>
    /// <exception cref="FileStorageException">The session's gone or expired, the part would leave a gap, it's smaller than the storage takes (<see cref="UploadSession.MinimumPartSize"/>) and isn't the last, or more than the file's length arrived (the session is then given up).</exception>
    Task<UploadSession> SendPartAsync(Key sessionId, long offset, Stream part, CancellationToken token = default);

    /// <summary>The session, or null when it's finished, cancelled or gone.</summary>
    Task<UploadSession?> GetUploadAsync(Key sessionId, CancellationToken token = default);

    /// <summary>
    /// Finishes the upload: every byte must have arrived, and the hash it was started with must
    /// match (if not, it's given up and nothing is kept). The file is recorded like an upload.
    /// </summary>
    Task<FileRecord> FinishUploadAsync(Key sessionId, CancellationToken token = default);

    /// <summary>Gives up an upload and what it received. Cancelling one that's gone succeeds.</summary>
    Task CancelUploadAsync(Key sessionId, CancellationToken token = default);

    /// <summary>Gives up every session that has expired, and returns how many.</summary>
    Task<int> ExpireUploadsAsync(CancellationToken token = default);

    /// <summary>
    /// Scans a connected storage: walks it, compares what's there with the catalog, records the
    /// folders' changes, and returns the files' changes for <see cref="RecordAsync"/>. Its state
    /// (<see cref="StorageScan"/>) is kept, with the error when it fails.
    /// </summary>
    /// <remarks>
    /// What's gone is only worked out once the whole walk is done: a walk that fails part way
    /// marks nothing Missing. Rules aren't checked: a scan records what the storage has, read-only
    /// or not.
    /// </remarks>
    /// <param name="storage">The storage's name; the Database can't be scanned (it's the catalog's own).</param>
    /// <param name="options">Where to scan, and what to take in.</param>
    /// <param name="token">A token to cancel the scan.</param>
    /// <exception cref="StorageNotSupportedException">The storage is the Database.</exception>
    Task<ScanResult> ScanAsync(string storage, ScanOptions? options = null, CancellationToken token = default);

    /// <summary>
    /// Records one file change a scan found. A new file is recorded in its folder (which the scan
    /// recorded first), with the storage's properties as <see cref="FileCatalog.SourcePrefix"/> metadata;
    /// a changed one is updated, and its source metadata replaced; a gone one is marked
    /// <see cref="StorageStatus.Missing"/>. A Missing file that's there again comes back. Recording
    /// the same change twice changes nothing more, so a retried step is harmless.
    /// </summary>
    /// <param name="storage">The storage's name.</param>
    /// <param name="change">The change, from <see cref="ScanResult.Files"/>.</param>
    /// <param name="details">What was read from the file, if anything.</param>
    /// <param name="by">Who's recording it.</param>
    /// <param name="token">A token to cancel the call.</param>
    /// <returns>The file as it's recorded now; null for a gone file the catalog never had.</returns>
    Task<FileRecord?> RecordAsync(string storage, StorageChange change, ScanDetails? details = null, string? by = null, CancellationToken token = default);

    /// <summary>The storage's last scan, or null when it's never been scanned.</summary>
    Task<StorageScan?> ScanStateAsync(string storage, CancellationToken token = default);

    /// <summary>
    /// The outbox: the oldest events still <see cref="FileEvent.Pending"/>, each with its file as
    /// it is now (null once it's purged). Whoever starts workflows from them marks them raised.
    /// </summary>
    /// <param name="max">How many at most.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<IReadOnlyList<PendingFileEvent>> PendingEventsAsync(int max = 100, CancellationToken token = default);

    /// <summary>Marks events raised: they're no longer <see cref="FileEvent.Pending"/>. Ones already raised are left alone.</summary>
    Task MarkRaisedAsync(IEnumerable<Key> eventIds, CancellationToken token = default);
}
