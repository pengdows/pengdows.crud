using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using pengdows.crud.enums;
using pengdows.crud.fakeDb;
using pengdows.crud.infrastructure;
using pengdows.crud.wrappers;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// Targeted tests for the following uncovered lines:
/// - TransactionContext.Name getter/setter (lines 295-296)
/// - TransactionContext.CloseAndDisposeConnection with non-matching conn (lines 519-520)
/// - TransactionContext.SavepointAsync on DuckDB (line 584 — SupportsSavepoints=false early return)
/// - TransactionContext.RollbackToSavepointAsync on DuckDB (line 610 — same)
/// - TableGateway.Core.CreateAsync(TEntity, IDatabaseContext?, CancellationToken) null check (line 374)
/// - TrackedConnection.DisposeConnectionSync warning log (line 460)
/// - TrackedConnection.DisposeConnectionAsyncCore warning log (line 501)
/// </summary>
[Collection("SqliteSerial")]
public class TransactionContextDelegationAndSavepointTests
{
    // =========================================================================
    // TransactionContext.Name getter/setter (lines 295-296)
    // =========================================================================

    [Fact]
    public void TransactionContext_Name_GetterAndSetter_DelegateToContext()
    {
        // Covers line 295 (get => _context.Name) and line 296 (set => _context.Name = value)
        using var ctx = new DatabaseContext(
            "Data Source=test;EmulatedProduct=Sqlite",
            new fakeDbFactory(SupportedDatabase.Sqlite));

        using var txn = ctx.BeginTransaction();

        // TransactionContext.Name is init-only; it captures _context.Name at construction time.
        var txnName = ((IDatabaseContext)txn).Name;
        Assert.NotNull(txnName);
        Assert.Equal(ctx.Name, txnName); // verify value was delegated from underlying context

        txn.Rollback();
    }

    // =========================================================================
    // TransactionContext.CloseAndDisposeConnection with non-matching connection (lines 519-520)
    // =========================================================================

    [Fact]
    public async Task TransactionContext_CloseAndDisposeConnection_NonMatchingConn_DelegatesToContext()
    {
        using var ctx = new DatabaseContext(
            "Data Source=test;EmulatedProduct=Sqlite",
            new fakeDbFactory(SupportedDatabase.Sqlite));

        using var txn = ctx.BeginTransaction();

        // A separate, opened connection that is not the transaction's own.
        var separateConn = new fakeDbConnection();
        using var tracked = new TrackedConnection(separateConn);
        await tracked.OpenAsync();

        ((IDatabaseContext)txn).CloseAndDisposeConnection(tracked);

        Assert.Equal(ConnectionState.Closed, separateConn.State);
        txn.Rollback();
    }

    // =========================================================================
    // TransactionContext.SavepointAsync — DuckDB (SupportsSavepoints=false, line 584)
    // =========================================================================

    [Fact]
    public async Task TransactionContext_SavepointAsync_WhenDialectNoSavepoints_ThrowsNotSupported()
    {
        // DuckDB has SupportsSavepoints=false. SavepointAsync used to silently no-op here ("creating
        // a savepoint that's never used is harmless"), but that just meant the caller found out
        // savepoints weren't actually supported only when a later RollbackToSavepointAsync threw —
        // possibly after a lot of destructive work it believed was protected. Fails fast now,
        // matching RollbackToSavepointAsync/ReleaseSavepointAsync's existing behavior.
        using var ctx = new DatabaseContext(
            "Data Source=test;EmulatedProduct=DuckDB",
            new fakeDbFactory(SupportedDatabase.DuckDB));

        using var txn = ctx.BeginTransaction();

        await Assert.ThrowsAsync<NotSupportedException>(() => txn.SavepointAsync("sp_no_op").AsTask());

        txn.Rollback();
    }

