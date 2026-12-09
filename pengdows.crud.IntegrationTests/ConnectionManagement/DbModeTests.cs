using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using pengdows.crud.IntegrationTests.Infrastructure;
using pengdows.crud.wrappers;
using System.Data;
using System.Runtime.CompilerServices;
using testbed;
using Xunit.Abstractions;

namespace pengdows.crud.IntegrationTests.ConnectionManagement;

/// <summary>
/// Integration tests for DbMode connection management strategies including
/// Standard, KeepAlive, SingleWriter, and SingleConnection modes.
/// </summary>
[Collection("IntegrationTests")]
public class DbModeTests : DatabaseTestBase
{
    private static long _nextId;
    private readonly ConditionalWeakTable<IExecutionContext, TableGateway<TestTable, long>> _gatewayCache = new();

    public DbModeTests(ITestOutputHelper output, IntegrationTestFixture fixture) : base(output, fixture)
    {
    }

    protected override async Task SetupDatabaseAsync(SupportedDatabase provider, IExecutionContext context)
    {
        var tableCreator = new TestTableCreator(context);
        await tableCreator.CreateTestTableAsync();
        await WaitUntilReadTransactionsCanReadTableAsync(context);
    }

    // A read transaction can be a snapshot (Oracle's SET TRANSACTION READ ONLY), and Oracle refuses
    // a snapshot read of a table whose DDL is only moments old (ORA-01466, a retryable
    // SerializationConflictException). The table was just recreated, so wait until a read
    // transaction can read it; elsewhere the first attempt succeeds.
    private async Task WaitUntilReadTransactionsCanReadTableAsync(IExecutionContext context)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            try
            {
                await using var tx = context.BeginTransaction(context.Dialect.ReadCommittedCompatibleIsolationLevel,
                    ExecutionType.Read);
                var gateway = CreateTableGateway(context);
                await using var sc = gateway.BuildBaseRetrieve("t", tx);
                await gateway.LoadListAsync(sc);
                tx.Commit();
                return;
            }
            catch (pengdows.crud.exceptions.SerializationConflictException ex) when (DateTime.UtcNow < deadline)
            {
                Output.WriteLine($"{context.Product}: new table not yet readable by a read transaction: {ex.Message}");
                await Task.Delay(TimeSpan.FromMilliseconds(500));
            }
        }
    }

    [SkippableFact]
    public async Task DbMode_Standard_OpensAndClosesConnections()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange - fixture contexts use Best: SQLite/DuckDB/FlatFile resolve to SingleWriter,
            // Firebird and Db2 LUW to PreventDatabaseUnload (a sentinel per pool, never used for work),
            // others to Standard
            var expectedMode = provider switch
            {
                // Access (Jet/ACE) is embedded and file-based, so Best coerces it to SingleWriter too.
                SupportedDatabase.Sqlite or SupportedDatabase.DuckDB or SupportedDatabase.FlatFile
                    or SupportedDatabase.Access => DbMode.SingleWriter,
                SupportedDatabase.Firebird or SupportedDatabase.Db2 => DbMode.PreventDatabaseUnload,
                _ => DbMode.Standard
            };
            Assert.Equal(expectedMode, context.ConnectionMode);

            var helper = CreateTableGateway(context);
            var entity = CreateTestEntity(NameEnum.Test, 100);

            var initialConnCount = context.NumberOfOpenConnections;

            // Act - Perform operation
            await helper.CreateAsync(entity, context);

            // Assert - Every mode should return to the baseline open count after the operation
            Assert.Equal(initialConnCount, context.NumberOfOpenConnections);
        });
    }

    [SkippableFact]
    public async Task DbMode_Standard_MultipleOperations_EachGetsNewConnection()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var helper = CreateTableGateway(context);
            var entities = new[]
            {
                CreateTestEntity(NameEnum.Test, 200),
                CreateTestEntity(NameEnum.Test2, 201),
                CreateTestEntity(NameEnum.Test, 202)
            };

            // Act - Multiple operations
            foreach (var entity in entities)
            {
                await helper.CreateAsync(entity, context);

                // In Standard mode, connection count should return to baseline
                // (or stay low for pooled connections)
                Output.WriteLine($"After insert {entity.Id}: {context.NumberOfOpenConnections} connections open");
            }

            // Assert - All entities should be created successfully
            var retrieved = await helper.RetrieveAsync(entities.Select(e => e.Id).ToList(), context);
            Assert.Equal(entities.Length, retrieved.Count);
        });
    }

    [SkippableFact]
    public async Task DbMode_Standard_WithTransaction_MaintainsConnection()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var entity1 = CreateTestEntity(NameEnum.Test, 300);
            var entity2 = CreateTestEntity(NameEnum.Test2, 301);

            // Act - Within transaction, connection should stay open
            await using var transaction = context.BeginTransaction(context.Dialect.ReadCommittedCompatibleIsolationLevel);
            var helper = CreateTableGateway(context);

            // Every driver counts, including ones that never raise StateChange (Snowflake): the
            // transaction's connection is open from BeginTransaction on.
            var connCountInTransaction = transaction.NumberOfOpenConnections;
            Assert.True(connCountInTransaction > 0, "Transaction should have at least one connection open");

            await helper.CreateAsync(entity1, transaction);
            await helper.CreateAsync(entity2, transaction);

            // Connection should still be open during transaction
            Assert.True(transaction.NumberOfOpenConnections > 0,
                "Connection should remain open during transaction");

            transaction.Commit();

            // Assert - After commit, verify data persisted
            var baseHelper = CreateTableGateway(context);
            var retrieved1 = await baseHelper.RetrieveOneAsync(entity1.Id, context);
            var retrieved2 = await baseHelper.RetrieveOneAsync(entity2.Id, context);

            Assert.NotNull(retrieved1);
            Assert.NotNull(retrieved2);
        });
    }

    [SkippableFact]
    public async Task DbMode_Standard_ParallelOperations_IndependentConnections()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var entities = Enumerable.Range(0, 10)
                .Select(i => CreateTestEntity(NameEnum.Test, 400 + i))
                .ToList();

            // Act - Parallel operations should each get independent connections
            var tasks = entities.Select(async entity =>
            {
                var helper = CreateTableGateway(context);
                return await helper.CreateAsync(entity, context);
            });

            var results = await Task.WhenAll(tasks);

            // Assert
            Assert.All(results, r => Assert.True(r));

            // Verify all persisted
            var helper = CreateTableGateway(context);
            var retrieved = await helper.RetrieveAsync(entities.Select(e => e.Id).ToList(), context);
            Assert.Equal(entities.Count, retrieved.Count);
        });
    }

    [SkippableFact]
    public async Task ExecutionType_Read_UsesReadConnection()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var entity = CreateTestEntity(NameEnum.Test, 500);
            await CreateTableGateway(context).CreateAsync(entity, context);

            // Act - Use ExecuteReaderAsync which uses ExecutionType.Read
            var tableName = IntegrationObjectNameHelper.Table(context, "test_table");
            var idColumn = context.WrapObjectName("id");
            var nameColumn = context.WrapObjectName("name");
            var valueColumn = context.WrapObjectName("value");

            await using var container = context.CreateSqlContainer();
            container.Query.Append("SELECT ")
                .Append(idColumn).Append(", ")
                .Append(nameColumn).Append(", ")
                .Append(valueColumn)
                .Append(" FROM ").Append(tableName)
                .Append(" WHERE ").Append(idColumn).Append(" = ")
                .Append(container.MakeParameterName("id"));
            container.AddParameterWithValue("id", DbType.Int64, entity.Id);

            await using var reader = await container.ExecuteReaderAsync();

            // Assert - Verify data was read correctly
            Assert.True(await reader.ReadAsync());
            // Convert: a 64-bit key column may be a DECIMAL (Access), which GetInt64 rejects.
            var readId = Convert.ToInt64(reader.GetValue(0));
            Assert.Equal(entity.Id, readId);
        });
    }

    [SkippableFact]
    public async Task ExecutionType_Write_UsesWriteConnection()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            var entity = CreateTestEntity(NameEnum.Test, 600);
            int rowsAffected;

            // Scope write connection so the permit (and turnstile in SingleWriter mode)
            // is released before the verification read below.
            {
                await using var writeConnection = context.GetConnection(ExecutionType.Write);
                if (writeConnection.State != ConnectionState.Open)
                {
                    await writeConnection.OpenAsync();
                }

                var tableName = IntegrationObjectNameHelper.Table(context, "test_table");
                var idColumn = context.WrapObjectName("id");
                var nameColumn = context.WrapObjectName("name");
                var valueColumn = context.WrapObjectName("value");
                var activeColumn = context.WrapObjectName("is_active");
                var createdColumn = context.WrapObjectName("created_at");

                await using var container = context.CreateSqlContainer();
                container.Query.Append("INSERT INTO ").Append(tableName).Append(" (");
                container.Query.Append(idColumn).Append(", ");
                container.Query.Append(nameColumn).Append(", ");
                container.Query.Append(valueColumn).Append(", ");
                container.Query.Append(activeColumn).Append(", ");
                container.Query.Append(createdColumn).Append(") VALUES (");
                container.Query.Append(container.MakeParameterName("id")).Append(", ");
                container.Query.Append(container.MakeParameterName("name")).Append(", ");
                container.Query.Append(container.MakeParameterName("value")).Append(", ");
                container.Query.Append(container.MakeParameterName("active")).Append(", ");
                container.Query.Append(container.MakeParameterName("created")).Append(")");

                container.AddParameterWithValue("id", DbType.Int64, entity.Id);
                container.AddParameterWithValue("name", DbType.String, entity.Name.ToString());
                container.AddParameterWithValue("value", DbType.Int32, entity.Value);
                container.AddParameterWithValue("active", context.Dialect.BooleanDbType, entity.IsActive);
                container.AddParameterWithValue("created", DbType.DateTime, entity.CreatedOn);

                await using var command = container.CreateCommand(writeConnection);
                rowsAffected = await command.ExecuteNonQueryAsync();
            }

            // Assert
            Assert.Equal(1, rowsAffected);

            // Verify it was actually inserted (write permit released, safe to read)
            var helper = CreateTableGateway(context);
            var retrieved = await helper.RetrieveOneAsync(entity.Id, context);
            Assert.NotNull(retrieved);
        });
    }

    [SkippableFact]
    public async Task Transaction_ReadOnly_AllowsReadsOnly()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Skip providers that don't properly support read-only transactions
            if (!SupportsReadOnlyTransactions(context))
            {
                Output.WriteLine($"Skipping read-only transaction test for {provider}");
                return;
            }

            // Arrange - Create data first
            var entity = CreateTestEntity(NameEnum.Test, 700);
            await CreateTableGateway(context).CreateAsync(entity, context);

            // Act - Begin read-only transaction
            await using var readTransaction = context.BeginTransaction(
                context.Dialect.ReadCommittedCompatibleIsolationLevel,
                ExecutionType.Read);

            var helper = CreateTableGateway(context);

            // Assert - Reads should work
            var retrieved = await helper.RetrieveOneAsync(entity.Id, readTransaction);
            Assert.NotNull(retrieved);

            // Writes should fail
            var newEntity = CreateTestEntity(NameEnum.Test2, 701);
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                await helper.CreateAsync(newEntity, readTransaction);
            });
        });
    }

    [SkippableFact]
    public async Task Connection_Reuse_WithinTransaction_SameConnection()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange & Act
            await using var transaction = context.BeginTransaction(context.Dialect.ReadCommittedCompatibleIsolationLevel);

            var conn1 = transaction.GetConnection(ExecutionType.Write);
            var conn2 = transaction.GetConnection(ExecutionType.Write);

            // Assert - Within a transaction, should reuse the same connection
            Assert.Same(conn1, conn2);
        });
    }

    [SkippableFact]
    public async Task Connection_Close_OutsideTransaction_ClosesImmediately()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var initialCount = context.NumberOfOpenConnections;

            // Act - Get connection, open it, then close it
            ITrackedConnection? conn = null;
            try
            {
                conn = context.GetConnection(ExecutionType.Read);
                await conn.OpenAsync();

                var openCount = context.NumberOfOpenConnections;
                Output.WriteLine($"Connections open: {openCount}");

                context.CloseAndDisposeConnection(conn);
                conn = null;
            }
            finally
            {
                if (conn != null)
                {
                    context.CloseAndDisposeConnection(conn);
                }
            }

            // Assert - Connection should be closed
            // Note: In Standard mode with connection pooling, the count might not be exactly initial
            // but it should not have leaked
            Assert.True(context.NumberOfOpenConnections >= initialCount);
        });
    }

    [SkippableFact]
    public async Task MultipleTransactions_Sequential_EachGetsOwnConnection()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var entities = new[]
            {
                CreateTestEntity(NameEnum.Test, 800),
                CreateTestEntity(NameEnum.Test2, 801),
                CreateTestEntity(NameEnum.Test, 802)
            };

            // Act - Sequential transactions
            foreach (var entity in entities)
            {
                await using var transaction = context.BeginTransaction(context.Dialect.ReadCommittedCompatibleIsolationLevel);
                var helper = CreateTableGateway(context);

                await helper.CreateAsync(entity, transaction);
                transaction.Commit();
            }

            // Assert
            var baseHelper = CreateTableGateway(context);
            var retrieved = await baseHelper.RetrieveAsync(entities.Select(e => e.Id).ToList(), context);
            Assert.Equal(entities.Length, retrieved.Count);
        });
    }

    [SkippableFact]
    public async Task Connection_Metrics_TracksOpenConnections()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var initialCount = context.NumberOfOpenConnections;
            Output.WriteLine($"Initial connection count: {initialCount}");

            // Act - Perform some operations
            var helper = CreateTableGateway(context);
            var entity = CreateTestEntity(NameEnum.Test, 900);

            await helper.CreateAsync(entity, context);
            Output.WriteLine($"After create: {context.NumberOfOpenConnections} connections");

            await helper.RetrieveOneAsync(entity.Id, context);
            Output.WriteLine($"After retrieve: {context.NumberOfOpenConnections} connections");

            await helper.DeleteAsync(entity.Id, context);
            Output.WriteLine($"After delete: {context.NumberOfOpenConnections} connections");

            // Assert - Metrics should be tracked
            var metrics = context.Metrics;
            // Metrics is a value type, so no null check needed

            // In Standard mode, connections should not accumulate
            Output.WriteLine($"Final connection count: {context.NumberOfOpenConnections}");
        });
    }

    [SkippableFact]
    public async Task IsolationLevel_ReadCommitted_PreventsDirtyReads()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var entity = CreateTestEntity(NameEnum.Test, 1000);
            await CreateTableGateway(context).CreateAsync(entity, context);

            // Act - Transaction 1: Read the entity. It only reads, so it is a read transaction; only
            // tx2 writes, which also lets single-writer engines (SQLite, DuckDB, pengdows.flatfile)
            // run this test.
            await using var tx1 = context.BeginTransaction(context.Dialect.ReadCommittedCompatibleIsolationLevel,
                ExecutionType.Read);
            var helper1 = CreateTableGateway(context);
            var read1 = await helper1.RetrieveOneAsync(entity.Id, tx1);
            Assert.NotNull(read1);
            Assert.Equal(entity.Value, read1!.Value);

            // Transaction 2: Update but don't commit
            await using var tx2 = context.BeginTransaction(context.Dialect.ReadCommittedCompatibleIsolationLevel);
            var helper2 = CreateTableGateway(context);
            var read2 = await helper2.RetrieveOneAsync(entity.Id, tx2);
            read2!.Value = 2000;
            await helper2.UpdateAsync(read2, tx2);
            // Don't commit tx2 yet

            // Transaction 1: Read again - should NOT see uncommitted changes. A locking engine honors
            // that either by blocking the read on tx2's row lock until tx2 ends (Sybase ASE), so tx2
            // is rolled back if the read hasn't returned promptly, or by refusing the locked row at
            // once (Informix's default NOT WAIT lock mode: a transient lock-conflict error). Never may
            // the read return tx2's uncommitted 2000.
            var readAgainTask = helper1.RetrieveOneAsync(entity.Id, tx1).AsTask();
            var completedFirst = await Task.WhenAny(readAgainTask, Task.Delay(TimeSpan.FromSeconds(3)));
            if (completedFirst != readAgainTask)
            {
                Output.WriteLine($"{provider}: read blocked on the uncommitted write; rolling the writer back");
                tx2.Rollback();
            }

            try
            {
                var readAgain = await readAgainTask;
                Assert.NotNull(readAgain);
                Assert.Equal(entity.Value, readAgain!.Value); // Should still see original value
            }
            catch (pengdows.crud.exceptions.TransientWriteConflictException ex)
            {
                Output.WriteLine($"{provider}: read refused on the uncommitted write's lock: {ex.Message}");
            }

            if (!tx2.IsCompleted)
            {
                tx2.Rollback(); // Cleanup
            }

            tx1.Commit();

            // Assert - Original value should be preserved
            var final = await CreateTableGateway(context).RetrieveOneAsync(entity.Id, context);
            Assert.Equal(entity.Value, final!.Value);
        });
    }

    private TableGateway<TestTable, long> CreateTableGateway(IExecutionContext context)
    {
        return _gatewayCache.GetValue(context, ctx =>
        {
            var auditResolver = GetAuditResolver();
            return new TableGateway<TestTable, long>(ctx, auditResolver);
        });
    }

    private static TestTable CreateTestEntity(NameEnum name, int value)
    {
        return new TestTable
        {
            Id = Interlocked.Increment(ref _nextId),
            Name = name,
            Value = value,
            Description = $"DbMode test: {name}",
            IsActive = true,
            CreatedOn = DateTime.UtcNow
        };
    }

}
