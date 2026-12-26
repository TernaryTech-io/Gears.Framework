using System.Globalization;
using System.Security.Cryptography;

namespace Gears.Data.Tests;

/// <summary>
/// A storage with folders, kept in memory, for testing the catalog against a connected storage:
/// ids are paths (as a share's are), so moving a folder changes the ids of everything in it.
/// It renames, moves and copies itself, and reads ranges.
/// </summary>
public sealed class MemoryStorageProvider : IStorageProvider
{
    private sealed class Item
    {
        public required bool IsFolder { get; init; }
        public byte[] Content { get; set; } = [];
        public string? ContentType { get; set; }
        public DateTime Modified { get; set; }
        public int Version { get; set; }
    }

    private readonly SortedDictionary<string, Item> _items = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <inheritdoc/>
    public string Kind => "Memory";

    /// <inheritdoc/>
    public StorageCapabilities Capabilities => StorageCapabilities.Folders | StorageCapabilities.Rename | StorageCapabilities.ServerMove
        | StorageCapabilities.ServerCopy | StorageCapabilities.RangeReads;

    /// <summary>Every path it holds, folders and files.</summary>
    public IReadOnlyList<string> Paths
    {
        get
        {
            lock (_lock)
                return [.. _items.Keys];
        }
    }

    /// <summary>While set, deletes fail with this message (an offline share, a locked file).</summary>
    public string? FailDeletes { get; set; }

    /// <summary>Changes a file's content behind the catalog's back, as something outside it would.</summary>
    public void Tamper(string path, byte[] content)
    {
        lock (_lock)
            _items[path].Content = content;
    }

    /// <summary>The content at a path, or null.</summary>
    public byte[]? ContentAt(string path)
    {
        lock (_lock)
            return _items.TryGetValue(path, out var item) && !item.IsFolder ? item.Content : null;
    }

