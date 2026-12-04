using Platform.SharedKernel.Persistence;

namespace Platform.Api.Infrastructure;

/// <summary>
/// Counts database work per request. With <c>Diagnostics:QueryHeaders</c> on, responses carry <c>X-Db-Commands</c> and
/// <c>X-Db-Connections</c> (used by the query-budget tests and the load-test script). Requests that run more than
/// <c>Diagnostics:QueryWarningThreshold</c> commands (default 40) are logged as warnings with their route, so an
/// N+1 query shows up in production logs.
/// </summary>
internal static class QueryDiagnostics
{
    public static IApplicationBuilder UseQueryDiagnostics(this WebApplication app)
    {
        var headers = app.Configuration.GetValue("Diagnostics:QueryHeaders", false);
        var threshold = app.Configuration.GetValue("Diagnostics:QueryWarningThreshold", 40);
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Platform.Api.QueryDiagnostics");

        return app.Use(async (http, next) =>
        {
            using var counter = QueryCounter.Begin();
            if (headers)
            {
                http.Response.OnStarting(() =>
                {
                    http.Response.Headers["X-Db-Commands"] = counter.Commands.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    http.Response.Headers["X-Db-Connections"] = counter.Connections.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return Task.CompletedTask;
                });
            }

            await next(http);

            if (counter.Commands > threshold)
            {
                var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? http.Request.Path.Value;
                logger.LogWarning("{Method} {Route} ran {Commands} database commands on {Connections} connections",
                    http.Request.Method, route, counter.Commands, counter.Connections);
            }
        });
    }
}
