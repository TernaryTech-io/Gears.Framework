namespace Gears.Data.Api;

public class ApiException(int statusCode, string detail) : Exception(detail)
{
    public int StatusCode { get; } = statusCode;
    public string Detail { get; } = detail;
    public static ApiException Unauthorized(string detail = "Not authenticated") => new(401, detail);
    public static ApiException Forbidden(string detail = "Admin access required") => new(403, detail);
    public static ApiException NotFound(string detail = "Not found") => new(404, detail);
    public static ApiException BadRequest(string detail) => new(400, detail);
    public static ApiException Conflict(string detail) => new(409, detail);
}

/// <summary>
/// A record that fails its DataAnnotations (<c>[Required]</c>, <c>[MaxLength]</c>, <c>[Range]</c>,
/// <c>[EmailAddress]</c>, <c>[RegularExpression]</c>…): 400, with each field's messages in
/// <see cref="Errors"/> (keyed as the JSON names it; <c>[1].email</c> in an array).
/// </summary>
public class RecordValidationException(string detail, IReadOnlyDictionary<string, string[]> errors) : ApiException(400, detail)
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

public class DomainException(int statusCode, string detail) : Exception(detail)
{
    public int StatusCode { get; } = statusCode;
    public string Detail { get; } = detail;
    public static DomainException NotFound(string detail) => new(404, detail);
    public static DomainException BadRequest(string detail) => new(400, detail);
    public static DomainException Forbidden(string detail) => new(403, detail);
    public static DomainException Conflict(string detail) => new(409, detail);
}