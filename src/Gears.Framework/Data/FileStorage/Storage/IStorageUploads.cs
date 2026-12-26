namespace Gears.Data;

/// <summary>An upload in parts, as a storage keeps it.</summary>
/// <param name="Id">The storage's id for the upload: what the other calls take. It names everything the storage needs to carry on.</param>
/// <param name="Received">How many bytes it has received, from the start.</param>
public sealed record StorageUpload(string Id, long Received);

/// <summary>
/// Uploads in parts that can be resumed, for storages with
/// <see cref="StorageCapabilities.Multipart"/>. An upload starts with the folder and name, takes
/// its parts in order (a part may start before what's been received, which is skipped; it may
/// not leave a gap), and is completed or aborted.
/// </summary>
/// <remarks>
/// Until it's completed, an upload isn't an entry: listings don't show it. The caller keeps the
/// upload's id and what it's for (an upload session, in the catalog), and aborts the ones it
/// gives up on.
/// </remarks>
public interface IStorageUploads
{
    /// <summary>
    /// The smallest part the storage takes, but for the last (S3: 5 MB); 0 for any size. A part
    /// that's smaller and doesn't end the upload is refused.
    /// </summary>
    long MinimumPartSize { get; }

    /// <summary>Starts an upload.</summary>
    /// <param name="folder">The folder's id; null for the root.</param>
    /// <param name="name">The file's name.</param>
    /// <param name="length">The file's whole length, when known: what tells a storage with a <see cref="MinimumPartSize"/> which part is the last.</param>
    /// <param name="token">A token to cancel the call.</param>
    Task<StorageUpload> StartUploadAsync(string? folder, string name, long? length = null, CancellationToken token = default);

    /// <summary>Adds a part, starting at <paramref name="offset"/> (at most what's been received).</summary>
    /// <param name="uploadId">The upload.</param>
    /// <param name="offset">Where the part starts.</param>
    /// <param name="part">The part, read once.</param>
    /// <param name="token">A token to cancel the call.</param>
    /// <returns>The upload, with what it's received now.</returns>
    /// <exception cref="FileStorageException">The upload is gone, or the part would leave a gap.</exception>
    Task<StorageUpload> SendPartAsync(string uploadId, long offset, Stream part, CancellationToken token = default);

    /// <summary>How much the upload has received; null when it's gone.</summary>
    Task<StorageUpload?> GetUploadAsync(string uploadId, CancellationToken token = default);

    /// <summary>
    /// Completes the upload: it becomes the file. A hash that's given is checked, and on a
    /// mismatch nothing is kept: the upload is left as it was (to be aborted), or, where the
    /// storage can only hash what it has put together (S3), it's ended.
    /// </summary>
    /// <param name="uploadId">The upload.</param>
    /// <param name="options">How to write (overwriting, the content type); its length, when given, must be what was received.</param>
    /// <param name="sha256">The SHA-256 the content should have, as hex; null not to check.</param>
    /// <param name="token">A token to cancel the call.</param>
    /// <returns>The new entry.</returns>
    Task<StorageEntry> CompleteUploadAsync(string uploadId, StorageWriteOptions? options = null, string? sha256 = null, CancellationToken token = default);

    /// <summary>Gives the upload up and removes what it received. Aborting one that's gone succeeds.</summary>
    Task AbortUploadAsync(string uploadId, CancellationToken token = default);
}
