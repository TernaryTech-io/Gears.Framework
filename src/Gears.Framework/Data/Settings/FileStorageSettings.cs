using System.ComponentModel.DataAnnotations;

namespace Gears.Data;

/// <summary>
/// How file content is stored by providers with no native file storage, which split it into
/// <see cref="DataChunk"/> rows. Ignored by providers that store files natively (e.g. LiteDB).
/// </summary>
public class FileStorageSettings
{
    /// <summary>The default <see cref="ChunkSize"/>: 255 KiB, the same as MongoDB GridFS.</summary>
    public const int DefaultChunkSize = 255 * 1024;

    /// <summary>The smallest allowed <see cref="ChunkSize"/> (1 KiB).</summary>
    public const int MinChunkSize = 1024;

    /// <summary>
    /// The largest allowed <see cref="ChunkSize"/> (15 MiB), leaving room under MongoDB's 16 MB
    /// document limit.
    /// </summary>
    public const int MaxChunkSize = 15 * 1024 * 1024;

    /// <summary>
    /// The size of each chunk in bytes. Larger chunks mean fewer rows; smaller chunks mean less
    /// memory per row. Defaults to <see cref="DefaultChunkSize"/>.
    /// </summary>
    [Display(GroupName = "File storage", Name = "Chunk size (bytes)", Description = "Size of each stored chunk of file content.")]
    [Range(MinChunkSize, MaxChunkSize)]
    public int ChunkSize { get; set; } = DefaultChunkSize;

    /// <summary>
    /// How many chunks are written per save while uploading. Each save releases the written
    /// chunks from memory, so large files upload with a flat memory footprint.
    /// </summary>
    [Display(GroupName = "File storage", Name = "Chunks per save", Description = "Chunks written per save during an upload.")]
    [Range(1, 1000)]
    public int ChunksPerSave { get; set; } = 16;

    /// <summary>
    /// Store a SHA-256 hash of each file and verify it on download.
    /// </summary>
    [Display(GroupName = "File storage", Name = "Verify hash", Description = "Store a SHA-256 hash of each file and verify it on download.")]
    public bool VerifyHash { get; set; } = true;

    /// <summary>
    /// Checks the settings for out-of-range values.
    /// </summary>
    /// <param name="prefix">The property path to prefix each result with.</param>
    public IEnumerable<SettingsValidationResult> Validate(string prefix)
    {
        if (ChunkSize < MinChunkSize || ChunkSize > MaxChunkSize)
            yield return new(SettingsSeverity.Error, $"{prefix}.{nameof(ChunkSize)}", $"Must be between {MinChunkSize} and {MaxChunkSize}; was {ChunkSize}.");
        if (ChunksPerSave < 1 || ChunksPerSave > 1000)
            yield return new(SettingsSeverity.Error, $"{prefix}.{nameof(ChunksPerSave)}", $"Must be between 1 and 1000; was {ChunksPerSave}.");
    }
}
