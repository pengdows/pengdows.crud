using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using pengdows.crud.IntegrationTests.Infrastructure;
using System.Runtime.CompilerServices;
using testbed;
using Xunit.Abstractions;

namespace pengdows.crud.IntegrationTests.Core;

/// <summary>
/// Comprehensive integration tests for basic CRUD operations across all database providers.
/// Each test method focuses on a specific CRUD operation and runs against all supported databases.
/// </summary>
[Collection("IntegrationTests")]
public class BasicCrudTests : DatabaseTestBase
{
    private static long _nextId;
    private readonly ConditionalWeakTable<IExecutionContext, TableGateway<TestTable, long>> _gatewayCache = new();

    public BasicCrudTests(ITestOutputHelper output, IntegrationTestFixture fixture) : base(output, fixture)
    {
    }

    protected override async Task SetupDatabaseAsync(SupportedDatabase provider, IExecutionContext context)
    {
        // Create test table for each provider
        var tableCreator = new TestTableCreator(context);
        await tableCreator.CreateTestTableAsync();
    }

    [SkippableFact]
    public async Task CreateAsync_WithValidEntity_InsertsRecordSuccessfully()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var helper = CreateTableGateway(context);
            var entity = CreateTestEntity(NameEnum.Test, 42);

            // Act
            var result = await helper.CreateAsync(entity, context);

            // Assert
            Assert.True(result);
            Assert.True(entity.Id > 0); // Should have ID set

