using System.Globalization;
using System.Security.Cryptography;
using IOPath = System.IO.Path;

namespace Gears.Data;

/// <summary>How a <see cref="PathStorageProvider"/> treats its folder.</summary>
public sealed record PathStorageOptions
{
    /// <summary>Make the root folder when it isn't there (a managed storage); otherwise a missing root is an error.</summary>
    public bool CreateRoot { get; init; }

    /// <summary>
    /// Follow symbolic links and junctions under the root. Off by default: they're left out of
    /// listings and refused, since they can point outside the root.
    /// </summary>
    public bool FollowLinks { get; init; }
}

/// <summary>
/// A folder or share (a local path or a UNC path) as a storage: what the machine running it can
/// reach. Entry ids are paths from the root, <c>/</c>-separated (<c>/Invoices/2026/march.pdf</c>),
/// so moving a folder changes the ids of everything in it.
/// </summary>
/// <remarks>
/// <para>
/// Nothing reaches outside the root: ids with <c>..</c>, <c>.</c>, backslashes or colons are
/// refused, and so are links and junctions unless <see cref="PathStorageOptions.FollowLinks"/>.
/// Names are checked against what Windows and Linux both accept (no <c>\ / : * ? " &lt; &gt; |</c>,
/// control characters, trailing dots or spaces, or reserved names such as <c>CON</c>), so a
/// storage can move between them.
/// </para>
/// <para>
/// Writes go to a hidden file beside the target (<c>.~{id}.gears-upload</c>) and are renamed
/// into place when complete, so a reader never sees half a file. Uploads in parts
/// (<see cref="IStorageUploads"/>) use the same file until they're completed. Listings leave
/// these files out. A file's <see cref="StorageEntry.ETag"/> is its length and last write time;
/// <see cref="StorageEntry.Hash"/> is set by writes only (reading a file to hash it is a scan's
/// job).
/// </para>
/// <para>
/// On a file system that ignores case (Windows, macOS), a name that differs only in case is the
/// same entry: writing <c>A.txt</c> beside <c>a.txt</c> is refused, and renaming <c>a.txt</c> to
/// <c>A.txt</c> works. Listing pages are offsets into the folder sorted by name, so a folder that
/// changes between pages can skip or repeat an entry.
/// </para>
/// </remarks>
public sealed class PathStorageProvider : IStorageProvider, IStorageUploads
{
    /// <summary>The <see cref="Kind"/> of a folder or share.</summary>
    public const string StorageKind = "Path";

    /// <summary>What the names of writes' and uploads' files in progress end with.</summary>
    public const string WorkingSuffix = ".gears-upload";

    /// <summary>The <see cref="StorageEntry.Properties"/> key that's <c>true</c> for a read-only file.</summary>
    public const string ReadOnlyProperty = "readOnly";

    /// <summary>The <see cref="StorageEntry.Properties"/> key that's <c>true</c> for a hidden entry.</summary>
    public const string HiddenProperty = "hidden";

    private const string WorkingPrefix = ".~";
    private const int MaxNameLength = 255;

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly char[] RefusedCharacters = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    private readonly bool _followLinks;
    private readonly StringComparison _comparison;

