using System.ComponentModel.DataAnnotations;

namespace Gears.Data;

/// <summary>
/// The last scan of a storage (<see cref="IFileCatalog.ScanAsync"/>): when it ran, what it found,
/// how it ended, and a change feed's token to carry on from. One per storage, kept in the file
/// store beside the catalog.
/// </summary>
[DbTable(nameof(StorageScan), Schema = "storage")]
public class StorageScan : RecordBase, IFileStorage
{
    /// <summary>The longest <see cref="Error"/> kept.</summary>
    public const int ErrorLength = 2000;

    /// <summary>The storage's name.</summary>
    [DbIndex]
    public string Storage { get; set; } = string.Empty;

    /// <summary>When the last scan started (UTC).</summary>
    public DateTime StartedAt { get; set; }

    /// <summary>When it finished (UTC); null while it runs, or when it failed.</summary>
    public DateTime? FinishedAt { get; set; }

    /// <summary>How many files and folders it saw.</summary>
    public int Seen { get; set; }

    /// <summary>How many files it found that the catalog didn't have (or had as Missing).</summary>
    public int Added { get; set; }

    /// <summary>How many files had changed.</summary>
    public int Changed { get; set; }

    /// <summary>How many files and folders the catalog had that the storage no longer has.</summary>
    public int Removed { get; set; }

    /// <summary>Why it failed, when it did; null when it finished.</summary>
    [MaxLength(ErrorLength)]
    public string? Error { get; set; }

    /// <summary>A change feed's token to ask with next time (<see cref="StorageChangeSet.Token"/>), for storages that have one.</summary>
    public string? Token { get; set; }

    /// <summary>When the last scan that finished, finished (UTC): kept when a later one fails.</summary>
    public DateTime? LastFinishedAt { get; set; }
}