            // Verify it was actually inserted
            var retrieved = await helper.RetrieveOneAsync(entity.Id, context);
            Assert.NotNull(retrieved);
            Assert.Equal(entity.Name, retrieved.Name);
            Assert.Equal(entity.Value, retrieved.Value);
        });
    }

    [SkippableFact]
    public async Task RetrieveOneAsync_WithExistingId_ReturnsCorrectEntity()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var helper = CreateTableGateway(context);
            var entity = CreateTestEntity(NameEnum.Test, 99);
            await helper.CreateAsync(entity, context);

            // Act
            var retrieved = await helper.RetrieveOneAsync(entity.Id, context);

            // Assert
            Assert.NotNull(retrieved);
            Assert.Equal(entity.Id, retrieved.Id);
            Assert.Equal(entity.Name, retrieved.Name);
            Assert.Equal(entity.Value, retrieved.Value);
        });
    }

    [SkippableFact]
    public async Task RetrieveOneAsync_WithNonExistentId_ReturnsNull()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var helper = CreateTableGateway(context);
            var nonExistentId = -999999L;

            // Act
            var result = await helper.RetrieveOneAsync(nonExistentId, context);

            // Assert
            Assert.Null(result);
        });
    }

    [SkippableFact]
    public async Task RetrieveAsync_WithMultipleIds_ReturnsMatchingEntities()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var helper = CreateTableGateway(context);
            var entities = new[]
            {
                CreateTestEntity(NameEnum.Test, 10),
                CreateTestEntity(NameEnum.Test, 20),
                CreateTestEntity(NameEnum.Test, 30)
            };

            // Insert test data
            await helper.CreateAsync(entities, context);

            var idsToRetrieve = entities.Take(2).Select(e => e.Id).ToList();

            // Act
            var retrieved = await helper.RetrieveAsync(idsToRetrieve, context);

            // Assert
            Assert.Equal(2, retrieved.Count);
            Assert.All(retrieved, r => Assert.Contains(r.Id, idsToRetrieve));
        });
    }

    [SkippableFact]
    public async Task UpdateAsync_WithValidChanges_UpdatesRecordSuccessfully()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var helper = CreateTableGateway(context);
            var entity = CreateTestEntity(NameEnum.Test, 100);
            await helper.CreateAsync(entity, context);

            // Act - Update the entity
            entity.Name = NameEnum.Test2;
            entity.Value = 999;
            var updateCount = await helper.UpdateAsync(entity, context);

            // Assert
            Assert.Equal(1, updateCount);

            // Verify the update
            var updated = await helper.RetrieveOneAsync(entity.Id, context);
            Assert.NotNull(updated);
            Assert.Equal(entity.Name, updated.Name);
            Assert.Equal(entity.Value, updated.Value);
        });
    }

    [SkippableFact]
    public async Task UpdateAsync_WithNonExistentEntity_ReturnsZero()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var helper = CreateTableGateway(context);
            var entity = CreateTestEntity(NameEnum.Test, 500);
            entity.Id = -999999; // Non-existent ID

            // Act
            var updateCount = await helper.UpdateAsync(entity, context);

            // Assert
            Assert.Equal(0, updateCount);
        });
    }

    [SkippableFact]
    public async Task DeleteAsync_WithExistingId_DeletesRecordSuccessfully()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var helper = CreateTableGateway(context);
            var entity = CreateTestEntity(NameEnum.Test, 200);
            await helper.CreateAsync(entity, context);

            // Act
            var deleteCount = await helper.DeleteAsync(entity.Id, context);

            // Assert
            Assert.Equal(1, deleteCount);

            // Verify it's actually deleted
            var retrieved = await helper.RetrieveOneAsync(entity.Id, context);
            Assert.Null(retrieved);
        });
    }

    [SkippableFact]
    public async Task DeleteAsync_WithMultipleIds_DeletesAllMatching()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var helper = CreateTableGateway(context);
            var entities = new[]
            {
                CreateTestEntity(NameEnum.Test, 301),
                CreateTestEntity(NameEnum.Test, 302),
                CreateTestEntity(NameEnum.Test, 303)
            };

            await helper.CreateAsync(entities, context);

            var idsToDelete = entities.Select(e => e.Id).ToList();

            // Act
            var deleteCount = await helper.DeleteAsync(idsToDelete, context);

            // Assert
            Assert.Equal(3, deleteCount);

            // Verify they're all deleted
            var remaining = await helper.RetrieveAsync(idsToDelete, context);
            Assert.Empty(remaining);
        });
    }

    [SkippableFact]
    public async Task UpsertAsync_WithNewEntity_InsertsRecord()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var helper = CreateTableGateway(context);
            var entity = CreateTestEntity(NameEnum.Test, 400);
            if (!SupportsUpsert(context))
            {
                await Assert.ThrowsAsync<NotSupportedException>(async () => await helper.UpsertAsync(entity, context));
                return;
            }

            // Act
            var upsertCount = await helper.UpsertAsync(entity, context);

            // Assert
            Assert.Equal(1, upsertCount);
            Assert.True(entity.Id > 0);

            // Verify it was inserted
            var retrieved = await helper.RetrieveOneAsync(entity.Id, context);
            Assert.NotNull(retrieved);
            Assert.Equal(entity.Name, retrieved.Name);
        });
    }

    [SkippableFact]
    public async Task UpsertAsync_WithExistingEntity_UpdatesRecord()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            // Arrange
            var helper = CreateTableGateway(context);
            var entity = CreateTestEntity(NameEnum.Test, 500);
            await helper.CreateAsync(entity, context);

            // Act - Upsert with changes
            entity.Name = NameEnum.Test2;
            entity.Value = 999;
            if (!SupportsUpsert(context))
            {
                await Assert.ThrowsAsync<NotSupportedException>(async () => await helper.UpsertAsync(entity, context));
                return;
            }

            var upsertCount = await helper.UpsertAsync(entity, context);

            // Assert - every upsert form reports the one updated row, except MySQL-family
            // ON DUPLICATE KEY UPDATE, which reports an updated row as 2 affected rows.
            if (context.Dialect.SupportsOnDuplicateKey && !context.Dialect.SupportsMerge
                && !context.Dialect.SupportsInsertOnConflict)
            {
                Assert.InRange(upsertCount, 1, 2);
            }
            else
            {
                Assert.Equal(1, upsertCount);
            }

            // Verify it was updated
            var retrieved = await helper.RetrieveOneAsync(entity.Id, context);
            Assert.NotNull(retrieved);
            Assert.Equal(entity.Name, retrieved.Name);
            Assert.Equal(entity.Value, retrieved.Value);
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
            Description = $"Test description for {name}",
            IsActive = true,
            CreatedOn = DateTime.UtcNow
        };
    }
}
