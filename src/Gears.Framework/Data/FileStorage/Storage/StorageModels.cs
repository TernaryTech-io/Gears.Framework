namespace Gears.Data;

/// <summary>
/// What an <see cref="IStorageProvider"/> can do beyond reading, writing, listing and deleting.
/// A member whose capability is missing throws <see cref="StorageNotSupportedException"/>.
/// </summary>
[Flags]
public enum StorageCapabilities
{
    /// <summary>Only the basic operations.</summary>
    None = 0,

    /// <summary>The storage has its own folder tree (<see cref="IStorageProvider.CreateFolderAsync"/>, listing a folder).</summary>
    Folders = 1,

    /// <summary>An entry can be renamed in place (<see cref="IStorageProvider.MoveAsync"/> with a new name).</summary>
    Rename = 2,

    /// <summary>The storage moves an entry between its folders itself, without copying the content through the caller.</summary>
    ServerMove = 4,

    /// <summary>The storage copies an entry itself, without streaming the content through the caller.</summary>
    ServerCopy = 8,

    /// <summary>The storage keeps earlier versions of a file.</summary>
    Versions = 16,

    /// <summary>The storage has a change feed (<see cref="IStorageProvider.ChangesAsync"/>).</summary>
    Changes = 32,

    /// <summary>Entries carry the storage's own metadata in <see cref="StorageEntry.Properties"/>.</summary>
    ProviderMetadata = 64,

    /// <summary>The storage can hand out addresses that read or write an entry directly (presigned URLs).</summary>
    DirectUrls = 128,

    /// <summary>Large writes are sent in parts the storage puts together, and can be resumed: the provider is an <see cref="IStorageUploads"/>.</summary>
    Multipart = 256,

    /// <summary>The storage can lock entries itself (S3 Object Lock, retention labels).</summary>
    NativeHold = 512,

    /// <summary><see cref="IStorageProvider.OpenReadAsync"/> can read a byte range without reading what's before it.</summary>
    RangeReads = 1024
}

/// <summary>A hash of an entry's content: the algorithm's name (<see cref="Sha256"/>, <c>md5</c>, a provider's own) and its value as the provider gives it.</summary>
/// <param name="Algorithm">The algorithm, in lower case.</param>
/// <param name="Value">The hash; lowercase hex for <see cref="Sha256"/>.</param>
public sealed record StorageHash(string Algorithm, string Value)
{
    /// <summary>The name of SHA-256, the hash Gears.Data computes itself.</summary>
    public const string Sha256 = "sha256";
}

/// <summary>A file or folder in an <see cref="IStorageProvider"/>.</summary>
public sealed record StorageEntry
{
    private static readonly IReadOnlyDictionary<string, string> NoProperties = new Dictionary<string, string>();

    /// <summary>The provider's identity for the entry: what <see cref="IStorageProvider.GetAsync"/> takes. A path for path-like storages, an id for the others.</summary>
    public required string Id { get; init; }

    /// <summary>Where the entry is, from the storage's root: <c>/</c>-separated, starting with <c>/</c>.</summary>
    public required string Path { get; init; }

    /// <summary>The entry's name: the last part of <see cref="Path"/>.</summary>
    public required string Name { get; init; }

    /// <summary>Whether the entry is a folder.</summary>
    public bool IsFolder { get; init; }

    /// <summary>The content's length in bytes; null for folders and when the storage doesn't say.</summary>
    public long? Size { get; init; }

    /// <summary>The content's MIME type, when the storage keeps one.</summary>
    public string? ContentType { get; init; }

    /// <summary>When the entry was made (UTC), when the storage says.</summary>
    public DateTime? CreatedAt { get; init; }

    /// <summary>When the entry's content last changed (UTC), when the storage says.</summary>
    public DateTime? ModifiedAt { get; init; }

    /// <summary>Who made the entry, as the storage names them.</summary>
    public string? CreatedBy { get; init; }

    /// <summary>Who last changed the entry, as the storage names them.</summary>
    public string? ModifiedBy { get; init; }

    /// <summary>A value that changes whenever the content does (an ETag, a version, a hash); compared, never parsed.</summary>
    public string? ETag { get; init; }

    /// <summary>A hash of the content, when the storage has one.</summary>
    public StorageHash? Hash { get; init; }

    /// <summary>The storage's own metadata (SharePoint columns, S3 object metadata, file attributes), as text.</summary>
    public IReadOnlyDictionary<string, string> Properties { get; init; } = NoProperties;
}

/// <summary>One page of a listing.</summary>
/// <param name="Entries">The page's entries.</param>
/// <param name="Cursor">What to pass for the next page; null on the last page.</param>
public sealed record StoragePage(IReadOnlyList<StorageEntry> Entries, string? Cursor);

/// <summary>How <see cref="IStorageProvider.WriteAsync"/> writes.</summary>
public sealed record StorageWriteOptions
{
    /// <summary>The content's MIME type, for storages that keep one.</summary>
    public string? ContentType { get; init; }

    /// <summary>The content's length, when it's known: storages that need it up front use it, and a write whose length differs is refused.</summary>
    public long? Length { get; init; }

    /// <summary>Whether to replace an entry of the same name in the folder; otherwise such a write is refused.</summary>
    public bool Overwrite { get; init; }

    /// <summary>The storage's own metadata to set, for storages with <see cref="StorageCapabilities.ProviderMetadata"/>.</summary>
    public IReadOnlyDictionary<string, string>? Properties { get; init; }
}

/// <summary>A part of an entry's content: from <see cref="Offset"/>, <see cref="Length"/> bytes (or to the end).</summary>
public readonly record struct ByteRange
{
    /// <summary>A range.</summary>
    /// <param name="offset">Where it starts; not negative.</param>
    /// <param name="length">How many bytes; null for the rest. Not negative.</param>
    /// <exception cref="ArgumentOutOfRangeException">A negative offset or length.</exception>
    public ByteRange(long offset, long? length = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        if (length is { } value)
            ArgumentOutOfRangeException.ThrowIfNegative(value, nameof(length));
        Offset = offset;
        Length = length;
    }

    /// <summary>Where the range starts.</summary>
    public long Offset { get; }

    /// <summary>How many bytes it holds; null for the rest of the content.</summary>
    public long? Length { get; }
}

/// <summary>What a change to an entry was.</summary>
public enum StorageChangeKind
{
    /// <summary>The entry is new.</summary>
    Added,

    /// <summary>The entry's content or details changed.</summary>
    Changed,

    /// <summary>The entry is gone.</summary>
    Removed
}

/// <summary>One change from a storage's change feed.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Id">The entry's <see cref="StorageEntry.Id"/>.</param>
/// <param name="Entry">The entry as it is now; null when it was removed.</param>
public sealed record StorageChange(StorageChangeKind Kind, string Id, StorageEntry? Entry);

/// <summary>Changes since a token, and the token to ask with next time.</summary>
/// <param name="Changes">The changes, oldest first.</param>
/// <param name="Token">What to pass next time.</param>
/// <param name="HasMore">Whether there are more changes to fetch now, with <paramref name="Token"/>.</param>
public sealed record StorageChangeSet(IReadOnlyList<StorageChange> Changes, string Token, bool HasMore);
