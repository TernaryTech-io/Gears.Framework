using System.ComponentModel.DataAnnotations;

namespace Gears.Data;

/// <summary>
/// What a move to another storage left behind (<see cref="IFileCatalog.TransferAsync"/>): the
/// original's content, which couldn't be deleted there at once. <see cref="IFileCatalog.CleanUpAsync"/>
/// tries again until it's gone or the tries run out (<see cref="GaveUpAt"/>). Kept in the file
/// store beside the catalog.
/// </summary>
[DbTable(nameof(StorageCleanup), Schema = "storage")]
public class StorageCleanup : RecordBase, IFileStorage
{
    /// <summary>The longest <see cref="Error"/> kept.</summary>
    public const int ErrorLength = 2000;

    /// <summary>The file that moved.</summary>
    [DbIndex]
    public Key FileId { get; set; } = null!;

    /// <summary>The storage it was left in; empty for the Database.</summary>
    public string Storage { get; set; } = string.Empty;

    /// <summary>The storage's id for what's left (<see cref="StorageEntry.Id"/>).</summary>
    public string ExternalId { get; set; } = string.Empty;

    /// <summary>Where it is in that storage.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Its name there.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>How many times deleting it has been tried.</summary>
    public int Attempts { get; set; }

    /// <summary>When to try again (UTC); null once it's given up.</summary>
    [DbIndex]
    public DateTime? NextAt { get; set; }

    /// <summary>When the tries ran out (UTC): the file got a left-behind event. Null while it's still tried.</summary>
    public DateTime? GaveUpAt { get; set; }

    /// <summary>Why the last try failed.</summary>
    [MaxLength(ErrorLength)]
    public string? Error { get; set; }
}
