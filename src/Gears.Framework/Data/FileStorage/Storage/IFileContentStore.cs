namespace Gears.Data;

/// <summary>Content kept by a file store, without the <see cref="FileRecord"/> that describes it.</summary>
/// <param name="Id">The content's id: a <see cref="FileRecord.StorageId"/>.</param>
/// <param name="Length">Its length in bytes.</param>
/// <param name="Sha256">Its SHA-256 as lowercase hex, when the store kept one.</param>
/// <param name="StoredAt">When it was written (UTC), when the store says.</param>
/// <param name="ChunkSize">The size of its chunks, for chunked stores.</param>
/// <param name="ChunkCount">How many chunks it has, for chunked stores.</param>
/// <param name="Pending">Whether it's still being uploaded in parts; <paramref name="Length"/> is then what's been received.</param>
public sealed record StoredContent(Key Id, long Length, string? Sha256, DateTime? StoredAt, int? ChunkSize = null, long? ChunkCount = null, bool Pending = false);

/// <summary>One page of a file store's content.</summary>
/// <param name="Items">The page's content, in id order.</param>
/// <param name="Cursor">What to pass for the next page; null on the last page.</param>
public sealed record StoredContentPage(IReadOnlyList<StoredContent> Items, string? Cursor);

/// <summary>
/// A file store's content, apart from its file records: what <see cref="DatabaseStorageProvider"/>
/// reads and writes. Every provider's file store has one (<see cref="IFileStore.Content"/>).
/// </summary>
/// <remarks>
/// Writes save at once, as the rest of the file store does. A stream from
/// <see cref="OpenContent"/> reads through the file store it came from, so it must be read
/// before the store is disposed, and the store mustn't be used by anything else meanwhile.
/// </remarks>
public interface IFileContentStore
{
    /// <summary>Stores the stream, read once from where it is, as new content.</summary>
    /// <param name="content">The content.</param>
    /// <param name="name">A name for logs and stores that keep one.</param>
    /// <param name="token">A token to cancel the write; a cancelled write leaves nothing behind.</param>
    Task<StoredContent> WriteContentAsync(Stream content, string name, CancellationToken token = default);

    /// <summary>The content with the id, or null.</summary>
    /// <param name="id">The content's id.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<StoredContent?> FindContentAsync(Key id, CancellationToken token = default);

    /// <summary>One page of the store's finished content, in id order (pending content isn't listed).</summary>
    /// <param name="cursor">The previous page's cursor; null for the first.</param>
    /// <param name="pageSize">How many at most.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<StoredContentPage> ListContentAsync(string? cursor, int pageSize, CancellationToken token = default);

    /// <summary>
    /// A stream over the content, read from the store as it's read. Reading it all from the start
    /// checks the content's length, chunks and hash; a range doesn't check the hash.
    /// </summary>
    /// <param name="content">The content, from <see cref="FindContentAsync"/>.</param>
    /// <param name="offset">Where to start.</param>
    /// <param name="length">How many bytes; null for the rest. Cut at the end.</param>
    /// <exception cref="ArgumentOutOfRangeException">The offset is past the end.</exception>
    Stream OpenContent(StoredContent content, long offset = 0, long? length = null);

    /// <summary>Deletes the content. Returns false when there was none (which isn't an error).</summary>
    /// <param name="id">The content's id.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<bool> DeleteContentAsync(Key id, CancellationToken token = default);

    /// <summary>
    /// Starts content to be uploaded in parts: it's <see cref="StoredContent.Pending"/> and
    /// empty. Cancelling the upload is deleting it (<see cref="DeleteContentAsync"/>).
    /// </summary>
    /// <param name="name">A name for logs and stores that keep one.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<StoredContent> StartContentAsync(string name, CancellationToken token = default);

    /// <summary>
    /// Adds a part to pending content. The part starts at <paramref name="offset"/>, which is at
    /// most what's been received: bytes already received are skipped, so a part sent again
    /// (when its answer was lost) is harmless.
    /// </summary>
    /// <param name="id">The pending content.</param>
    /// <param name="offset">Where the part starts.</param>
    /// <param name="part">The part, read once.</param>
    /// <param name="token">A token to cancel the call; a cancelled part leaves what was received before it.</param>
    /// <returns>The content, with what's been received as its length.</returns>
    /// <exception cref="FileStorageException">The content isn't pending, or the part would leave a gap.</exception>
    Task<StoredContent> AppendContentAsync(Key id, long offset, Stream part, CancellationToken token = default);

    /// <summary>Finishes pending content: hashes it, checks the hash when one is expected, and lists it.</summary>
    /// <param name="id">The pending content.</param>
    /// <param name="sha256">The SHA-256 it should have, as hex; null not to check.</param>
    /// <param name="token">A token to cancel the call.</param>
    /// <exception cref="FileStorageException">The content isn't pending, or its hash isn't the one expected (it's left pending).</exception>
    Task<StoredContent> FinishContentAsync(Key id, string? sha256, CancellationToken token = default);
}
