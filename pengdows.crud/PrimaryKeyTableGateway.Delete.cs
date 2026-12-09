// =============================================================================
// FILE: PrimaryKeyTableGateway.Delete.cs
// PURPOSE: Batch DELETE and batch CREATE operations keyed on [PrimaryKey] columns.
// =============================================================================

using System.Data;
using System.Data.Common;
using pengdows.crud.@internal;

namespace pengdows.crud;

/// <summary>
/// PrimaryKeyTableGateway partial: DELETE and batch CREATE operations.
/// </summary>
public partial class PrimaryKeyTableGateway<TEntity>
{
    // =========================================================================
    // BATCH CREATE
    // =========================================================================

    /// <inheritdoc/>
    public IReadOnlyList<ISqlContainer> BuildBatchCreate(IReadOnlyList<TEntity> entities,
        IExecutionContext? context = null)
    {
        if (entities == null)
        {
            throw new ArgumentNullException(nameof(entities));
        }

        if (entities.Count == 0)
        {
            return Array.Empty<ISqlContainer>();
        }

        var ctx = context ?? _context;
        var dialect = GetDialect(ctx);

        if (!dialect.SupportsBatchInsert)
        {
            var fallback = new List<ISqlContainer>(entities.Count);
            foreach (var entity in entities)
            {
                var container = BuildCreate(entity, ctx);
                TrackBatchContainer(container, [entity]);
                fallback.Add(container);
            }

            return fallback;
        }

        var insertableColumns = GetCachedInsertableColumns();
        var auditValues = _hasAuditColumns ? ResolveAuditValuesForBatch() : null;

        foreach (var entity in entities)
        {
            if (_hasAuditColumns)
            {
                SetAuditFields(entity, false, auditValues);
            }

            InitializeVersion(entity);
        }

        var chunks = ChunkList(entities, insertableColumns.Count, ctx.MaxParameterLimit, dialect.MaxRowsPerBatch);
        var result = new List<ISqlContainer>(chunks.Count);

        foreach (var chunk in chunks)
        {
            result.Add(BuildBatchInsertContainer(chunk, insertableColumns, ctx, dialect));
        }

        return result;
    }

    /// <inheritdoc/>
    public async ValueTask<int> BatchCreateAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null,
        CancellationToken cancellationToken = default)
    {
        if (entities == null)
        {
            throw new ArgumentNullException(nameof(entities));
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (entities.Count == 0)
        {
            return 0;
        }

        var ctx = context ?? _context;
        await EnsureDeclaredTypesAsync(ctx, cancellationToken).ConfigureAwait(false); // TYPE-020
        if (entities.Count == 1)
        {
            return await CreateAsync(entities[0], ctx, cancellationToken).ConfigureAwait(false) ? 1 : 0;
        }

        var auditSnapshots = SnapshotBatchAuditFields(entities);
        return await ExecuteBatchAsync(entities, BuildBatchCreate(entities, ctx), auditSnapshots,
            BatchCheck.None, ctx, cancellationToken).ConfigureAwait(false);
    }

    // =========================================================================
    // BATCH DELETE
    // =========================================================================

    /// <inheritdoc/>
    public IReadOnlyList<ISqlContainer> BuildBatchDelete(IReadOnlyCollection<TEntity> entities,
        IExecutionContext? context = null)
    {
        if (entities == null)
        {
            throw new ArgumentNullException(nameof(entities));
        }

        if (entities.Count == 0)
        {
            return Array.Empty<ISqlContainer>();
        }

        var ctx = context ?? _context;
        var dialect = GetDialect(ctx);
        var pkCols = _tableInfo.PrimaryKeys;

        var result = new List<ISqlContainer>(entities.Count);

        foreach (var entity in entities)
        {
            var sc = ctx.CreateSqlContainer();
            var parameters = new List<DbParameter>(pkCols.Count);
            var counters = new ClauseCounters();

            sc.Query.Append("DELETE FROM ").Append(BuildWrappedTableName(dialect)).Append('\n')
                .Append(SqlFragments.Where);

            for (var i = 0; i < pkCols.Count; i++)
            {
                if (i > 0)
                {
                    sc.Query.Append(SqlFragments.And);
                }

                var pk = pkCols[i];
                var value = pk.MakeParameterValueFromField(entity);

                sc.Query.Append(WrapColumnReference(dialect, pk.Name));

                if (Utils.IsNullOrDbNull(value))
                {
                    sc.Query.Append(" IS NULL");
                }
                else
                {
                    var pName = counters.NextKey();
                    var param = dialect.CreateDbParameter(pName, pk.DbType, value);
                    parameters.Add(param);
                    sc.Query.Append(" = ");
                    if (dialect.SupportsNamedParameters)
                    {
                        sc.Query.Append(dialect.ParameterMarker);
                        sc.Query.Append(pName);
                    }
                    else
                    {
                        sc.Query.Append('?');
                    }
                }
            }

            sc.AddParameters(parameters);
            result.Add(sc);
        }

        return result;
    }

    /// <inheritdoc/>
    public async ValueTask<int> BatchDeleteAsync(IReadOnlyCollection<TEntity> entities, IExecutionContext? context = null,
        CancellationToken cancellationToken = default)
    {
        if (entities == null)
        {
            throw new ArgumentNullException(nameof(entities));
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (entities.Count == 0)
        {
            return 0;
        }

        var ctx = context ?? _context;
        return await ExecuteBatchAsync(Array.Empty<TEntity>(), BuildBatchDelete(entities, ctx),
            null, BatchCheck.None, ctx, cancellationToken).ConfigureAwait(false);
    }
}
