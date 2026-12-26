namespace Gears.Data;

/// <summary>What the catalog last knew of an entry, to compare a storage's listing with.</summary>
/// <param name="Id">The entry's <see cref="StorageEntry.Id"/>.</param>
/// <param name="ETag">Its ETag then, when there was one.</param>
/// <param name="Size">Its size then.</param>
/// <param name="ModifiedAt">When it had last changed then.</param>
public sealed record KnownEntry(string Id, string? ETag, long? Size, DateTime? ModifiedAt);

/// <summary>
/// Finding what changed in a storage without a change feed (a folder or share, S3): walk it and
/// compare what's there with what the catalog knew. Scans use it.
/// </summary>
public static class StorageChanges
{
    /// <summary>
    /// Every entry under a folder (the folder itself left out), folders before what's in them,
    /// read a page at a time.
    /// </summary>
    /// <param name="storage">The storage.</param>
    /// <param name="folder">Where to start; null for the root.</param>
    /// <param name="recursive">Whether to go into subfolders (for storages with folders).</param>
    /// <param name="token">A token to cancel the walk.</param>
    public static async IAsyncEnumerable<StorageEntry> WalkAsync(IStorageProvider storage, string? folder = null, bool recursive = true,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        var folders = new Queue<string?>();
        folders.Enqueue(folder);
        var descend = recursive && storage.Capabilities.HasFlag(StorageCapabilities.Folders);
        while (folders.TryDequeue(out var current))
        {
            string? cursor = null;
            do
            {
                token.ThrowIfCancellationRequested();
                var page = await storage.ListAsync(current, cursor, IStorageProvider.MaxPageSize, token);
                foreach (var entry in page.Entries)
                {
                    yield return entry;
                    if (entry.IsFolder && descend)
                        folders.Enqueue(entry.Id);
                }
                cursor = page.Cursor;
            }
            while (cursor != null);
        }
    }

    /// <summary>
    /// What changed between what the catalog knew and what's there now: new entries (Added),
    /// entries whose content changed (Changed: their ETag differs where both have one, else their
    /// size or modified time), and entries no longer there (Removed, with no entry).
    /// </summary>
    /// <param name="current">What's there now (a whole walk).</param>
    /// <param name="known">What the catalog knew, by id.</param>
    /// <param name="ignoreCase">Whether ids differing only in case are the same entry (a file system that ignores case).</param>
    public static IReadOnlyList<StorageChange> Compare(IEnumerable<StorageEntry> current, IEnumerable<KnownEntry> known, bool ignoreCase = false)
    {
        var comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var remaining = new Dictionary<string, KnownEntry>(comparer);
        foreach (var entry in known)
            remaining[entry.Id] = entry;
        List<StorageChange> changes = [];
        foreach (var entry in current)
        {
            if (!remaining.Remove(entry.Id, out var was))
                changes.Add(new StorageChange(StorageChangeKind.Added, entry.Id, entry));
            else if (!entry.IsFolder && Differs(entry, was))
                changes.Add(new StorageChange(StorageChangeKind.Changed, entry.Id, entry));
        }
        changes.AddRange(remaining.Values.Select(was => new StorageChange(StorageChangeKind.Removed, was.Id, null)));
        return changes;
    }

    private static bool Differs(StorageEntry entry, KnownEntry was)
    {
        if (entry.ETag != null && was.ETag != null)
            return entry.ETag != was.ETag;
        return entry.Size != was.Size || Truncated(entry.ModifiedAt) != Truncated(was.ModifiedAt);
    }

    /// <summary>A time to the second: stores keep times at different precisions.</summary>
    private static DateTime? Truncated(DateTime? at)
        => at is { } value ? new DateTime(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc) : null;
}
