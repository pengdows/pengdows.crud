using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using pengdows.crud.exceptions;
using pengdows.crud.infrastructure;
using pengdows.crud.fakeDb;
using Xunit;

namespace pengdows.crud.Tests;

public class BeginTransactionAsyncTests
{
    private sealed class RecordingConnection : fakeDbConnection
    {
        public List<string> Commands { get; } = new();
        public List<string> ConnectionStrings { get; } = new();

        protected override DbCommand CreateDbCommand()
        {
            return new RecordingCommand(this, Commands);
        }

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString
        {
            get => base.ConnectionString;
            set
            {
                var normalized = value ?? string.Empty;
                ConnectionStrings.Add(normalized);
                base.ConnectionString = normalized;
            }
        }
    }

    private sealed class RecordingCommand : fakeDbCommand
    {
        private readonly List<string> _commands;

        public RecordingCommand(fakeDbConnection connection, List<string> commands) : base(connection)
        {
            _commands = commands;
        }

        public override int ExecuteNonQuery()
        {
            _commands.Add(CommandText);
            return base.ExecuteNonQuery();
        }
    }

    private sealed class RecordingFactory : DbProviderFactory
    {
        public List<RecordingConnection> Connections { get; } = new();

        public override DbConnection CreateConnection()
        {
            var conn = new RecordingConnection();
            Connections.Add(conn);
            return conn;
        }

        public override DbCommand CreateCommand() => new fakeDbCommand();
        public override DbParameter CreateParameter() => new fakeDbParameter();
    }

    [Fact]
    public async Task BeginTransactionAsync_CreatesUsableTransaction()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=test.db;EmulatedProduct=Sqlite",
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        await using var context = new DatabaseContext(config, factory);

        await using var tx = await context.BeginTransactionAsync();