    /// <summary>A storage over a folder.</summary>
    /// <param name="root">The folder: a local path or a UNC path.</param>
    /// <param name="options">How to treat it; null for the defaults.</param>
    /// <exception cref="FileStorageException">The folder isn't there (and isn't to be made), or can't be reached.</exception>
    public PathStorageProvider(string root, PathStorageOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        options ??= new();
        var full = IOPath.TrimEndingDirectorySeparator(IOPath.GetFullPath(root));
        if (!Directory.Exists(full))
        {
            if (!options.CreateRoot)
                throw new FileStorageException($"The folder {root} isn't there, or can't be reached from here.");
            Directory.CreateDirectory(full);
        }
        Root = full;
        _followLinks = options.FollowLinks;
        _comparison = IgnoresCase(full) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    /// <summary>The root folder's full path.</summary>
    public string Root { get; }

    /// <summary>Whether the root's file system ignores case in names.</summary>
    public bool IgnoresCaseInNames => _comparison == StringComparison.OrdinalIgnoreCase;

    /// <inheritdoc/>
    public string Kind => StorageKind;

    /// <inheritdoc/>
    public StorageCapabilities Capabilities => StorageCapabilities.Folders | StorageCapabilities.Rename | StorageCapabilities.ServerMove
        | StorageCapabilities.ServerCopy | StorageCapabilities.RangeReads | StorageCapabilities.Multipart | StorageCapabilities.ProviderMetadata;

    #region Reading
    /// <inheritdoc/>
    public Task<StoragePage> ListAsync(string? folder = null, string? cursor = null, int pageSize = IStorageProvider.DefaultPageSize, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, IStorageProvider.MaxPageSize);
        var path = RequireFolder(folder);
        var skip = ContentCursor.Skip(cursor);
        var entries = new DirectoryInfo(path).EnumerateFileSystemInfos()
            .Where(Listed)
            .OrderBy(i => i.Name, StringComparer.Ordinal)
            .Skip(skip)
            .Take(pageSize + 1)
            .Select(Entry)
            .ToList();
        var more = entries.Count > pageSize;
        return Task.FromResult(new StoragePage([.. entries.Take(pageSize)], more ? ContentCursor.Next(skip, pageSize) : null));
    }

    /// <inheritdoc/>
    public Task<StorageEntry?> GetAsync(string id, CancellationToken token = default)
    {
        if (!TryResolve(id, out var path) || path == Root)
            return Task.FromResult<StorageEntry?>(null);
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        return Task.FromResult(info.Exists && Listed(info) ? Entry(info) : null);
    }

