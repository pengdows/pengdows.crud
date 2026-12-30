#region

using System.Data.Common;
using System.Reflection;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using pengdows.crud.wrappers;

#endregion

namespace pengdows.crud;

/// <summary>
/// Table gateway + mapper. SQL-first. No change tracking.
/// Primary table gateway interface for v2.0 and beyond.
/// </summary>
/// <remarks>
/// Reuses the CRUD generation, parameter binding, and mapping surface that existing helpers already depend on.
/// </remarks>
// 2.0 primary
public interface ITableGateway<TEntity, TRowID>
    where TEntity : class, new()
{
    /// <summary>
    /// Fully qualified, quoted table name used by this entity.
    /// </summary>
    string WrappedTableName { get; }

    /// <summary>
    /// Determines what happens when enum parsing fails.
    /// </summary>
    EnumParseFailureMode EnumParseBehavior { get; }

    /// <summary>
    /// Controls how <c>CreatedBy</c>/<c>CreatedOn</c> audit fields treat an entity's existing
    /// values on create. Defaults to <see cref="AuditCreationPolicy.PreserveExplicitValues"/>.
    /// </summary>
    /// <remarks>
    /// Set once when the gateway is constructed (object initializer, e.g.
    /// <c>new TableGateway&lt;T, TId&gt;(ctx) { AuditCreationPolicy = ... }</c>). A gateway is a
    /// singleton shared by every caller, so a request-time setter would let one caller change the
    /// policy for all of them. The accessor is <c>set</c>, not <c>init</c>, only so existing implementers and proxies
    /// of the 2.0.5 interface stay compatible (3.0 makes it <c>init</c>).
    /// </remarks>
    // Default implementation keeps implementations compiled against 2.0.5 binary compatible.
    AuditCreationPolicy AuditCreationPolicy
    {
        get => AuditCreationPolicy.PreserveExplicitValues;
        set
        {
            if (value != AuditCreationPolicy.PreserveExplicitValues)
            {
                throw new NotSupportedException(
                    $"{GetType().Name} does not support {nameof(AuditCreationPolicy)}.{value}.");
            }
        }
    }

    /// <summary>
    /// Returns the database column name that <typeparamref name="TEntity"/>'s property
    /// <paramref name="propertyName"/> is mapped to with <c>[Column]</c>, for custom SQL. Pass
    /// <c>nameof(TEntity.Property)</c> so a renamed property or column can't leave a hard-coded
    /// name behind, and wrap the result for your container's context:
    /// <c>sc.WrapObjectName("o." + ColumnName(nameof(Order.CustomerId)))</c>.
    /// </summary>
    /// <param name="propertyName">The CLR property name (case-sensitive).</param>
    /// <returns>The unquoted column name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="propertyName"/> is null.</exception>
    /// <exception cref="ArgumentException">The property doesn't exist or has no <c>[Column]</c> mapping.</exception>
    // Default implementation keeps implementations compiled against 2.0.5 binary compatible.
    string ColumnName(string propertyName) =>
        throw new NotSupportedException($"{GetType().Name} does not support {nameof(ColumnName)}.");

    /// <summary>
    /// Builds a SQL INSERT for the given object.
    /// </summary>
    /// <remarks>
    /// Creates an <see cref="ISqlContainer"/> without executing it, allowing callers to
    /// inspect or augment the generated command before running it. Override
    /// <paramref name="context"/> only when the command will execute inside a
    /// transaction derived from the parent database context.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildCreate(entity);
    /// sc.Query.Append(" RETURNING Id");
    /// var rows = await sc.ExecuteNonQueryAsync();
    /// </code>
    /// </example>
    ISqlContainer BuildCreate(TEntity objectToCreate, IDatabaseContext? context = null);

    /// <summary>
    /// Executes a SQL INSERT for the given object.
    /// Returns true when exactly one row was affected.
    /// </summary>
    ValueTask<bool> CreateAsync(TEntity entity);

    /// <summary>
    /// Executes a SQL INSERT for the given object with cancellation support.
    /// Returns true when exactly one row was affected.
    /// </summary>
    ValueTask<bool> CreateAsync(TEntity entity, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts a list of entities using the most efficient path for the current dialect.
    /// Delegates to <see cref="BatchCreateAsync"/> — the dialect automatically uses
    /// multi-row VALUES or a per-row fallback as appropriate.
    /// </summary>
    /// <param name="entities">Entities to insert. Empty list returns 0.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>Total number of rows inserted.</returns>
    ValueTask<int> CreateAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default)
        => BatchCreateAsync(entities, context, cancellationToken);

    /// <summary>
    /// Returns a SELECT clause with no WHERE clause.
    /// </summary>
    /// <remarks>
    /// Useful as a starting point when composing more complex queries. When
    /// <paramref name="alias"/> is provided, all column references are qualified
    /// with it; pass an empty string to omit aliasing. The returned container is
    /// not executed automatically; callers may append custom WHERE or ORDER BY
    /// clauses before execution. Provide <paramref name="context"/> only when the
    /// command will run within a transaction created from the parent context.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildBaseRetrieve("e");
    /// sc.AppendWhere()
    ///     .AppendName("e", helper.ColumnName("IsActive"))
    ///     .AppendEquals()
    ///     .AppendParam("isActive");
    /// sc.AddParameterWithValue("isActive", DbType.Boolean, true);
    /// var items = await helper.LoadListAsync(sc);
    /// </code>
    /// </example>
    ISqlContainer BuildBaseRetrieve(string alias, IDatabaseContext? context = null);

    /// <summary>
    /// Returns a SELECT clause with no WHERE clause, including additional projected expressions
    /// beyond the entity's mapped columns.
    /// </summary>
    /// <remarks>
    /// Use this overload when the query needs to SELECT columns from joined tables alongside
    /// the entity's own columns. Each entry in <paramref name="extraSelectExpressions"/> is a
    /// dotted alias.column string (e.g. <c>"tr.object_id"</c>) that is dialect-quoted and
    /// appended to the SELECT list before the FROM clause. This avoids string-parsing the
    /// generated SQL to inject extra columns.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = gateway.BuildBaseRetrieve("t", new[] { "tr.object_id" });
    /// sc.Query.Append(" JOIN wp_term_relationships tr ON ...");
    /// </code>
    /// </example>
    ISqlContainer BuildBaseRetrieve(string alias, IReadOnlyCollection<string> extraSelectExpressions,
        IDatabaseContext? context = null);

    /// <summary>
    /// Builds a SQL SELECT for a list of row IDs (pseudo keys).
    /// </summary>
    /// <remarks>
    /// Use this overload when constructing a query that participates in a larger
    /// statement and therefore requires a table alias. The alias is applied to
    /// all generated column references. The returned container is not executed;
    /// append additional clauses as needed and then call <see cref="LoadListAsync"/>
    /// or <see cref="LoadSingleAsync"/>. Override <paramref name="context"/> only
    /// when executing inside a transaction derived from the parent context.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildRetrieve(new[] { 1, 2, 3 }, "e");
    /// sc.Query.Append(" ORDER BY e.Name");
    /// var list = await helper.LoadListAsync(sc);
    /// </code>
    /// </example>
    ISqlContainer BuildRetrieve(IReadOnlyCollection<TRowID>? listOfIds, string alias,
        IDatabaseContext? context = null);

    /// <summary>
    /// Builds a SQL SELECT for a list of object identities.
    /// </summary>
    /// <remarks>
    /// Similar to the ID-based overload, the alias is mandatory when the generated
    /// SQL needs to join with other tables or be embedded in a subquery. The
    /// returned container can be inspected or modified before execution. Pass
    /// <paramref name="context"/> only for queries that will run within a parent
    /// transaction.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildRetrieve(objectsToFind, "e");
    /// sc.AppendAnd()
    ///     .AppendName("e", helper.ColumnName("IsActive"))
    ///     .AppendEquals()
    ///     .AppendParam("isActive");
    /// sc.AddParameterWithValue("isActive", DbType.Boolean, true);
    /// var list = await helper.LoadListAsync(sc);
    /// </code>
    /// </example>
    ISqlContainer BuildRetrieve(IReadOnlyCollection<TEntity>? listOfObjects, string alias,
        IDatabaseContext? context = null);

    /// <summary>
    /// Overload for retrieving by row IDs (pseudo keys) without alias.
    /// </summary>
    /// <remarks>
    /// Choose this overload for standalone queries where no table alias is required.
    /// The returned container is not executed, enabling inspection or further
    /// modification. Override <paramref name="context"/> only when executing inside
    /// a parent transaction.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildRetrieve(new[] { 1L, 2L });
    /// var items = await helper.LoadListAsync(sc);
    /// </code>
    /// </example>
    ISqlContainer BuildRetrieve(IReadOnlyCollection<TRowID>? listOfIds, IDatabaseContext? context = null);

    /// <summary>
    /// Overload for retrieving by objects without alias.
    /// </summary>
    /// <remarks>
    /// Use when you already have entity instances and do not need to prefix
    /// generated columns with an alias. The resulting container can be adjusted
    /// before being executed against the database. Specify <paramref name="context"/>
    /// only if the command will run within a transaction created from the parent
    /// context.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildRetrieve(objectsToFind);
    /// sc.Query.Append(" ORDER BY Name");
    /// var list = await helper.LoadListAsync(sc);
    /// </code>
    /// </example>
    ISqlContainer BuildRetrieve(IReadOnlyCollection<TEntity>? listOfObjects, IDatabaseContext? context = null);

    /// <summary>
    /// Builds an UPDATE statement asynchronously.
    /// </summary>
    /// <remarks>
    /// Generates SQL using the current values on <paramref name="objectToUpdate"/>. The original
    /// row is reloaded first only when the entity has a <c>[Version]</c> column (equivalent to
    /// <c>loadOriginal: true</c>); otherwise the database is not consulted. The returned container is
    /// not executed automatically, giving callers a chance to adjust the command
    /// before issuing it. Override <paramref name="context"/> only for execution
    /// within a transaction derived from the parent context.
    /// </remarks>
    /// <param name="objectToUpdate">The entity whose current values generate the UPDATE.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the build operation.</param>
    /// <exception cref="InvalidOperationException">No changed columns were found, or the original
    /// row could not be reloaded.</exception>
    /// <example>
    /// <code>
    /// var sc = await helper.BuildUpdateAsync(entity);
    /// sc.Query.Append("; SELECT @@ROWCOUNT");
    /// var rows = await sc.ExecuteNonQueryAsync();
    /// </code>
    /// </example>
    ValueTask<ISqlContainer> BuildUpdateAsync(TEntity objectToUpdate, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds an UPDATE statement, optionally reloading the original.
    /// </summary>
    /// <remarks>
    /// Set <paramref name="loadOriginal"/> to <c>true</c> when the original
    /// persisted values are needed to compute the update statement. The resulting
    /// container is returned without being executed so that it can be inspected or
    /// modified. Supply <paramref name="context"/> only when running within a
    /// transaction created from the parent context.
    /// </remarks>
    /// <param name="objectToUpdate">The entity whose current values generate the UPDATE.</param>
    /// <param name="loadOriginal">When true, reloads the original row before building the statement.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the build operation.</param>
    /// <example>
    /// <code>
    /// var sc = await helper.BuildUpdateAsync(entity, loadOriginal: true);
    /// sc.Query.Append("; SELECT @@ROWCOUNT");
    /// var rows = await sc.ExecuteNonQueryAsync();
    /// </code>
    /// </example>
    ValueTask<ISqlContainer> BuildUpdateAsync(TEntity objectToUpdate, bool loadOriginal, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds a DELETE by row identifier (pseudo key).
    /// </summary>
    /// <remarks>
    /// Returns a container representing the DELETE statement without executing it,
    /// allowing additional clauses to be appended. Override <paramref name="context"/>
    /// only when the command will execute within a transaction from the parent
    /// context.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildDelete(42);
    /// var rows = await sc.ExecuteNonQueryAsync();
    /// </code>
    /// </example>
    ISqlContainer BuildDelete(TRowID id, IDatabaseContext? context = null);

    /// <summary>
    /// Executes a DELETE for the given row identifier (pseudo key) and returns the number of affected rows.
    /// </summary>
    /// <remarks>
    /// Use for deleting a single row by its identifier.
    /// </remarks>
    /// <param name="id">The pseudo key of the row to delete.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <example>
    /// <code>
    /// var rows = await helper.DeleteAsync(42);
    /// </code>
    /// </example>
    ValueTask<int> DeleteAsync(TRowID id, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads all entities matching the provided row IDs (pseudo keys).
    /// </summary>
    /// <remarks>
    /// Convenience wrapper that builds a SELECT for <paramref name="ids"/> and
    /// internally calls <see cref="LoadListAsync"/>. Override
    /// <paramref name="context"/> only when executing within a transaction
    /// created from the parent database context.
    /// </remarks>
    /// <param name="ids">The row IDs to retrieve.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <example>
    /// <code>
    /// var entities = await helper.RetrieveAsync(new[] { 1, 2 });
    /// </code>
    /// </example>
    ValueTask<List<TEntity>> RetrieveAsync(IEnumerable<TRowID> ids, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams entities matching the provided row IDs, yielding results as they are read from the database.
    /// Memory-efficient for large ID lists as it does not materialize the entire result set.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ideal for processing large sets of entities without loading them all into memory at once.
    /// Internally builds a SELECT statement and streams results via <see cref="LoadStreamAsync"/>.
    /// </para>
    /// <para>
    /// The stream can be enumerated multiple times; each enumeration issues a new database query.
    /// Breaking from the enumeration early disposes the reader and stops processing remaining results.
    /// Cancellation is observed during database operations and iteration.
    /// </para>
    /// <para>
    /// Override <paramref name="context"/> only when executing within a transaction created from the parent database context.
    /// </para>
    /// </remarks>
    /// <param name="ids">Collection of row IDs to retrieve.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the streaming operation.</param>
    /// <returns>An async stream of entities matching the provided IDs.</returns>
    /// <example>
    /// <code>
    /// await foreach (var order in helper.RetrieveStreamAsync(orderIds, cancellationToken: cts.Token))
    /// {
    ///     await ProcessOrderAsync(order);
    ///     if (shouldStop) break;
    /// }
    /// </code>
    /// </example>
    IAsyncEnumerable<TEntity> RetrieveStreamAsync(IEnumerable<TRowID> ids, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a batch DELETE for row IDs (pseudo keys) and returns the number of affected rows.
    /// Automatically chunks requests that exceed the dialect's parameter limit.
    /// </summary>
    /// <param name="ids">The row IDs to delete.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <example>
    /// <code>
    /// var rows = await helper.BatchDeleteAsync(new[] { 1, 2, 3 });
    /// </code>
    /// </example>
    ValueTask<int> BatchDeleteAsync(IEnumerable<TRowID> ids, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes a DELETE for all provided row IDs (pseudo keys) and returns the number of affected rows.
    /// Delegates to <see cref="BatchDeleteAsync(IEnumerable{TRowID}, IDatabaseContext?, CancellationToken)"/>.
    /// </summary>
    /// <param name="ids">The row IDs to delete.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <example>
    /// <code>
    /// var rows = await helper.DeleteAsync(new[] { 1, 2, 3 });
    /// </code>
    /// </example>
    ValueTask<int> DeleteAsync(IEnumerable<TRowID> ids, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default)
        => BatchDeleteAsync(ids, context, cancellationToken);

    /// <summary>
    /// Builds one or more SQL DELETE statements for row IDs (pseudo keys).
    /// Chunking follows the same parameter-limit rules as execution.
    /// </summary>
    /// <param name="ids">The row IDs to delete.</param>
    /// <param name="context">Optional database context override for transaction scenarios.</param>
    /// <returns>One or more SQL containers, each representing a chunk of the batch.</returns>
    IReadOnlyList<ISqlContainer> BuildBatchDelete(IEnumerable<TRowID> ids, IDatabaseContext? context = null);

    /// <summary>
    /// Builds one or more SQL DELETE statements for a list of object identities (primary keys).
    /// </summary>
    /// <remarks>
    /// Generates <c>DELETE FROM t WHERE (k1 = @p1 AND k2 = @p2) OR (k1 = @p3 AND k2 = @p4) ...</c>.
    /// Automatically chunked to respect parameter limits.
    /// </remarks>
    /// <param name="entities">The entities to delete. Must not be null.</param>
    /// <param name="context">Optional database context override for transaction scenarios.</param>
    /// <returns>One or more SQL containers, each representing a chunk of the batch.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="entities"/> is null.</exception>
    IReadOnlyList<ISqlContainer> BuildBatchDelete(IReadOnlyCollection<TEntity> entities,
        IDatabaseContext? context = null);

    /// <summary>
    /// Executes a DELETE for all provided object identities (primary keys) and returns the total number of affected rows.
    /// Empty lists return 0. Automatically chunked to respect parameter limits.
    /// </summary>
    /// <param name="entities">The entities to delete. Must not be null.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>Total number of affected rows across all chunks.</returns>
    ValueTask<int> BatchDeleteAsync(IReadOnlyCollection<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes all provided entities (by primary key) and returns the total number of affected rows.
    /// Delegates to <see cref="BatchDeleteAsync(IReadOnlyCollection{TEntity}, IDatabaseContext?, CancellationToken)"/>.
    /// </summary>
    /// <param name="entities">The entities to delete. Must not be null.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>Total number of affected rows across all chunks.</returns>
    ValueTask<int> DeleteAsync(IReadOnlyCollection<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default)
        => BatchDeleteAsync(entities, context, cancellationToken);

    /// <summary>
    /// Executes an UPDATE for the given object and returns the number of affected rows.
    /// Returns 0 when no changes are detected.
    /// </summary>
    /// <remarks>
    /// Executes an UPDATE using the values currently on <paramref name="objectToUpdate"/>. The
    /// original row is reloaded first only when the entity has a <c>[Version]</c> column; for
    /// versioned entities, 0 rows affected throws <c>ConcurrencyConflictException</c>.
    /// On success, a numeric <c>[Version]</c> is written back into the entity as the incremented value.
    /// </remarks>
    /// <param name="objectToUpdate">The entity whose current values generate the UPDATE.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <example>
    /// <code>
    /// var rows = await helper.UpdateAsync(entity);
    /// </code>
    /// </example>
    ValueTask<int> UpdateAsync(TEntity objectToUpdate, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates a list of entities using the most efficient path for the current dialect.
    /// Delegates to <see cref="BatchUpdateAsync"/> — dialects that support native batch UPDATE
    /// (PostgreSQL, SQL Server, Snowflake) use a single multi-row statement; others fall back
    /// to individual UPDATE statements automatically.
    /// </summary>
    /// <param name="entities">Entities to update. Empty list returns 0.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>Total number of rows affected.</returns>
    ValueTask<int> UpdateAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default)
        => BatchUpdateAsync(entities, context, cancellationToken);

    /// <summary>
    /// Executes an UPDATE for the given object, optionally reloading the original,
    /// and returns the number of affected rows. Returns 0 when no changes are detected.
    /// </summary>
    /// <remarks>
    /// Setting <paramref name="loadOriginal"/> to <c>true</c> reloads the
    /// original row so that differences can be detected before executing the update.
    /// For versioned entities, 0 rows affected throws <c>ConcurrencyConflictException</c>.
    /// On success, a numeric <c>[Version]</c> is written back into the entity as the incremented value.
    /// </remarks>
    /// <param name="objectToUpdate">The entity whose current values generate the UPDATE.</param>
    /// <param name="loadOriginal">When true, reloads the original row before building the update.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <example>
    /// <code>
    /// var rows = await helper.UpdateAsync(entity, loadOriginal: true);
    /// </code>
    /// </example>
    ValueTask<int> UpdateAsync(TEntity objectToUpdate, bool loadOriginal, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds a provider-specific UPSERT statement.
    /// </summary>
    /// <remarks>
    /// Generates dialect-specific INSERT-or-UPDATE logic but does not execute it,
    /// enabling callers to inspect or tweak the resulting statement. Pass
    /// <paramref name="context"/> only when executing within a transaction of the
    /// parent context.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildUpsert(entity);
    /// var rows = await sc.ExecuteNonQueryAsync();
    /// </code>
    /// </example>
    ISqlContainer BuildUpsert(TEntity entity, IDatabaseContext? context = null);

    /// <summary>
    /// Executes a provider-specific UPSERT for the given entity and returns the affected row count.
    /// </summary>
    /// <param name="entity">The entity to insert or update.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    ValueTask<int> UpsertAsync(TEntity entity, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Upserts a list of entities using the most efficient path for the current dialect.
    /// Delegates to <see cref="BatchUpsertAsync"/> — PostgreSQL/CockroachDB/SQLite/DuckDB use
    /// <c>INSERT … ON CONFLICT DO UPDATE</c>, MySQL/MariaDB use <c>ON DUPLICATE KEY UPDATE</c>,
    /// and other dialects fall back to individual MERGE/UPSERT per entity.
    /// </summary>
    /// <param name="entities">Entities to upsert. Empty list returns 0.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>Total number of rows affected.</returns>
    ValueTask<int> UpsertAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default)
        => BatchUpsertAsync(entities, context, cancellationToken);

    /// <summary>
    /// Loads a single object from the database using its <c>[PrimaryKey]</c> column values.
    /// </summary>
    /// <remarks>
    /// Use when the entity has a composite key or when the values are already
    /// populated on an instance of <typeparamref name="TEntity"/>. Internally
    /// builds the query and delegates materialization to <see cref="LoadSingleAsync"/>.
    /// Supply <paramref name="context"/> only for transactions derived from the
    /// parent context.
    /// </remarks>
    /// <param name="objectToRetrieve">Entity instance with primary key values populated.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <example>
    /// <code>
    /// var found = await helper.RetrieveOneAsync(entity);
    /// </code>
    /// </example>
    ValueTask<TEntity?> RetrieveOneAsync(TEntity objectToRetrieve, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads a single object from the database using the row ID (<c>[Id]</c> pseudo key).
    /// </summary>
    /// <remarks>
    /// Use this overload when only the row ID is known. Builds the query and delegates
    /// materialization to <see cref="LoadSingleAsync"/>. Override
    /// <paramref name="context"/> only when running inside a transaction from
    /// the parent context.
    /// </remarks>
    /// <param name="id">The pseudo key of the row to retrieve.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <example>
    /// <code>
    /// var found = await helper.RetrieveOneAsync(42);
    /// </code>
    /// </example>
    ValueTask<TEntity?> RetrieveOneAsync(TRowID id, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads a single object using a custom SQL container.
    /// </summary>
    /// <remarks>
    /// Executes the provided <paramref name="sc"/> and maps the first row into
    /// a <typeparamref name="TEntity"/>. Useful when you already have a SQL
    /// statement, such as one produced by <c>BuildRetrieve</c>.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildRetrieve(new[] { id });
    /// var entity = await helper.LoadSingleAsync(sc);
    /// </code>
    /// </example>
    ValueTask<TEntity?> LoadSingleAsync(ISqlContainer sc);

    /// <summary>
    /// Loads a single object using a custom SQL container with cancellation support.
    /// </summary>
    ValueTask<TEntity?> LoadSingleAsync(ISqlContainer sc, CancellationToken cancellationToken);

    /// <summary>
    /// Loads a list of objects using the provided SQL container.
    /// </summary>
    /// <remarks>
    /// Executes <paramref name="sc"/> and materializes each row into a
    /// <typeparamref name="TEntity"/>. Serves as the lower-level counterpart
    /// to <see cref="RetrieveAsync"/> when a custom query is required.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildRetrieve(new[] { 1, 2, 3 });
    /// var list = await helper.LoadListAsync(sc);
    /// </code>
    /// </example>
    ValueTask<List<TEntity>> LoadListAsync(ISqlContainer sc);

    /// <summary>
    /// Loads a list of objects using the provided SQL container with cancellation support.
    /// </summary>
    ValueTask<List<TEntity>> LoadListAsync(ISqlContainer sc, CancellationToken cancellationToken);

    /// <summary>
    /// Streams objects using the provided SQL container, yielding results as they are read from the database.
    /// This method is memory-efficient for large result sets as it does not materialize the entire list in memory.
    /// </summary>
    /// <param name="sc">The SQL container with the query to execute.</param>
    /// <returns>An async enumerable stream of entities.</returns>
    /// <remarks>
    /// Use this method when processing large result sets to avoid loading all rows into memory at once.
    /// The underlying database reader remains open while enumerating, so ensure you consume the stream
    /// or dispose of it properly. Supports cancellation via the async enumerable pattern.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildBaseRetrieve("e");
    /// sc.Query.Append(" WHERE e.Status = 'Active'");
    ///
    /// await foreach (var entity in helper.LoadStreamAsync(sc))
    /// {
    ///     await ProcessEntityAsync(entity);
    /// }
    /// </code>
    /// </example>
    IAsyncEnumerable<TEntity> LoadStreamAsync(ISqlContainer sc);

    /// <summary>
    /// Streams objects using the provided SQL container with cancellation support,
    /// yielding results as they are read from the database.
    /// This method is memory-efficient for large result sets as it does not materialize the entire list in memory.
    /// </summary>
    /// <param name="sc">The SQL container with the query to execute.</param>
    /// <param name="cancellationToken">Token to cancel the streaming operation.</param>
    /// <returns>An async enumerable stream of entities.</returns>
    /// <remarks>
    /// Use this method when processing large result sets to avoid loading all rows into memory at once.
    /// The underlying database reader remains open while enumerating, so ensure you consume the stream
    /// or dispose of it properly.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildBaseRetrieve("e");
    /// sc.Query.Append(" WHERE e.CreatedDate > @startDate");
    /// sc.AddParameterWithValue("startDate", DbType.DateTime, DateTime.UtcNow.AddDays(-30));
    ///
    /// await foreach (var entity in helper.LoadStreamAsync(sc, cancellationToken))
    /// {
    ///     await ProcessEntityAsync(entity, cancellationToken);
    /// }
    /// </code>
    /// </example>
    IAsyncEnumerable<TEntity> LoadStreamAsync(ISqlContainer sc, CancellationToken cancellationToken);

    // =========================================================================
    // Batch Operations
    // =========================================================================

    /// <summary>
    /// Builds one or more multi-row INSERT statements for the given entities.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Generates <c>INSERT INTO t (cols) VALUES (...), (...), (...)</c> statements.
    /// When the number of entities exceeds the dialect's parameter limit, the result
    /// is automatically chunked into multiple containers.
    /// </para>
    /// <para>
    /// Audit fields and version columns are set on each entity before SQL generation,
    /// following the same rules as <see cref="BuildCreate"/>.
    /// </para>
    /// </remarks>
    /// <param name="entities">The entities to insert. Must not be null.</param>
    /// <param name="context">Optional database context override for transaction scenarios.</param>
    /// <returns>One or more SQL containers, each representing a chunk of the batch.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="entities"/> is null.</exception>
    /// <example>
    /// <code>
    /// var containers = helper.BuildBatchCreate(entities);
    /// foreach (var sc in containers)
    /// {
    ///     await sc.ExecuteNonQueryAsync();
    /// }
    /// </code>
    /// </example>
    IReadOnlyList<ISqlContainer> BuildBatchCreate(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null);

    /// <summary>
    /// Executes a batch INSERT for the given entities and returns the total number of affected rows.
    /// </summary>
    /// <remarks>
    /// Empty lists return 0. Single-entity lists delegate to <see cref="CreateAsync(TEntity, IDatabaseContext?, CancellationToken)"/>.
    /// Multiple entities are chunked and executed sequentially.
    /// </remarks>
    /// <param name="entities">The entities to insert. Must not be null.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    /// <returns>Total number of affected rows across all chunks.</returns>
    ValueTask<int> BatchCreateAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds one or more optimized statements for the given entities to perform a batch UPDATE.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Uses the most efficient dialect-specific strategy (e.g. UPDATE FROM VALUES for Snowflake/Postgres,
    /// MERGE for SQL Server).
    /// </para>
    /// <para>
    /// All columns are updated; change tracking is not used for batch updates.
    /// </para>
    /// </remarks>
    /// <param name="entities">The entities to update. Must not be null.</param>
    /// <param name="context">Optional database context override for transaction scenarios.</param>
    /// <returns>One or more SQL containers, each representing a chunk of the batch.</returns>
    IReadOnlyList<ISqlContainer> BuildBatchUpdate(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null);

    /// <summary>
    /// Executes a batch UPDATE for the given entities and returns the total affected rows.
    /// </summary>
    /// <remarks>
    /// Versioned entities are updated one by one: an entity whose UPDATE affects 0 rows throws
    /// <c>ConcurrencyConflictException</c>, and each successfully updated entity gets its incremented
    /// <c>[Version]</c> written back.
    /// </remarks>
    /// <param name="entities">The entities to update. Must not be null.</param>
    /// <param name="context">Optional database context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Optional token to cancel the operation.</param>
    /// <returns>A Task representing the total number of rows affected across all chunks.</returns>
    ValueTask<int> BatchUpdateAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds one or more provider-specific batch UPSERT statements for the given entities.
    /// </summary>
    /// <remarks>
    /// <para>
    /// SQL generated depends on the database dialect:
    /// </para>
    /// <list type="bullet">
    /// <item><description>PostgreSQL family, SQLite, DuckDB: Multi-row <c>INSERT ... ON CONFLICT DO UPDATE</c></description></item>
    /// <item><description>MySQL family: Multi-row <c>INSERT ... ON DUPLICATE KEY UPDATE</c></description></item>
    /// <item><description>Other dialects (e.g. SQL Server, Oracle, Firebird): Falls back to individual <see cref="BuildUpsert"/> per entity</description></item>
    /// </list>
    /// <para>
    /// Requires either <c>[PrimaryKey]</c> columns or a writable <c>[Id]</c> attribute for conflict detection.
    /// </para>
    /// </remarks>
    /// <param name="entities">The entities to upsert. Must not be null.</param>
    /// <param name="context">Optional database context override for transaction scenarios.</param>
    /// <returns>One or more SQL containers.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="entities"/> is null.</exception>
    /// <exception cref="NotSupportedException">Thrown when the entity has no suitable conflict key.</exception>
    IReadOnlyList<ISqlContainer> BuildBatchUpsert(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null);

    /// <summary>
    /// Executes a batch UPSERT for the given entities and returns the total number of affected rows.
    /// </summary>
    /// <remarks>
    /// With a <c>[Version]</c> column, a stale version on an existing row is detected where the
    /// generated SQL carries a version guard: <c>MERGE</c> dialects (except Firebird) and
    /// <c>INSERT ... ON CONFLICT DO UPDATE ... WHERE</c> dialects. There, a statement that affects
    /// fewer rows than it contains entities throws <c>ConcurrencyConflictException</c>; statements
    /// executed before it have already been written, so run the batch inside a transaction to make
    /// it all-or-nothing. MySQL/MariaDB-family <c>ON DUPLICATE KEY UPDATE</c> and Firebird
    /// <c>UPDATE OR INSERT</c> have no version guard and cannot detect a stale version: the row is
    /// overwritten and no exception is thrown. Use <see cref="BatchUpdateAsync"/> there when a stale
    /// write must be rejected.
    /// </remarks>
    /// <param name="entities">The entities to upsert. Must not be null.</param>
    /// <param name="context">Optional context override for transaction scenarios.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    ValueTask<int> BatchUpsertAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Appends a WHERE (or AND, when <see cref="ISqlContainer.HasWhereAppended"/> is set) filter matching any of the given
    /// IDs on the given column — an IN list, <c>=</c> for a single ID, or a set-valued parameter
    /// where the dialect supports one. A null ID renders as <c>IS NULL</c>; duplicates are removed.
    /// </summary>
    /// <remarks>
    /// Useful for extending a custom <see cref="ISqlContainer"/> with an IN filter.
    /// This helper only mutates the provided container; it does not execute the
    /// command.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildBaseRetrieve("e");
    /// helper.BuildWhere("e.Id", new[] { 1, 2 }, sc);
    /// var rows = await helper.LoadListAsync(sc);
    /// </code>
    /// </example>
    ISqlContainer BuildWhere(string wrappedColumnName, IEnumerable<TRowID> ids, ISqlContainer sqlContainer);

    /// <summary>
    /// Appends a composite primary key WHERE clause to the SQL container.
    /// </summary>
    /// <remarks>
    /// Call when multiple key columns are required to identify rows. If
    /// <paramref name="alias"/> is provided, each column reference is qualified
    /// accordingly; otherwise the table name is used as-is. The method only
    /// augments <paramref name="sc"/>; execution remains the caller's
    /// responsibility.
    /// </remarks>
    /// <example>
    /// <code>
    /// var sc = helper.BuildBaseRetrieve("e");
    /// helper.BuildWhereByPrimaryKey(entities, sc, "e");
    /// var list = await helper.LoadListAsync(sc);
    /// </code>
    /// </example>
    void BuildWhereByPrimaryKey(IReadOnlyCollection<TEntity>? listOfObjects, ISqlContainer sc, string alias = "");

    // =========================================================================
    // COUNT helpers
    // =========================================================================

    /// <summary>Returns <c>SELECT COUNT(*)</c> of all rows in this table.</summary>
    ValueTask<long> CountAllAsync(IDatabaseContext? context = null);

    /// <summary>
    /// Returns <c>SELECT COUNT(*)</c> filtered by a single column equality (or LIKE when
    /// <paramref name="isLike"/> is <see langword="true"/>) check.
    /// All identifiers are quoted and values parameterized.
    /// </summary>
    ValueTask<long> CountWhereAsync(string column, string value, bool isLike = false,
        IDatabaseContext? context = null);

    /// <summary>Returns <c>SELECT COUNT(*)</c> of rows where <paramref name="column"/> IS NULL.</summary>
    ValueTask<long> CountWhereNullAsync(string column, IDatabaseContext? context = null);

    /// <summary>
    /// Returns <c>SELECT COUNT(*)</c> where <paramref name="column"/> equals <paramref name="value"/>,
    /// optionally combined with an IS NULL or IS NOT NULL check on a second column.
    /// At most one of <paramref name="andWhereNull"/> or <paramref name="andWhereNotNull"/> may be set.
    /// <exception cref="ArgumentException">
    /// Both <paramref name="andWhereNull"/> and <paramref name="andWhereNotNull"/> were supplied.
    /// </exception>
    /// </summary>
    ValueTask<long> CountWhereEqualsAsync(string column, string value,
        string? andWhereNull = null, string? andWhereNotNull = null,
        IDatabaseContext? context = null);
}
