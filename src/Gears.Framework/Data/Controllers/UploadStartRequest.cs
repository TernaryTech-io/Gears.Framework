namespace Gears.Data.Api.Controllers;

/// <summary>An upload in parts to start (<c>POST api/{interface}/files/uploads</c>).</summary>
/// <param name="FileName">The file's name, with its extension.</param>
/// <param name="Length">Its whole length, in bytes.</param>
/// <param name="Storage">The catalog's storage to keep it in; none for the database's own file store.</param>
/// <param name="Sha256">Its SHA-256 as hex, when the sender knows it: checked when the upload finishes.</param>
/// <param name="MimeType">Its MIME type; none to take it from the extension.</param>
/// <param name="Tags">Its tags.</param>
/// <param name="Folder">The folder of the storage to put it in (its key); none for the storage's top.</param>
public sealed record UploadStartRequest(string FileName, long Length, string? Storage = null, string? Sha256 = null, string? MimeType = null,
    IReadOnlyList<string>? Tags = null, string? Folder = null);
