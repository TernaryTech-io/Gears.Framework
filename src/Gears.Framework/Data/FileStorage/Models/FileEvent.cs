using System.ComponentModel.DataAnnotations;

namespace Gears.Data;

/// <summary>
/// One thing that happened to a file or folder: the catalog's audit trail. Events are kept after
/// the file is purged, so what happened to it can still be told.
/// </summary>
[DbTable(nameof(FileEvent), Schema = "storage")]
public class FileEvent : RecordBase, IFileStorage
{
    /// <summary>The longest <see cref="Action"/>.</summary>
    public const int ActionLength = 40;

    /// <summary>The file's or folder's <see cref="IRecord.Id"/>.</summary>
    [DbIndex]
    public Key FileId { get; set; } = null!;

    /// <summary>What happened: one of <see cref="FileEventActions"/>, or a caller's own.</summary>
    [MaxLength(ActionLength)]
    public string Action { get; set; } = string.Empty;

    /// <summary>When (UTC).</summary>
    public DateTime At { get; set; }

    /// <summary>Who: an id the caller chooses.</summary>
    public string? By { get; set; }

    /// <summary>More about it, for people: the new name, the folder moved to, the record linked.</summary>
    public string? Detail { get; set; }

    /// <summary>
    /// Waiting to be raised to automation (an outbox): <c>true</c> for a file's arrivals (uploaded,
    /// found, returned), content changes (replaced, modified) and Missing, until whoever starts
    /// workflows from them marks them raised (<see cref="IFileCatalog.MarkRaisedAsync"/>). Null
    /// otherwise, and for events written before there was an outbox.
    /// </summary>
    [DbIndex]
    public bool? Pending { get; set; }
}

/// <summary>The <see cref="FileEvent.Action"/>s the catalog writes.</summary>
public static class FileEventActions
{
    /// <summary>A file was uploaded.</summary>
    public const string Uploaded = "uploaded";
    /// <summary>A file's content was read whole.</summary>
    public const string Downloaded = "downloaded";
    /// <summary>A file's content was replaced.</summary>
    public const string Replaced = "replaced";
    /// <summary>A file or folder was renamed.</summary>
    public const string Renamed = "renamed";
    /// <summary>A file or folder was moved to another folder.</summary>
    public const string Moved = "moved";
    /// <summary>A file or folder was deleted (hidden).</summary>
    public const string Deleted = "deleted";
    /// <summary>A deleted file or folder was restored.</summary>
    public const string Restored = "restored";
    /// <summary>A file or folder and its content were removed for good.</summary>
    public const string Purged = "purged";
    /// <summary>Its tags, metadata or file type changed.</summary>
    public const string Changed = "changed";
    /// <summary>It was linked to a record.</summary>
    public const string Linked = "linked";
    /// <summary>Its link to a record was removed.</summary>
    public const string Unlinked = "unlinked";
    /// <summary>A folder was made.</summary>
    public const string Created = "created";
    /// <summary>A scan found a file or folder made outside the catalog.</summary>
    public const string Found = "found";
    /// <summary>A scan found that a file's content changed outside the catalog.</summary>
    public const string Modified = "modified";
    /// <summary>A scan found that the storage no longer has a file or folder: it's Missing.</summary>
    public const string Missing = "missing";
    /// <summary>A scan found a Missing file or folder again.</summary>
    public const string Returned = "returned";
    /// <summary>A file was copied: on the copy, from what; on the original, to where.</summary>
    public const string Copied = "copied";
    /// <summary>A file moved to another storage, but its original couldn't be deleted there: it's left behind.</summary>
    public const string LeftBehind = "left-behind";
    /// <summary>A file's content was read whole and its hash matched.</summary>
    public const string Verified = "verified";
    /// <summary>A file's content was read whole and its hash didn't match.</summary>
    public const string VerifyFailed = "verify-failed";
}
