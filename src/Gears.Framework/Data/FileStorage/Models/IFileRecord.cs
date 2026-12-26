using MimeTypes;
using Gears.Data.Conversion.Extensions;

namespace Gears.Data;

/// <summary>
/// A stored file: its name, MIME type and size, where its content lives, and what it shares with
/// folders (<see cref="IStorageRecord"/>: metadata, tags, status, who uploaded and deleted it, and
/// the folder it's in).
/// </summary>
public interface IFileRecord : IStorageRecord
{
    /// <summary>
    /// Where the content lives: a <see cref="StorageItem"/>'s id for chunked stores, or the
    /// store's native file id (e.g. LiteDB file storage). Set by the file store on upload.
    /// </summary>
    Key StorageId { get; set; }

    /// <summary>The file's name, including its extension.</summary>
    string FileName { get; set; }

    /// <summary>The file's content. Supplied for uploads, populated by downloads; never stored.</summary>
    Stream? Stream { get; set; }

    /// <summary>The file's MIME type.</summary>
    string MimeType { get; set; }

    /// <summary>The content's length in bytes.</summary>
    long Size { get; set; }

    /// <summary>A value from its storage that changes whenever the content does (<see cref="StorageEntry.ETag"/>).</summary>
    string? ETag { get; set; }

    /// <summary>A hash of the content, as <c>algorithm:value</c> (<c>sha256:…</c>), when there is one.</summary>
    string? Hash { get; set; }

    /// <summary>When its storage says the content last changed (UTC).</summary>
    DateTime? ExternalModifiedAt { get; set; }

    /// <summary>The name of its file type (the model describing it); <see langword="null"/> when it's unclassified.</summary>
    string? FileType { get; set; }
}

/// <summary>
/// A stored file's descriptor: name, MIME type, size and metadata, plus a pointer
/// (<see cref="StorageId"/>) to where its content lives in the file store. The content itself
/// travels in <see cref="Stream"/> and is never mapped.
/// </summary>
[DbTable(nameof(FileRecord), Schema = "storage")]
public class FileRecord : RecordBase, IFileRecord
{
    private IFolderRecord? _parentFolder;

    /// <inheritdoc/>
    public Key StorageId { get; set; } = null!;

    /// <inheritdoc/>
    public string FileName { get; set; } = string.Empty;

    /// <inheritdoc/>
    [DbIgnore]
    public Stream? Stream { get; set; }

    /// <inheritdoc/>
    public string MimeType { get; set; } = string.Empty;

    /// <inheritdoc/>
    public long Size { get; set; }

    /// <inheritdoc/>
    public string? ETag { get; set; }

    /// <inheritdoc/>
    public string? Hash { get; set; }

    /// <inheritdoc/>
    public DateTime? ExternalModifiedAt { get; set; }

    /// <inheritdoc/>
    public string? FileType { get; set; }

    /// <inheritdoc/>
    public string? Storage { get; set; }

    /// <inheritdoc/>
    public string? ExternalId { get; set; }

    /// <inheritdoc/>
    public string? Path { get; set; }

    /// <inheritdoc/>
    public DateTime? LastSeenAt { get; set; }

    /// <inheritdoc/>
    [DbHasConversion<string, StorageMetadataConverter>]
    public StorageMetadata Metadata { get; set; } = [];

    /// <inheritdoc/>
    public StorageStatus Status { get; set; }

    /// <summary>When the current content was uploaded (UTC); set by the file store on upload and on replacing the content.</summary>
    public DateTime? UploadedAt { get; set; }

    /// <summary>Who uploaded the current content: an id the caller chooses (Gears.Data has no users of its own).</summary>
    public string? UploadedBy { get; set; }

    /// <inheritdoc/>
    public DateTime? DeletedAt { get; set; }

    /// <inheritdoc/>
    public string? DeletedBy { get; set; }

    /// <inheritdoc/>
    [DbHasConversion<string, StorageTagsConverter>]
    public StorageTags Tags { get; set; } = [];

    /// <inheritdoc/>
    [DbIgnore]
    public bool IsDeleted => Status.HasFlag(StorageStatus.Deleted);

    /// <inheritdoc/>
    public Key? ParentFolderId { get; set; }

    /// <inheritdoc/>
    [DbIgnore]
    public IFolderRecord? ParentFolder
    {
        get => _parentFolder;
        set
        {
            _parentFolder = value;
            ParentFolderId = value?.Id;
        }
    }

    /// <summary>Adds an entry linking the file to <paramref name="record"/> (its id → its type name).</summary>
    /// <returns>This record, for chaining.</returns>
    public FileRecord AddMetaData<T>(T record) where T : IRecord
    {
        Metadata.Add(record.Id,record.GetType().Name);
        return this;
    }

    /// <summary>Adds a metadata entry.</summary>
    /// <returns>This record, for chaining.</returns>
    public FileRecord AddMetadata(string key, string value)
    {
        Metadata.Add(key, value); return this;
    }

    /// <summary>Creates a record for the file at <paramref name="fullPath"/>, with an open read stream over it.</summary>
    public static FileRecord FromPath(string fullPath)
    {
        var fi = new FileInfo(fullPath);
        var stream = fi.OpenRead();
        var mimetype = MimeTypeMap.GetMimeType(fi.Extension);
        return new() { FileName = fi.Name, Stream = stream, MimeType = mimetype, Size = fi.Length };
    }

    /// <summary>Creates a record over an open file stream.</summary>
    public static FileRecord FromStream(FileStream stream)
    {
        var fileName = System.IO.Path.GetFileName(stream.Name);
        var ext = System.IO.Path.GetExtension(stream.Name);
        var mimeType = MimeTypeMap.GetMimeType(ext);
        return new() { FileName = fileName, Stream = stream, MimeType = mimeType, Size = stream.Length };
    }

    /// <summary>Creates a record over any stream, taking the MIME type from <paramref name="fileName"/>'s extension.</summary>
    public static FileRecord FromStream(Stream stream, string fileName)
    {
        var mimeType = MimeTypeMap.GetMimeType(System.IO.Path.GetExtension(fileName));
        return new() { FileName = fileName, Stream = stream, MimeType = mimeType, Size = stream.Length };
    }

    /// <summary>Writes <see cref="Stream"/> to <paramref name="path"/>, then disposes the stream.</summary>
    /// <exception cref="InvalidOperationException">The record has no content stream.</exception>
    public void SaveFile(string path)
    {
        using var ms = Stream ?? throw new InvalidOperationException($"The file record '{FileName}' has no content stream to save.");
        ms.Position = 0;
        using var filestream = new FileStream(path, FileMode.Create);
        ms.CopyTo(filestream);
    }
}
