using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using Gears.Data.Api.Query;
using Gears.Data.Query;

namespace Gears.Data.Api.Controllers;

/// <summary>
/// A REST surface over <see cref="IDataSourceProvider"/> for every registered record interface.
/// The interface is given in train case without the 'I' (<c>IDirectoryRecord</c> is
/// <c>directory-record</c>), followed by the concrete record type, so a fetch is
/// <c>GET api/directory-record/folder/{key}</c>. Keys are 24 hex characters, or a GUID/integer
/// for placeholder keys. Bodies are a single record or an array of records.
/// <c>POST api/{interface}/{record}/query</c> finds records with a filter, sort and page
/// (<see cref="RecordQuery"/>).
/// </summary>
/// <remarks>
/// <c>files</c> is reserved under each interface for the provider's file store, so a record type
/// named <c>Files</c> can't be reached through this controller.
/// </remarks>
/// <param name="serviceProvider">Resolves the provider (service) registered for the interface.</param>
/// <param name="dataSourceResolver">Maps the route names to a registered configuration and record type.</param>
/// <param name="jsonOptions">The MVC JSON options, used to read request bodies as the resolved record type.</param>
[Route("api/{interface}")]
public class DynamicController(
    IServiceProvider serviceProvider,
    IDataSourceProviderResolver dataSourceResolver,
    IOptions<JsonOptions> jsonOptions
    ) : TernaryDataControllerBase(dataSourceResolver)
{
    /// <summary>The largest page <see cref="List"/> returns.</summary>
    public const int MaxPageSize = 1000;

    private static readonly MethodInfo s_listMethod = typeof(DynamicController)
        .GetMethod(nameof(ListAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo s_queryMethod = typeof(DynamicController)
        .GetMethod(nameof(QueryAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private JsonSerializerOptions SerializerOptions => jsonOptions.Value.JsonSerializerOptions;

    #region Records
    /// <summary>Fetches the record with the given key (<see cref="IDataSourceProvider.FetchAsync(Type, IKey, CancellationToken)"/>).</summary>
    /// <response code="200">The record.</response>
    /// <response code="404">The interface, record type or record doesn't exist.</response>
    [HttpGet("{record}/{key}")]
    [Authorize]
    public async Task<IActionResult> Fetch([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromRoute(Name = "key")] string key, CancellationToken ct)
    {
        var target = Resolve(interfaceName, recordName);
        var item = await target.Service.FetchAsync(target.Type, ParseKey(key, target.Type), ct);
        if (item == null)
            throw ApiException.NotFound($"No {target.Type.Name} with key '{key}'.");
        return Ok(item);
    }

    /// <summary>
    /// Fetches the records with the given keys (<see cref="IDataSourceProvider.FetchAsync(Type, IEnumerable{IKey}, CancellationToken)"/>),
    /// or, without <paramref name="ids"/>, a page of records (<see cref="IDataSourceProvider{TRecord, TKey}.FindAsync{T}(Func{IQueryable{T}, CancellationToken, Task{IEnumerable{T}}}, CancellationToken)"/>).
    /// Pages are in the data source's natural order.
    /// </summary>
    /// <param name="interfaceName">The record interface, in train case without the 'I'.</param>
    /// <param name="recordName">The concrete record type.</param>
    /// <param name="ids">The keys to fetch (<c>?id=a&amp;id=b</c>).</param>
    /// <param name="skip">The number of records to skip when paging.</param>
    /// <param name="take">The page size, at most <see cref="MaxPageSize"/>.</param>
    /// <param name="ct">A token to cancel the request.</param>
    [HttpGet("{record}")]
    [Authorize]
    public async Task<IActionResult> List([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromQuery(Name = "id")] string[]? ids, [FromQuery] int skip = 0, [FromQuery] int take = 100, CancellationToken ct = default)
    {
        var target = Resolve(interfaceName, recordName);
        if (ids is { Length: > 0 })
            return Ok(AsSerializable(await target.Service.FetchAsync(target.Type, ParseKeys(ids, target.Type), ct)));

        if (skip < 0 || take < 1 || take > MaxPageSize)
            throw ApiException.BadRequest($"'skip' must be at least 0 and 'take' between 1 and {MaxPageSize}.");
        var providerInterface = ProviderInterface(target.Service);
        var list = s_listMethod.MakeGenericMethod([.. providerInterface.GenericTypeArguments, target.Type]);
        var records = await (Task<IEnumerable<IRecord>>)list.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [target.Service, skip, take, ct], null)!;
        return Ok(AsSerializable(records));
    }

    /// <summary>
    /// Finds records: those matching <see cref="RecordQuery.Filter"/> (nested and/or groups of
    /// conditions on the record type's properties), in <see cref="RecordQuery.Sort"/> order, one
    /// page, with the number that match in all (<see cref="RecordPage"/>). Fields are <c>Id</c>,
    /// other keys (such as a relation's foreign key) and simple values. Values are text in
    /// invariant form, as <see cref="QueryValues.Parse"/> reads them.
    /// </summary>
    /// <remarks>
    /// The query runs through the provider's LINQ. When it can't translate part of it (SQLite can't
    /// sort or compare decimals, for instance), the records are matched in memory instead.
    /// </remarks>
    /// <response code="200">The page and the total.</response>
    /// <response code="400">A field doesn't exist, an operator doesn't fit its type, or a value doesn't parse.</response>
    [HttpPost("{record}/query")]
    [Authorize]
    public async Task<IActionResult> Query([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromBody] RecordQuery query, CancellationToken ct)
    {
        var target = Resolve(interfaceName, recordName);
        if (query.Skip < 0 || query.Take < 1 || query.Take > MaxPageSize)
            throw ApiException.BadRequest($"'skip' must be at least 0 and 'take' between 1 and {MaxPageSize}.");
        var providerInterface = ProviderInterface(target.Service);
        var source = RecordQuerySchema.For(target.Type);
        var model = new QueryModel { Source = source.Name, Filter = query.Filter, Sort = query.Sort, Skip = query.Skip, Take = query.Take };
        var run = s_queryMethod.MakeGenericMethod([.. providerInterface.GenericTypeArguments, target.Type]);
        return Ok(await (Task<RecordPage>)run.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [target.Service, model, source, ct], null)!);
    }

    /// <summary>
    /// Inserts a record, or an array of records (<see cref="IDataSourceProvider.InsertAsync(IRecord, CancellationToken)"/>).
    /// </summary>
    /// <response code="201">The inserted record, with its location.</response>
    /// <response code="200">The inserted records, when the body was an array.</response>
    [HttpPost("{record}")]
    [Authorize]
    public async Task<IActionResult> Insert([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromBody] JsonElement body, CancellationToken ct)
    {
        var target = Resolve(interfaceName, recordName);
        if (body.ValueKind == JsonValueKind.Array)
            return Ok(AsSerializable(await target.Service.InsertAsync(ReadRecords(body, target.Type), ct)));
        var record = await target.Service.InsertAsync(ReadRecord(body, target.Type), ct);
        return CreatedAtAction(nameof(Fetch), RouteValues(interfaceName, recordName, record.Id), record);
    }

    /// <summary>
    /// Updates the record with the given key (<see cref="IDataSourceProvider.UpdateAsync(IRecord, CancellationToken)"/>).
    /// The body's id may be omitted; if present it must match <paramref name="key"/>.
    /// </summary>
    /// <param name="interfaceName">The record interface, in train case without the 'I'.</param>
    /// <param name="recordName">The concrete record type.</param>
    /// <param name="key">The key of the record to update.</param>
    /// <param name="body">The record.</param>
    /// <param name="ct">A token to cancel the request.</param>
    [HttpPut("{record}/{key}")]
    [Authorize]
    public async Task<IActionResult> Update([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromRoute(Name = "key")] string key, [FromBody] JsonElement body, CancellationToken ct)
    {
        var target = Resolve(interfaceName, recordName);
        var id = ParseKey(key, target.Type);
        var record = ReadRecord(body, target.Type);
        if (record.IdIsNull())
            record.Id = id;
        else if (!record.Id.Equals(id))
            throw ApiException.BadRequest($"The body's id '{record.Id}' doesn't match the route key '{key}'.");
        return Ok(await target.Service.UpdateAsync(record, ct));
    }

    /// <summary>
    /// Updates a record, or an array of records, each identified by its own id
    /// (<see cref="IDataSourceProvider.UpdateAsync(IEnumerable{IRecord}, CancellationToken)"/>).
    /// </summary>
    [HttpPut("{record}")]
    [Authorize]
    public async Task<IActionResult> Update([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromBody] JsonElement body, CancellationToken ct)
    {
        var target = Resolve(interfaceName, recordName);
        if (body.ValueKind == JsonValueKind.Array)
        {
            var records = ReadRecords(body, target.Type);
            if (records.Any(r => r.IdIsNull()))
                throw ApiException.BadRequest("Every record being updated needs an id.");
            return Ok(AsSerializable(await target.Service.UpdateAsync(records, ct)));
        }
        var record = ReadRecord(body, target.Type);
        if (record.IdIsNull())
            throw ApiException.BadRequest("The record being updated needs an id.");
        return Ok(await target.Service.UpdateAsync(record, ct));
    }

    /// <summary>
    /// Inserts each record that is new and updates the rest
    /// (<see cref="IDataSourceProvider.UpsertAsync(IRecord, CancellationToken)"/>). The body is a
    /// record or an array of records.
    /// </summary>
    [HttpPost("{record}/upsert")]
    [Authorize]
    public async Task<IActionResult> Upsert([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromBody] JsonElement body, CancellationToken ct)
    {
        var target = Resolve(interfaceName, recordName);
        if (body.ValueKind == JsonValueKind.Array)
            return Ok(AsSerializable(await target.Service.UpsertAsync(ReadRecords(body, target.Type), ct)));
        return Ok(await target.Service.UpsertAsync(ReadRecord(body, target.Type), ct));
    }

    /// <summary>Deletes the record with the given key (<see cref="IDataSourceProvider.DeleteAsync(Type, IKey, CancellationToken)"/>).</summary>
    [HttpDelete("{record}/{key}")]
    [Authorize]
    public async Task<IActionResult> Delete([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromRoute(Name = "key")] string key, CancellationToken ct)
    {
        var target = Resolve(interfaceName, recordName);
        await target.Service.DeleteAsync(target.Type, ParseKey(key, target.Type), ct);
        return NoContent();
    }

    /// <summary>
    /// Deletes the records with the given keys, <c>?id=a&amp;id=b</c>
    /// (<see cref="IDataSourceProvider.DeleteAsync(Type, IEnumerable{IKey}, CancellationToken)"/>).
    /// </summary>
    [HttpDelete("{record}")]
    [Authorize]
    public async Task<IActionResult> Delete([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromQuery(Name = "id")] string[] ids, CancellationToken ct)
    {
        var target = Resolve(interfaceName, recordName);
        if (ids.Length == 0)
            throw ApiException.BadRequest("Give the keys to delete as '?id=...&id=...'.");
        await target.Service.DeleteAsync(target.Type, ParseKeys(ids, target.Type), ct);
        return NoContent();
    }
    #endregion

    #region Files
    // Files go through a file catalog: the one the application registers (IFileCatalog: its
    // storages beside the database's own file store), or else one over the interface's file store.

    /// <summary>
    /// Uploads a file (multipart form data, field <c>file</c>): to the interface's file store, or to
    /// one of the catalog's storages (<paramref name="storage"/>), streamed.
    /// </summary>
    /// <param name="interfaceName">The record interface, in train case without the 'I'.</param>
    /// <param name="file">The file.</param>
    /// <param name="storage">The storage to keep it in (an <see cref="IFileCatalog"/> the application registers); none for the database's own file store.</param>
    /// <param name="folder">The folder of that storage to put it in (its key); none for the storage's top.</param>
    /// <param name="ct">A token to cancel the request.</param>
    /// <response code="201">The stored file's descriptor, with the location to download it from.</response>
    /// <response code="403">The storage is read-only.</response>
    [HttpPost("files")]
    [Authorize]
    public async Task<IActionResult> Upload([FromRoute(Name = "interface")] string interfaceName, IFormFile file, [FromQuery] string? storage = null,
        [FromQuery] string? folder = null, CancellationToken ct = default)
    {
        var catalog = CatalogFor(interfaceName);
        await using var stream = file.OpenReadStream();
        var record = await catalog.UploadAsync(new FileUpload
        {
            Storage = storage, FolderId = string.IsNullOrWhiteSpace(folder) ? null : ParseKey(folder), FileName = file.FileName, Content = stream, Length = file.Length,
            MimeType = string.IsNullOrEmpty(file.ContentType) ? null : file.ContentType, By = User.Identity?.Name
        }, ct);
        record.Stream = null;
        return CreatedAtAction(nameof(Download), RouteValues(interfaceName, null, record.Id), record);
    }

    /// <summary>
    /// Downloads a file's content, from whichever storage holds it. A <c>Range</c> header
    /// (<c>bytes=0-99</c>, <c>bytes=100-</c>) gets that part (206).
    /// </summary>
    /// <response code="200">The content.</response>
    /// <response code="206">The range asked for.</response>
    [HttpGet("files/{key}")]
    [Authorize]
    public async Task<IActionResult> Download([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "key")] string key, CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        var id = ParseKey(key);
        var record = await catalog.GetFileAsync(id, ct) ?? throw ApiException.NotFound($"No file with key '{key}'.");
        var type = string.IsNullOrEmpty(record.MimeType) ? "application/octet-stream" : record.MimeType;
        Response.Headers.AcceptRanges = "bytes";
        if (RangeOf(Request.Headers.Range.ToString(), record.Size) is not { } range)
            return File((await catalog.OpenAsync(id, token: ct)).Content, type, record.FileName);
        var content = await catalog.OpenAsync(id, range, User.Identity?.Name, ct);
        Response.StatusCode = StatusCodes.Status206PartialContent;
        Response.Headers.ContentRange = $"bytes {range.Offset}-{range.Offset + range.Length!.Value - 1}/{record.Size}";
        Response.ContentLength = range.Length;
        Response.ContentType = type;
        await using (content.Content)
            await content.Content.CopyToAsync(Response.Body, ct);
        return new EmptyResult();
    }

    /// <summary>Fetches a file's descriptor without its content.</summary>
    [HttpGet("files/{key}/info")]
    [Authorize]
    public async Task<IActionResult> FetchFile([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "key")] string key, CancellationToken ct)
    {
        var record = await CatalogFor(interfaceName).GetFileAsync(ParseKey(key), ct);
        if (record == null)
            throw ApiException.NotFound($"No file with key '{key}'.");
        return Ok(record);
    }

    /// <summary>Replaces a file's content, in the storage it's in.</summary>
    /// <param name="interfaceName">The record interface, in train case without the 'I'.</param>
    /// <param name="key">The key of the file to update.</param>
    /// <param name="file">The new content.</param>
    /// <param name="replaceExisting">Kept for older clients: the previous content is always replaced.</param>
    /// <param name="ct">A token to cancel the request.</param>
    [HttpPut("files/{key}")]
    [Authorize]
    public async Task<IActionResult> UpdateFile([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "key")] string key,
        IFormFile file, [FromQuery] bool replaceExisting = true, CancellationToken ct = default)
    {
        await using var stream = file.OpenReadStream();
        var record = await CatalogFor(interfaceName).ReplaceContentAsync(ParseKey(key), stream, User.Identity?.Name, ct);
        record.Stream = null;
        return Ok(record);
    }

    /// <summary>Deletes a file and its content, from the storage it's in.</summary>
    [HttpDelete("files/{key}")]
    [Authorize]
    public async Task<IActionResult> DeleteFile([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "key")] string key, CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        var id = ParseKey(key);
        if (await catalog.GetFileAsync(id, ct) is not { } record)
            throw ApiException.NotFound($"No file with key '{key}'.");
        if (!record.IsDeleted)
            await catalog.DeleteAsync(id, User.Identity?.Name, ct);
        await catalog.PurgeAsync(id, User.Identity?.Name, ct);
        return NoContent();
    }

    /// <summary>
    /// Starts an upload in parts (<see cref="IFileCatalog.StartUploadAsync"/>), for large files and to
    /// resume after a dropped connection. Send the parts in order to <c>files/uploads/{session}</c>.
    /// </summary>
    /// <response code="200">The session: its id, the length, what's received, and the storage's smallest part.</response>
    [HttpPost("files/uploads")]
    [Authorize]
    public async Task<IActionResult> StartUpload([FromRoute(Name = "interface")] string interfaceName, [FromBody] UploadStartRequest request, CancellationToken ct)
        => Ok(SessionView(await CatalogFor(interfaceName).StartUploadAsync(new UploadStart
        {
            Storage = request.Storage, FolderId = string.IsNullOrWhiteSpace(request.Folder) ? null : ParseKey(request.Folder),
            FileName = request.FileName, Length = request.Length, Sha256 = request.Sha256,
            MimeType = request.MimeType, Tags = request.Tags, By = User.Identity?.Name
        }, ct)));

    /// <summary>
    /// Sends a part of an upload (the request body) at <paramref name="offset"/>, where the last one
    /// ended. A part that ends within what's arrived is a resend, and skipped; one that leaves a gap
    /// is refused.
    /// </summary>
    [HttpPut("files/uploads/{session}")]
    [Authorize]
    public async Task<IActionResult> SendPart([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "session")] string session,
        [FromQuery] long offset, CancellationToken ct)
        => Ok(SessionView(await CatalogFor(interfaceName).SendPartAsync(ParseKey(session), offset, Request.Body, ct)));

    /// <summary>What's arrived of an upload, to resume from.</summary>
    [HttpGet("files/uploads/{session}")]
    [Authorize]
    public async Task<IActionResult> GetUpload([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "session")] string session, CancellationToken ct)
        => Ok(SessionView(await CatalogFor(interfaceName).GetUploadAsync(ParseKey(session), ct)
            ?? throw ApiException.NotFound($"There's no upload '{session}': it was finished, cancelled or given up.")));

    /// <summary>Finishes an upload once every byte has arrived: the file is checked (its hash, when given) and recorded.</summary>
    /// <response code="201">The stored file's descriptor.</response>
    [HttpPost("files/uploads/{session}/finish")]
    [Authorize]
    public async Task<IActionResult> FinishUpload([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "session")] string session,
        CancellationToken ct)
    {
        var record = await CatalogFor(interfaceName).FinishUploadAsync(ParseKey(session), ct);
        record.Stream = null;
        return CreatedAtAction(nameof(Download), RouteValues(interfaceName, null, record.Id), record);
    }

    /// <summary>Cancels an upload: what arrived is removed.</summary>
    [HttpDelete("files/uploads/{session}")]
    [Authorize]
    public async Task<IActionResult> CancelUpload([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "session")] string session,
        CancellationToken ct)
    {
        await CatalogFor(interfaceName).CancelUploadAsync(ParseKey(session), ct);
        return NoContent();
    }

    /// <summary>
    /// A record's files: those its File properties name and those linked to it without one, each
    /// with what it's linked as (<c>property</c>; null for a plain link). Deleted files aren't listed.
    /// </summary>
    /// <param name="interfaceName">The record interface, in train case without the 'I'.</param>
    /// <param name="recordType">The record's model (its class name).</param>
    /// <param name="recordKey">The record's id.</param>
    /// <param name="ct">A token to cancel the request.</param>
    [HttpGet("files/linked/{recordType}/{recordKey}")]
    [Authorize]
    public async Task<IActionResult> RecordFiles([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string recordType, [FromRoute] string recordKey,
        CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        List<object> files = [];
        foreach (var link in await catalog.LinksOfRecordAsync(recordType, recordKey, ct))
            if (await catalog.GetFileAsync(link.FileId, ct) is { IsDeleted: false } file)
                files.Add(new { file, property = string.IsNullOrEmpty(link.Property) ? null : link.Property, link.LinkedAt, link.LinkedBy });
        return Ok(files);
    }

    /// <summary>Links a file to a record without a File property: "this drawing belongs to Project 1042".</summary>
    [HttpPost("files/{key}/links")]
    [Authorize]
    public async Task<IActionResult> LinkFile([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "key")] string key,
        [FromBody] FileLinkRequest request, CancellationToken ct)
        => Ok(await CatalogFor(interfaceName).LinkAsync(ParseKey(key), request.RecordType, request.RecordKey, request.Property, User.Identity?.Name, ct));

    /// <summary>Takes a file's link to a record off; 404 when there was none.</summary>
    [HttpDelete("files/{key}/links")]
    [Authorize]
    public async Task<IActionResult> UnlinkFile([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "key")] string key,
        [FromQuery] string recordType, [FromQuery] string recordKey, [FromQuery] string? property, CancellationToken ct)
        => await CatalogFor(interfaceName).UnlinkAsync(ParseKey(key), recordType, recordKey, property, User.Identity?.Name, ct)
            ? NoContent()
            : throw ApiException.NotFound($"File '{key}' isn't linked to {recordType} {recordKey}.");

    /// <summary>The application's file catalog, or one over the interface's file store.</summary>
    private IFileCatalog CatalogFor(string interfaceName)
        => serviceProvider.GetService(typeof(IFileCatalog)) as IFileCatalog ?? FileCatalog.For(ResolveService(interfaceName));

    private static object SessionView(UploadSession session)
        => new { id = FormatKey(session.Id), session.FileName, session.Length, session.Received, session.MinimumPartSize, storage = string.IsNullOrEmpty(session.Storage) ? null : session.Storage, session.ExpiresAt };

    /// <summary>One range from a <c>Range</c> header, clamped to the file; null for none, several, a suffix range or one past the end.</summary>
    internal static ByteRange? RangeOf(string? header, long size)
    {
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || header.Contains(','))
            return null;
        var parts = header[6..].Split('-', 2);
        if (parts.Length != 2 || !long.TryParse(parts[0], out var start) || start >= size)
            return null;
        var end = parts[1].Length == 0 ? size - 1 : long.TryParse(parts[1], out var last) ? Math.Min(last, size - 1) : -1;
        return end < start ? null : new ByteRange(start, end - start + 1);
    }
    #endregion

    #region Storage
    // A file explorer's routes (File-Storage-Plan S7 step 4): drives, a folder's contents in pages,
    // new folders, renames, moves within a drive, deleting, details and history, through the same
    // catalog as the files routes, so its rules apply (a read-only storage; Gears' File Category
    // grants). Each item says what the caller may do with it, as the rules would allow. The shapes
    // are the Gears Studio explorer's, so one client works over both.

    /// <summary>
    /// The catalog's storages as drives: the database's own (its id empty) first. A drive where the
    /// caller can't make a folder at the top (a read-only storage; a caller who may change nothing)
    /// is read-only for them, so an explorer offers no uploads or new folders there.
    /// </summary>
    [HttpGet("storage/drives")]
    [Authorize]
    public IActionResult StorageDrives([FromRoute(Name = "interface")] string interfaceName)
    {
        var catalog = CatalogFor(interfaceName);
        var by = User.Identity?.Name;
        return Ok(catalog.Storages.OrderBy(s => s.Name.Length == 0 ? 0 : 1).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Select(s => new
            {
                id = s.Name, name = s.Name, kind = s.Provider is DatabaseStorageProvider ? "Database" : null,
                readOnly = !catalog.Allows(new FileChange(FileAction.CreateFolder, s.Name, null, null, by)), unavailable = (string?)null
            }));
    }

    /// <summary>A folder's contents (none for the drive's top), a page at a time: folders first, then files, only those the caller may see.</summary>
    [HttpGet("storage/list")]
    [Authorize]
    public async Task<IActionResult> StorageList([FromRoute(Name = "interface")] string interfaceName, [FromQuery] string? drive, [FromQuery] string? folder,
        [FromQuery] string? cursor, [FromQuery] int? pageSize, CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        var page = await catalog.ListAsync(string.IsNullOrWhiteSpace(drive) ? null : drive, string.IsNullOrWhiteSpace(folder) ? null : ParseKey(folder), false, cursor,
            Math.Clamp(pageSize ?? 100, 1, IStorageProvider.MaxPageSize), ct);
        return Ok(new { items = page.Items.Select(i => StorageEntry(catalog, (IStorageRecord?)i.Folder ?? i.File!)), cursor = page.Cursor });
    }

    /// <summary>Makes a folder in a drive.</summary>
    [HttpPost("storage/folders")]
    [Authorize]
    public async Task<IActionResult> StorageCreateFolder([FromRoute(Name = "interface")] string interfaceName, [FromBody] StorageFolderRequest request, CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        var made = await catalog.CreateFolderAsync(string.IsNullOrWhiteSpace(request.Drive) ? null : request.Drive,
            string.IsNullOrWhiteSpace(request.Parent) ? null : ParseKey(request.Parent), (request.Name ?? "").Trim(), User.Identity?.Name, ct);
        return Ok(StorageEntry(catalog, made));
    }

    /// <summary>Renames a file or folder (in its storage too, where it has names).</summary>
    [HttpPut("storage/items/{key}/name")]
    [Authorize]
    public async Task<IActionResult> StorageRename([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "key")] string key,
        [FromBody] StorageRenameRequest request, CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        var item = await StorageItem(catalog, key, ct);
        return Ok(StorageEntry(catalog, await catalog.RenameAsync(item.Id, (request.Name ?? "").Trim(), User.Identity?.Name, ct)));
    }

    /// <summary>Moves files and folders into a folder of their drive (none for its top), one at a time.</summary>
    [HttpPost("storage/move")]
    [Authorize]
    public async Task<IActionResult> StorageMove([FromRoute(Name = "interface")] string interfaceName, [FromBody] StorageItemsRequest request, CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        var folder = string.IsNullOrWhiteSpace(request.Folder) ? null : ParseKey(request.Folder);
        foreach (var key in (request.Items ?? []).Distinct(StringComparer.Ordinal))
            await catalog.MoveAsync((await StorageItem(catalog, key, ct)).Id, folder, User.Identity?.Name, ct);
        return NoContent();
    }

    /// <summary>
    /// Copies a file into a folder of any drive, as a new file with its type, tags and metadata
    /// (not its links); its file type's fields are copied too, keyed by the copy.
    /// </summary>
    /// <response code="200">The copy, as the explorer lists it.</response>
    [HttpPost("storage/copy")]
    [Authorize]
    public async Task<IActionResult> StorageCopy([FromRoute(Name = "interface")] string interfaceName, [FromBody] StorageSendRequest request, CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        var item = await StorageItem(catalog, request.Item, ct);
        if (item is not FileRecord file)
            throw ApiException.BadRequest("Only files are copied; a folder can't be.");
        var copy = await catalog.CopyAsync(file.Id, string.IsNullOrWhiteSpace(request.Drive) ? null : request.Drive,
            string.IsNullOrWhiteSpace(request.Folder) ? null : ParseKey(request.Folder), null, User.Identity?.Name, ct);
        await CopyFields(interfaceName, file.Id, copy, ct);
        return Ok(StorageEntry(catalog, copy));
    }

    /// <summary>Moves a file into a folder of another drive, keeping its key, links and details (into its own drive, it's a move).</summary>
    /// <response code="200">The file where it is now, as the explorer lists it.</response>
    [HttpPost("storage/transfer")]
    [Authorize]
    public async Task<IActionResult> StorageTransfer([FromRoute(Name = "interface")] string interfaceName, [FromBody] StorageSendRequest request, CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        var item = await StorageItem(catalog, request.Item, ct);
        if (item is not FileRecord file)
            throw ApiException.BadRequest("Only files move to another drive; a folder moves within its own.");
        var moved = await catalog.TransferAsync(file.Id, string.IsNullOrWhiteSpace(request.Drive) ? null : request.Drive,
            string.IsNullOrWhiteSpace(request.Folder) ? null : ParseKey(request.Folder), User.Identity?.Name, ct);
        return Ok(StorageEntry(catalog, moved));
    }

    /// <summary>A copy's file type fields: the original's record of its type, under the copy's key. Nothing when it has none, or its type isn't a record type here.</summary>
    private async Task CopyFields(string interfaceName, Key original, FileRecord copy, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(copy.FileType))
            return;
        Target target;
        try
        {
            target = Resolve(interfaceName, copy.FileType.Trim());
        }
        catch (ApiException)
        {
            return;
        }
        if (!target.Type.IsDefined(typeof(DbFileTypeAttribute), inherit: false) || await target.Service.FetchAsync(target.Type, original, ct) is not { } record)
            return;
        var fields = ReadRecord(JsonSerializer.SerializeToElement(record, target.Type, SerializerOptions), target.Type);
        fields.Id = copy.Id;
        await target.Service.InsertAsync(fields, ct);
    }

    /// <summary>Deletes (hides) files and folders.</summary>
    [HttpPost("storage/delete")]
    [Authorize]
    public async Task<IActionResult> StorageDelete([FromRoute(Name = "interface")] string interfaceName, [FromBody] StorageItemsRequest request, CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        foreach (var key in (request.Items ?? []).Distinct(StringComparer.Ordinal))
            await catalog.DeleteAsync((await StorageItem(catalog, key, ct)).Id, User.Identity?.Name, ct);
        return NoContent();
    }

    /// <summary>A file's or folder's details: its entry, drive, path, status, who added it and when, tags and metadata.</summary>
    [HttpGet("storage/items/{key}")]
    [Authorize]
    public async Task<IActionResult> StorageDetails([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "key")] string key, CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        var item = await StorageItem(catalog, key, ct);
        return Ok(new
        {
            entry = StorageEntry(catalog, item), drive = item.Storage?.Trim() ?? "", path = item.Path, status = item.Status,
            uploadedAt = item.UploadedAt, uploadedBy = item.UploadedBy, tags = item.Tags.ToList(), metadata = item.Metadata.ToDictionary(m => m.Key, m => m.Value)
        });
    }

    /// <summary>What happened to a file or folder, oldest first.</summary>
    [HttpGet("storage/items/{key}/history")]
    [Authorize]
    public async Task<IActionResult> StorageHistory([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "key")] string key, CancellationToken ct)
    {
        var catalog = CatalogFor(interfaceName);
        var item = await StorageItem(catalog, key, ct);
        return Ok((await catalog.EventsAsync(item.Id, ct)).Select(e => new { action = e.Action, at = e.At, by = e.By, detail = e.Detail }));
    }

    /// <summary>The file or folder with the key, if the caller may see it.</summary>
    private static async Task<IStorageRecord> StorageItem(IFileCatalog catalog, string key, CancellationToken ct)
    {
        var id = ParseKey(key);
        return (IStorageRecord?)await catalog.GetFileAsync(id, ct) ?? await catalog.GetFolderAsync(id, ct)
            ?? throw ApiException.NotFound($"No file or folder with key '{key}'.");
    }

    /// <summary>An item as the explorer lists it, with what the caller may do with it (as the catalog's rules would allow).</summary>
    private object StorageEntry(IFileCatalog catalog, IStorageRecord record)
    {
        var by = User.Identity?.Name;
        var storage = record.Storage?.Trim() ?? "";
        var file = record as FileRecord;
        var type = string.IsNullOrWhiteSpace(file?.FileType) ? null : file!.FileType!.Trim();
        bool Allows(FileAction action) => catalog.Allows(new FileChange(action, storage, record, null, by, type));
        return new
        {
            id = FormatKey(record.Id), name = file?.FileName ?? ((FolderRecord)record).Name, folder = file is null, size = file?.Size,
            modifiedAt = file?.ExternalModifiedAt ?? record.UploadedAt, mimeType = file?.MimeType, fileType = type,
            can = new { rename = Allows(FileAction.Rename), move = Allows(FileAction.Move), delete = Allows(FileAction.Delete) }
        };
    }
    #endregion

    #region Related records
    /// <summary>
    /// The records a record's has-many relation holds (<c>GET api/{interface}/{record}/{key}/{relation}</c>),
    /// such as a product's tags in a many-to-many. Entity Framework data sources only.
    /// </summary>
    /// <response code="200">The related records.</response>
    /// <response code="404">The record or relation doesn't exist.</response>
    [HttpGet("{record}/{key}/{relation}")]
    [Authorize]
    public IActionResult Related([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromRoute(Name = "key")] string key, [FromRoute(Name = "relation")] string relationName)
    {
        var target = Resolve(interfaceName, recordName);
        using var source = target.Service.OpenDataSource();
        var (context, collection) = RelatedCollection(source, target.Type, relationName);
        var record = context.Find(target.Type, FindValues(target.Type, key)) ?? throw ApiException.NotFound($"No {target.Type.Name} '{key}'.");
        return Ok(Load(context, record, collection));
    }

    /// <summary>
    /// The records each of several records' has-many relation holds, by key
    /// (<c>POST api/{interface}/{record}/related/{relation}</c>, the keys as the body): a table's rows at once.
    /// </summary>
    [HttpPost("{record}/related/{relation}")]
    [Authorize]
    public IActionResult RelatedOfMany([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromRoute(Name = "relation")] string relationName, [FromBody] string[] keys)
    {
        var target = Resolve(interfaceName, recordName);
        using var source = target.Service.OpenDataSource();
        var (context, collection) = RelatedCollection(source, target.Type, relationName);
        var result = new Dictionary<string, object[]>();
        foreach (var key in keys.Distinct())
            if (context.Find(target.Type, FindValues(target.Type, key)) is { } record)
                result[key] = Load(context, record, collection);
        return Ok(result);
    }

    /// <summary>
    /// Replaces the records a record's has-many relation holds with the records the body's keys name
    /// (<c>PUT api/{interface}/{record}/{key}/{relation}</c>): for a many-to-many, its join rows.
    /// </summary>
    /// <response code="200">The related records now.</response>
    /// <response code="404">The record, relation or one of the related records doesn't exist.</response>
    [HttpPut("{record}/{key}/{relation}")]
    [Authorize]
    public async Task<IActionResult> SetRelated([FromRoute(Name = "interface")] string interfaceName, [FromRoute(Name = "record")] string recordName,
        [FromRoute(Name = "key")] string key, [FromRoute(Name = "relation")] string relationName, [FromBody] string[] keys, CancellationToken ct)
    {
        var target = Resolve(interfaceName, recordName);
        using var source = target.Service.OpenDataSource();
        var (context, collection) = RelatedCollection(source, target.Type, relationName);
        var record = context.Find(target.Type, FindValues(target.Type, key)) ?? throw ApiException.NotFound($"No {target.Type.Name} '{key}'.");
        Load(context, record, collection);
        if (collection.GetValue(record) is not System.Collections.IList list)
            throw ApiException.BadRequest($"{target.Type.Name}.{collection.Name} isn't a list that can be set.");
        var relatedType = collection.PropertyType.GetGenericArguments()[0];
        list.Clear();
        foreach (var related in keys.Distinct())
            list.Add(context.Find(relatedType, FindValues(relatedType, related)) ?? throw ApiException.NotFound($"No {relatedType.Name} '{related}'."));
        await context.SaveChangesAsync(ct);
        return Ok(list.Cast<object>().ToArray());
    }

    /// <summary>The Entity Framework context, and the record type's has-many property.</summary>
    private static (Microsoft.EntityFrameworkCore.DbContext Context, PropertyInfo Collection) RelatedCollection(IDataSource source, Type type, string relationName)
    {
        if (source is not Microsoft.EntityFrameworkCore.DbContext context)
            throw ApiException.BadRequest("Related records can only be read and set on Entity Framework data sources.");
        var property = type.GetProperties().FirstOrDefault(p => string.Equals(p.Name, relationName, StringComparison.OrdinalIgnoreCase)
            && p.GetCustomAttribute<DbHasManyAttribute>() is { StoreAsCollection: false })
            ?? throw ApiException.NotFound($"{type.Name} has no has-many relation '{relationName}'.");
        return (context, property);
    }

    private static object[] Load(Microsoft.EntityFrameworkCore.DbContext context, object record, PropertyInfo collection)
    {
        var entry = context.Entry(record).Collection(collection.Name);
        if (!entry.IsLoaded)
            entry.Load();
        return entry.CurrentValue is { } items ? items.Cast<object>().ToArray() : [];
    }
    #endregion

    private readonly record struct Target(IDataSourceProvider Service, Type Type);

    private Target Resolve(string interfaceName, string recordName)
    {
        var config = DataSourceResolver.GetConfigForRecord(ToInterfaceName(interfaceName), recordName, out Type? type);
        if (!config.HasValue || type == null)
            throw ApiException.NotFound($"No record type '{recordName}' is registered for '{interfaceName}'.");
        return new(GetService(config.Value), type);
    }

    private IDataSourceProvider ResolveService(string interfaceName)
        => GetService(ResolveConfiguration(interfaceName));

    private IDataSourceProvider GetService(DataSourceConfiguration config)
        => serviceProvider.GetService(config.ServiceType) as IDataSourceProvider
            ?? throw ApiException.NotFound($"The provider '{config.ServiceType.Name}' isn't registered.");

    /// <summary>The provider's <see cref="IDataSourceProvider{TRecord, TKey}"/>, which lists and finds records.</summary>
    private static Type ProviderInterface(IDataSourceProvider service)
        => service.GetType().GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDataSourceProvider<,>))
            ?? throw ApiException.BadRequest($"'{service.GetType().Name}' doesn't support finding records.");

    /// <summary>A record from the body, checked against its type's DataAnnotations (<see cref="Validate"/>).</summary>
    private IRecord ReadRecord(JsonElement body, Type type)
    {
        var record = Deserialize(body, type);
        Validate([record], array: false);
        return record;
    }

    /// <summary>The records of an array body, each checked; every record's problems are reported together.</summary>
    private List<IRecord> ReadRecords(JsonElement body, Type type)
    {
        var records = body.EnumerateArray().Select(e => Deserialize(e, type)).ToList();
        Validate(records, array: true);
        return records;
    }

    private IRecord Deserialize(JsonElement body, Type type)
    {
        if (body.ValueKind != JsonValueKind.Object)
            throw ApiException.BadRequest($"Expected a {type.Name} object.");
        return (IRecord?)body.Deserialize(type, SerializerOptions)
            ?? throw ApiException.BadRequest($"Expected a {type.Name} object.");
    }

    /// <summary>
    /// Checks records against their type's DataAnnotations (the generated models carry
    /// <c>[Required]</c>, <c>[MaxLength]</c>, <c>[MinLength]</c>, <c>[Range]</c>, <c>[EmailAddress]</c>,
    /// <c>[Phone]</c>, <c>[Url]</c> and <c>[RegularExpression]</c>), so a record that breaks them
    /// isn't saved, whoever sends it.
    /// </summary>
    /// <exception cref="RecordValidationException">400: what's wrong, by field (as the JSON names it; <c>[1].email</c> in an array).</exception>
    private void Validate(IReadOnlyList<IRecord> records, bool array)
    {
        Dictionary<string, List<string>> errors = [];
        for (var i = 0; i < records.Count; i++)
        {
            List<ValidationResult> results = [];
            if (Validator.TryValidateObject(records[i], new ValidationContext(records[i]), results, validateAllProperties: true))
                continue;
            foreach (var result in results)
            {
                var members = result.MemberNames.Any() ? result.MemberNames : [""];
                foreach (var member in members)
                {
                    var name = member.Length == 0 ? "" : SerializerOptions.PropertyNamingPolicy?.ConvertName(member) ?? member;
                    var key = array ? $"[{i}]{(name.Length > 0 ? "." + name : "")}" : name;
                    if (!errors.TryGetValue(key, out var list))
                        errors[key] = list = [];
                    list.Add(result.ErrorMessage ?? "Isn't valid.");
                }
            }
        }
        if (errors.Count == 0)
            return;
        var detail = string.Join(" ", errors.SelectMany(e => e.Value).Distinct());
        throw new RecordValidationException(detail, errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
    }

    private static Key ParseKey(string key)
        => KeyJsonConverter.TryParse(key, out var parsed)
            ? parsed
            : throw ApiException.BadRequest($"'{key}' is not a valid key.");

    private static List<IKey> ParseKeys(IEnumerable<string> keys)
        => keys.Select(k => (IKey)ParseKey(k)).ToList();

    /// <summary>
    /// A record type's key from route text. An <see cref="ExternalRecord"/>'s is its key
    /// properties' values, typed as they are: one value, or a composite's separated by commas in
    /// key order (<c>7,2</c>; a text value's own commas only in the last). Others' are as
    /// <see cref="KeyJsonConverter.TryParse"/> reads them.
    /// </summary>
    /// <exception cref="ApiException">400: the text isn't a key of the type, or the type has none (a view).</exception>
    internal static Key ParseKey(string key, Type type)
    {
        if (!ExternalKeys.IsExternal(type))
            return ParseKey(key);
        var count = ExternalKeys.Properties(type).Count;
        if (count == 0)
            throw ApiException.BadRequest($"{type.Name} has no key: it can be listed and queried, not reached by key.");
        var parts = count == 1 ? [key] : key.Split(',', count);
        try
        {
            return Key.Of(ExternalKeys.Values(type, Key.Of([.. parts.Cast<object>()])));
        }
        catch (ArgumentException e)
        {
            throw ApiException.BadRequest($"'{key}' is not a key of {type.Name}: {e.Message}");
        }
    }

    private static List<IKey> ParseKeys(IEnumerable<string> keys, Type type)
        => keys.Select(k => (IKey)ParseKey(k, type)).ToList();

    /// <summary>The key values Entity Framework's <c>Find</c> takes: an external record's typed values, or the <see cref="Key"/>.</summary>
    private static object[] FindValues(Type type, string key)
        => ExternalKeys.IsExternal(type) ? ExternalKeys.Values(type, ParseKey(key, type)) : [ParseKey(key)];

    private static RouteValueDictionary RouteValues(string interfaceName, string? recordName, Key key)
    {
        var values = new RouteValueDictionary { ["interface"] = interfaceName, ["key"] = FormatKey(key) };
        if (recordName != null)
            values["record"] = recordName;
        return values;
    }

    /// <summary>The key as route text, the same form <see cref="KeyJsonConverter"/> writes.</summary>
    private static string FormatKey(Key key)
        => key.IsLong || key.IsInt ? key.LongValue.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : key.IsGuid ? key.GuidValue.ToString()
            // A text key's value, or a composite's values separated by commas.
            : key.IsPlaceholder ? key.ToString()
            : key.ToHexString();

    /// <summary>
    /// Records as <see cref="object"/>s, so the serializer writes each one's runtime type rather
    /// than just the <see cref="IRecord"/> members.
    /// </summary>
    private static object[] AsSerializable(IEnumerable<IRecord> records)
        => records.Cast<object>().ToArray();

    /// <summary>Runs a paged <c>FindAsync</c> on the strongly-typed provider for <typeparamref name="T"/>.</summary>
    private static async Task<IEnumerable<IRecord>> ListAsync<TRecord, TKey, T>(IDataSourceProvider<TRecord, TKey> provider, int skip, int take, CancellationToken ct)
        where TRecord : IRecord
        where TKey : class, IKey
        where T : class, TRecord
        => (await provider.FindAsync<T>((q, _) => Task.FromResult<IEnumerable<T>>(q.Skip(skip).Take(take).ToList()), ct)).Cast<IRecord>();

    /// <summary>Runs a query on the strongly-typed provider for <typeparamref name="T"/>: the page, and the total.</summary>
    private static async Task<RecordPage> QueryAsync<TRecord, TKey, T>(IDataSourceProvider<TRecord, TKey> provider, QueryModel query, QuerySource source, CancellationToken ct)
        where TRecord : IRecord
        where TKey : class, IKey
        where T : class, TRecord
    {
        long total = 0;
        var items = await provider.FindAsync<T>((records, _) =>
        {
            List<T> page;
            try
            {
                total = LinqTranslator.Where(records, query, source).LongCount();
                page = [.. LinqTranslator.Apply(records, query, source)];
            }
            catch (InvalidOperationException)
            {
                // The provider can't translate part of the query: match in memory.
                var all = records.ToList().AsQueryable();
                total = LinqTranslator.Where(all, query, source).LongCount();
                page = [.. LinqTranslator.Apply(all, query, source)];
            }
            return Task.FromResult<IEnumerable<T>>(page);
        }, ct);
        return new RecordPage([.. items.Cast<object>()], total);
    }
}
