namespace Gears.Data;

/// <summary>
/// An upload in parts through the file catalog: what the file will be, where it's going, the
/// storage's own upload (<see cref="IStorageUploads"/>), and how much has arrived. Kept in the
/// file store so it can be resumed later, and removed when it's finished, cancelled or expired.
/// </summary>
[DbTable(nameof(UploadSession), Schema = "storage")]
public class UploadSession : RecordBase, IFileStorage
{
    /// <summary>The storage it's going to; null for the Database.</summary>
    public string? Storage { get; set; }

    /// <summary>The folder it's going into; null for the top.</summary>
    public Key? FolderId { get; set; }

    /// <summary>The file's name.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>The file's MIME type.</summary>
    public string MimeType { get; set; } = string.Empty;

    /// <summary>The file's whole length.</summary>
    public long Length { get; set; }

    /// <summary>How many bytes have arrived, from the start.</summary>
    public long Received { get; set; }

    /// <summary>The SHA-256 the file should have, as hex, when the sender gave one.</summary>
    public string? Sha256 { get; set; }

    /// <summary>The smallest part the storage takes, but for the last (<see cref="IStorageUploads.MinimumPartSize"/>); 0 for any size.</summary>
    public long MinimumPartSize { get; set; }

    /// <summary>The storage's id for its upload (<see cref="StorageUpload.Id"/>).</summary>
    public string UploadId { get; set; } = string.Empty;

    /// <summary>When it was started (UTC).</summary>
    public DateTime StartedAt { get; set; }

    /// <summary>When it's given up unless a part arrives first (UTC); each part moves it on.</summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>Who's uploading it.</summary>
    public string? By { get; set; }

    /// <summary>The file's file type, when it has one.</summary>
    public string? FileType { get; set; }

    /// <summary>The file's tags.</summary>
    [DbHasConversion<string, StorageTagsConverter>]
    public StorageTags Tags { get; set; } = [];

    /// <summary>The file's metadata.</summary>
    [DbHasConversion<string, StorageMetadataConverter>]
    public StorageMetadata Metadata { get; set; } = [];
}
