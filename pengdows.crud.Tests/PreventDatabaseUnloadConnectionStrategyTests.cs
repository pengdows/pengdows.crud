#region

using System;
using System.Threading.Tasks;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using pengdows.crud.fakeDb;
using pengdows.crud.infrastructure;
using pengdows.crud.strategies.connection;
using pengdows.crud.@internal;
using Xunit;
using System.Data;

#endregion

namespace pengdows.crud.Tests;

public class PreventDatabaseUnloadConnectionStrategyTests
{

    // Regression guard: GetConnectionAsync must open the connection via OpenAsync, not the
    // blocking sync Open() -- calling Open() from inside an async method is exactly the
    // sync-over-async CLR ThreadPool-starvation pattern the "connection acquisition blocked
    // calling thread under async load" fix was meant to eliminate everywhere. Found as a real
    // regression on the 2.1.0 branch's equivalent (PreventDatabaseUnloadConnectionStrategy)
    // method; this test locks the correct behavior down here too.
    [Fact]
    public async Task GetConnectionAsync_OpensConnectionAsynchronously_NotSynchronously()
    {
        var factory = new fakeDbFactory(SupportedDatabase.SqlServer);
        var cfg = new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=keepalive-asyncopen;EmulatedProduct=SqlServer",
            DbMode = DbMode.KeepAlive,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        await using var ctx = new DatabaseContext(cfg, factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy(ctx);
        var conn = await strategy.GetConnectionAsync(ExecutionType.Read, false);
        try
        {
            var underlying = (fakeDbConnection)((IInternalConnectionWrapper)conn).UnderlyingConnection;
            Assert.Equal(1, underlying.OpenAsyncCount);
            Assert.Equal(0, underlying.OpenCount);
        }
        finally
        {
            conn.Dispose();
        }
    }

    [Fact]
    public async Task GetConnectionAsync_Should_Return_Connection_For_Read_Operations()
    {
        var factory = new fakeDbFactory(SupportedDatabase.SqlServer);
        var context = new DatabaseContext("test", factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        var connection = await strategy.GetConnectionAsync(context, ExecutionType.Read, false);

        Assert.Equal(ConnectionState.Open, connection.State);
    }

    [Fact]
    public async Task GetConnectionAsync_Should_Return_Connection_For_Write_Operations()
    {
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql);
        var context = new DatabaseContext("test", factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        var connection = await strategy.GetConnectionAsync(context, ExecutionType.Write, false);

        Assert.Equal(ConnectionState.Open, connection.State);
    }

    [Fact]
    public async Task GetConnectionAsync_Should_Handle_Shared_Connection_Request()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        var context = new DatabaseContext("test", factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        var connection = await strategy.GetConnectionAsync(context, ExecutionType.Read, true);

        Assert.Equal(ConnectionState.Open, connection.State);
    }


    [Fact]
    public async Task CloseConnectionAsync_Should_Handle_Connection_Cleanup()
    {
        // Arrange
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql);
        var context = new DatabaseContext("test", factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        var connection = await strategy.GetConnectionAsync(context, ExecutionType.Read, false);

        // Act - should not throw
        await strategy.CloseConnectionAsync(connection, context);
        Assert.Null(await Record.ExceptionAsync(() => strategy.CloseConnectionAsync(connection, context)));
    }

    [Fact]
    public async Task CloseConnectionAsync_Should_Handle_Null_Connection()
    {
        // Arrange
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        var context = new DatabaseContext("test", factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        // Act - should not throw
        await strategy.CloseConnectionAsync(null, context);
        Assert.Null(await Record.ExceptionAsync(() => strategy.CloseConnectionAsync(null, context)));
    }

    [Fact]
    public async Task GetConnectionAsync_Should_Maintain_KeepAlive_Sentinel_Connection()
    {
        var factory = new fakeDbFactory(SupportedDatabase.SqlServer);
        var context = new DatabaseContext("test", factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        var connection1 = await strategy.GetConnectionAsync(context, ExecutionType.Read, false);
        var connection2 = await strategy.GetConnectionAsync(context, ExecutionType.Write, false);

        Assert.Equal(ConnectionState.Open, connection1.State);
        Assert.Equal(ConnectionState.Open, connection2.State);
    }


    [Fact]
    public async Task CloseConnectionAsync_Should_Handle_Connection_Close_Failure()
    {
        // Arrange
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        var context = new DatabaseContext("test", factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        var connection = await strategy.GetConnectionAsync(context, ExecutionType.Read, false);

        // Simulate connection close failure
        factory.SetException(new InvalidOperationException("Failed to close connection"));

        // Act - either succeeds silently or propagates InvalidOperationException; must not throw anything else
        var ex = await Record.ExceptionAsync(() => strategy.CloseConnectionAsync(connection, context));
        Assert.True(ex == null || ex is InvalidOperationException,
            $"Expected no exception or InvalidOperationException, got: {ex?.GetType().Name}");
    }

    [Fact]
    public async Task GetConnectionAsync_Should_Work_With_Different_Execution_Types()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Oracle);
        var context = new DatabaseContext("test", factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        var readConnection = await strategy.GetConnectionAsync(context, ExecutionType.Read, false);
        var writeConnection = await strategy.GetConnectionAsync(context, ExecutionType.Write, false);

        Assert.Equal(ConnectionState.Open, readConnection.State);
        Assert.Equal(ConnectionState.Open, writeConnection.State);
    }

    [Fact]
    public async Task Strategy_Should_Handle_Concurrent_Connection_Requests()
    {
        // Arrange
        var factory = new fakeDbFactory(SupportedDatabase.MySql);
        var context = new DatabaseContext("test", factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        // Act - Simulate concurrent requests
        var task1 = strategy.GetConnectionAsync(context, ExecutionType.Read, false);
        var task2 = strategy.GetConnectionAsync(context, ExecutionType.Write, false);
        var task3 = strategy.GetConnectionAsync(context, ExecutionType.Read, true);

        var connections = await Task.WhenAll(task1, task2, task3);

        // Assert - All should succeed
        Assert.All(connections, conn => Assert.NotNull(conn));
    }

    [Fact]
    public async Task GetConnectionAsync_Should_Handle_Context_With_Different_Connection_Strings()
    {
        var factory1 = new fakeDbFactory(SupportedDatabase.SqlServer);
        var factory2 = new fakeDbFactory(SupportedDatabase.PostgreSql);

        var context1 = new DatabaseContext("server=test1", factory1);
        var context2 = new DatabaseContext("host=test2", factory2);

        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        var connection1 = await strategy.GetConnectionAsync(context1, ExecutionType.Read, false);
        var connection2 = await strategy.GetConnectionAsync(context2, ExecutionType.Read, false);

        Assert.NotSame(connection1, connection2);
        Assert.Equal(ConnectionState.Open, connection1.State);
        Assert.Equal(ConnectionState.Open, connection2.State);
    }

    [Fact]
    public async Task CloseConnectionAsync_Should_Handle_Already_Closed_Connection()
    {
        // Arrange
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        var context = new DatabaseContext("test", factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        var connection = await strategy.GetConnectionAsync(context, ExecutionType.Read, false);

        // Close connection first time
        await strategy.CloseConnectionAsync(connection, context);

        // Act - second close should not throw
        await strategy.CloseConnectionAsync(connection, context);
        Assert.Null(await Record.ExceptionAsync(() => strategy.CloseConnectionAsync(connection, context)));
    }

    [Fact]
    public void Strategy_Should_Implement_IDisposable_Pattern()
    {
        // Arrange
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        // Act & Assert - Test disposable pattern
        Assert.True(strategy is IDisposable);
        Assert.True(strategy is IAsyncDisposable);

        // Multiple dispose calls should not throw
        strategy.Dispose();
        strategy.Dispose();
    }

    [Fact]
    public async Task Strategy_Should_Handle_Sentinel_Connection_Failure()
    {
        // Arrange
        var factory = new fakeDbFactory(SupportedDatabase.SqlServer);
        var context = new DatabaseContext("test", factory);
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        // Simulate sentinel connection failure after initial success
        var connection1 = await strategy.GetConnectionAsync(context, ExecutionType.Read, false);
        Assert.NotNull(connection1);

        // Now simulate factory failure
        factory.SetConnectionException(new InvalidOperationException("Sentinel connection lost"));

        // Act - either recovers (returns connection) or propagates InvalidOperationException; must not throw anything else
        var ex = await Record.ExceptionAsync(() => strategy.GetConnectionAsync(context, ExecutionType.Write, false));
        Assert.True(ex == null || ex is InvalidOperationException,
            $"Expected no exception or InvalidOperationException, got: {ex?.GetType().Name}");
    }

    [Fact]
    public void Dispose_Should_Cleanup_Resources()
    {
        // Arrange
        var strategy = new PreventDatabaseUnloadConnectionStrategy();
        Assert.False(strategy.IsDisposed);

        // Act
        strategy.Dispose();

        // Assert: disposed, and a second Dispose is a harmless no-op
        Assert.True(strategy.IsDisposed);
        var second = Record.Exception(() => strategy.Dispose());
        Assert.Null(second);
    }

    [Fact]
    public async Task DisposeAsync_Should_Cleanup_Resources_Async()
    {
        // Arrange
        var strategy = new PreventDatabaseUnloadConnectionStrategy();
        Assert.False(strategy.IsDisposed);

        // Act
        await strategy.DisposeAsync();

        // Assert: disposed, and a second DisposeAsync is a harmless no-op
        Assert.True(strategy.IsDisposed);
        var second = await Record.ExceptionAsync(() => strategy.DisposeAsync().AsTask());
        Assert.Null(second);
    }

    [Fact]
    public void Constructor_Should_Initialize_Strategy()
    {
        // Arrange & Act
        var strategy = new PreventDatabaseUnloadConnectionStrategy();

        // Assert
        Assert.NotNull(strategy);
    }
}
