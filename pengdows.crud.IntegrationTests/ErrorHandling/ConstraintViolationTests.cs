using System.Linq;
using pengdows.crud.enums;
using pengdows.crud.exceptions;
using pengdows.crud.infrastructure;
using pengdows.crud.IntegrationTests.Infrastructure;
using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using testbed;
using Xunit.Abstractions;

namespace pengdows.crud.IntegrationTests.ErrorHandling;

/// <summary>
/// Integration tests for database constraint violations including
/// primary key, unique constraint, and foreign key violations.
/// </summary>
[Collection("IntegrationTests")]
public class ConstraintViolationTests : DatabaseTestBase
{
    private static long _nextId;
    private readonly ConditionalWeakTable<IExecutionContext, TableGateway<TestTable, long>> _gatewayCache = new();

    public ConstraintViolationTests(ITestOutputHelper output, IntegrationTestFixture fixture) : base(output, fixture)
    {
    }

    protected override IEnumerable<SupportedDatabase> GetSupportedProviders()
    {
        return base.GetSupportedProviders();
    }

    protected override async Task SetupDatabaseAsync(SupportedDatabase provider, IExecutionContext context)
    {
        if (!context.Dialect.EnforcesConstraints)
        {
            // Constraints are declared but not enforced (Snowflake); every test here is skipped for
            // that capability, so there is no table to set up.
            return;
        }

        var tableCreator = new TestTableCreator(context);
        await tableCreator.CreateTestTableAsync();

        // Create a second table with foreign key for FK tests
        await CreateRelatedTableAsync(provider, context);
    }

    // A constraint name is an identifier, or it is null. A phrase such as "fails" or a quoted or
    // parenthesised fragment from the message text is never a name (see ConstraintNameExtractionTests).
    [SkippableFact]
    public async Task UniqueViolation_ConstraintName_IsAnIdentifierOrNull()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            var helper = CreateTableGateway(context);
            var entity1 = CreateTestEntity(NameEnum.Test, 100);
            await helper.CreateAsync(entity1, context);

            var duplicate = CreateTestEntity(NameEnum.Test2, 200);
            duplicate.Id = entity1.Id;

            var ex = await Assert.ThrowsAsync<UniqueConstraintViolationException>(async () =>
            {
                await using var container = helper.BuildCreate(duplicate, context);
                await container.ExecuteNonQueryAsync();
            });