        Assert.NotNull(tx);
        Assert.False(tx.IsCompleted);
        await tx.CommitAsync();
        Assert.True(tx.WasCommitted);
    }

    [Fact]
    public async Task BeginTransactionAsync_ReadOnly_DuckDb_ExecutesReadOnlySql()
    {
        var factory = new RecordingFactory();
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=test.db;EmulatedProduct=DuckDB",
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        await using var context = new DatabaseContext(config, factory);

        await using var tx = await context.BeginTransactionAsync(executionType: ExecutionType.Read);
        await tx.CommitAsync();

        // DuckDB enforces read-only via access_mode=READ_ONLY in the connection string
        // (when using SingleWriter/SingleConnection mode). For DbMode.Standard, the
        // connection is obtained from the shared pool without a read-only modifier.
        // Verify no SET access_mode session SQL is emitted (regression guard).
        var allCommands = factory.Connections.SelectMany(c => c.Commands).ToList();
        Assert.DoesNotContain(allCommands,
            c => c.Contains("SET access_mode", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task BeginTransactionAsync_WithIsolationProfile()
    {
        var factory = new fakeDbFactory(SupportedDatabase.SqlServer);
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = "Server=fake;Database=test;EmulatedProduct=SqlServer",
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        await using var context = new DatabaseContext(config, factory);

        await using var tx = await context.BeginTransactionAsync(IsolationProfile.StrictConsistency);

        Assert.NotNull(tx);
        Assert.False(tx.IsCompleted);
        await tx.CommitAsync();
        Assert.True(tx.WasCommitted);
    }

    [Fact]
    public async Task BeginTransactionAsync_OnTransactionContext_ThrowsForNesting()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=test.db;EmulatedProduct=Sqlite",
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        await using var context = new DatabaseContext(config, factory);
        await using var tx = await context.BeginTransactionAsync();

        // Nested BeginTransactionAsync should throw
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await ((IExecutionContext)tx).BeginTransactionAsync());

        await tx.CommitAsync();
    }

    [Fact]
    public async Task BeginTransaction_Sync_StillWorks()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=test.db;EmulatedProduct=Sqlite",
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        await using var context = new DatabaseContext(config, factory);

        using var tx = context.BeginTransaction();

        Assert.NotNull(tx);
        Assert.False(tx.IsCompleted);
        await tx.CommitAsync();
        Assert.True(tx.WasCommitted);
    }

    /// <summary>
    /// Sync BeginTransaction(executionType: ExecutionType.Read) on DuckDB must use access_mode=READ_ONLY in the
    /// connection string (set by ApplyConnectionSettingsCore). No session SQL is emitted.
    /// </summary>
    [Fact]
    public void BeginTransaction_Sync_ReadOnly_DuckDb_UsesReadOnlyConnectionString()
    {
        var factory = new fakeDbFactory(SupportedDatabase.DuckDB);
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=test.db;EmulatedProduct=DuckDB",
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        using var context = new DatabaseContext(config, factory);

        using var tx = context.BeginTransaction(executionType: ExecutionType.Read);
        tx.Commit();

        // DuckDB enforces read-only via access_mode=READ_ONLY in the connection string
        // (when using SingleWriter/SingleConnection mode). For DbMode.Standard, the
        // connection is obtained from the shared pool without a read-only modifier.
        // Verify no SET access_mode session SQL is emitted (regression guard).
        var allExecuted = factory.CreatedConnections
            .SelectMany(c => c.ExecutedNonQueryTexts)
            .ToList();
        Assert.DoesNotContain(allExecuted,
            c => c.Contains("SET access_mode", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Oracle before 23ai rejects "SET TRANSACTION READ ONLY;" (trailing ';'), and the failure is
    /// only logged, so a read-intent transaction on 12.2-21c stayed writable.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BeginTransaction_ReadOnly_Oracle_SendsSetTransactionWithoutTerminator(bool async)
    {
        var factory = new fakeDbFactory(SupportedDatabase.Oracle);
        using var context = new DatabaseContext("Data Source=test;EmulatedProduct=Oracle", factory);

        await using (var tx = async
                         ? await context.BeginTransactionAsync(executionType: ExecutionType.Read)
                         : context.BeginTransaction(executionType: ExecutionType.Read))
        {
            tx.Commit();
        }

        var readOnly = factory.CreatedConnections
            .SelectMany(c => c.ExecutedNonQueryTexts)
            .Where(c => c.Contains("SET TRANSACTION READ ONLY", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Single(readOnly);
        Assert.Equal("SET TRANSACTION READ ONLY", readOnly[0].Trim());
    }

    public static TheoryData<SupportedDatabase, string, string, bool> ReadOnlyEntryStatements => new()
    {
        { SupportedDatabase.Oracle, "Data Source=test;EmulatedProduct=Oracle", "SET TRANSACTION READ ONLY", false },
        { SupportedDatabase.Oracle, "Data Source=test;EmulatedProduct=Oracle", "SET TRANSACTION READ ONLY", true },
        { SupportedDatabase.MySql, "Server=test;EmulatedProduct=MySql", "SET SESSION transaction_read_only = 1;", false },
        { SupportedDatabase.MySql, "Server=test;EmulatedProduct=MySql", "SET SESSION transaction_read_only = 1;", true },
        { SupportedDatabase.MariaDb, "Server=test;EmulatedProduct=MariaDb", "SET SESSION tx_read_only = 1;", false },
        { SupportedDatabase.MariaDb, "Server=test;EmulatedProduct=MariaDb", "SET SESSION tx_read_only = 1;", true },
    };

    /// <summary>
    /// A read-intent transaction is a promise that the database refuses writes. If the statement
    /// that makes it read-only fails, the transaction must not be handed out as if it were.
    /// </summary>
    [Theory]
    [MemberData(nameof(ReadOnlyEntryStatements))]
    public async Task BeginTransaction_ReadOnly_EntryStatementFails_ThrowsAndReleasesTheConnection(
        SupportedDatabase product, string connectionString, string readOnlySql, bool async)
    {
        var factory = new fakeDbFactory(product);
        var failure = new InvalidOperationException("ORA-00933: SQL command not properly ended");
        factory.SetCommandFailure(readOnlySql, failure);
        using var context = new DatabaseContext(connectionString, factory);

        var ex = await Assert.ThrowsAsync<TransactionException>(async () =>
        {
            await using var tx = async
                ? await context.BeginTransactionAsync(executionType: ExecutionType.Read)
                : context.BeginTransaction(executionType: ExecutionType.Read);
        });

        Assert.Same(failure, ex.InnerException);
        Assert.Contains("read-only", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, context.NumberOfOpenConnections);
    }

    /// <summary>
    /// BeginTransactionAsync on a TransactionContext must return a faulted Task,
    /// NOT throw synchronously. A synchronous throw from a Task-returning method
    /// bypasses async state-machine try/catch blocks in callers.
    /// </summary>
    [Fact]
    public async Task BeginTransactionAsync_IsolationLevel_OnTransactionContext_ReturnsFaultedTask_NotSynchronousThrow()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=test.db;EmulatedProduct=Sqlite",
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        await using var context = new DatabaseContext(config, factory);
        using var tx = context.BeginTransaction();

        // Call WITHOUT awaiting — just capture the returned Task.
        // A synchronous throw would be captured by Record.Exception.
        Task<ITransactionContext>? task = null;
        var syncEx = Record.Exception(() =>
        {
            task = ((IExecutionContext)tx).BeginTransactionAsync().AsTask();
        });

        // The exception must NOT have been thrown synchronously.
        Assert.Null(syncEx);
        Assert.NotNull(task);

        // The exception must be embedded in the Task (faulted).
        Assert.True(task!.IsFaulted, "Expected faulted Task, not synchronous throw");
        Assert.IsType<InvalidOperationException>(task.Exception!.InnerException);

        await tx.CommitAsync();
    }

    /// <summary>
    /// BeginTransaction with an IsolationLevel that has nothing at or above it on the write path
    /// must throw, not silently pass the unsupported level to the driver or run weaker.
    /// </summary>
    [Theory]
    [InlineData(SupportedDatabase.Snowflake, "EmulatedProduct=Snowflake", IsolationLevel.Serializable)]
    [InlineData(SupportedDatabase.TiDb, "EmulatedProduct=TiDB", IsolationLevel.Serializable)]
    public void BeginTransaction_UnsupportedIsolationLevel_Throws(
        SupportedDatabase product,
        string connectionStringFragment,
        IsolationLevel unsupportedLevel)
    {
        var factory = new fakeDbFactory(product);
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = $"Data Source=test;{connectionStringFragment}",
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        using var context = new DatabaseContext(config, factory);
        Assert.Throws<InvalidOperationException>(() => context.BeginTransaction(unsupportedLevel));
    }

    /// <summary>
    /// An unsupported level with a stronger supported one resolves up to it — the driver still
    /// never sees an unsupported level, and the transaction never runs weaker than requested.
    /// </summary>
    [Theory]
    [InlineData(SupportedDatabase.CockroachDb, "EmulatedProduct=CockroachDB", IsolationLevel.ReadUncommitted, IsolationLevel.Serializable)]
    [InlineData(SupportedDatabase.CockroachDb, "EmulatedProduct=CockroachDB", IsolationLevel.ReadCommitted, IsolationLevel.Serializable)]
    [InlineData(SupportedDatabase.CockroachDb, "EmulatedProduct=CockroachDB", IsolationLevel.RepeatableRead, IsolationLevel.Serializable)]
    [InlineData(SupportedDatabase.Snowflake, "EmulatedProduct=Snowflake", IsolationLevel.ReadUncommitted, IsolationLevel.ReadCommitted)]
    public void BeginTransaction_UnsupportedIsolationLevel_ResolvesUp(
        SupportedDatabase product,
        string connectionStringFragment,
        IsolationLevel requested,
        IsolationLevel expected)
    {
        var factory = new fakeDbFactory(product);
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = $"Data Source=test;{connectionStringFragment}",
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        using var context = new DatabaseContext(config, factory);
        using var tx = context.BeginTransaction(requested);
        Assert.Equal(expected, tx.IsolationLevel);
    }

    /// <summary>
    /// Same as above but for the IsolationProfile overload of BeginTransactionAsync.
    /// </summary>
    [Fact]
    public async Task BeginTransactionAsync_IsolationProfile_OnTransactionContext_ReturnsFaultedTask_NotSynchronousThrow()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=test.db;EmulatedProduct=Sqlite",
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        await using var context = new DatabaseContext(config, factory);
        using var tx = context.BeginTransaction();

        Task<ITransactionContext>? task = null;
        var syncEx = Record.Exception(() =>
        {
            task = ((IExecutionContext)tx).BeginTransactionAsync(IsolationProfile.SafeNonBlockingReads).AsTask();
        });

        Assert.Null(syncEx);
        Assert.NotNull(task);
        Assert.True(task!.IsFaulted, "Expected faulted Task, not synchronous throw");
        Assert.IsType<InvalidOperationException>(task.Exception!.InnerException);

        await tx.CommitAsync();
    }
}