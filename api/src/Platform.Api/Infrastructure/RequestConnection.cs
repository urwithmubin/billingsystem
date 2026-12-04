using Microsoft.EntityFrameworkCore;
using Platform.SharedKernel.Persistence;

namespace Platform.Api.Infrastructure;

/// <summary>
/// Opens the request's database connection once, for the whole API request. Without this EF opens and closes a pooled
/// connection around every query, and each open costs an extra round trip to set the tenant for row-level security.
/// The connection goes back to the pool when the request's DbContext is disposed. The tenant is re-checked before each
/// command (see <see cref="TenantConnectionInterceptor"/>), so code that switches tenant mid-request stays correct.
/// Turn it off with <c>Database:ConnectionPerRequest=false</c> if the pool runs short under very high concurrency.
/// </summary>
internal static class RequestConnection
{
    public static IApplicationBuilder UseRequestConnection(this WebApplication app) =>
        !app.Configuration.GetValue("Database:ConnectionPerRequest", true) ? app : app.UseWhen(http => http.Request.Path.StartsWithSegments("/api"), branch => branch.Use(async (http, next) =>
        {
            var db = http.RequestServices.GetRequiredService<PlatformDbContext>();
            await db.Database.OpenConnectionAsync(http.RequestAborted);
            await next(http);
        }));
}
