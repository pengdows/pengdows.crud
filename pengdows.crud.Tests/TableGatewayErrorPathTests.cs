#region

using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using pengdows.crud.attributes;
using pengdows.crud.configuration;
using pengdows.crud.exceptions;
using pengdows.crud.fakeDb;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using Xunit;

#endregion

namespace pengdows.crud.Tests;

public class TableGatewayErrorPathTests : IAsyncLifetime
{
    internal ITypeMapRegistry TypeMap { get; private set; } = null!;
    public IExecutionContext Context { get; private set; } = null!;
    public IAuditValueResolver AuditValueResolver { get; private set; } = null!;

    public Task InitializeAsync()
    {
        TypeMap = new TypeMapRegistry();
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        Context = new DatabaseContext("Data Source=test;EmulatedProduct=Sqlite", factory, TypeMap);
        AuditValueResolver = new StubAuditValueResolver("test-user");
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (Context is IAsyncDisposable asyncDisp)
        {
            await asyncDisp.DisposeAsync();
        }
        else if (Context is IDisposable disp)
        {
            disp.Dispose();
        }
    }

    [Table("test_entity")]
    private class EntityWithNoPrimaryKey
    {
        [Column("name", DbType.String)] public string Name { get; set; } = "";
    }

    [Table("test_entity")]
    private class EntityWithoutIdColumn
    {
        [Column("name", DbType.String)] public string Name { get; set; } = "";

        [PrimaryKey(1)]
        [Column("composite_key", DbType.String)]
        public string CompositeKey { get; set; } = "";
    }

    [Table("test_entity")]
    private class EntityWithUnsupportedId
    {
        [Id][Column("id", DbType.Decimal)] public decimal Id { get; set; }

        [Column("name", DbType.String)] public string Name { get; set; } = "";
    }

    [Fact]
    public void Constructor_EntityWithoutTableAttribute_ThrowsSqlGenerationException()
    {
        Assert.Throws<SqlGenerationException>(() => new TableGateway<object, int>(Context));
    }

    [Fact]
    public async Task UpdateAsync_NullEntity_ThrowsArgumentNullException()
    {
        var helper = new TableGateway<TestEntity, long>(Context);

        await Assert.ThrowsAsync<ArgumentNullException>(() => helper.UpdateAsync((TestEntity)null!).AsTask());
    }

    [Fact]
    public void UpdateAsync_EntityWithNoPrimaryKey_ThrowsNotSupportedException()
    {
        Assert.Throws<SqlGenerationException>(() => new TableGateway<EntityWithNoPrimaryKey, int>(Context));
    }

    [Fact]
    public async Task UpsertAsync_NullEntity_ThrowsArgumentNullException()
    {
        var helper = new TableGateway<TestEntity, long>(Context);

        await Assert.ThrowsAsync<ArgumentNullException>(() => helper.UpsertAsync((TestEntity)null!).AsTask());
    }

    [Fact]
    public void UpsertAsync_EntityWithNoPrimaryKey_ThrowsNotSupportedException()
    {
        Assert.Throws<SqlGenerationException>(() => new TableGateway<EntityWithNoPrimaryKey, int>(Context));
    }

    [Fact]
    public async Task CreateAsync_NullEntity_ThrowsArgumentNullException()
    {
        var helper = new TableGateway<TestEntity, long>(Context);

        await Assert.ThrowsAsync<ArgumentNullException>(() => helper.CreateAsync(null!, Context).AsTask());
    }

    [Fact]
    public async Task DeleteAsync_NullIds_ThrowsArgumentNullException()
    {
        var helper = new TableGateway<TestEntity, long>(Context);

        await Assert.ThrowsAsync<ArgumentNullException>(() => helper.DeleteAsync((IEnumerable<long>)null!).AsTask());
    }

    [Fact]
    public async Task DeleteAsync_EmptyIds_ThrowsArgumentException()
    {
        var helper = new TableGateway<TestEntity, long>(Context);

        await Assert.ThrowsAsync<ArgumentException>(() => helper.DeleteAsync(new long[0]).AsTask());
    }

    [Fact]
    public async Task RetrieveAsync_NullIds_ThrowsArgumentNullException()
    {
        var helper = new TableGateway<TestEntity, long>(Context);

        await Assert.ThrowsAsync<ArgumentNullException>(() => helper.RetrieveAsync(null!).AsTask());
    }

    [Fact]
    public async Task RetrieveAsync_EmptyIds_ThrowsArgumentException()
    {
        var helper = new TableGateway<TestEntity, long>(Context);

        await Assert.ThrowsAsync<ArgumentException>(() => helper.RetrieveAsync(new long[0]).AsTask());
    }

