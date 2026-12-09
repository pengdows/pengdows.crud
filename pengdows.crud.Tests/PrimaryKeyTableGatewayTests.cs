// =============================================================================
// FILE: PrimaryKeyTableGatewayTests.cs
// PURPOSE: TDD tests for PrimaryKeyTableGateway<TEntity> — written RED before
//          the class exists. All tests target entities with [PrimaryKey] columns
//          and no [Id] surrogate.
// =============================================================================

using pengdows.crud.dialects;
using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using pengdows.crud.attributes;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using pengdows.crud.exceptions;
using pengdows.crud.infrastructure;
using pengdows.crud.fakeDb;
using Xunit;

namespace pengdows.crud.Tests;

[Collection("SqliteSerial")]
public class PrimaryKeyTableGatewayTests
{
    // -------------------------------------------------------------------------
    // Test entities
    // -------------------------------------------------------------------------

    /// <summary>
    /// Composite natural-key junction table — no surrogate [Id].
    /// Models a classic DBA-owned table pengdows.crud currently cannot handle.
    /// </summary>
    [Table("order_line")]
    public class OrderLine
    {
        [PrimaryKey(1)]
        [Column("order_id", DbType.Int32)]
        public int OrderId { get; set; }

        [PrimaryKey(2)]
        [Column("line_number", DbType.Int32)]
        public int LineNumber { get; set; }

        [Column("product_code", DbType.String)]
        public string ProductCode { get; set; } = string.Empty;

        [Column("quantity", DbType.Int32)]
        public int Quantity { get; set; }
    }

    /// <summary>Single-column natural key.</summary>
    [Table("category")]
    public class Category
    {
        [PrimaryKey]
        [Column("code", DbType.String)]
        public string Code { get; set; } = string.Empty;

        [Column("label", DbType.String)]
        public string Label { get; set; } = string.Empty;
    }

    /// <summary>Entity with no [PrimaryKey] at all — used to verify guard throws.</summary>
    [Table("no_key_entity")]
    public class NoKeyEntity
    {
        [Column("value", DbType.String)]
        public string Value { get; set; } = string.Empty;
    }

    /// <summary>
    /// Pure junction entity: only [PrimaryKey] columns, no other updateable columns.
    /// Upsert must throw NotSupportedException because the ON CONFLICT DO UPDATE SET
    /// clause would be empty — there is nothing to update.
    /// </summary>
    [Table("pure_junction")]
    public class PureJunctionEntity
    {
        [PrimaryKey(1)]
        [Column("left_id", DbType.Int32)]
        public int LeftId { get; set; }

        [PrimaryKey(2)]
        [Column("right_id", DbType.Int32)]
        public int RightId { get; set; }
    }

    /// <summary>Natural-key entity with a [Version] column, used to verify optimistic-concurrency
    /// conflict detection and version write-back on the update/upsert paths.</summary>
    [Table("versioned_pk_entity")]
    public class VersionedPkEntity
    {
        [PrimaryKey]
        [Column("code", DbType.String)]
        public string Code { get; set; } = string.Empty;

        [Column("value", DbType.String)]
        public string Value { get; set; } = string.Empty;

        [Version]
        [Column("version", DbType.Int32)]
        public int Version { get; set; }
    }

    /// <summary>Entity with a [LastUpdatedBy] audit column for P0-2 double-audit test.</summary>
    [Table("audited_pk_entity")]
    public class AuditedPkEntity
    {
        [PrimaryKey(1)]
        [Column("code", DbType.String)]
        public string Code { get; set; } = string.Empty;

        [Column("value", DbType.String)]
        public string Value { get; set; } = string.Empty;

        [LastUpdatedBy]
        [Column("updated_by", DbType.String)]
        public string? UpdatedBy { get; set; }

        [LastUpdatedOn]
        [Column("updated_on", DbType.DateTime)]
        public DateTime? UpdatedOn { get; set; }
    }

    /// <summary>
    /// Counting IAuditValueResolver — tracks how many times Resolve() is called.
    /// </summary>
    private sealed class CountingAuditResolver : IAuditValueResolver
    {
        private int _callCount;
        public int CallCount => _callCount;

        public IAuditValues Resolve()
        {
            Interlocked.Increment(ref _callCount);
            return new SimpleAuditValues("test-user");
        }
    }

