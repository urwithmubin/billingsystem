using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Platform.SharedKernel.Persistence;

/// <summary>
/// Counts database commands and connection opens for the current unit of work (one HTTP request). A count that grows
/// with the number of rows on a page is an N+1 query. The API reports the counts in response headers when
/// <c>Diagnostics:QueryHeaders</c> is on, and logs a warning for requests over <c>Diagnostics:QueryWarningThreshold</c>.
/// </summary>
public sealed class QueryCounter : DbCommandInterceptor
{
    public sealed class Scope : IDisposable
    {
        private int commands, connections;
        private readonly Scope? parent;

        internal Scope(Scope? parent) => this.parent = parent;

        public int Commands => commands;
        public int Connections => connections;

        internal void Command() => Interlocked.Increment(ref commands);
        internal void Connection() => Interlocked.Increment(ref connections);

        public void Dispose() => Current.Value = parent;
    }

    private static readonly AsyncLocal<Scope?> Current = new();

    public static Scope Begin() => Current.Value = new Scope(Current.Value);

    /// <summary>Called by <see cref="TenantConnectionInterceptor"/> when a pooled connection is opened.</summary>
    public static void ConnectionOpened() => Current.Value?.Connection();

    private static void Count() => Current.Value?.Command();

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Count();
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Count();
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Count();
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Count();
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Count();
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Count();
        return ValueTask.FromResult(result);
    }
}
