using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Api;

public class ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
{    
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (RecordValidationException ex)
        {
            context.Response.StatusCode = ex.StatusCode;
            await context.Response.WriteAsJsonAsync(new { detail = ex.Detail, errors = ex.Errors });
        }
        catch (ApiException ex)
        {
            context.Response.StatusCode = ex.StatusCode;
            await context.Response.WriteAsJsonAsync(new { detail = ex.Detail });
        }
        catch (DomainException ex)
        {
            context.Response.StatusCode = ex.StatusCode;
            await context.Response.WriteAsJsonAsync(new { detail = ex.Detail });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception serving {Path}", context.Request.Path);
            context.Response.StatusCode = 500;
            await context.Response.WriteAsJsonAsync(new { detail = "Internal server error" });
        }
    }
}