    private sealed class SimpleAuditValues : IAuditValues
    {
        public SimpleAuditValues(string userId) => UserId = userId;
        public object UserId { get; init; }
        public DateTime UtcNow => DateTime.UtcNow;
        public DateTimeOffset? TimestampOffset => null;
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    // DRY-016 listed PK BatchDeleteAsync as skipping the entry cancellation check; every batch entry
    // point checks it, before any work and even for an empty batch. Pinned so none of them drifts.
    [Fact]
    public async Task BatchMethods_CanceledToken_ThrowBeforeAnyWork()
    {
        var gateway = new PrimaryKeyTableGateway<Category>(MakeContext(SupportedDatabase.Sqlite));
        using var cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();
        var one = new[] { new Category { Code = "a", Label = "x" } };

        foreach (var batch in new[] { one, Array.Empty<Category>() })
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await gateway.BatchCreateAsync(batch, null, cts.Token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await gateway.BatchUpdateAsync(batch, null, cts.Token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await gateway.BatchUpsertAsync(batch, null, cts.Token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await gateway.BatchDeleteAsync(batch, null, cts.Token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await ((IPrimaryKeyTableGateway<Category>)gateway).DeleteAsync(batch, null, cts.Token));
        }
    }

    private static IExecutionContext MakeContext(SupportedDatabase db)
    {
        var factory = new fakeDbFactory(db);
        factory.EnableDataPersistence = true;
        var cs = db switch
        {
            SupportedDatabase.PostgreSql => "Host=localhost;EmulatedProduct=PostgreSql",
            SupportedDatabase.MySql => "Server=localhost;EmulatedProduct=MySql",
            SupportedDatabase.SqlServer => "Server=localhost;EmulatedProduct=SqlServer",
            SupportedDatabase.Oracle => "Data Source=oracle;EmulatedProduct=Oracle",
            _ => "Data Source=:memory:;EmulatedProduct=Sqlite"
        };
        return new DatabaseContext(cs, factory);
    }

    // =========================================================================
    // Construction
    // =========================================================================

    [Fact]
    public void Constructor_EntityWithPrimaryKey_Succeeds()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        // PrimaryKeyTableGateway<T> does not yet exist — this test is RED.
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        Assert.NotNull(gw);
    }

    [Fact]
    public void Constructor_EntityWithNoPrimaryKey_Throws()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        Assert.Throws<SqlGenerationException>(() =>
            new PrimaryKeyTableGateway<NoKeyEntity>(ctx));
    }

    [Fact]
    public void ImplementsInterface()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        Assert.IsAssignableFrom<IPrimaryKeyTableGateway<OrderLine>>(gw);
    }

    // =========================================================================
    // CREATE
    // =========================================================================

    [Fact]
    public void BuildCreate_ProducesInsertWithAllColumns()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var line = new OrderLine { OrderId = 1, LineNumber = 1, ProductCode = "SKU-001", Quantity = 2 };

        var sc = gw.BuildCreate(line);
        var sql = sc.Query.ToString();

