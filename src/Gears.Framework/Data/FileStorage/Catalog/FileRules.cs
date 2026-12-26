namespace Gears.Data;

/// <summary>What the catalog is about to do, for <see cref="IFileRules"/>.</summary>
public enum FileAction
{
    /// <summary>Write a new file.</summary>
    Upload,
    /// <summary>Read a file's content.</summary>
    Read,
    /// <summary>Replace a file's content.</summary>
    Replace,
    /// <summary>Rename a file or folder.</summary>
    Rename,
    /// <summary>Move a file or folder to another folder.</summary>
    Move,
    /// <summary>Make a folder.</summary>
    CreateFolder,
    /// <summary>Delete (hide) a file or folder; the catalog only.</summary>
    Delete,
    /// <summary>Restore a deleted file or folder; the catalog only.</summary>
    Restore,
    /// <summary>Remove a file or folder and its content for good.</summary>
    Purge,
    /// <summary>Change tags, metadata or the file type; the catalog only.</summary>
    ChangeDetails,
    /// <summary>Link a file to a record; the catalog only.</summary>
    Link,
    /// <summary>Remove a file's link to a record; the catalog only.</summary>
    Unlink,
    /// <summary>
    /// Copy a file into a storage (<see cref="FileChange.To"/>, maybe its own), as a new file.
    /// <see cref="FileChange.Storage"/> is the original's storage, and <see cref="FileChange.Folder"/> the copy's folder.
    /// </summary>
    Copy,
    /// <summary>
    /// Move a file to another storage (<see cref="FileChange.To"/>), keeping its id.
    /// <see cref="FileChange.Storage"/> is where it is now, and <see cref="FileChange.Folder"/> where it goes.
    /// </summary>
    Transfer
}

/// <summary>A change the catalog is about to make.</summary>
/// <param name="Action">What it is.</param>
/// <param name="Storage">The storage's name; empty for the Database.</param>
/// <param name="Target">The file or folder it's made to; null for an upload or a new folder.</param>
/// <param name="Folder">The folder involved: an upload's or new folder's parent, or a move's destination. Null for the root or none.</param>
/// <param name="By">Who's making it: the caller's id.</param>
/// <param name="FileType">
/// The file type the file has once the change is made: an upload's, a new classification's, or
/// otherwise the target's own. Null for Unclassified and for folders. A classification's old type
/// is the target's (<see cref="FileRecord.FileType"/>).
/// </param>
public sealed record FileChange(FileAction Action, string Storage, IStorageRecord? Target, IFolderRecord? Folder, string? By, string? FileType = null)
{
    /// <summary>The target's file type before the change, as it was when the change was made: null for Unclassified, a folder or an upload.</summary>
    public string? FormerType { get; } = string.IsNullOrWhiteSpace((Target as FileRecord)?.FileType) ? null : ((FileRecord)Target!).FileType!.Trim();

    /// <summary>
    /// The storage a copy or a move to another storage goes to (<see cref="FileAction.Copy"/>,
    /// <see cref="FileAction.Transfer"/>); null for every other change.
    /// </summary>
    public string? To { get; init; }

    /// <summary>
    /// Whether the action changes <see cref="Storage"/> itself, not only the catalog. A copy
    /// doesn't: it writes <see cref="To"/>. A move to another storage removes the file from
    /// <see cref="Storage"/>, unless it's read-only (<see cref="CatalogStorage.ReadOnly"/>).
    /// </summary>
    public bool WritesStorage => Action is FileAction.Upload or FileAction.Replace or FileAction.Rename
        or FileAction.Move or FileAction.CreateFolder or FileAction.Purge;
}

/// <summary>
/// Checks each change before the catalog makes it, and throws <see cref="FileRuleException"/>
/// to refuse it. The catalog is where these are enforced, so every caller (an app's API, pages,
/// automation nodes, a developer's code) obeys them.
/// </summary>
public interface IFileRules
{
    /// <summary>Throws <see cref="FileRuleException"/> when the change isn't allowed.</summary>
    /// <param name="change">The change.</param>
    void Check(FileChange change);

    /// <summary>
    /// The files in a storage that may be seen, by their file type. The catalog leaves the others
    /// out of lists, gets and links, as if they weren't there, and refuses them as not found.
    /// Folders are always seen. Every file, unless a rule says otherwise.
    /// </summary>
    /// <param name="storage">The storage's name; empty for the Database.</param>
    FileVisibility Visible(string storage) => FileVisibility.All;
}

/// <summary>Which files may be seen, by their file type (<see cref="IFileRules.Visible"/>).</summary>
public sealed class FileVisibility
{
    private readonly HashSet<string>? _types;

    private FileVisibility(HashSet<string>? types, bool unclassified)
    {
        _types = types;
        Unclassified = unclassified;
    }

