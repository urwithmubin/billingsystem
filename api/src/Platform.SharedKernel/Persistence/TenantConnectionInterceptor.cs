using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Platform.SharedKernel.Tenancy;

namespace Platform.SharedKernel.Persistence;

/// <summary>
/// Sets the PostgreSQL session variable <c>app.tenant_id</c> when a connection opens, so row-level security policies
/// only expose the current tenant's rows. Npgsql resets session state when a pooled connection is returned, so the
/// value never leaks to another request.
/// <para>
/// A connection can stay open across several commands (a transaction, or an API request, which keeps one connection
/// for its whole lifetime). The tenant can change in between, for example inside <see cref="TenantScope.Begin"/>, so
/// before each command the value last set on that connection is compared with the current tenant and set again when
/// they differ.
/// </para>
/// </summary>
public sealed class TenantConnectionInterceptor(ITenantContext tenant) : DbConnectionInterceptor, IDbCommandInterceptor
{
    public const string SettingName = "app.tenant_id";

    // The tenant value last set on each open connection. Weak, so closed and collected connections drop out.
    private static readonly ConditionalWeakTable<DbConnection, string> Applied = new();

    private string Current => tenant.TenantId?.ToString() ?? string.Empty;

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        QueryCounter.ConnectionOpened();
        Apply(connection, null, Current);
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        QueryCounter.ConnectionOpened();
        await ApplyAsync(connection, null, Current, cancellationToken);
    }

    public InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Ensure(command);
        return result;
    }

    public async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await EnsureAsync(command, cancellationToken);
        return result;
    }

    public InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Ensure(command);
        return result;
    }

    public async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await EnsureAsync(command, cancellationToken);
        return result;
    }

    public InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Ensure(command);
        return result;
    }

    public async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        await EnsureAsync(command, cancellationToken);
        return result;
    }

    private void Ensure(DbCommand command)
    {
        var current = Current;
        if (command.Connection is { } connection && (!Applied.TryGetValue(connection, out var applied) || applied != current))
            Apply(connection, command.Transaction, current);
    }

    private async Task EnsureAsync(DbCommand command, CancellationToken ct)
    {
        var current = Current;
        if (command.Connection is { } connection && (!Applied.TryGetValue(connection, out var applied) || applied != current))
            await ApplyAsync(connection, command.Transaction, current, ct);
    }

    private static void Apply(DbConnection connection, DbTransaction? transaction, string value)
    {
        using var command = CreateCommand(connection, transaction, value);
        command.ExecuteNonQuery();
        Remember(connection, transaction, value);
    }

    private static async Task ApplyAsync(DbConnection connection, DbTransaction? transaction, string value, CancellationToken ct)
    {
        await using var command = CreateCommand(connection, transaction, value);
        await command.ExecuteNonQueryAsync(ct);
        Remember(connection, transaction, value);
    }

    // A value set inside a transaction is undone if the transaction rolls back, so it is not remembered: the next
    // command sets it again. Outside a transaction it holds until the connection is returned to the pool.
    private static void Remember(DbConnection connection, DbTransaction? transaction, string value)
    {
        if (transaction is null) Applied.AddOrUpdate(connection, value);
        else Applied.Remove(connection);
    }

    private static DbCommand CreateCommand(DbConnection connection, DbTransaction? transaction, string value)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT set_config('{SettingName}', @tenant, false)";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "tenant";
        parameter.Value = value;
        command.Parameters.Add(parameter);
        return command;
    }
}
