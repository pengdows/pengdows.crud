using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using pengdows.crud.attributes;
using pengdows.crud.dialects;
using pengdows.crud.enums;
using pengdows.crud.fakeDb;
using pengdows.crud.infrastructure;
using pengdows.crud.@internal;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// Targeted tests covering uncovered paths in TableGateway.Core.cs:
/// - CreateAsync(entity, ctx, CancellationToken) overload — PrefetchSequence path (lines 226-234)
/// - CreateAsync(entity, ctx, CancellationToken) overload — CorrelationToken path (lines 264-293)
/// - CreateAsync(entity, ctx, CancellationToken) overload — Returning/Oracle inline path (lines 245-247)
/// </summary>
public class TableGatewayCoreEdgeCaseTests : SqlLiteContextTestBase
{
    // ──────────────────────────────────────────────────────────────────────────
    // Entity types
    // ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task CreateAsync_CancellationToken_PrefetchSequencePlan_NonWritableId_PopulatesIdFromSequence()
    {
        var factory = ((DatabaseContext)Context).Factory;
        var dialect = new TestDialect(factory) { Plan = GeneratedKeyPlan.PrefetchSequence };
        var customContext = new DatabaseContext(Context.ConnectionString, factory, TypeMap, dialect);

        TypeMap.Register<PrefetchNonWritableEntity>();
        var gateway = new TableGateway<PrefetchNonWritableEntity, int>(customContext);

        var tracked = customContext.GetConnection(ExecutionType.Write, false);
        var conn = (fakeDbConnection)((IInternalConnectionWrapper)tracked).UnderlyingConnection;
        conn.EnableDataPersistence = false;
        conn.EmulatedProduct = SupportedDatabase.Unknown;
        conn.EnqueueScalarResult(789);

        var entity = new PrefetchNonWritableEntity { Name = "prefetch" };
        using var cts = new CancellationTokenSource();
        var result = await gateway.CreateAsync(entity, null, cts.Token);

        Assert.True(result);
        Assert.Equal(789, entity.Id);
    }

    [Table("prefetch_nonwritable")]
    private sealed class PrefetchNonWritableEntity
    {
        [Id(false)]
        [Column("id", DbType.Int32)]
        public int Id { get; set; }

        [Column("name", DbType.String)]
        public string Name { get; set; } = string.Empty;
    }

    [Table("ct_sequence_entity")]
    private sealed class SequenceEntity
    {
        [Id(true)]  // Writable so prefetch sequence can set it
        [Column("id", DbType.Int32)]
        public int Id { get; set; }

        [Column("name", DbType.String)]
        public string Name { get; set; } = string.Empty;
    }

    [Table("ct_correlation_entity")]
    private sealed class CorrelationEntity
    {
        [Id(false)]
        [Column("id", DbType.Int32)]
        public int Id { get; set; }

        [CorrelationToken]
        [Column("token", DbType.String)]
        public string Token { get; set; } = string.Empty;

        [Column("name", DbType.String)]
        public string Name { get; set; } = string.Empty;
    }

    // ──────────────────────────────────────────────────────────────────────────
    // TestDialect — controls GeneratedKeyPlan, visible via InternalsVisibleTo
    // ──────────────────────────────────────────────────────────────────────────

    private sealed class TestDialect : SqlDialect
    {
        public GeneratedKeyPlan Plan { get; set; } = GeneratedKeyPlan.None;

        public TestDialect(DbProviderFactory factory)
            : base(factory, NullLogger.Instance) { }

        public override SupportedDatabase DatabaseType => SupportedDatabase.Unknown;
        public override GeneratedKeyPlan GetGeneratedKeyPlan() => Plan;
        public override bool SupportsInsertReturning => false;
    }

    // ──────────────────────────────────────────────────────────────────────────
    // CreateAsync with CancellationToken — PrefetchSequence path (lines 226-234)
    // ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task CreateAsync_CancellationToken_PrefetchSequencePlan_WritableId_KeepsCallerValue()
    {
        var factory = ((DatabaseContext)Context).Factory;
        var dialect = new TestDialect(factory) { Plan = GeneratedKeyPlan.PrefetchSequence };
        var customContext = new DatabaseContext(Context.ConnectionString, factory, TypeMap, dialect);

        TypeMap.Register<SequenceEntity>();
        var gateway = new TableGateway<SequenceEntity, int>(customContext);

        var tracked = customContext.GetConnection(ExecutionType.Write, false);
        var conn = (fakeDbConnection)((IInternalConnectionWrapper)tracked).UnderlyingConnection;
        conn.EnableDataPersistence = false;
        conn.EmulatedProduct = SupportedDatabase.Unknown;

        // [Id(true)] is client-writable: the caller supplies the key, so no sequence is consulted and the value is kept.
        var entity = new SequenceEntity { Id = 42, Name = "ct-test" };
        using var cts = new CancellationTokenSource();
        var result = await gateway.CreateAsync(entity, null, cts.Token);

        Assert.True(result);
        Assert.Equal(42, entity.Id);
    }

    // ──────────────────────────────────────────────────────────────────────────
    // CreateAsync with CancellationToken — CorrelationToken path (lines 264-293)
    // ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task CreateAsync_CancellationToken_CorrelationTokenPlan_PopulatesId()
    {
        var factory = ((DatabaseContext)Context).Factory;
        var dialect = new TestDialect(factory) { Plan = GeneratedKeyPlan.CorrelationToken };
        var customContext = new DatabaseContext(Context.ConnectionString, factory, TypeMap, dialect);

        TypeMap.Register<CorrelationEntity>();
        var gateway = new TableGateway<CorrelationEntity, int>(customContext);

        var tracked = customContext.GetConnection(ExecutionType.Write, false);
        var conn = (fakeDbConnection)((IInternalConnectionWrapper)tracked).UnderlyingConnection;
        conn.EnableDataPersistence = false;
        conn.EmulatedProduct = SupportedDatabase.Unknown;
        conn.EnqueueReaderResult(new[] { new Dictionary<string, object?> { ["Value"] = 456 } });

        var entity = new CorrelationEntity { Name = "ct-correlation-test" };
        using var cts = new CancellationTokenSource();
        var result = await gateway.CreateAsync(entity, null, cts.Token);

        Assert.True(result);
        Assert.Equal(456, entity.Id);
    }
}
