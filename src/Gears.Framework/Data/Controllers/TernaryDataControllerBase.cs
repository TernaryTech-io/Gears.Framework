using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Gears.Data.Conversion.Extensions;
using Gears.Data.Query;

namespace Gears.Data.Api.Controllers;

/// <summary>
/// The base for the Gears.Data controllers: resolves route interface names and maps the
/// exceptions the controllers and data sources throw for bad requests to JSON error responses
/// (<c>{ "detail": "..." }</c>, with <c>errors</c> by field for a record that fails its
/// DataAnnotations), so the API behaves the same with or without
/// <see cref="ApiExceptionMiddleware"/>.
/// </summary>
/// <param name="dataSourceResolver">Maps route names to registered configurations.</param>
public abstract class TernaryDataControllerBase(IDataSourceProviderResolver dataSourceResolver) : Controller
{
    /// <summary>Maps route names to registered configurations.</summary>
    protected IDataSourceProviderResolver DataSourceResolver => dataSourceResolver;

    /// <summary>Maps the exceptions listed on <see cref="TernaryDataControllerBase"/> to JSON error responses.</summary>
    /// <param name="context">The action context.</param>
    /// <param name="next">Runs the action.</param>
    [NonAction]
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();
        int? status = executed.Exception switch
        {
            ApiException ex => ex.StatusCode,
            RecordNotFoundException => StatusCodes.Status404NotFound,
            ReadOnlyDataSourceException => StatusCodes.Status403Forbidden,
            // The file catalog's rules (a read-only storage, a hold), what a storage can't do, and a file it can't take.
            FileRuleException rule => (int)rule.Refusal,
            StorageNotSupportedException => StatusCodes.Status501NotImplemented,
            FileMissingException => StatusCodes.Status410Gone,
            FileStorageException => StatusCodes.Status400BadRequest,
            JsonException or InvalidTypeException or QueryException => StatusCodes.Status400BadRequest,
            DbUpdateException => StatusCodes.Status409Conflict,
            NotImplementedException or NotSupportedException => StatusCodes.Status501NotImplemented,
            _ => null
        };
        if (status == null || executed.ExceptionHandled)
            return;
        var detail = executed.Exception switch
        {
            ApiException api => api.Detail,
            // The database's own reason (a foreign key or unique index) is in the inner exception.
            DbUpdateException { InnerException: { } inner } => inner.Message,
            _ => executed.Exception!.Message
        };
        executed.Result = new ObjectResult(executed.Exception is RecordValidationException invalid ? new { detail, errors = invalid.Errors } : (object)new { detail })
        {
            StatusCode = status
        };
        executed.ExceptionHandled = true;
    }

    /// <summary>
    /// The configuration registered for the record interface named in the route (train case
    /// without the 'I', so <c>directory-record</c> is <c>IDirectoryRecord</c>).
    /// </summary>
    /// <param name="interfaceName">The route's interface name.</param>
    /// <exception cref="ApiException">404 when no data source is registered for the interface.</exception>
    protected DataSourceConfiguration ResolveConfiguration(string interfaceName)
    {
        var name = ToInterfaceName(interfaceName);
        foreach (var config in DataSourceResolver.RegisteredConfiguration.Values)
        {
            if (string.Equals(config.DataSourceType.RecordInterfaceType()?.Name, name, StringComparison.OrdinalIgnoreCase))
                return config;
        }
        throw ApiException.NotFound($"No data source is registered for '{interfaceName}'.");
    }

    /// <summary>The record interface's type name for a route name (<c>directory-record</c> → <c>IDirectoryRecord</c>).</summary>
    /// <param name="interfaceName">The route's interface name.</param>
    protected static string ToInterfaceName(string interfaceName)
        => "I" + interfaceName.ToPascalCase();
}