    /// <summary>Every file.</summary>
    public static FileVisibility All { get; } = new(null, true);

    /// <summary>
    /// Files of these types, and Unclassified ones when <paramref name="unclassified"/> is set.
    /// Names match as files store them (<see cref="FileRecord.FileType"/>), case and all, since
    /// the catalog filters in the database's query.
    /// </summary>
    public static FileVisibility Of(IEnumerable<string> types, bool unclassified)
        => new(new HashSet<string>(types, StringComparer.Ordinal), unclassified);

    /// <summary>Whether it's every file.</summary>
    public bool IsAll => _types is null;

    /// <summary>Whether Unclassified files (no file type) are seen.</summary>
    public bool Unclassified { get; }

    /// <summary>The file types seen; every one when <see cref="IsAll"/>.</summary>
    public IReadOnlyCollection<string> Types => _types ?? [];

    /// <summary>Whether a file of the type is seen; null for Unclassified.</summary>
    public bool Sees(string? fileType) => fileType is null ? Unclassified : _types is null || _types.Contains(fileType);

    /// <summary>Files both see.</summary>
    public FileVisibility And(FileVisibility other)
    {
        if (IsAll) return other.IsAll ? this : new(other._types, Unclassified && other.Unclassified);
        if (other.IsAll) return new(_types, Unclassified && other.Unclassified);
        return new(new HashSet<string>(_types!.Where(other._types!.Contains), StringComparer.Ordinal), Unclassified && other.Unclassified);
    }
}

/// <summary>
/// Gives a file that arrives with no type one, by where it is (Gears' folder rules: everything
/// under <c>/Invoices</c> is an Invoice). The catalog asks for uploads and for files a scan finds;
/// the type it gives is then checked by the <see cref="IFileRules"/> like a type given by the caller.
/// </summary>
public interface IFileTypeRules
{
    /// <summary>The file type for a file at <paramref name="path"/> in <paramref name="storage"/>, or null for none (Unclassified).</summary>
    /// <param name="storage">The storage's name; empty for the Database.</param>
    /// <param name="path">The file's path in the storage: <c>/Invoices/2026/march.pdf</c>.</param>
    string? TypeFor(string storage, string path);
}

/// <summary>Rules to build a catalog's from.</summary>
public static class FileRules
{
    /// <summary>Rules that allow everything.</summary>
    public static IFileRules None { get; } = new AllRules([]);

    /// <summary>Every one of the rules, in order: the first to refuse wins.</summary>
    public static IFileRules All(params IEnumerable<IFileRules> rules) => new AllRules([.. rules]);

    /// <summary>
    /// Refuses whatever writes to a read-only storage: uploads, replacing content, renames, moves,
    /// new folders and purges, and copies or moves into it. Catalog-only changes (tags, metadata,
    /// file types, links, deleting and restoring in the catalog) are still allowed: that's how a
    /// read-only storage gets metadata of its own. A copy or move out of one is allowed; a move
    /// leaves the original there (<see cref="CatalogStorage.ReadOnly"/>).
    /// </summary>
    /// <param name="storages">The read-only storages' names (case aside).</param>
    public static IFileRules ReadOnly(params IEnumerable<string> storages) => new ReadOnlyRules([.. storages]);

    private sealed class AllRules(IFileRules[] rules) : IFileRules
    {
        public void Check(FileChange change)
        {
            foreach (var rule in rules)
                rule.Check(change);
        }

        public FileVisibility Visible(string storage)
            => rules.Aggregate(FileVisibility.All, (seen, rule) => seen.And(rule.Visible(storage)));
    }

    private sealed class ReadOnlyRules(string[] storages) : IFileRules
    {
        private readonly HashSet<string> _storages = new(storages.Select(s => s ?? ""), StringComparer.OrdinalIgnoreCase);

        public void Check(FileChange change)
        {
            if (change.Action is FileAction.Copy or FileAction.Transfer)
            {
                if (_storages.Contains(change.To ?? ""))
                    throw new FileRuleException($"{Label(change.To ?? "")} is read-only, so it can't be changed: {Describe(change.Action)}.");
                return;
            }
            if (change.WritesStorage && _storages.Contains(change.Storage))
                throw new FileRuleException($"{Label(change.Storage)} is read-only, so it can't be changed: {Describe(change.Action)}.");
        }

        private static string Label(string storage) => storage.Length == 0 ? "The Database storage" : storage;

        private static string Describe(FileAction action) => action switch
        {
            FileAction.Upload or FileAction.Copy or FileAction.Transfer => "no new files",
            FileAction.Replace => "no replacing content",
            FileAction.Rename => "no renaming",
            FileAction.Move => "no moving",
            FileAction.CreateFolder => "no new folders",
            _ => "nothing removed"
        };
    }
}
