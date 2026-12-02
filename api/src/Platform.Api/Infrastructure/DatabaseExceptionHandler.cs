using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Api.Infrastructure;

/// <summary>Turns database conflicts into RFC 7807 responses instead of 500s.</summary>
internal sealed class DatabaseExceptionHandler(IProblemDetailsService problems, ILogger<DatabaseExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        (int status, string title)? mapped = exception switch
        {
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "This record was changed by someone else. Reload and try again."),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } =>
                (StatusCodes.Status409Conflict, "A record with the same code already exists."),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation } } =>
                (StatusCodes.Status409Conflict, "This record is referenced by other data."),
            TenantIsolationException => (StatusCodes.Status403Forbidden, "Access denied."),
            PermissionDeniedException => (StatusCodes.Status403Forbidden, "You do not have permission to do this."),
            BusinessRuleException rule => (StatusCodes.Status422UnprocessableEntity, rule.Message),
            _ => null,
        };

        if (mapped is null)
        {
            return false;
        }

        if (exception is TenantIsolationException)
        {
            logger.LogWarning(exception, "Blocked a cross-tenant write");
        }

        http.Response.StatusCode = mapped.Value.status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            Exception = exception,
            ProblemDetails =
            {
                Status = mapped.Value.status,
                Title = mapped.Value.title,
                Extensions = exception is BusinessRuleException { Field: { } field } ? new Dictionary<string, object?> { ["field"] = field } : new Dictionary<string, object?>(),
            },
        });
    }
}