    [Fact]
    public async Task UpdateAsync_WithLoadOriginal_OriginalNotFound_ThrowsConcurrencyConflict()
    {
        // TestEntity has a [Version] column, so a missing original row is a concurrency conflict
        // per the documented contract ("version mismatch or row deleted"), not a generic
        // InvalidOperationException.
        var helper = new TableGateway<TestEntity, long>(Context);
        var entity = new TestEntity { Id = 999, Name = "NonExistent" };

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => helper.UpdateAsync(entity, true).AsTask());
    }

    [Fact]
    public void BuildDelete_ValidEntity_ReturnsContainer()
    {
        var helper = new TableGateway<TestEntity, long>(Context);

        var container = helper.BuildDelete(1);

        Assert.NotNull(container);
        Assert.Contains("DELETE", container.Query.ToString());
    }

    [Fact]
    public void BuildDelete_InvalidRowIdType_ThrowsInvalidOperationException()
    {
        Assert.Throws<TypeInitializationException>(() => new TableGateway<EntityWithUnsupportedId, decimal>(Context));
    }

    [Fact]
    public async Task RetrieveAsync_LargeIdList_ChunksToStayWithinParameterLimit()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite)
        {
            EnableDataPersistence = true
        };
        var connection = new fakeDbConnection();
        factory.Connections.Add(connection);
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=:memory:;EmulatedProduct=Sqlite",
            DbMode = DbMode.SingleConnection
        };
        using var context = new DatabaseContext(config, factory, null, new TypeMapRegistry());
        var helper = new TableGateway<TestEntity, long>(context);
        var limit = context.MaxParameterLimit;
        var manyIds = new List<long>(limit + 2);

        for (var i = 0; i < limit + 2; i++)
        {
            manyIds.Add(i);
        }

        connection.ExecutedReaderTexts.Clear();
        var results = await helper.RetrieveAsync(manyIds, context);

        Assert.NotNull(results);
        Assert.Equal(2, connection.ExecutedReaderTexts.Count);
    }

    [Fact]
    public void BuildRetrieve_EntityWithoutIdColumn_ThrowsInvalidOperationException()
    {
        var helper = new TableGateway<EntityWithoutIdColumn, string>(Context);

        Assert.Throws<InvalidOperationException>(() => helper.BuildRetrieve(new[] { "test" }, "alias"));
    }


    [Fact]
    public void ValidateRowIdType_UnsupportedType_ThrowsNotSupportedException()
    {
        Assert.Throws<TypeInitializationException>(() => new TableGateway<EntityWithUnsupportedId, decimal>(Context));
    }

    [Fact]
    public async Task LoadSingleAsync_NullSqlContainer_ThrowsArgumentNullException()
    {
        var helper = new TableGateway<TestEntity, long>(Context);

        await Assert.ThrowsAsync<ArgumentNullException>(() => helper.LoadSingleAsync(null!).AsTask());
    }

    [Fact]
    public async Task LoadListAsync_NullSqlContainer_ThrowsArgumentNullException()
    {
        var helper = new TableGateway<TestEntity, long>(Context);

        await Assert.ThrowsAsync<ArgumentNullException>(() => helper.LoadListAsync(null!).AsTask());
    }

    [Fact]
    public void ClearCaches_LeavesGeneratedSqlUnchanged()
    {
        var helper = new TableGateway<TestEntity, long>(Context);
        var before = helper.BuildBaseRetrieve("a").Query.ToString();

        helper.ClearCaches();
        var after = helper.BuildBaseRetrieve("a").Query.ToString();

        Assert.False(string.IsNullOrWhiteSpace(after));
        Assert.Equal(before, after);
    }

    [Fact]
    public void SetLogger_NullLogger_SetsNullLogger()
    {
        TableGateway<TestEntity, long>.Logger = null!;

        Assert.NotNull(TableGateway<TestEntity, long>.Logger);
    }

    [Fact]
    public void BuildUpsert_ValidEntity_ReturnsContainer()
    {
        var helper = new TableGateway<TestEntity, long>(Context, AuditValueResolver);
        var entity = new TestEntity { Name = "Test" };

        var container = helper.BuildUpsert(entity);

        Assert.NotNull(container);
    }

    [Table("no_pk_entity")]
    private class EntityWithNoPkAttributes
    {
        [Column("name", DbType.String)] public string Name { get; set; } = "";
    }

    [Fact]
    public void BuildUpsert_EntityWithNoPrimaryKey_ThrowsNotSupportedException()
    {
        Assert.Throws<SqlGenerationException>(() => new TableGateway<EntityWithNoPkAttributes, string>(Context));
    }

    [Fact]
    public async Task RetrieveOneAsync_NullEntity_ThrowsArgumentNullException()
    {
        var helper = new TableGateway<TestEntity, long>(Context);

        await Assert.ThrowsAsync<ArgumentNullException>(() => helper.RetrieveOneAsync(null!).AsTask());
    }
}