    /// <inheritdoc/>
    public Task<StoragePage> ListAsync(string? folder = null, string? cursor = null, int pageSize = IStorageProvider.DefaultPageSize, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, IStorageProvider.MaxPageSize);
        var parent = FolderPath(folder);
        var skip = string.IsNullOrEmpty(cursor) ? 0 : int.Parse(cursor, CultureInfo.InvariantCulture);
        lock (_lock)
        {
            RequireFolder(parent);
            var children = _items.Where(i => ParentOf(i.Key) == parent).Select(i => Entry(i.Key, i.Value)).ToList();
            var page = children.Skip(skip).Take(pageSize).ToList();
            var next = skip + page.Count < children.Count ? (skip + page.Count).ToString(CultureInfo.InvariantCulture) : null;
            return Task.FromResult(new StoragePage(page, next));
        }
    }

    /// <inheritdoc/>
    public Task<StorageEntry?> GetAsync(string id, CancellationToken token = default)
    {
        lock (_lock)
            return Task.FromResult(_items.TryGetValue(id, out var item) ? Entry(id, item) : null);
    }

    /// <inheritdoc/>
    public Task<Stream> OpenReadAsync(StorageEntry entry, ByteRange? range = null, CancellationToken token = default)
    {
        byte[] content;
        lock (_lock)
        {
            if (!_items.TryGetValue(entry.Id, out var item) || item.IsFolder)
                throw new FileStorageException($"{entry.Id} is gone.");
            content = item.Content;
        }
        var (offset, length) = StorageStreams.Clamp(content.Length, range?.Offset ?? 0, range?.Length);
        return Task.FromResult<Stream>(new MemoryStream(content, (int)offset, (int)length, writable: false));
    }

    /// <inheritdoc/>
    public async Task<StorageEntry> WriteAsync(string? folder, string name, Stream content, StorageWriteOptions? options = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, token);
        if (options?.Length is { } expected && expected != copy.Length)
            throw new FileStorageException($"{name} was {copy.Length} bytes, not {expected}.");
        var path = Combine(FolderPath(folder), name);
        lock (_lock)
        {
            RequireFolder(FolderPath(folder));
            if (_items.TryGetValue(path, out var existing))
            {
                if (existing.IsFolder || options?.Overwrite != true)
                    throw new FileStorageException($"{path} is already there.");
                existing.Content = copy.ToArray();
                existing.ContentType = options.ContentType;
                existing.Modified = DateTime.UtcNow;
                existing.Version++;
                return Entry(path, existing);
            }
            var item = new Item { IsFolder = false, Content = copy.ToArray(), ContentType = options?.ContentType, Modified = DateTime.UtcNow, Version = 1 };
            _items[path] = item;
            return Entry(path, item);
        }
    }

    /// <inheritdoc/>
    public Task<StorageEntry> CreateFolderAsync(string? folder, string name, CancellationToken token = default)
    {
        var path = Combine(FolderPath(folder), name);
        lock (_lock)
        {
            RequireFolder(FolderPath(folder));
            if (_items.ContainsKey(path))
                throw new FileStorageException($"{path} is already there.");
            var item = new Item { IsFolder = true, Modified = DateTime.UtcNow };
            _items[path] = item;
            return Task.FromResult(Entry(path, item));
        }
    }

    /// <inheritdoc/>
    public Task DeleteAsync(StorageEntry entry, CancellationToken token = default)
    {
        if (FailDeletes is { } why)
            throw new IOException(why);
        lock (_lock)
            foreach (var path in _items.Keys.Where(p => p == entry.Id || p.StartsWith(entry.Id + "/", StringComparison.Ordinal)).ToList())
                _items.Remove(path);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<StorageEntry> MoveAsync(StorageEntry entry, string? folder, string? name = null, CancellationToken token = default)
    {
        lock (_lock)
        {
            if (!_items.TryGetValue(entry.Id, out var item))
                throw new FileStorageException($"{entry.Id} is gone.");
            RequireFolder(FolderPath(folder));
            var target = Combine(FolderPath(folder), name ?? NameOf(entry.Id));
            if (target == entry.Id)
                return Task.FromResult(Entry(target, item));
            if (_items.ContainsKey(target))
                throw new FileStorageException($"{target} is already there.");
            if (target.StartsWith(entry.Id + "/", StringComparison.Ordinal))
                throw new FileStorageException($"{entry.Id} can't go inside itself.");
            foreach (var path in _items.Keys.Where(p => p == entry.Id || p.StartsWith(entry.Id + "/", StringComparison.Ordinal)).ToList())
            {
                var moved = _items[path];
                _items.Remove(path);
                _items[target + path[entry.Id.Length..]] = moved;
            }
            return Task.FromResult(Entry(target, item));
        }
    }

    /// <inheritdoc/>
    public Task<StorageEntry> CopyAsync(StorageEntry entry, string? folder, string? name = null, CancellationToken token = default)
    {
        lock (_lock)
        {
            if (!_items.TryGetValue(entry.Id, out var item) || item.IsFolder)
                throw new FileStorageException($"{entry.Id} isn't a file.");
            var target = Combine(FolderPath(folder), name ?? NameOf(entry.Id));
            if (_items.ContainsKey(target))
                throw new FileStorageException($"{target} is already there.");
            var copy = new Item { IsFolder = false, Content = item.Content, ContentType = item.ContentType, Modified = DateTime.UtcNow, Version = 1 };
            _items[target] = copy;
            return Task.FromResult(Entry(target, copy));
        }
    }

    /// <inheritdoc/>
    public Task<StorageChangeSet> ChangesAsync(string? since, CancellationToken token = default)
        => throw new StorageNotSupportedException("The memory storage has no change feed.");

    private static string FolderPath(string? folder) => string.IsNullOrEmpty(folder) ? "" : folder;

    private static string Combine(string folder, string name) => $"{folder}/{name}";

    private static string ParentOf(string path) => path[..path.LastIndexOf('/')];

    private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    private void RequireFolder(string folder)
    {
        if (folder.Length > 0 && !(_items.TryGetValue(folder, out var item) && item.IsFolder))
            throw new FileStorageException($"There's no folder {folder}.");
    }

    private static StorageEntry Entry(string path, Item item)
    {
        var hash = item.IsFolder ? null : Convert.ToHexString(SHA256.HashData(item.Content)).ToLowerInvariant();
        return new StorageEntry
        {
            Id = path,
            Path = path,
            Name = NameOf(path),
            IsFolder = item.IsFolder,
            Size = item.IsFolder ? null : item.Content.Length,
            ContentType = item.ContentType,
            CreatedAt = item.Modified,
            ModifiedAt = item.Modified,
            ETag = item.IsFolder ? null : $"{hash}-{item.Version}",
            Hash = hash is null ? null : new StorageHash(StorageHash.Sha256, hash)
        };
    }
}