            AssertNameIsNullOrQuotedInMessage(provider, ex);
        });
    }

    // A reported name is null, or it appears in the message delimited the way providers delimit
    // identifiers: "name", 'name', `name`, (SCHEMA.name) or .name). A bare word such as "fails" from
    // "a foreign key constraint fails" is never delimited, so it is rejected.
    private static void AssertNameIsNullOrQuotedInMessage(SupportedDatabase provider, ConstraintViolationException ex)
    {
        var name = ex.ConstraintName;
        if (name is null)
        {
            return;
        }

        var message = ex.Message;
        var delimitedInMessage =
            message.Contains("\"" + name + "\"", StringComparison.Ordinal) ||
            message.Contains("'" + name + "'", StringComparison.Ordinal) ||
            message.Contains("`" + name + "`", StringComparison.Ordinal) ||
            message.Contains("." + name + ")", StringComparison.Ordinal);
        Assert.True(delimitedInMessage, $"{provider} reported ConstraintName '{name}', which the message does not delimit as a name.");
    }

    // Foreign-key messages carry the word "constraint" in prose ("a foreign key constraint fails" on
    // MySQL), which is exactly where a message-based fallback once produced a phrase as a name.
    [SkippableFact]
    public async Task ForeignKeyViolation_ConstraintName_IsAnIdentifierOrNull()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints || !context.Dialect.EnforcesForeignKeyConstraints)
            {
                Output.WriteLine($"Skipping FK name test for {provider} (foreign keys are not enforced)");
                return;
            }

            var ex = await Assert.ThrowsAsync<ForeignKeyViolationException>(async () =>
            {
                await using var container = context.CreateSqlContainer();
                AppendInsertRelatedTable(container, provider, -99999L, "Related Item");
                await container.ExecuteNonQueryAsync();
            });

            AssertNameIsNullOrQuotedInMessage(provider, ex);
        });
    }

    [SkippableFact]
    public async Task PrimaryKeyViolation_DuplicateId_ThrowsException()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            // Arrange
            var helper = CreateTableGateway(context);
            var entity1 = CreateTestEntity(NameEnum.Test, 100);

            // Create first entity
            await helper.CreateAsync(entity1, context);

            // Act & Assert - Try to insert duplicate ID
            var entity2 = CreateTestEntity(NameEnum.Test2, 200);
            entity2.Id = entity1.Id; // Same ID as first entity

            await Assert.ThrowsAsync<UniqueConstraintViolationException>(async () =>
            {
                await using var container = helper.BuildCreate(entity2, context);
                await container.ExecuteNonQueryAsync();
            });

            // The context stays usable after the failed statement (no poisoned connection).
            var stillThere = await helper.RetrieveOneAsync(entity1.Id, context);
            Assert.Equal(entity1.Value, stillThere?.Value);
        });
    }

    [SkippableFact]
    public async Task PrimaryKeyViolation_DuplicateId_ClassifiesAsUniqueConstraintViolation()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            var helper = CreateTableGateway(context);
            var entity1 = CreateTestEntity(NameEnum.Test, 101);
            await helper.CreateAsync(entity1, context);

            var entity2 = CreateTestEntity(NameEnum.Test2, 201);
            entity2.Id = entity1.Id;

            var ex = await CaptureDatabaseExceptionAsync(async () =>
            {
                await using var container = helper.BuildCreate(entity2, context);
                await container.ExecuteNonQueryAsync();
            });

            Assert.Equal(provider, ex.Database);
            Assert.IsType<UniqueConstraintViolationException>(ex);
            var info = context.GetDialect().AnalyzeException(ExtractInnerProviderException(ex));
            Assert.Equal(DbErrorCategory.ConstraintViolation, info.Category);
            Assert.Equal(DbConstraintKind.Unique, info.ConstraintKind);
            Assert.True(IsUniqueViolation(context, ExtractInnerProviderException(ex)));
        });
    }

    [SkippableFact]
    public async Task PrimaryKeyViolation_ManualInsert_ThrowsException()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            // Arrange
            var id = Interlocked.Increment(ref _nextId);
            var tableName = IntegrationObjectNameHelper.Table(context, "test_table");
            var idColumn = context.WrapObjectName("id");
            var nameColumn = context.WrapObjectName("name");
            var valueColumn = context.WrapObjectName("value");
            var activeColumn = context.WrapObjectName("is_active");
            var createdColumn = context.WrapObjectName("created_at");

            // Insert first record
            await using (var container = context.CreateSqlContainer())
            {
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

                container.AddParameterWithValue("id", DbType.Int64, id);
                container.AddParameterWithValue("name", DbType.String, "Test");
                container.AddParameterWithValue("value", DbType.Int32, 100);
                container.AddParameterWithValue("active", context.Dialect.BooleanDbType, true);
                container.AddParameterWithValue("created", DbType.DateTime, DateTime.UtcNow);

                await container.ExecuteNonQueryAsync();
            }

            // Act & Assert - Try to insert duplicate
            await Assert.ThrowsAsync<UniqueConstraintViolationException>(async () =>
            {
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

                container.AddParameterWithValue("id", DbType.Int64, id); // Same ID
                container.AddParameterWithValue("name", DbType.String, "Test2");
                container.AddParameterWithValue("value", DbType.Int32, 200);
                container.AddParameterWithValue("active", context.Dialect.BooleanDbType, true);
                container.AddParameterWithValue("created", DbType.DateTime, DateTime.UtcNow);

                await container.ExecuteNonQueryAsync();
            });
        });
    }

    [SkippableFact]
    public async Task UniqueConstraint_DuplicateValue_ThrowsException()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            // Skip providers where we can't easily add unique constraints
            if (!context.Dialect.SupportsUniqueConstraints)
            {
                Output.WriteLine($"Skipping unique constraint test for {provider}");
                return;
            }

            // Arrange - Add unique constraint on name field
            await AddUniqueConstraintAsync(provider, context);

            var helper = CreateTableGateway(context);
            var entity1 = CreateTestEntity(NameEnum.Test, 100);
            await helper.CreateAsync(entity1, context);

            // Act & Assert - Try to insert duplicate name
            var entity2 = CreateTestEntity(NameEnum.Test2, 200);
            entity2.Name = entity1.Name; // Same as entity1

            await Assert.ThrowsAsync<UniqueConstraintViolationException>(async () => { await helper.CreateAsync(entity2, context); });
        });
    }

    [SkippableFact]
    public async Task UniqueConstraint_DuplicateValue_ClassifiesAsUniqueConstraintViolation()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            if (!context.Dialect.SupportsUniqueConstraints)
            {
                Output.WriteLine($"Skipping unique constraint test for {provider}");
                return;
            }

            await AddUniqueConstraintAsync(provider, context);

            var helper = CreateTableGateway(context);
            var entity1 = CreateTestEntity(NameEnum.Test, 110);
            await helper.CreateAsync(entity1, context);

            var entity2 = CreateTestEntity(NameEnum.Test2, 210);
            entity2.Name = entity1.Name;

            var ex = await CaptureDatabaseExceptionAsync(() => helper.CreateAsync(entity2, context).AsTask());

            Assert.IsType<UniqueConstraintViolationException>(ex);
            var info = context.GetDialect().AnalyzeException(ExtractInnerProviderException(ex));
            Assert.Equal(DbErrorCategory.ConstraintViolation, info.Category);
            Assert.Equal(DbConstraintKind.Unique, info.ConstraintKind);
            Assert.True(IsUniqueViolation(context, ExtractInnerProviderException(ex)));
        });
    }

    [SkippableFact]
    public async Task ForeignKeyViolation_InvalidReference_ThrowsException()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            // Skip SQLite and TiDB which don't enforce FK by default
            if (!context.Dialect.EnforcesForeignKeyConstraints)
            {
                Output.WriteLine($"Skipping FK test for {provider} (FK not enforced by default)");
                return;
            }

            // Arrange - Try to insert into related table with non-existent parent ID
            var nonExistentId = -99999L;

            // Act & Assert
            await Assert.ThrowsAsync<ForeignKeyViolationException>(async () =>
            {
                await using var container = context.CreateSqlContainer();
                AppendInsertRelatedTable(container, provider, nonExistentId, "Related Item");
                await container.ExecuteNonQueryAsync();
            });
        });
    }

    [SkippableFact]
    public async Task ForeignKeyViolation_InvalidReference_ClassifiesAsConstraintButNotUnique()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            if (!context.Dialect.EnforcesForeignKeyConstraints)
            {
                Output.WriteLine($"Skipping FK test for {provider} (FK not enforced by default)");
                return;
            }

            var ex = await CaptureDatabaseExceptionAsync(async () =>
            {
                await using var container = context.CreateSqlContainer();
                AppendInsertRelatedTable(container, provider, -99999L, "Related Item");
                await container.ExecuteNonQueryAsync();
            });

            Assert.IsType<ForeignKeyViolationException>(ex);
            var info = context.GetDialect().AnalyzeException(ExtractInnerProviderException(ex));
            Assert.Equal(DbErrorCategory.ConstraintViolation, info.Category);
            Assert.Equal(DbConstraintKind.ForeignKey, info.ConstraintKind);
            Assert.False(IsUniqueViolation(context, ExtractInnerProviderException(ex)));
        });
    }

    [SkippableFact]
    public async Task ForeignKeyViolation_DeleteParent_ThrowsException()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            if (!context.Dialect.EnforcesForeignKeyConstraints)
            {
                Output.WriteLine($"Skipping FK delete test for {provider} (FK not enforced by default)");
                return;
            }

            // Arrange - Create parent record
            var helper = CreateTableGateway(context);
            var parent = CreateTestEntity(NameEnum.Test, 300);
            await helper.CreateAsync(parent, context);

            // Create child record
            await using (var container = context.CreateSqlContainer())
            {
                AppendInsertRelatedTable(container, provider, parent.Id, "Child Item");
                await container.ExecuteNonQueryAsync();
            }

            // Act & Assert - Try to delete parent (should fail due to FK)
            await Assert.ThrowsAsync<ForeignKeyViolationException>(async () => { await helper.DeleteAsync(parent.Id, context); });
        });
    }

    [SkippableFact]
    public async Task NotNullViolation_NullRequiredField_ThrowsException()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            var tableName = IntegrationObjectNameHelper.Table(context, "test_table");
            var idColumn = context.WrapObjectName("id");
            var nameColumn = context.WrapObjectName("name");
            var valueColumn = context.WrapObjectName("value");
            var activeColumn = context.WrapObjectName("is_active");
            var createdColumn = context.WrapObjectName("created_at");

            // Act & Assert - Try to insert NULL into NOT NULL column
            await Assert.ThrowsAsync<NotNullViolationException>(async () =>
            {
                await using var container = context.CreateSqlContainer();

                // name is NOT NULL, so this should fail
                container.Query.Append("INSERT INTO ").Append(tableName).Append(" (");
                container.Query.Append(idColumn).Append(", ");
                container.Query.Append(nameColumn).Append(", ");
                container.Query.Append(valueColumn).Append(", ");
                container.Query.Append(activeColumn).Append(", ");
                container.Query.Append(createdColumn).Append(") VALUES (");
                container.Query.Append(container.MakeParameterName("id")).Append(", ");
                container.Query.Append("NULL, "); // NULL in NOT NULL column
                container.Query.Append(container.MakeParameterName("value")).Append(", ");
                container.Query.Append(container.MakeParameterName("active")).Append(", ");
                container.Query.Append(container.MakeParameterName("created")).Append(")");

                container.AddParameterWithValue("id", DbType.Int64, Interlocked.Increment(ref _nextId));
                container.AddParameterWithValue("value", DbType.Int32, 400);
                container.AddParameterWithValue("active", context.Dialect.BooleanDbType, true);
                container.AddParameterWithValue("created", DbType.DateTime, DateTime.UtcNow);

                await container.ExecuteNonQueryAsync();
            });
        });
    }

    [SkippableFact]
    public async Task NotNullViolation_NullRequiredField_ClassifiesAsConstraintButNotUnique()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            var tableName = IntegrationObjectNameHelper.Table(context, "test_table");
            var idColumn = context.WrapObjectName("id");
            var nameColumn = context.WrapObjectName("name");
            var valueColumn = context.WrapObjectName("value");
            var activeColumn = context.WrapObjectName("is_active");
            var createdColumn = context.WrapObjectName("created_at");

            var ex = await CaptureDatabaseExceptionAsync(async () =>
            {
                await using var container = context.CreateSqlContainer();
                container.Query.Append("INSERT INTO ").Append(tableName).Append(" (");
                container.Query.Append(idColumn).Append(", ");
                container.Query.Append(nameColumn).Append(", ");
                container.Query.Append(valueColumn).Append(", ");
                container.Query.Append(activeColumn).Append(", ");
                container.Query.Append(createdColumn).Append(") VALUES (");
                container.Query.Append(container.MakeParameterName("id")).Append(", ");
                container.Query.Append("NULL, ");
                container.Query.Append(container.MakeParameterName("value")).Append(", ");
                container.Query.Append(container.MakeParameterName("active")).Append(", ");
                container.Query.Append(container.MakeParameterName("created")).Append(")");

                container.AddParameterWithValue("id", DbType.Int64, Interlocked.Increment(ref _nextId));
                container.AddParameterWithValue("value", DbType.Int32, 401);
                container.AddParameterWithValue("active", context.Dialect.BooleanDbType, true);
                container.AddParameterWithValue("created", DbType.DateTime, DateTime.UtcNow);

                await container.ExecuteNonQueryAsync();
            });

            Assert.IsType<NotNullViolationException>(ex);
            var info = context.GetDialect().AnalyzeException(ExtractInnerProviderException(ex));
            Assert.Equal(DbErrorCategory.ConstraintViolation, info.Category);
            Assert.Equal(DbConstraintKind.NotNull, info.ConstraintKind);
            Assert.False(IsUniqueViolation(context, ExtractInnerProviderException(ex)));
        });
    }

    [SkippableFact]
    public async Task CheckConstraint_InvalidValue_ThrowsException()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            // Skip providers that don't support CHECK constraints well
            if (!context.Dialect.SupportsCheckConstraints)
            {
                Output.WriteLine($"Skipping CHECK constraint test for {provider}");
                return;
            }

            // Arrange - Add CHECK constraint
            await AddCheckConstraintAsync(provider, context);

            var tableName = IntegrationObjectNameHelper.Table(context, "test_table");
            var idColumn = context.WrapObjectName("id");
            var nameColumn = context.WrapObjectName("name");
            var valueColumn = context.WrapObjectName("value");
            var activeColumn = context.WrapObjectName("is_active");
            var createdColumn = context.WrapObjectName("created_at");

            // Act & Assert - Try to insert value that violates CHECK
            await Assert.ThrowsAsync<CheckConstraintViolationException>(async () =>
            {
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

                container.AddParameterWithValue("id", DbType.Int64, Interlocked.Increment(ref _nextId));
                container.AddParameterWithValue("name", DbType.String, "Test");
                container.AddParameterWithValue("value", DbType.Int32, -100); // Negative value should violate CHECK
                container.AddParameterWithValue("active", context.Dialect.BooleanDbType, true);
                container.AddParameterWithValue("created", DbType.DateTime, DateTime.UtcNow);

                await container.ExecuteNonQueryAsync();
            });
        });
    }

    [SkippableFact]
    public async Task CheckConstraint_InvalidValue_ClassifiesAsCheckConstraint()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            if (!context.Dialect.SupportsCheckConstraints)
            {
                Output.WriteLine($"Skipping CHECK constraint test for {provider}");
                return;
            }

            await AddCheckConstraintAsync(provider, context);

            var tableName = IntegrationObjectNameHelper.Table(context, "test_table");
            var idColumn = context.WrapObjectName("id");
            var nameColumn = context.WrapObjectName("name");
            var valueColumn = context.WrapObjectName("value");
            var activeColumn = context.WrapObjectName("is_active");
            var createdColumn = context.WrapObjectName("created_at");

            var ex = await CaptureDatabaseExceptionAsync(async () =>
            {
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

                container.AddParameterWithValue("id", DbType.Int64, Interlocked.Increment(ref _nextId));
                container.AddParameterWithValue("name", DbType.String, "Test");
                container.AddParameterWithValue("value", DbType.Int32, -100);
                container.AddParameterWithValue("active", context.Dialect.BooleanDbType, true);
                container.AddParameterWithValue("created", DbType.DateTime, DateTime.UtcNow);

                await container.ExecuteNonQueryAsync();
            });

            Assert.IsType<CheckConstraintViolationException>(ex);
            var info = context.GetDialect().AnalyzeException(ExtractInnerProviderException(ex));
            Assert.Equal(DbErrorCategory.ConstraintViolation, info.Category);
            Assert.Equal(DbConstraintKind.Check, info.ConstraintKind);
            Assert.False(IsUniqueViolation(context, ExtractInnerProviderException(ex)));
        });
    }

    [SkippableFact]
    public async Task Transaction_RollbackOnConstraintViolation_LeavesNoSideEffects()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            if (context.Dialect.ReadCommittedCompatibleIsolationLevel != System.Data.IsolationLevel.ReadCommitted)
            {
                Output.WriteLine($"Skipping ReadCommitted transaction test for {provider} (only Serializable isolation is supported)");
                return;
            }

            // Arrange
            var helper = CreateTableGateway(context);
            var validEntity = CreateTestEntity(NameEnum.Test, 500);

            // Act
            try
            {
                await using var transaction = context.BeginTransaction(IsolationLevel.ReadCommitted);
                var txHelper = CreateTableGateway(context);

                // Insert valid entity
                await txHelper.CreateAsync(validEntity, transaction);

                // Try to insert duplicate ID (should fail)
                var duplicateEntity = CreateTestEntity(NameEnum.Test2, 501);
                duplicateEntity.Id = validEntity.Id;

                await using var container = txHelper.BuildCreate(duplicateEntity, transaction);
                await container.ExecuteNonQueryAsync(); // This should throw

                transaction.Commit(); // Should never reach here
            }
            catch (DatabaseException)
            {
                // Expected - constraint violation
            }

            // Assert - First entity should NOT exist (transaction rolled back)
            var retrieved = await helper.RetrieveOneAsync(validEntity.Id, context);
            Assert.Null(retrieved);
        });
    }

    [SkippableFact]
    public async Task BatchInsert_OneConstraintViolation_DoesNotAffectOthers()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (!context.Dialect.EnforcesConstraints)
            {
                Output.WriteLine($"Skipping constraint test for {provider} (constraints are not enforced)");
                return;
            }

            // Arrange
            var helper = CreateTableGateway(context);
            var validEntities = new[]
            {
                CreateTestEntity(NameEnum.Test, 600),
                CreateTestEntity(NameEnum.Test2, 601),
                CreateTestEntity(NameEnum.Test, 602)
            };

            // Insert first entity to create conflict later
            await helper.CreateAsync(validEntities[0], context);

            // Act - Try batch insert with one duplicate
            var successCount = 0;
            var failureCount = 0;

            foreach (var entity in validEntities)
            {
                try
                {
                    await helper.CreateAsync(entity, context);
                    successCount++;
                }
                catch (ConstraintViolationException)
                {
                    failureCount++;
                }
            }

            // Assert
            Assert.Equal(2, successCount); // validEntities[1] and validEntities[2]
            Assert.Equal(1, failureCount); // validEntities[0] duplicate

            // Verify successful inserts persisted
            var retrieved = await helper.RetrieveAsync(
                new[] { validEntities[1].Id, validEntities[2].Id },
                context);

            Assert.Equal(2, retrieved.Count);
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
            Description = $"Constraint test: {name}",
            IsActive = true,
            CreatedOn = DateTime.UtcNow
        };
    }

    private async Task CreateRelatedTableAsync(SupportedDatabase provider, IExecutionContext context)
    {
        // DuckDB requires a sequence for auto-increment and needs two separate DDL statements
        if (provider == SupportedDatabase.DuckDB)
        {
            await using var seq = context.CreateSqlContainer("CREATE SEQUENCE IF NOT EXISTS seq_test_related");
            await seq.ExecuteNonQueryAsync();

            await using var tbl = context.CreateSqlContainer(@"
                CREATE TABLE IF NOT EXISTS test_related (
                    id BIGINT DEFAULT nextval('seq_test_related') PRIMARY KEY,
                    test_table_id BIGINT NOT NULL,
                    name VARCHAR(255) NOT NULL,
                    FOREIGN KEY (test_table_id) REFERENCES test_table(id)
                )");
            await tbl.ExecuteNonQueryAsync();
            return;
        }

        // Firebird has no CREATE TABLE IF NOT EXISTS; catch "already exists" instead. InterBase
        // likewise, and has neither BIGINT (NUMERIC(18,0)) nor identity columns, so its inserts
        // supply the id (AppendInsertRelatedTable) (HARN-011).
        if (provider is SupportedDatabase.Firebird or SupportedDatabase.InterBase)
        {
            var qpFb = context.QuotePrefix;
            var qsFb = context.QuoteSuffix;
            var idDecl = provider == SupportedDatabase.InterBase
                ? "NUMERIC(18,0) NOT NULL PRIMARY KEY"
                : "BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY";
            var fkType = provider == SupportedDatabase.InterBase ? "NUMERIC(18,0)" : "BIGINT";
            var fbSql = $@"CREATE TABLE {qpFb}test_related{qsFb} (
                {qpFb}id{qsFb} {idDecl},
                {qpFb}test_table_id{qsFb} {fkType} NOT NULL,
                {qpFb}name{qsFb} VARCHAR(255) NOT NULL,
                FOREIGN KEY ({qpFb}test_table_id{qsFb}) REFERENCES {qpFb}test_table{qsFb}({qpFb}id{qsFb})
            )";
            try
            {
                await using var tbl = context.CreateSqlContainer(fbSql);
                await tbl.ExecuteNonQueryAsync();
            }
            catch (Exception ex) when (ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
            {
                // Table already present; swallow
            }
            return;
        }

        var qp = context.QuotePrefix;
        var qs = context.QuoteSuffix;
        var sql = provider switch
        {
            SupportedDatabase.Sqlite => @"
                CREATE TABLE IF NOT EXISTS test_related (
                    id INTEGER PRIMARY KEY,
                    test_table_id INTEGER NOT NULL,
                    name TEXT NOT NULL,
                    FOREIGN KEY (test_table_id) REFERENCES test_table(id)
                )",
            // pengdows.flatfile has no auto-increment/identity/sequence concept at all (see
            // TestTableCreator.CreateFlatFileTableSql's plain "id BIGINT PRIMARY KEY") — same
            // client-supplied-id shape as Spanner, so AppendInsertRelatedTable below treats it the
            // same way. "TEXT"/vendor syntax is rejected (ISO SQL only - see
            // pengdows.flatfile/SQL_STANDARDS_STATUS.md), hence VARCHAR(255) here.
            SupportedDatabase.FlatFile => @"
                CREATE TABLE IF NOT EXISTS test_related (
                    id BIGINT PRIMARY KEY,
                    test_table_id BIGINT NOT NULL,
                    name VARCHAR(255) NOT NULL,
                    FOREIGN KEY (test_table_id) REFERENCES test_table(id)
                )",
            SupportedDatabase.PostgreSql or SupportedDatabase.AuroraPostgreSql or SupportedDatabase.CockroachDb or SupportedDatabase.YugabyteDb => @"
                CREATE TABLE IF NOT EXISTS test_related (
                    id BIGSERIAL PRIMARY KEY,
                    test_table_id BIGINT NOT NULL,
                    name VARCHAR(255) NOT NULL,
                    FOREIGN KEY (test_table_id) REFERENCES test_table(id)
                )",
            // Spanner's PostgreSQL interface has no SERIAL/sequence support the same way real
            // Postgres does — plain BIGINT PRIMARY KEY, matching TestTableCreator.CreateSpannerTableSql().
            SupportedDatabase.Spanner => @"
                CREATE TABLE IF NOT EXISTS test_related (
                    id BIGINT PRIMARY KEY,
                    test_table_id BIGINT NOT NULL,
                    name VARCHAR(255) NOT NULL,
                    FOREIGN KEY (test_table_id) REFERENCES test_table(id)
                )",
            SupportedDatabase.SqlServer => @"
                IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[test_related]') AND type in (N'U'))
                CREATE TABLE [dbo].[test_related] (
                    [id] BIGINT IDENTITY(1,1) PRIMARY KEY,
                    [test_table_id] BIGINT NOT NULL,
                    [name] NVARCHAR(255) NOT NULL,
                    FOREIGN KEY ([test_table_id]) REFERENCES [dbo].[test_table]([id])
                )",
            SupportedDatabase.MySql or SupportedDatabase.AuroraMySql or SupportedDatabase.MariaDb or SupportedDatabase.TiDb => @"
                CREATE TABLE IF NOT EXISTS test_related (
                    id BIGINT AUTO_INCREMENT PRIMARY KEY,
                    test_table_id BIGINT NOT NULL,
                    name VARCHAR(255) NOT NULL,
                    FOREIGN KEY (test_table_id) REFERENCES test_table(id)
                )",
            // SingleStore rejects a FOREIGN KEY clause at CREATE TABLE time outright (confirmed
            // live: "Foreign keys are not supported...") — see
            // MySqlDialect.EnforcesForeignKeyConstraints's SingleStore comment. No FK clause here;
            // the FK-specific tests below skip themselves via that flag instead.
            SupportedDatabase.SingleStore => @"
                CREATE TABLE IF NOT EXISTS test_related (
                    id BIGINT AUTO_INCREMENT PRIMARY KEY,
                    test_table_id BIGINT NOT NULL,
                    name VARCHAR(255) NOT NULL
                )",
            SupportedDatabase.Oracle => string.Format(@"
                DECLARE
                    table_exists NUMBER;
                BEGIN
                    SELECT COUNT(*) INTO table_exists FROM user_tables WHERE table_name = 'TEST_RELATED';
                    IF table_exists = 0 THEN
                        EXECUTE IMMEDIATE '
                            CREATE TABLE {0}test_related{1} (
                                {0}id{1} NUMBER GENERATED BY DEFAULT ON NULL AS IDENTITY PRIMARY KEY,
                                {0}test_table_id{1} NUMBER NOT NULL,
                                {0}name{1} VARCHAR2(255) NOT NULL,
                                CONSTRAINT fk_test_related FOREIGN KEY ({0}test_table_id{1}) REFERENCES {0}test_table{1}({0}id{1})
                            )';
                    END IF;
                END;", qp, qs),
            // Db2 has no CREATE TABLE IF NOT EXISTS — the shared reset step already drops
            // "test_related" before this runs (tolerating SQL0204N if it never existed).
            SupportedDatabase.Db2 => string.Format(@"
                CREATE TABLE {0}test_related{1} (
                    {0}id{1} BIGINT NOT NULL GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    {0}test_table_id{1} BIGINT NOT NULL,
                    {0}name{1} VARCHAR(255) NOT NULL,
                    CONSTRAINT fk_test_related FOREIGN KEY ({0}test_table_id{1}) REFERENCES {0}test_table{1}({0}id{1})
                )", qp, qs),
            SupportedDatabase.Informix => string.Format(@"
                CREATE TABLE IF NOT EXISTS {0}test_related{1} (
                    {0}id{1} BIGSERIAL NOT NULL PRIMARY KEY,
                    {0}test_table_id{1} BIGINT NOT NULL,
                    {0}name{1} VARCHAR(255) NOT NULL,
                    FOREIGN KEY ({0}test_table_id{1}) REFERENCES {0}test_table{1}({0}id{1})
                )", qp, qs),
            // No CREATE TABLE IF NOT EXISTS in ASE; the shared reset drops test_related first.
            SupportedDatabase.SybaseASE => string.Format(@"
                CREATE TABLE {0}test_related{1} (
                    {0}id{1} BIGINT IDENTITY NOT NULL PRIMARY KEY,
                    {0}test_table_id{1} BIGINT NOT NULL,
                    {0}name{1} VARCHAR(255) NOT NULL,
                    CONSTRAINT fk_test_related FOREIGN KEY ({0}test_table_id{1}) REFERENCES {0}test_table{1}({0}id{1})
                )", qp, qs),
            // Access: COUNTER is the AutoNumber column; no CREATE TABLE IF NOT EXISTS (the shared
            // reset drops test_related first). test_table_id is DECIMAL(19,0) to match test_table's id.
            SupportedDatabase.Access => string.Format(@"
                CREATE TABLE {0}test_related{1} (
                    {0}id{1} COUNTER NOT NULL PRIMARY KEY,
                    {0}test_table_id{1} DECIMAL(19,0) NOT NULL,
                    {0}name{1} TEXT(255) NOT NULL,
                    CONSTRAINT fk_test_related FOREIGN KEY ({0}test_table_id{1}) REFERENCES {0}test_table{1}({0}id{1})
                )", qp, qs),
            // SAP HANA: column store, identity by default; no CREATE TABLE IF NOT EXISTS (the shared
            // reset drops test_related first) (HARN-011).
            SupportedDatabase.SapHana => string.Format(@"
                CREATE COLUMN TABLE {0}test_related{1} (
                    {0}id{1} BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    {0}test_table_id{1} BIGINT NOT NULL,
                    {0}name{1} NVARCHAR(255) NOT NULL,
                    CONSTRAINT fk_test_related FOREIGN KEY ({0}test_table_id{1}) REFERENCES {0}test_table{1}({0}id{1})
                )", qp, qs),
            _ => throw new NotSupportedException($"Provider {provider} not supported for related table")
        };

        await using var container = context.CreateSqlContainer(sql);
        await container.ExecuteNonQueryAsync();
    }

    private void AppendInsertRelatedTable(ISqlContainer container, SupportedDatabase provider, long testTableId,
        string name)
    {
        var table = container.WrapObjectName("test_related");
        var fkColumn = container.WrapObjectName("test_table_id");
        var nameColumn = container.WrapObjectName("name");

        // Verified live: omitting "id" here relies on auto-generation, which every other provider
        // has (BIGSERIAL/AUTO_INCREMENT/IDENTITY/sequence) but Spanner's and FlatFile's plain
        // "id BIGINT PRIMARY KEY" does not (see CreateRelatedTableAsync's Spanner/FlatFile
        // branches above). For Spanner, the resulting NOT-NULL-with-no-default insert doesn't fail fast the way a
        // real Postgres NOT NULL violation would — PGAdapter hangs until the command timeout
        // instead, which is what made every FK/constraint test using this helper look like an
        // unrelated "Spanner is slow to detect constraint violations" issue. Reproduced with a
        // minimal raw Npgsql insert with no pengdows.crud involved at all, confirming this is a
        // platform-level gap, not a connection/pooling/prepare-caching issue on our side.
        //
        // Supplying an explicit id was first tried unconditionally (matching every other insert
        // in this file), on the assumption an explicit id is harmless for a
        // generated-by-default/serial/auto_increment column everywhere. That assumption is wrong
        // for exactly one provider: SQL Server's IDENTITY, unlike every other engine's "GENERATED
        // BY DEFAULT"-style semantics (Oracle/Db2/Firebird all use BY DEFAULT, not ALWAYS; MySQL/
        // MariaDb/TiDb AUTO_INCREMENT and Postgres-family BIGSERIAL never restrict explicit values
        // at all), unconditionally rejects an explicit value into an identity column unless
        // IDENTITY_INSERT is turned on for that table — verified live via the exact regression
        // this caused: "Cannot insert explicit value for identity column in table 'test_related'
        // when IDENTITY_INSERT is set to OFF." Scope the explicit id to Spanner/FlatFile
        // specifically, leaving every other provider's own auto-generation working as it always did.
        if (provider is SupportedDatabase.Spanner or SupportedDatabase.FlatFile or SupportedDatabase.InterBase)
        {
            var idColumn = container.WrapObjectName("id");
            container.Query.Append("INSERT INTO ")
                .Append(table)
                .Append(" (")
                .Append(idColumn)
                .Append(", ")
                .Append(fkColumn)
                .Append(", ")
                .Append(nameColumn)
                .Append(") VALUES (");
            container.Query.Append(container.MakeParameterName("id")).Append(", ");
            container.Query.Append(container.MakeParameterName("fk_id")).Append(", ");
            container.Query.Append(container.MakeParameterName("name")).Append(")");
            container.AddParameterWithValue("id", DbType.Int64, Interlocked.Increment(ref _nextId));
        }
        else
        {
            container.Query.Append("INSERT INTO ")
                .Append(table)
                .Append(" (")
                .Append(fkColumn)
                .Append(", ")
                .Append(nameColumn)
                .Append(") VALUES (");
            container.Query.Append(container.MakeParameterName("fk_id")).Append(", ");
            container.Query.Append(container.MakeParameterName("name")).Append(")");
        }

        container.AddParameterWithValue("fk_id", DbType.Int64, testTableId);
        container.AddParameterWithValue("name", DbType.String, name);
    }

    private async Task AddUniqueConstraintAsync(SupportedDatabase provider, IExecutionContext context)
    {
        var qp = context.QuotePrefix;
        var qs = context.QuoteSuffix;
        var sql = provider switch
        {
            SupportedDatabase.PostgreSql or SupportedDatabase.AuroraPostgreSql or SupportedDatabase.CockroachDb or SupportedDatabase.YugabyteDb =>
                "ALTER TABLE test_table ADD CONSTRAINT uq_name UNIQUE (name)",
            SupportedDatabase.SqlServer => "ALTER TABLE test_table ADD CONSTRAINT uq_name UNIQUE ([name])",
            SupportedDatabase.MySql or SupportedDatabase.AuroraMySql or SupportedDatabase.MariaDb or SupportedDatabase.TiDb =>
                "ALTER TABLE test_table ADD CONSTRAINT uq_name UNIQUE (name)",
            // SingleStore is NOT handled here — ISqlDialect.SupportsUniqueConstraints is false
            // for it (confirmed live: any unique key beyond the table's shard key is rejected,
            // "unique keys must contain all columns of the shard key"), so every call site gates
            // on that flag before ever reaching this method. Falls through to `_ => null`.
            SupportedDatabase.Oracle =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT uq_name UNIQUE ({0}name{1})", qp, qs),
            SupportedDatabase.Firebird or SupportedDatabase.InterBase or SupportedDatabase.SapHana =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT uq_name UNIQUE ({0}name{1})", qp, qs),
            SupportedDatabase.Db2 =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT uq_name UNIQUE ({0}name{1})", qp, qs),
            // Spanner rejects a table-level UNIQUE constraint via ALTER TABLE the same way it
            // rejects one inline in CREATE TABLE ("P0001: <UNIQUE> constraint is not supported,
            // create a unique index instead.") — see IntegrationObjectNameHelper.SpannerUniqueIndexSql
            // for the same fix applied elsewhere. This was previously missing entirely (fell to the
            // `_ => null` default), meaning no unique constraint was ever added for Spanner at all —
            // the real root cause of the Unique-classification gap tracked as CLAUDE.md item 21.
            SupportedDatabase.Spanner => "CREATE UNIQUE INDEX uq_name ON test_table (name)",
            // pengdows.flatfile's SqlParser accepts ALTER TABLE ADD CONSTRAINT ... UNIQUE, but
            // DefaultFlatFileQueryExecutor.ExecuteAlterTableAddConstraint only implements CHECK and
            // FOREIGN KEY there (confirmed live: "ALTER TABLE ADD CONSTRAINT only supports CHECK
            // and FOREIGN KEY constraints right now, not 'UniqueConstraintNode'"). CREATE UNIQUE
            // INDEX is the route pengdows.flatfile's own CLAUDE.md documents as fully supported
            // for adding uniqueness over pre-existing data — same fix as the Spanner case above.
            SupportedDatabase.FlatFile => "CREATE UNIQUE INDEX uq_name ON test_table (name)",
            // Informix names a constraint after its definition.
            SupportedDatabase.Informix =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT UNIQUE ({0}name{1}) CONSTRAINT uq_name", qp, qs),
            SupportedDatabase.SybaseASE =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT uq_name UNIQUE ({0}name{1})", qp, qs),
            SupportedDatabase.Access =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT uq_name UNIQUE ({0}name{1})", qp, qs),
            _ => null
        };

        if (sql != null)
        {
            try
            {
                await using var container = context.CreateSqlContainer(sql);
                await container.ExecuteNonQueryAsync();
            }
            catch (DatabaseException)
            {
                // Constraint might already exist, ignore
            }
        }
    }

    private async Task AddCheckConstraintAsync(SupportedDatabase provider, IExecutionContext context)
    {
        var qp = context.QuotePrefix;
        var qs = context.QuoteSuffix;
        var sql = provider switch
        {
            SupportedDatabase.PostgreSql or SupportedDatabase.AuroraPostgreSql or SupportedDatabase.CockroachDb or SupportedDatabase.YugabyteDb =>
                "ALTER TABLE test_table ADD CONSTRAINT chk_value_positive CHECK (value >= 0)",
            SupportedDatabase.SqlServer =>
                "ALTER TABLE test_table ADD CONSTRAINT chk_value_positive CHECK (value >= 0)",
            SupportedDatabase.MySql or SupportedDatabase.AuroraMySql or SupportedDatabase.MariaDb or SupportedDatabase.TiDb =>
                "ALTER TABLE test_table ADD CONSTRAINT chk_value_positive CHECK (value >= 0)",
            // SingleStore is NOT handled here — ISqlDialect.SupportsCheckConstraints is false for
            // it (confirmed live: "Feature 'Check constraints' is not supported by SingleStore."),
            // so every call site gates on that flag before ever reaching this method. Falls
            // through to `_ => null`.
            SupportedDatabase.Oracle =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT chk_value_positive CHECK ({0}value{1} >= 0)", qp, qs),
            SupportedDatabase.Firebird or SupportedDatabase.InterBase or SupportedDatabase.SapHana =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT chk_value_positive CHECK ({0}value{1} >= 0)", qp, qs),
            SupportedDatabase.Db2 =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT chk_value_positive CHECK ({0}value{1} >= 0)", qp, qs),
            // Unlike UNIQUE (see AddUniqueConstraintAsync above), Spanner's PostgreSQL interface
            // has no documented restriction on table-level CHECK constraints via ALTER TABLE —
            // this was simply missing (fell to the `_ => null` default), never verified either
            // way. Uses the same syntax as PostgreSql/CockroachDb/YugabyteDb; verify live.
            SupportedDatabase.Spanner =>
                "ALTER TABLE test_table ADD CONSTRAINT chk_value_positive CHECK (value >= 0)",
            // Same ANSI ALTER TABLE ADD CONSTRAINT ... CHECK support as UNIQUE above.
            SupportedDatabase.FlatFile =>
                "ALTER TABLE test_table ADD CONSTRAINT chk_value_positive CHECK (value >= 0)",
            // Informix names a constraint after its definition.
            SupportedDatabase.Informix =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT CHECK ({0}value{1} >= 0) CONSTRAINT chk_value_positive", qp, qs),
            // Access/ACE accepts table-level CHECK through OLE DB (ANSI-92 mode); "value" is reserved,
            // hence the wrapped column.
            SupportedDatabase.Access =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT chk_value_positive CHECK ({0}value{1} >= 0)", qp, qs),
            SupportedDatabase.SybaseASE =>
                string.Format("ALTER TABLE {0}test_table{1} ADD CONSTRAINT chk_value_positive CHECK ({0}value{1} >= 0)", qp, qs),
            _ => null
        };

        if (sql != null)
        {
            try
            {
                await using var container = context.CreateSqlContainer(sql);
                await container.ExecuteNonQueryAsync();
            }
            catch (DatabaseException)
            {
                // Constraint might already exist, ignore
            }
        }
    }

    /// <summary>
    /// The raw provider exception every DatabaseException preserves. Not always a DbException:
    /// AdoNetCore.AseClient's AseException (Sybase ASE) derives from Exception directly.
    /// </summary>
    private static Exception ExtractInnerProviderException(DatabaseException exception)
    {
        Assert.NotNull(exception.InnerException);
        return exception.InnerException!;
    }

    // SqlDialect.IsUniqueViolation(Exception) covers provider exceptions that are not DbExceptions
    // (Sybase); for a DbException it defers to the ISqlDialect.IsUniqueViolation(DbException) path.
    private static bool IsUniqueViolation(IExecutionContext context, Exception providerException)
    {
        return ((pengdows.crud.dialects.SqlDialect)context.GetDialect()).IsUniqueViolation(providerException);
    }

    private static async Task<DatabaseException> CaptureDatabaseExceptionAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (DatabaseException ex)
        {
            return ex;
        }

        throw new Xunit.Sdk.XunitException("Expected a DatabaseException to be thrown.");
    }
}
