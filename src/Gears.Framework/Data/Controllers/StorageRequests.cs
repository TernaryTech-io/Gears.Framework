namespace Gears.Data.Api.Controllers;

/// <summary>A folder to make in a drive (a storage's name; empty for the database's own), in a parent folder or at its top.</summary>
public sealed record StorageFolderRequest(string? Drive, string? Parent, string Name);

/// <summary>A file's or folder's new name.</summary>
public sealed record StorageRenameRequest(string Name);

/// <summary>Files and folders to move into a folder of their drive (none for its top), or to delete.</summary>
public sealed record StorageItemsRequest(List<string> Items, string? Folder = null);

/// <summary>A file to copy or move into a folder of a drive (File-Storage-Plan S8 step 4): Copy to… and Move to….</summary>
/// <param name="Item">The file's key.</param>
/// <param name="Drive">The drive it goes to: empty for the database's own, else a storage's name.</param>
/// <param name="Folder">The folder there (its key); none for its top.</param>
public sealed record StorageSendRequest(string Item, string? Drive = null, string? Folder = null);