    /// <inheritdoc/>
    public Task<Stream> OpenReadAsync(StorageEntry entry, ByteRange? range = null, CancellationToken token = default)
    {
        var path = Resolve(entry.Id);
        if (!File.Exists(path))
            throw new FileStorageException($"{entry.Id} is gone.");
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            if (range is { } part && (part.Offset != 0 || part.Length is not null))
                stream = StorageStreams.Range(stream, part.Offset, part.Length);
            return Task.FromResult(stream);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
    #endregion

    #region Writing
    /// <inheritdoc/>
    public async Task<StorageEntry> WriteAsync(string? folder, string name, Stream content, StorageWriteOptions? options = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var directory = RequireFolder(folder);
        var target = Target(directory, name, options?.Overwrite == true);
        var working = WorkingFile(directory, Guid.NewGuid());
        string sha256;
        try
        {
            await using (var file = new FileStream(working, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            using (var hashing = new Sha256ReadStream(content))
            {
                await hashing.CopyToAsync(file, token);
                sha256 = hashing.Sha256;
                if (options?.Length is { } expected && expected != hashing.BytesRead)
                    throw new FileStorageException($"{name} was {hashing.BytesRead} bytes, not the {expected} it was said to be, so it wasn't kept.");
            }
            Place(working, target, options?.Overwrite == true);
        }
        catch
        {
            TryDelete(working);
            throw;
        }
        return Entry(new FileInfo(target)) with { Hash = new StorageHash(StorageHash.Sha256, sha256), ContentType = options?.ContentType };
    }

    /// <inheritdoc/>
    public Task<StorageEntry> CreateFolderAsync(string? folder, string name, CancellationToken token = default)
    {
        var directory = RequireFolder(folder);
        var target = Target(directory, name, overwrite: false);
        return Task.FromResult(Entry(Directory.CreateDirectory(target)));
    }

    /// <inheritdoc/>
    public Task DeleteAsync(StorageEntry entry, CancellationToken token = default)
    {
        if (!TryResolve(entry.Id, out var path))
            return Task.CompletedTask;
        if (path == Root)
            throw new FileStorageException("The storage's root folder can't be deleted.");
        if (File.Exists(path))
        {
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            File.Delete(path);
        }
        else if (Directory.Exists(path))
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            Directory.Delete(path, recursive: true);
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<StorageEntry> MoveAsync(StorageEntry entry, string? folder, string? name = null, CancellationToken token = default)
    {
        var source = Resolve(entry.Id);
        var isFolder = Directory.Exists(source);
        if (!isFolder && !File.Exists(source))
            throw new FileStorageException($"{entry.Id} is gone.");
        var directory = RequireFolder(folder);
        var newName = CheckName(name ?? IOPath.GetFileName(source));
        var target = IOPath.Join(directory, newName);
        if (string.Equals(source, target, StringComparison.Ordinal))
            return Task.FromResult(Entry(Info(source)));
        if (isFolder && target.StartsWith(source + IOPath.DirectorySeparatorChar, _comparison))
            throw new FileStorageException($"{entry.Id} can't go inside itself.");
        var caseOnly = string.Equals(source, target, _comparison);
        if (!caseOnly && (File.Exists(target) || Directory.Exists(target)))
            throw new FileStorageException($"{newName} is already there.");
        if (caseOnly)
        {
            // A rename that only changes case: through a working name, since the file system sees one entry.
            var step = WorkingFile(directory, Guid.NewGuid());
            Relocate(source, step, isFolder);
            Relocate(step, target, isFolder);
        }
        else
            Relocate(source, target, isFolder);
        return Task.FromResult(Entry(Info(target)));
    }

    /// <inheritdoc/>
    /// <remarks>Files only: a folder can't be copied.</remarks>
    public Task<StorageEntry> CopyAsync(StorageEntry entry, string? folder, string? name = null, CancellationToken token = default)
    {
        var source = Resolve(entry.Id);
        if (Directory.Exists(source))
            throw new StorageNotSupportedException("A folder storage copies files, not folders.");
        if (!File.Exists(source))
            throw new FileStorageException($"{entry.Id} is gone.");
        var directory = RequireFolder(folder);
        var target = Target(directory, name ?? IOPath.GetFileName(source), overwrite: false);
        File.Copy(source, target, overwrite: false);
        return Task.FromResult(Entry(new FileInfo(target)));
    }

    /// <inheritdoc/>
    public Task<StorageChangeSet> ChangesAsync(string? since, CancellationToken token = default)
        => throw new StorageNotSupportedException("A folder storage has no change feed: it's walked (StorageChanges.Compare).");
    #endregion

    #region Uploads in parts
    /// <inheritdoc/>
    public long MinimumPartSize => 0;

    /// <inheritdoc/>
    /// <remarks>The upload's id holds its folder, its own id and the file's name.</remarks>
    public Task<StorageUpload> StartUploadAsync(string? folder, string name, long? length = null, CancellationToken token = default)
    {
        var directory = RequireFolder(folder);
        name = CheckName(name);
        var id = Guid.NewGuid();
        File.Create(WorkingFile(directory, id)).Dispose();
        return Task.FromResult(new StorageUpload(string.Join('|', FolderId(folder), id.ToString("N"), name), 0));
    }

    /// <inheritdoc/>
    public async Task<StorageUpload> SendPartAsync(string uploadId, long offset, Stream part, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var (working, _, _) = Upload(uploadId);
        await using var file = new FileStream(working, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous);
        var received = file.Length;
        if (offset > received)
            throw new FileStorageException($"The part starts at {offset}, but only {received} bytes have been received.");
        // Bytes already received are read past.
        var skip = received - offset;
        var buffer = new byte[81920];
        while (skip > 0)
        {
            var read = await part.ReadAsync(buffer.AsMemory(0, (int)Math.Min(skip, buffer.Length)), token);
            if (read == 0)
                return new StorageUpload(uploadId, received);
            skip -= read;
        }
        file.Seek(0, SeekOrigin.End);
        await part.CopyToAsync(file, token);
        return new StorageUpload(uploadId, file.Length);
    }

    /// <inheritdoc/>
    public Task<StorageUpload?> GetUploadAsync(string uploadId, CancellationToken token = default)
    {
        if (!TryUpload(uploadId, out var working, out _, out _) || !File.Exists(working))
            return Task.FromResult<StorageUpload?>(null);
        return Task.FromResult<StorageUpload?>(new StorageUpload(uploadId, new FileInfo(working).Length));
    }

    /// <inheritdoc/>
    public async Task<StorageEntry> CompleteUploadAsync(string uploadId, StorageWriteOptions? options = null, string? sha256 = null, CancellationToken token = default)
    {
        var (working, directory, name) = Upload(uploadId);
        var length = new FileInfo(working).Length;
        if (options?.Length is { } expected && expected != length)
            throw new FileStorageException($"The upload has received {length} bytes, not the {expected} it's for.");
        string actual;
        await using (var file = new FileStream(working, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            actual = Convert.ToHexString(await SHA256.HashDataAsync(file, token)).ToLowerInvariant();
        if (sha256 != null && !string.Equals(actual, sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new FileStorageException($"{name} doesn't have the SHA-256 it was sent with, so it wasn't kept.");
        var target = Target(directory, name, options?.Overwrite == true);
        Place(working, target, options?.Overwrite == true);
        return Entry(new FileInfo(target)) with { Hash = new StorageHash(StorageHash.Sha256, actual), ContentType = options?.ContentType };
    }

    /// <inheritdoc/>
    public Task AbortUploadAsync(string uploadId, CancellationToken token = default)
    {
        if (TryUpload(uploadId, out var working, out _, out _))
            TryDelete(working);
        return Task.CompletedTask;
    }

    private (string Working, string Directory, string Name) Upload(string uploadId)
    {
        if (!TryUpload(uploadId, out var working, out var directory, out var name))
            throw new FileStorageException($"'{uploadId}' isn't an upload to this storage.");
        if (!File.Exists(working))
            throw new FileStorageException("The upload is gone: it was completed or aborted.");
        return (working, directory, name);
    }

    private bool TryUpload(string uploadId, out string working, out string directory, out string name)
    {
        working = directory = name = "";
        var parts = uploadId?.Split('|') ?? [];
        if (parts.Length != 3 || !Guid.TryParseExact(parts[1], "N", out var id) || !TryResolve(parts[0], out directory) || !ValidName(parts[2]))
            return false;
        name = parts[2];
        working = WorkingFile(directory, id);
        return true;
    }
    #endregion

    #region Paths and names
    /// <summary>The id of a full path under the root.</summary>
    private string IdOf(string path)
    {
        var relative = IOPath.GetRelativePath(Root, path);
        return "/" + relative.Replace(IOPath.DirectorySeparatorChar, '/');
    }

    private static string FolderId(string? folder) => string.IsNullOrEmpty(folder) || folder == "/" ? "" : folder;

    /// <summary>The full path an id names, or false when it isn't a well-formed id inside the root (or it goes through a link).</summary>
    private bool TryResolve(string? id, out string path)
    {
        path = Root;
        if (string.IsNullOrEmpty(id) || id == "/")
            return true;
        if (id[0] != '/')
            return false;
        var segments = id[1..].Split('/');
        if (segments.Any(s => !ValidSegment(s)))
            return false;
        var full = IOPath.GetFullPath(IOPath.Join([Root, .. segments]));
        if (!full.StartsWith(Root + IOPath.DirectorySeparatorChar, _comparison))
            return false;
        if (!_followLinks)
        {
            var current = Root;
            foreach (var segment in segments)
            {
                current = IOPath.Join(current, segment);
                if (!File.Exists(current) && !Directory.Exists(current))
                    break;
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    return false;
            }
        }
        path = full;
        return true;
    }

    private string Resolve(string? id)
        => TryResolve(id, out var path) ? path : throw new FileStorageException($"'{id}' isn't a path in this storage (paths start with '/', with no '..' or links).");

    private string RequireFolder(string? folder)
    {
        var path = Resolve(folder);
        if (!Directory.Exists(path))
            throw new FileStorageException($"There's no folder {folder}.");
        return path;
    }

    /// <summary>The full path of a new entry, refusing a name that's taken unless a file may be overwritten.</summary>
    private static string Target(string directory, string name, bool overwrite)
    {
        var target = IOPath.Join(directory, CheckName(name));
        if (Directory.Exists(target) || (File.Exists(target) && !overwrite))
            throw new FileStorageException($"{name} is already there.");
        return target;
    }

    private static string WorkingFile(string directory, Guid id) => IOPath.Join(directory, $"{WorkingPrefix}{id:N}{WorkingSuffix}");

    /// <summary>Moves a finished working file to its name.</summary>
    private static void Place(string working, string target, bool overwrite)
    {
        try
        {
            File.Move(working, target, overwrite);
        }
        catch (IOException) when (!overwrite && File.Exists(target))
        {
            throw new FileStorageException($"{IOPath.GetFileName(target)} is already there.");
        }
    }

    private static void Relocate(string source, string target, bool isFolder)
    {
        if (isFolder)
            Directory.Move(source, target);
        else
            File.Move(source, target);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Checks a file or folder name against what Windows and Linux both accept.</summary>
    /// <exception cref="FileStorageException">It isn't one.</exception>
    public static string CheckName(string name)
        => ValidName(name) ? name : throw new FileStorageException($"'{name}' can't be a file or folder name here: no \\ / : * ? \" < > |, control characters, trailing dots or spaces, or names like CON.");

    /// <summary>Whether a name is one Windows and Linux both accept (and isn't a working file's).</summary>
    public static bool ValidName(string? name)
        => ValidSegment(name) && !(name!.StartsWith(WorkingPrefix, StringComparison.Ordinal) && name.EndsWith(WorkingSuffix, StringComparison.Ordinal));

    private static bool ValidSegment(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength || name is "." or "..")
            return false;
        if (name.IndexOfAny(RefusedCharacters) >= 0 || name.Any(char.IsControl))
            return false;
        if (name.EndsWith('.') || name.EndsWith(' '))
            return false;
        var stem = name.Split('.')[0];
        return !ReservedNames.Contains(stem);
    }

    /// <summary>Whether an entry is listed: not a working file, and not a link unless links are followed.</summary>
    private bool Listed(FileSystemInfo info)
        => !(info.Name.StartsWith(WorkingPrefix, StringComparison.Ordinal) && info.Name.EndsWith(WorkingSuffix, StringComparison.Ordinal))
           && (_followLinks || !info.Attributes.HasFlag(FileAttributes.ReparsePoint));

    private static FileSystemInfo Info(string path) => Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);

    private StorageEntry Entry(FileSystemInfo info)
    {
        var id = IdOf(info.FullName);
        var file = info as FileInfo;
        Dictionary<string, string> properties = [];
        if (info.Attributes.HasFlag(FileAttributes.ReadOnly))
            properties[ReadOnlyProperty] = "true";
        if (info.Attributes.HasFlag(FileAttributes.Hidden))
            properties[HiddenProperty] = "true";
        return new StorageEntry
        {
            Id = id,
            Path = id,
            Name = info.Name,
            IsFolder = file is null,
            Size = file?.Length,
            CreatedAt = info.CreationTimeUtc,
            ModifiedAt = info.LastWriteTimeUtc,
            ETag = file is null ? null : string.Create(CultureInfo.InvariantCulture, $"{file.Length:x}-{file.LastWriteTimeUtc.Ticks:x}"),
            Properties = properties
        };
    }

    /// <summary>Whether the folder's file system ignores case, tried with a file of its own.</summary>
    private static bool IgnoresCase(string folder)
    {
        var probe = IOPath.Join(folder, $"{WorkingPrefix}{Guid.NewGuid():N}{WorkingSuffix}");
        try
        {
            File.Create(probe).Dispose();
            // The same name in capitals finds it only where case is ignored.
            return File.Exists(IOPath.Join(folder, IOPath.GetFileName(probe).ToUpperInvariant()));
        }
        catch (IOException)
        {
            return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        }
        catch (UnauthorizedAccessException)
        {
            return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        }
        finally
        {
            TryDelete(probe);
        }
    }
    #endregion
}
