namespace Gears.Data;

/// <summary>
/// A stored file's or folder's status. <see cref="Attached"/> and <see cref="Orphaned"/> don't go
/// together; <see cref="Deleted"/> and <see cref="Missing"/> combine with either (or neither), so
/// restoring one brings back what it was.
/// </summary>
[Flags]
public enum StorageStatus
{
    /// <summary>Standalone: never attached to a record.</summary>
    None = 0,

    /// <summary>Linked to one record or more.</summary>
    Attached = 1,

    /// <summary>Was attached to records, and no links are left.</summary>
    Orphaned = 2,

    /// <summary>Deleted and hidden; kept (a file's content too) until it's purged.</summary>
    Deleted = 4,

    /// <summary>
    /// In the catalog, but its storage didn't have it the last time it was looked at (a scan).
    /// Cleared when it's found again. Combines with the others.
    /// </summary>
    Missing = 8
}
