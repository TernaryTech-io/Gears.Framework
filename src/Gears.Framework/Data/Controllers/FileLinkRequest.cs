namespace Gears.Data.Api.Controllers;

/// <summary>A file's link to a record (<c>POST api/{interface}/files/{key}/links</c>): the record's model and id, and what it's linked as.</summary>
/// <param name="RecordType">The record's model: its class name.</param>
/// <param name="RecordKey">The record's id.</param>
/// <param name="Property">What it's linked as (a File property's name, or a word of your own); null for a plain link.</param>
public sealed record FileLinkRequest(string RecordType, string RecordKey, string? Property = null);