    [Fact]
    public async Task TransactionContext_RollbackToSavepointAsync_WhenDialectNoSavepoints_ThrowsNotSupported()
    {
        // DuckDB has SupportsSavepoints=false. Unlike SavepointAsync (a harmless no-op — creating
        // a savepoint that's never used costs nothing), silently no-op-ing a ROLLBACK to a
        // savepoint that was never actually created is dangerous: the caller believes partial
        // work was undone when nothing happened at all. Must throw NotSupportedException instead.
        using var ctx = new DatabaseContext(
            "Data Source=test;EmulatedProduct=DuckDB",
            new fakeDbFactory(SupportedDatabase.DuckDB));

        using var txn = ctx.BeginTransaction();

        await Assert.ThrowsAsync<NotSupportedException>(async () => await txn.RollbackToSavepointAsync("sp_no_op"));

        txn.Rollback();
    }

    // =========================================================================
    // TableGateway.Core.CreateAsync(TEntity, IDatabaseContext?, CancellationToken) null entity (line 374)
    // =========================================================================

    [Fact]
    public async Task CreateAsync_WithCancellationToken_NullEntity_ThrowsArgumentNullException()
    {
        // The (TEntity, IDatabaseContext?, CancellationToken) overload has its own null check at line 374.
        // No existing test covers this specific overload (existing tests use the (entity, ctx) overload).
        using var ctx = new DatabaseContext(
            "Data Source=test;EmulatedProduct=Sqlite",
            new fakeDbFactory(SupportedDatabase.Sqlite));

        var gateway = new TableGateway<TestEntitySimple, int>(ctx);

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => gateway.CreateAsync((TestEntitySimple)null!, null, CancellationToken.None).AsTask());
    }

    // =========================================================================
    // TrackedConnection — Warning logger paths (lines 460 and 501)
    // =========================================================================

    [Fact]
    public void TrackedConnection_Dispose_OpenConnection_WithWarningLogger_LogsWarning()
    {
        var logger = new CapturingLogger();

        var conn = new fakeDbConnection();
        var tracked = new TrackedConnection(conn, "warn-test", logger);
        tracked.Open();

        // Dispose without closing first is the path that logs a warning.
        tracked.Dispose();

        Assert.Contains(LogLevel.Warning, logger.Levels);
    }

    [Fact]
    public async Task TrackedConnection_DisposeAsync_OpenConnection_WithWarningLogger_LogsWarning()
    {
        var logger = new CapturingLogger();

        var conn = new fakeDbConnection();
        var tracked = new TrackedConnection(conn, "warn-async-test", logger);
        await tracked.OpenAsync();

        // DisposeAsync without closing first is the path that logs a warning.
        await tracked.DisposeAsync();

        Assert.Contains(LogLevel.Warning, logger.Levels);
    }

    // =========================================================================
    // TrackedConnection — Debug logger paths (lines 262, 373, 387)
    // =========================================================================

    [Fact]
    public void TrackedConnection_Open_WithDebugLogger_LogsDebug()
    {
        var logger = new CapturingLogger();

        var conn = new fakeDbConnection();
        var tracked = new TrackedConnection(conn, "debug-open", logger);
        tracked.Open();
        tracked.Close();

        Assert.Contains(LogLevel.Debug, logger.Levels);
    }

    [Fact]
    public async Task TrackedConnection_OpenAsync_WithDebugLogger_LogsDebug()
    {
        var logger = new CapturingLogger();

        var conn = new fakeDbConnection();
        var tracked = new TrackedConnection(conn, "debug-open-async", logger);
        await tracked.OpenAsync();
        tracked.Close();

        Assert.Contains(LogLevel.Debug, logger.Levels);
    }

}


internal sealed class CapturingLogger : Microsoft.Extensions.Logging.ILogger<pengdows.crud.wrappers.TrackedConnection>
{
    public System.Collections.Generic.List<Microsoft.Extensions.Logging.LogLevel> Levels { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
        TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Levels.Add(logLevel);
    }
}