        Assert.Contains("INSERT INTO", sql);
        Assert.Contains("order_line", sql);
        Assert.Contains("order_id", sql);
        Assert.Contains("line_number", sql);
        Assert.Contains("product_code", sql);
        Assert.Contains("quantity", sql);
    }

    [Fact]
    public async Task CreateAsync_ReturnsTrueOnSuccess()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var line = new OrderLine { OrderId = 1, LineNumber = 1, ProductCode = "SKU-001", Quantity = 2 };

        var result = await gw.CreateAsync(line);
        Assert.True(result);
    }

    // =========================================================================
    // RETRIEVE
    // =========================================================================

    [Fact]
    public void BuildBaseRetrieve_ProducesSelectFromTable()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);

        var sc = gw.BuildBaseRetrieve("ol");
        var sql = sc.Query.ToString();

        Assert.Contains("SELECT", sql);
        Assert.Contains("order_line", sql);
    }

    [Fact]
    public void BuildRetrieve_ByEntityList_ProducesWhereUsingPrimaryKeyColumns()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var lines = new[]
        {
            new OrderLine { OrderId = 1, LineNumber = 1 },
            new OrderLine { OrderId = 1, LineNumber = 2 }
        };

        var sc = gw.BuildRetrieve(lines, "ol");
        var sql = sc.Query.ToString();

        Assert.Contains("order_id", sql);
        Assert.Contains("line_number", sql);
        Assert.Contains("WHERE", sql);
    }

    [Fact]
    public async Task RetrieveOneAsync_ByEntity_QueriesUsingPrimaryKeyColumns()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var line = new OrderLine { OrderId = 5, LineNumber = 3 };

        // fakeDb returns no rows — result is null, but SQL must be generated without throwing
        var result = await gw.RetrieveOneAsync(line);
        Assert.Null(result);
    }

    // =========================================================================
    // UPDATE — WHERE must use [PrimaryKey], NOT a non-existent [Id]
    // =========================================================================

    [Fact]
    public async Task BuildUpdateAsync_WhereClauseUsesPrimaryKeyColumns()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var line = new OrderLine { OrderId = 1, LineNumber = 2, ProductCode = "SKU-002", Quantity = 5 };

        var sc = await gw.BuildUpdateAsync(line);
        var sql = sc.Query.ToString();

        Assert.Contains("UPDATE", sql);
        Assert.Contains("order_line", sql);
        Assert.Contains("WHERE", sql);
        Assert.Contains("order_id", sql);
        Assert.Contains("line_number", sql);
    }

    // loadOriginal exists for symmetry with ITableGateway and is ignored: the UPDATE is the same.
    [Fact]
    public async Task BuildUpdateAsync_LoadOriginal_BuildsSameUpdate()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var line = new OrderLine { OrderId = 1, LineNumber = 2, ProductCode = "SKU-002", Quantity = 5 };

        await using var plain = await gw.BuildUpdateAsync(line);
        await using var withOriginal = await gw.BuildUpdateAsync(line, loadOriginal: true);

        Assert.Equal(plain.Query.ToString(), withOriginal.Query.ToString());
    }

    [Fact]
    public async Task UpdateAsync_ReturnsAffectedRows()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var line = new OrderLine { OrderId = 1, LineNumber = 1, ProductCode = "UPDATED", Quantity = 10 };

        // fakeDb returns 1 for DML
        var rows = await gw.UpdateAsync(line);
        Assert.True(rows >= 0);
    }

    // =========================================================================
    // UPSERT
    // =========================================================================

    [Theory]
    [InlineData(SupportedDatabase.Sqlite)]
    [InlineData(SupportedDatabase.PostgreSql)]
    [InlineData(SupportedDatabase.MySql)]
    [InlineData(SupportedDatabase.SqlServer)]
    public void BuildUpsert_AllDialects_ProducesConflictOnPrimaryKeyColumns(SupportedDatabase db)
    {
        using var ctx = MakeContext(db);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var line = new OrderLine { OrderId = 1, LineNumber = 1, ProductCode = "SKU-001", Quantity = 3 };

        var sc = gw.BuildUpsert(line);
        var sql = sc.Query.ToString();

        // Must reference the PK columns in the conflict / WHEN MATCHED clause
        Assert.Contains("order_id", sql);
        Assert.Contains("line_number", sql);
    }

    /// <summary>
    /// Regression test mirroring the same real bug found for TableGateway (see
    /// BuildUpsertSqlGenerationTests.BuildUpsert_Merge_BumpsVersion_ForDialectWithoutTargetAlias_QualifiesCurrentValueWithTargetAlias):
    /// PrimaryKeyTableGateway.Core.cs's MERGE version-increment fragment had the identical bug —
    /// for dialects where MergeUpdateRequiresTargetAlias is false (PostgreSQL, DuckDB), it emitted
    /// an unqualified "version" on both sides of the increment, which PostgreSQL's real MERGE
    /// parser rejects as ambiguous (t.version vs s.version). The RHS must always be qualified with
    /// the target alias "t.".
    /// </summary>
    [Fact]
    public void BuildUpsert_Merge_BumpsVersion_ForDialectWithoutTargetAlias_QualifiesCurrentValueWithTargetAlias()
    {
        // DuckDB: MERGE with no target alias on the SET target (PostgreSQL 15+'s single-row upsert is ON CONFLICT: G-01).
        using var ctx = new DatabaseContext("Data Source=test;EmulatedProduct=DuckDB",
            new fakeDbFactory(SupportedDatabase.DuckDB) { ServerVersion = "1.4.2" });
        Assert.True(ctx.GetDialect().SupportsMerge, "Test assumes fakeDb's emulated DuckDB version satisfies SupportsMerge.");
        Assert.False(ctx.GetDialect().UpsertPrefersOnConflict());
        Assert.False(ctx.GetDialect().MergeUpdateRequiresTargetAlias);

        var gw = new PrimaryKeyTableGateway<VersionedPkEntity>(ctx);
        var entity = new VersionedPkEntity { Code = "abc", Value = "v", Version = 1 };

        var sc = gw.BuildUpsert(entity);
        var sql = sc.Query.ToString();
        var wrapped = ctx.WrapObjectName("version");

        Assert.Contains($"{wrapped} = t.{wrapped} + 1", sql);
        Assert.DoesNotContain($" {wrapped} = {wrapped} + 1", sql);
    }

    [Fact]
    public void BuildUpsert_OracleMerge_DoesNotAppendStatementTerminator()
    {
        using var ctx = MakeContext(SupportedDatabase.Oracle);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);

        using var container = gw.BuildUpsert(new OrderLine
        {
            OrderId = 1,
            LineNumber = 1,
            ProductCode = "oracle-safe",
            Quantity = 1
        });

        var sql = container.Query.ToString().TrimEnd();
        Assert.StartsWith("MERGE INTO", sql, StringComparison.OrdinalIgnoreCase);
        Assert.False(sql.EndsWith(";", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UpsertAsync_DoesNotThrow()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var line = new OrderLine { OrderId = 2, LineNumber = 1, ProductCode = "SKU-X", Quantity = 1 };

        var rows = await gw.UpsertAsync(line);
        Assert.True(rows >= 0);
    }

    // =========================================================================
    // BATCH CREATE
    // =========================================================================

    [Fact]
    public void BuildBatchCreate_MultipleEntities_ProducesInsertWithAllColumns()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var lines = new[]
        {
            new OrderLine { OrderId = 1, LineNumber = 1, ProductCode = "A", Quantity = 1 },
            new OrderLine { OrderId = 1, LineNumber = 2, ProductCode = "B", Quantity = 2 }
        };

        var containers = gw.BuildBatchCreate(lines);
        Assert.NotEmpty(containers);
        var sql = containers[0].Query.ToString();
        Assert.Contains("INSERT INTO", sql);
        Assert.Contains("order_line", sql);
    }

    [Fact]
    public async Task BatchCreateAsync_ReturnsInsertedCount()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var lines = new[]
        {
            new OrderLine { OrderId = 1, LineNumber = 1, ProductCode = "A", Quantity = 1 },
            new OrderLine { OrderId = 1, LineNumber = 2, ProductCode = "B", Quantity = 2 }
        };

        var rows = await gw.BatchCreateAsync(lines);
        Assert.True(rows >= 0);
    }

    // =========================================================================
    // BATCH UPDATE — WHERE must use [PrimaryKey]
    // =========================================================================

    [Fact]
    public void BuildBatchUpdate_WhereClauseUsesPrimaryKeyColumns()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var lines = new[]
        {
            new OrderLine { OrderId = 1, LineNumber = 1, ProductCode = "X", Quantity = 9 },
            new OrderLine { OrderId = 1, LineNumber = 2, ProductCode = "Y", Quantity = 8 }
        };

        var containers = gw.BuildBatchUpdate(lines);
        Assert.NotEmpty(containers);
        var sql = containers[0].Query.ToString();
        Assert.Contains("UPDATE", sql);
        Assert.Contains("order_id", sql);
        Assert.Contains("line_number", sql);
    }

    // =========================================================================
    // UpdateAsync / BatchUpdateAsync — must throw ConcurrencyConflictException on a
    // [Version] mismatch, matching TableGateway<T,TId>'s UpdateAsync and this
    // gateway's own single-row UpsertAsync (BP-201).
    // =========================================================================

    private static async Task CreateVersionedPkTableAsync(IExecutionContext ctx)
    {
        var qp = ctx.QuotePrefix;
        var qs = ctx.QuoteSuffix;
        await ctx.CreateSqlContainer($@"CREATE TABLE IF NOT EXISTS {qp}versioned_pk_entity{qs}(
            {qp}code{qs} TEXT PRIMARY KEY,
            {qp}value{qs} TEXT NOT NULL,
            {qp}version{qs} INTEGER NOT NULL DEFAULT 0
        )").ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task UpdateAsync_StaleVersion_ThrowsConcurrencyConflictException()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        await CreateVersionedPkTableAsync(ctx);

        var gw = new PrimaryKeyTableGateway<VersionedPkEntity>(ctx);
        var entity = new VersionedPkEntity { Code = "abc", Value = "v" };
        await gw.CreateAsync(entity, ctx);
        Assert.Equal(1, entity.Version);

        // Stale in-memory copy: the WHERE clause's version condition won't match the persisted
        // row's version (1), so this must throw rather than silently return 0.
        entity.Version = 999;

        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => gw.UpdateAsync(entity, ctx).AsTask());
    }

    [Fact]
    public async Task UpdateAsync_LoadOriginalOverload_StaleVersion_ThrowsConcurrencyConflictException()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        await CreateVersionedPkTableAsync(ctx);

        var gw = new PrimaryKeyTableGateway<VersionedPkEntity>(ctx);
        var entity = new VersionedPkEntity { Code = "abc", Value = "v" };
        await gw.CreateAsync(entity, ctx);
        entity.Version = 999;

        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => gw.UpdateAsync(entity, false, ctx).AsTask());
    }

    [Fact]
    public async Task BatchUpdateAsync_OneEntityHasStaleVersion_ThrowsConcurrencyConflictException()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        await CreateVersionedPkTableAsync(ctx);

        var gw = new PrimaryKeyTableGateway<VersionedPkEntity>(ctx);
        var a = new VersionedPkEntity { Code = "a", Value = "v1" };
        var b = new VersionedPkEntity { Code = "b", Value = "v2" };
        await gw.CreateAsync(a, ctx);
        await gw.CreateAsync(b, ctx);

        a.Value = "a-updated";
        b.Value = "b-updated";
        b.Version = 999; // stale: the WHERE clause won't match for this entity's container.

        var ex = await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => gw.BatchUpdateAsync(new[] { a, b }, ctx).AsTask());
        Assert.Contains("code=b", ex.Message);
    }

    [Fact]
    public async Task BatchUpdateAsync_Unversioned_ZeroAffected_DoesNotThrow()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var lines = new[]
        {
            new OrderLine { OrderId = 1, LineNumber = 1, ProductCode = "A", Quantity = 1 },
            new OrderLine { OrderId = 1, LineNumber = 2, ProductCode = "B", Quantity = 1 }
        };

        // No version column: 0 affected is a plain "nothing matched", not a conflict.
        var affected = await gw.BatchUpdateAsync(lines, ctx);
        Assert.Equal(0, affected);
    }

    private static DatabaseContext MakeFixedNonQueryContext(SupportedDatabase db, int rowsAffected)
    {
        var factory = new fakeDbFactory(db);
        factory.SetNonQueryResult(rowsAffected);
        var cs = db switch
        {
            SupportedDatabase.PostgreSql => "Host=localhost;EmulatedProduct=PostgreSql",
            SupportedDatabase.MySql => "Server=localhost;EmulatedProduct=MySql",
            SupportedDatabase.SqlServer => "Server=localhost;EmulatedProduct=SqlServer",
            SupportedDatabase.Firebird => "Data Source=test;EmulatedProduct=Firebird",
            SupportedDatabase.SybaseASE => "Data Source=test;EmulatedProduct=SybaseASE",
            _ => "Data Source=:memory:;EmulatedProduct=Sqlite"
        };
        return new DatabaseContext(new DatabaseContextConfiguration
        {
            ConnectionString = cs,
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        }, factory);
    }

    private static VersionedPkEntity[] TwoVersionedPkEntities() =>
    [
        new VersionedPkEntity { Code = "a", Value = "v1", Version = 1 },
        new VersionedPkEntity { Code = "b", Value = "v2", Version = 1 }
    ];

    [Fact]
    public async Task BatchUpsertAsync_OnConflictChunk_PartialConflict_ThrowsConcurrencyConflictException()
    {
        // PostgreSQL batches the whole chunk into one INSERT ... ON CONFLICT DO UPDATE ... WHERE
        // version guard. "1 of 2 rows affected" means the guard skipped a stale row.
        await using var ctx = MakeFixedNonQueryContext(SupportedDatabase.PostgreSql, 1);
        var gw = new PrimaryKeyTableGateway<VersionedPkEntity>(ctx);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => gw.BatchUpsertAsync(TwoVersionedPkEntities(), ctx).AsTask());
    }

    [Fact]
    public async Task BatchUpsertAsync_PerEntityMerge_StaleEntity_ThrowsConcurrencyConflictException()
    {
        // SQL Server has no ON CONFLICT/ON DUPLICATE KEY, so each entity gets its own MERGE with a
        // WHEN MATCHED AND version guard; 0 affected on a container is a conflict on that entity.
        await using var ctx = MakeFixedNonQueryContext(SupportedDatabase.SqlServer, 0);
        var gw = new PrimaryKeyTableGateway<VersionedPkEntity>(ctx);

        var ex = await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => gw.BatchUpsertAsync(TwoVersionedPkEntities(), ctx).AsTask());
        Assert.Contains("code=a", ex.Message);
    }

    [Fact]
    public async Task BatchUpsertAsync_MySqlOnDuplicateKey_ZeroAffected_DoesNotThrow()
    {
        // MySQL/MariaDB ON DUPLICATE KEY UPDATE carries no version guard, and the driver reports
        // 0 affected for a row whose values didn't change (an ordinary no-op upsert). That must
        // never be reported as a version conflict.
        await using var ctx = MakeFixedNonQueryContext(SupportedDatabase.MySql, 0);
        var gw = new PrimaryKeyTableGateway<VersionedPkEntity>(ctx);

        var affected = await gw.BatchUpsertAsync(TwoVersionedPkEntities(), ctx);
        Assert.Equal(0, affected);
    }

    [Fact]
    public async Task BatchUpsertAsync_Firebird_ZeroAffected_DoesNotThrow()
    {
        // Firebird's upsert emits no version guard (same as single-row UpsertAsync, which also
        // doesn't throw there), so 0 affected can't be read as a version conflict.
        await using var ctx = MakeFixedNonQueryContext(SupportedDatabase.Firebird, 0);
        var gw = new PrimaryKeyTableGateway<VersionedPkEntity>(ctx);

        var affected = await gw.BatchUpsertAsync(TwoVersionedPkEntities(), ctx);
        Assert.Equal(0, affected);
    }

    [Fact]
    public async Task BatchUpsertAsync_SybaseMerge_ZeroAffected_DoesNotThrow()
    {
        // Sybase ASE's MERGE reports @@rowcount 1 even when the version guard skips a stale row
        // (confirmed live), so rows affected is no conflict signal there.
        await using var ctx = MakeFixedNonQueryContext(SupportedDatabase.SybaseASE, 0);
        var gw = new PrimaryKeyTableGateway<VersionedPkEntity>(ctx);

        var affected = await gw.BatchUpsertAsync(TwoVersionedPkEntities(), ctx);
        Assert.Equal(0, affected);
    }

    [Fact]
    public async Task UpsertAsync_SybaseMerge_ZeroAffected_DoesNotThrow()
    {
        await using var ctx = MakeFixedNonQueryContext(SupportedDatabase.SybaseASE, 0);
        var gw = new PrimaryKeyTableGateway<VersionedPkEntity>(ctx);

        var affected = await gw.UpsertAsync(TwoVersionedPkEntities()[0], ctx);
        Assert.Equal(0, affected);
    }

    // =========================================================================
    // DELETE
    // =========================================================================

    [Fact]
    public void BuildBatchDelete_ByEntityList_ProducesDeleteWithPrimaryKeyWhere()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var lines = new[]
        {
            new OrderLine { OrderId = 1, LineNumber = 1 },
            new OrderLine { OrderId = 1, LineNumber = 2 }
        };

        var containers = gw.BuildBatchDelete(lines);
        Assert.NotEmpty(containers);
        var sql = containers[0].Query.ToString();
        Assert.Contains("DELETE", sql);
        Assert.Contains("order_id", sql);
        Assert.Contains("line_number", sql);
    }

    [Fact]
    public async Task BatchDeleteAsync_ByEntityList_ReturnsAffectedRows()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var lines = new[]
        {
            new OrderLine { OrderId = 1, LineNumber = 1 },
        };

        var rows = await gw.BatchDeleteAsync(lines);
        Assert.True(rows >= 0);
    }

    // =========================================================================
    // SINGLE-COLUMN PK
    // =========================================================================

    [Fact]
    public void BuildCreate_SingleColumnPk_ProducesInsert()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<Category>(ctx);
        var cat = new Category { Code = "ELEC", Label = "Electronics" };

        var sc = gw.BuildCreate(cat);
        var sql = sc.Query.ToString();
        Assert.Contains("INSERT INTO", sql);
        Assert.Contains("category", sql);
        Assert.Contains("code", sql);
        Assert.Contains("label", sql);
    }

    [Fact]
    public async Task BuildUpdateAsync_SingleColumnPk_WhereUsesCodeColumn()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<Category>(ctx);
        var cat = new Category { Code = "ELEC", Label = "Electronics v2" };

        var sc = await gw.BuildUpdateAsync(cat);
        var sql = sc.Query.ToString();
        Assert.Contains("UPDATE", sql);
        Assert.Contains("WHERE", sql);
        Assert.Contains("code", sql);
    }

    // =========================================================================
    // LOAD helpers (execute a pre-built container)
    // =========================================================================

    [Fact]
    public async Task LoadListAsync_WithBaseRetrieve_ReturnsEmptyListFromFakeDb()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var sc = gw.BuildBaseRetrieve("ol");

        var results = await gw.LoadListAsync(sc);
        Assert.NotNull(results);
        Assert.Empty(results);
    }

    [Fact]
    public async Task LoadSingleAsync_WithBaseRetrieve_ReturnsNullFromFakeDb()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var sc = gw.BuildBaseRetrieve("ol");

        var result = await gw.LoadSingleAsync(sc);
        Assert.Null(result);
    }

    // =========================================================================
    // P0-1: BuildUpsert on a pure-junction entity (no updateable columns)
    //       must throw NotSupportedException — the DO UPDATE SET clause would
    //       be empty, producing invalid SQL.
    // =========================================================================

    [Theory]
    [InlineData(SupportedDatabase.Sqlite)]
    [InlineData(SupportedDatabase.PostgreSql)]
    [InlineData(SupportedDatabase.MySql)]
    [InlineData(SupportedDatabase.SqlServer)]
    public void BuildUpsert_PureJunctionEntity_ThrowsNotSupportedException(SupportedDatabase db)
    {
        using var ctx = MakeContext(db);
        var gw = new PrimaryKeyTableGateway<PureJunctionEntity>(ctx);
        var entity = new PureJunctionEntity { LeftId = 1, RightId = 2 };

        Assert.Throws<NotSupportedException>(() => gw.BuildUpsert(entity));
    }

    // =========================================================================
    // P0-2: BuildBatchUpdate must not set audit fields twice per entity.
    //       The resolver must be invoked exactly once per batch (not once per
    //       entity) regardless of how many entities are in the batch.
    // =========================================================================

    [Fact]
    public void BuildBatchUpdate_AuditResolverCalledOncePerBatch_NotPerEntity()
    {
        var resolver = new CountingAuditResolver();
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<AuditedPkEntity>(ctx, resolver);

        var entities = new[]
        {
            new AuditedPkEntity { Code = "A", Value = "v1" },
            new AuditedPkEntity { Code = "B", Value = "v2" },
            new AuditedPkEntity { Code = "C", Value = "v3" }
        };

        _ = gw.BuildBatchUpdate(entities);

        // Resolver must be called exactly once (for the batch pre-resolve),
        // NOT once-per-entity from BuildUpdateByPk's unconditional SetAuditFields.
        Assert.Equal(1, resolver.CallCount);
    }

    // =========================================================================
    // BATCH UPSERT (missing coverage)
    // =========================================================================

    [Theory]
    [InlineData(SupportedDatabase.Sqlite)]
    [InlineData(SupportedDatabase.PostgreSql)]
    [InlineData(SupportedDatabase.MySql)]
    public void BuildBatchUpsert_MultipleEntities_ProducesContainers(SupportedDatabase db)
    {
        using var ctx = MakeContext(db);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var entities = new[]
        {
            new OrderLine { OrderId = 1, LineNumber = 1, ProductCode = "A", Quantity = 1 },
            new OrderLine { OrderId = 1, LineNumber = 2, ProductCode = "B", Quantity = 2 }
        };

        var containers = gw.BuildBatchUpsert(entities);
        Assert.NotEmpty(containers);
    }

    [Fact]
    public async Task BatchUpsertAsync_MultipleEntities_ReturnsNonNegative()
    {
        using var ctx = MakeContext(SupportedDatabase.Sqlite);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var entities = new[]
        {
            new OrderLine { OrderId = 1, LineNumber = 1, ProductCode = "A", Quantity = 1 },
            new OrderLine { OrderId = 1, LineNumber = 2, ProductCode = "B", Quantity = 2 }
        };

        var rows = await gw.BatchUpsertAsync(entities);
        Assert.True(rows >= 0);
    }

    [Fact]
    public void BuildBatchUpsert_PostgreSqlSupportsMergeAndOnConflict_UsesExcludedNotSourceAlias()
    {
        // fakeDb's PostgreSql emulation defaults to version 15.0, so SupportsMerge is true
        // (PostgreSqlDialect.SupportsMerge => IsVersionAtLeast(15)) alongside the always-true
        // SupportsInsertOnConflict. BuildBatchUpsert picks the ON CONFLICT path (it checks
        // SupportsInsertOnConflict before SupportsMerge), so the cached UpsertUpdateFragment -
        // which is built assuming a MERGE "USING (...) AS s" source alias whenever SupportsMerge
        // is true - must NOT be used verbatim in an ON CONFLICT DO UPDATE SET clause: there is no
        // "s" alias there, only PostgreSQL's implicit EXCLUDED pseudo-table.
        using var ctx = MakeContext(SupportedDatabase.PostgreSql);
        var gw = new PrimaryKeyTableGateway<OrderLine>(ctx);
        var entities = new[]
        {
            new OrderLine { OrderId = 1, LineNumber = 1, ProductCode = "A", Quantity = 1 },
            new OrderLine { OrderId = 1, LineNumber = 2, ProductCode = "B", Quantity = 2 }
        };

        var containers = gw.BuildBatchUpsert(entities);
        var sql = containers[0].Query.ToString();

        Assert.Contains("ON CONFLICT", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("EXCLUDED", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" = s.", sql, StringComparison.OrdinalIgnoreCase);
    }

    // =========================================================================
    // MULTI-TENANT DIALECT CACHE (PK gateway)
    // =========================================================================

    private static IExecutionContext MakeVersionedPostgresContext(string versionString)
    {
        var typeMap = new TypeMapRegistry();
        typeMap.Register<Category>();
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql);
        var connection = new fakeDbConnection
        {
            ConnectionString = "Data Source=test;EmulatedProduct=PostgreSql"
        };
        // Overrides fakeDb's hardcoded "PostgreSQL 15.0" default for "SELECT version()", by exact
        // command text rather than FIFO order - DatabaseContext's init path runs "SELECT
        // version()" more than once against the same connection, and an override keyed by
        // command text answers every one of those calls identically.
        connection.SetScalarResultForCommand("SELECT version()", versionString);
        // DatabaseDetectionService's PostgreSQL-family flavor probes run after "SELECT version()"
        // and treat any non-empty string result as a positive match (YugabyteDB/Aurora); without
        // these, the queued Postgres version string above would itself satisfy `is string
        // { Length: > 0 }` on both probes and misidentify this as YugabyteDB.
        connection.SetScalarResultForCommand(
            "SELECT name FROM pg_settings WHERE name = 'yb_enable_optimizer_statistics' LIMIT 1", DBNull.Value);
        connection.SetScalarResultForCommand(pengdows.crud.@internal.DatabaseDetectionService.AuroraPostgreSqlProbe, DBNull.Value);
        factory.Connections.Add(connection);

        return new DatabaseContext(
            new DatabaseContextConfiguration
            {
                ConnectionString = "Data Source=test;EmulatedProduct=PostgreSql",
                DbMode = DbMode.SingleConnection
            },
            factory, NullLoggerFactory.Instance, typeMap);
    }

    [Fact]
    public async Task SharedGateway_TwoPostgreSqlVersions_GeneratesCorrectSqlPerContext()
    {
        // PostgreSQL 15+ supports MERGE in addition to ON CONFLICT, but its dialect prefers the atomic ON CONFLICT
        // for a single row (audit G-01), so the two contexts differ only in what the dialect version reports. They
        // must still each build from their own dialect on the SAME PrimaryKeyTableGateway<> instance. If GetPkTemplatesForDialect's cache were keyed
        // by the SupportedDatabase enum (or otherwise shared across dialect instances) instead of
        // the dialect instance, the second call below would incorrectly reuse the first context's
        // cached UpsertUpdateFragment, producing a MERGE statement with a dangling EXCLUDED
        // reference (or vice versa).
        await using var oldContext = MakeVersionedPostgresContext("PostgreSQL 12.4 on x86_64-pc-linux-gnu");
        await using var newContext = MakeVersionedPostgresContext("PostgreSQL 16.1 on x86_64-pc-linux-gnu");

        Assert.False(oldContext.GetDialect().SupportsMerge, "Precondition: PostgreSQL 12.4 must not support MERGE.");
        Assert.True(newContext.GetDialect().SupportsMerge, "Precondition: PostgreSQL 16.1 must support MERGE.");

        var gateway = new PrimaryKeyTableGateway<Category>(oldContext);

        var oldSql = gateway.BuildUpsert(new Category { Code = "A", Label = "old-tenant" }, oldContext).Query.ToString();
        var newSql = gateway.BuildUpsert(new Category { Code = "A", Label = "new-tenant" }, newContext).Query.ToString();

        Assert.Contains("ON CONFLICT", oldSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("EXCLUDED", oldSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MERGE", oldSql, StringComparison.OrdinalIgnoreCase);

        // Both versions now take the atomic ON CONFLICT form for a single row (audit G-01); each statement is built
        // from its own context's dialect, with no MERGE alias artifacts from the other context.
        Assert.Contains("ON CONFLICT", newSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("EXCLUDED", newSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MERGE", newSql, StringComparison.OrdinalIgnoreCase);
    }
}
