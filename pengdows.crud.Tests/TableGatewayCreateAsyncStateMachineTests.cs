using System.Collections.Generic;
#region

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using pengdows.crud.enums;
using pengdows.crud.exceptions;
using pengdows.crud.infrastructure;
using pengdows.crud.fakeDb;
using Xunit;
using System.Linq;

#endregion

namespace pengdows.crud.Tests;

public class TableGatewayCreateAsyncStateMachineTests
{
    private readonly TypeMapRegistry _typeMap;
    private readonly fakeDbFactory _factory;
    private readonly ILogger<TableGateway<TestEntity, int>> _logger;

    public TableGatewayCreateAsyncStateMachineTests()
    {
        _typeMap = new TypeMapRegistry();
        _typeMap.Register<TestEntity>();
        _typeMap.Register<TestEntitySimple>();
        _factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        _logger = new LoggerFactory().CreateLogger<TableGateway<TestEntity, int>>();
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Cancellation_Token()
    {
        var context = new DatabaseContext("test", _factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var entity = new TestEntitySimple { Name = "Test" };

        using var cts = new CancellationTokenSource();
        cts.Cancel(); // Cancel immediately

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => helper.CreateAsync(entity, context, cts.Token).AsTask()
        );
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Null_Entity()
    {
        var context = new DatabaseContext("test", _factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();

        await Assert.ThrowsAsync<ArgumentNullException>(() => helper.CreateAsync(null!, context).AsTask()
        );
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Null_Context()
    {
        var context = new DatabaseContext("test", _factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var entity = new TestEntitySimple { Name = "Test" };

        var result = await helper.CreateAsync(entity, null!);

        Assert.True(result);
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Database_Exception_During_Execution()
    {
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql); // Use separate factory for this test
        var context = new DatabaseContext("test", factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        var entity = new TestEntitySimple { Name = "Test" };

        factory.SetScalarException(new InvalidOperationException("Database connection failed"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => helper.CreateAsync(entity, context).AsTask()
        );
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Zero_Rows_Affected()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Unknown);
        factory.SetNonQueryResult(0); // Zero rows affected
        var context = new DatabaseContext("Data Source=test;EmulatedProduct=Unknown", factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var entity = new TestEntitySimple { Name = "Test" };

        var result = await helper.CreateAsync(entity, context);

        Assert.False(result);
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Multiple_Rows_Affected()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Unknown);
        factory.SetNonQueryResult(2); // Multiple rows affected (unexpected)
        var context = new DatabaseContext("Data Source=test;EmulatedProduct=Unknown", factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var entity = new TestEntitySimple { Name = "Test" };

        var result = await helper.CreateAsync(entity, context);

        Assert.False(result); // Should return false for anything other than exactly 1 row
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Negative_Rows_Affected()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Unknown);
        factory.SetNonQueryResult(-1); // Negative rows affected (unusual but possible)
        var context = new DatabaseContext("Data Source=test;EmulatedProduct=Unknown", factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var entity = new TestEntitySimple { Name = "Test" };

        var result = await helper.CreateAsync(entity, context);

        Assert.False(result);
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Exception_During_ID_Population()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Unknown);
        var context = new DatabaseContext("Data Source=test;EmulatedProduct=Unknown", factory, _typeMap);
        var helper = new TableGateway<TestEntityWithAutoId, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntityWithAutoId, int>>());
        _typeMap.Register<TestEntityWithAutoId>();
        var entity = new TestEntityWithAutoId { Name = "Test" };

        factory.SetNonQueryResult(1);

        // Should not throw even if ID population is skipped (no last-id for Unknown)
        var result = await helper.CreateAsync(entity, context);

        Assert.True(result); // Insert succeeded even if ID population failed
        Assert.Equal(0, entity.Id); // ID remains unchanged
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Disposed_Context()
    {
        var context = new DatabaseContext("test", _factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var entity = new TestEntitySimple { Name = "Test" };

        await context.DisposeAsync(); // Dispose the context

        await Assert.ThrowsAsync<ObjectDisposedException>(() => helper.CreateAsync(entity, context).AsTask()
        );
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Connection_Failure()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        // Set exception before creating context
        factory.SetException(new InvalidOperationException("Connection failed"));

        var context = new DatabaseContext("test", factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var entity = new TestEntitySimple { Name = "Test" };

        await Assert.ThrowsAsync<InvalidOperationException>(() => helper.CreateAsync(entity, context).AsTask()
        );
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Command_Creation_Failure()
    {
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql);
        var context = new DatabaseContext("test", factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var entity = new TestEntitySimple { Name = "Test" };

        // Command creation fails on every connection the create uses (the first is the declared-type
        // probe, TYPE-020, whose own failure is ignored).
        factory.Connections.Clear();
        for (var i = 0; i < 2; i++)
        {
            var connection = new fakeDbConnection { EmulatedProduct = SupportedDatabase.PostgreSql };
            connection.SetFailOnCommand();
            factory.Connections.Add(connection);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => helper.CreateAsync(entity, context).AsTask()
        );
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Transaction_Rollback_On_Exception()
    {
        // Arrange
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql);
        var context = new DatabaseContext("test", factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var entity = new TestEntitySimple { Name = "Test" };

        // Set up factory to throw exception during scalar operations (ID retrieval)
        factory.SetScalarException(new InvalidOperationException("RETURNING failed"));

        // Act & Assert - should propagate the exception
        await Assert.ThrowsAsync<InvalidOperationException>(() => helper.CreateAsync(entity, context).AsTask()
        );
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Timeout_Exception()
    {
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql);
        var context = new DatabaseContext("test", factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var entity = new TestEntitySimple { Name = "Test" };

        factory.SetScalarException(new TimeoutException("Command timeout"));

        await Assert.ThrowsAsync<CommandTimeoutException>(() => helper.CreateAsync(entity, context).AsTask()
        );
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Invalid_Cast_Exception()
    {
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql); // Use separate factory for this test
        var context = new DatabaseContext("test", factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        var entity = new TestEntitySimple { Name = "Test" };

        factory.SetScalarException(new InvalidCastException("Parameter type mismatch"));

        await Assert.ThrowsAsync<InvalidCastException>(() => helper.CreateAsync(entity, context).AsTask()
        );
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_OutOfMemoryException()
    {
        var context = new DatabaseContext("test", _factory, _typeMap);
        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var entity = new TestEntitySimple { Name = "Test" };

        var of = new fakeDbFactory(SupportedDatabase.PostgreSql);
        var octx = new DatabaseContext("test", of, _typeMap);
        var ohelper = new TableGateway<TestEntitySimple, int>(octx,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());
        _typeMap.Register<TestEntitySimple>();
        var oentity = new TestEntitySimple { Name = "Test" };
        of.SetScalarException(new OutOfMemoryException("Out of memory"));

        await Assert.ThrowsAsync<OutOfMemoryException>(() => ohelper.CreateAsync(oentity, octx).AsTask()
        );
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_ThreadAbortException()
    {
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql);
        var context = new DatabaseContext("test", factory, _typeMap);
        _typeMap.Register<TestEntitySimple>();

        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());

        // Set exception AFTER helper creation to avoid consuming during initialization
        // Note: ThreadAbortException is obsolete in .NET Core/.NET 5+, using OperationCanceledException as a substitute
        factory.SetScalarException(new OperationCanceledException("Simulated thread abort"));
        var entity = new TestEntitySimple { Name = "Test" };

        await Assert.ThrowsAsync<OperationCanceledException>(() => helper.CreateAsync(entity, context).AsTask()
        );
    }

    // -------------------------------------------------------------------------
    // CT CreateAsync default path + CT PopulateGeneratedIdAsync (TableGateway.Core.cs)
    // MySQL: SupportsInsertReturning=false, HasSessionScopedLastIdFunction=true
    // → GetGeneratedKeyPlan() = SessionScopedFunction → falls to default path (line 296)
    // → rowsAffected==1 && _idColumn!=null && !IsIdWritable → PopulateGeneratedIdAsync called (line 301)
    // PopulateGeneratedIdAsync: GetLastInsertedIdQuery()="SELECT LAST_INSERT_ID()" → non-empty
    // → fakeDb returns 42 → generatedId non-null → TypeCoercionHelper.ConvertWithCache (lines 361-362)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task CreateAsync_CT_MySql_DefaultPath_PopulatesGeneratedIntId()
    {
        var typeMap = new TypeMapRegistry();
        typeMap.Register<TestEntityWithAutoId>();
        var factory = new fakeDbFactory(SupportedDatabase.MySql);
        var context = new DatabaseContext("Data Source=test;EmulatedProduct=MySql", factory, typeMap);
        var helper = new TableGateway<TestEntityWithAutoId, int>(context);
        var entity = new TestEntityWithAutoId { Name = "Test" };

        // The operation connection returns the generated id as the second result set of the compound INSERT.
        var opConn = new fakeDbConnection();
        opConn.EnqueueMultiResultReader(new[]
        {
            Array.Empty<Dictionary<string, object?>>(),
            new[] { new Dictionary<string, object?> { { "id", 55L } } }
        });
        factory.Connections.Insert(0, opConn);

        // CT overload → CT CreateAsync → default path → CT PopulateGeneratedIdAsync
        var result = await helper.CreateAsync(entity, context, CancellationToken.None);

        Assert.True(result);
        Assert.Equal(55, entity.Id);
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_StackOverflowException()
    {
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql);
        var context = new DatabaseContext("test", factory, _typeMap);
        _typeMap.Register<TestEntitySimple>();

        var helper = new TableGateway<TestEntitySimple, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntitySimple, int>>());

        // Set exception AFTER helper creation to avoid consuming during initialization
        // Note: StackOverflowException cannot be caught in .NET Core/.NET 5+, using OutOfMemoryException as a substitute
        factory.SetScalarException(new OutOfMemoryException("Simulated stack overflow"));

        var entity = new TestEntitySimple { Name = "Test" };

        await Assert.ThrowsAsync<OutOfMemoryException>(() => helper.CreateAsync(entity, context).AsTask()
        );
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Successful_Execution_With_ID_Population()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite); // SQLite supports INSERT RETURNING

        // Set up ID population BEFORE creating DatabaseContext for proper initialization
        factory.SetIdPopulationResult(42, 1);

        var context = new DatabaseContext("test", factory, _typeMap);
        var helper = new TableGateway<TestEntityWithAutoId, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntityWithAutoId, int>>());
        var entity = new TestEntityWithAutoId { Name = "Test" };

        var result = await helper.CreateAsync(entity, context);

        Assert.True(result);
        Assert.Equal(42, entity.Id); // ID should be populated
    }

    [Fact]
    public async Task CreateAsync_Should_Handle_Entity_With_Complex_Properties()
    {
        var context = new DatabaseContext("test", _factory, _typeMap);
        var helper = new TableGateway<TestEntityComplex, int>(context,
            logger: new LoggerFactory().CreateLogger<TableGateway<TestEntityComplex, int>>());
        _typeMap.Register<TestEntityComplex>();

        var entity = new TestEntityComplex
        {
            Name = "Test",
            CreatedOn = DateTime.Now,
            IsActive = true,
            Score = 95.5m
        };

        _factory.SetNonQueryResult(1);

        var result = await helper.CreateAsync(entity, context);

        Assert.True(result);
        var bound = _factory.Connections.Concat(_factory.CreatedConnections)
            .SelectMany(c => c.ExecutedNonQueryCommands.Concat(c.ExecutedReaderCommands))
            .SelectMany(c => c.Parameters)
            .Select(p => p.Value)
            .ToList();
        Assert.Contains("Test", bound);
        // SQLite binds a decimal as a REAL when a double holds it exactly, so 95.5 arrives as 95.5d.
        Assert.Contains(95.5d, bound);
        Assert.Contains(true, bound);
    }
}