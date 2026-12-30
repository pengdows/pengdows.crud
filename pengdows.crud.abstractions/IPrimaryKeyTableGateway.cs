#region

using System.Data.Common;
using System.Reflection;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using pengdows.crud.wrappers;

#endregion

namespace pengdows.crud;

/// <summary>
/// Table gateway for entities identified solely by <c>[PrimaryKey]</c> columns —
/// no surrogate <c>[Id]</c> column required.
/// </summary>
/// <remarks>
/// <para>
/// Use <see cref="IPrimaryKeyTableGateway{TEntity}"/> as the entry point for tables that carry
/// only a natural/composite primary key and no surrogate identity column. All CRUD, batch,
/// and upsert operations use the <c>[PrimaryKey]</c> column(s) as the conflict / lookup key.
/// </para>
/// <para>
/// For tables that also carry a surrogate <c>[Id]</c> column use
/// <see cref="ITableGateway{TEntity,TRowID}"/> instead — it exposes both key styles.
/// </para>
/// </remarks>
/// <typeparam name="TEntity">Entity type mapped to the table. Must have a parameterless constructor.</typeparam>
public interface IPrimaryKeyTableGateway<TEntity>
    where TEntity : class, new()
{
    /// <summary>Fully qualified, quoted table name used by this entity.</summary>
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

    // =========================================================================
    // CREATE
    // =========================================================================

    /// <summary>Builds a SQL INSERT for the given entity without executing it.</summary>
    ISqlContainer BuildCreate(TEntity objectToCreate, IDatabaseContext? context = null);

    /// <summary>Executes a SQL INSERT. Returns true when exactly one row was affected.</summary>
    ValueTask<bool> CreateAsync(TEntity entity);

    /// <summary>Executes a SQL INSERT with optional context and cancellation support.</summary>
    ValueTask<bool> CreateAsync(TEntity entity, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts a list of entities. Delegates to <see cref="BatchCreateAsync"/>.
    /// </summary>
    ValueTask<int> CreateAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default)
        => BatchCreateAsync(entities, context, cancellationToken);

    // =========================================================================
    // RETRIEVE
    // =========================================================================

    /// <summary>Returns a SELECT clause with no WHERE clause.</summary>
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
    /// Returns a SELECT clause with no WHERE clause, including extra projected expressions.
    /// </summary>
    ISqlContainer BuildBaseRetrieve(string alias, IReadOnlyCollection<string> extraSelectExpressions,
        IDatabaseContext? context = null);

    /// <summary>
    /// Builds a SELECT … WHERE (pk1 = … AND pk2 = …) OR … over the <c>[PrimaryKey]</c> values of
    /// the given entity list. Throws <see cref="ArgumentException"/> if the list is null or empty.
    /// </summary>
    ISqlContainer BuildRetrieve(IReadOnlyCollection<TEntity>? listOfObjects, string alias,
        IDatabaseContext? context = null);

    /// <summary>
    /// Builds a SELECT … WHERE (pk1 = … AND pk2 = …) OR … over the <c>[PrimaryKey]</c> values of
    /// the given entity list, without alias. Throws <see cref="ArgumentException"/> if the list is
    /// null or empty.
    /// </summary>
    ISqlContainer BuildRetrieve(IReadOnlyCollection<TEntity>? listOfObjects,
        IDatabaseContext? context = null);

    /// <summary>
    /// Retrieves a single entity by its <c>[PrimaryKey]</c> column values.
    /// </summary>
    ValueTask<TEntity?> RetrieveOneAsync(TEntity objectToRetrieve, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    // =========================================================================
    // UPDATE
    // =========================================================================

    /// <summary>
    /// Builds an UPDATE statement. WHERE clause is built from <c>[PrimaryKey]</c> columns.
    /// </summary>
    ValueTask<ISqlContainer> BuildUpdateAsync(TEntity objectToUpdate, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds an UPDATE statement. <paramref name="loadOriginal"/> exists for symmetry with
    /// <c>ITableGateway</c> and is ignored: the SET clause always lists every updateable column.
    /// </summary>
    ValueTask<ISqlContainer> BuildUpdateAsync(TEntity objectToUpdate, bool loadOriginal,
        IDatabaseContext? context = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes an UPDATE keyed on <c>[PrimaryKey]</c> columns. Returns rows affected.
    /// </summary>
    /// <remarks>
    /// For entities with a <c>[Version]</c> column, 0 rows affected (version mismatch or row
    /// deleted) throws <c>ConcurrencyConflictException</c>.
    /// On success, a numeric <c>[Version]</c> is written back into the entity as the incremented value.
    /// </remarks>
    ValueTask<int> UpdateAsync(TEntity objectToUpdate, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes an UPDATE. <paramref name="loadOriginal"/> is ignored (see
    /// <see cref="BuildUpdateAsync(TEntity, bool, IDatabaseContext?, CancellationToken)"/>). Returns rows affected.
    /// </summary>
    /// <remarks>
    /// For entities with a <c>[Version]</c> column, 0 rows affected (version mismatch or row
    /// deleted) throws <c>ConcurrencyConflictException</c>.
    /// On success, a numeric <c>[Version]</c> is written back into the entity as the incremented value.
    /// </remarks>
    ValueTask<int> UpdateAsync(TEntity objectToUpdate, bool loadOriginal, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates a list of entities. Delegates to <see cref="BatchUpdateAsync"/>.
    /// </summary>
    ValueTask<int> UpdateAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default)
        => BatchUpdateAsync(entities, context, cancellationToken);

    // =========================================================================
    // DELETE
    // =========================================================================

    /// <summary>
    /// Builds one or more DELETE statements for the given entities keyed on <c>[PrimaryKey]</c>.
    /// </summary>
    IReadOnlyList<ISqlContainer> BuildBatchDelete(IReadOnlyCollection<TEntity> entities,
        IDatabaseContext? context = null);

    /// <summary>
    /// Executes DELETE for all given entities (by <c>[PrimaryKey]</c>). Returns rows affected.
    /// </summary>
    ValueTask<int> BatchDeleteAsync(IReadOnlyCollection<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the given entities by <c>[PrimaryKey]</c>. Delegates to
    /// <see cref="BatchDeleteAsync(IReadOnlyCollection{TEntity}, IDatabaseContext?, CancellationToken)"/>.
    /// </summary>
    ValueTask<int> DeleteAsync(IReadOnlyCollection<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default)
        => BatchDeleteAsync(entities, context, cancellationToken);

    // =========================================================================
    // UPSERT
    // =========================================================================

    /// <summary>
    /// Builds a provider-specific UPSERT using <c>[PrimaryKey]</c> columns as the conflict key.
    /// </summary>
    ISqlContainer BuildUpsert(TEntity entity, IDatabaseContext? context = null);

    /// <summary>
    /// Executes a provider-specific UPSERT keyed on <c>[PrimaryKey]</c> columns.
    /// </summary>
    ValueTask<int> UpsertAsync(TEntity entity, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Upserts a list of entities. Delegates to <see cref="BatchUpsertAsync"/>.
    /// </summary>
    ValueTask<int> UpsertAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default)
        => BatchUpsertAsync(entities, context, cancellationToken);

    // =========================================================================
    // LOAD (execute a pre-built container)
    // =========================================================================

    /// <summary>Executes the container and returns the first mapped entity, or null.</summary>
    ValueTask<TEntity?> LoadSingleAsync(ISqlContainer sc);

    /// <inheritdoc cref="LoadSingleAsync(ISqlContainer)"/>
    ValueTask<TEntity?> LoadSingleAsync(ISqlContainer sc, CancellationToken cancellationToken);

    /// <summary>Executes the container and returns all mapped entities.</summary>
    ValueTask<List<TEntity>> LoadListAsync(ISqlContainer sc);

    /// <inheritdoc cref="LoadListAsync(ISqlContainer)"/>
    ValueTask<List<TEntity>> LoadListAsync(ISqlContainer sc, CancellationToken cancellationToken);

    /// <summary>Streams entities from the container without materializing the full result set.</summary>
    IAsyncEnumerable<TEntity> LoadStreamAsync(ISqlContainer sc);

    /// <inheritdoc cref="LoadStreamAsync(ISqlContainer)"/>
    IAsyncEnumerable<TEntity> LoadStreamAsync(ISqlContainer sc, CancellationToken cancellationToken);

    // =========================================================================
    // BATCH
    // =========================================================================

    /// <summary>Builds one or more multi-row INSERT statements for the given entities.</summary>
    IReadOnlyList<ISqlContainer> BuildBatchCreate(IReadOnlyList<TEntity> entities,
        IDatabaseContext? context = null);

    /// <summary>Executes a batch INSERT. Returns total rows affected.</summary>
    ValueTask<int> BatchCreateAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>Builds one or more batch UPDATE statements keyed on <c>[PrimaryKey]</c>.</summary>
    IReadOnlyList<ISqlContainer> BuildBatchUpdate(IReadOnlyList<TEntity> entities,
        IDatabaseContext? context = null);

    /// <summary>Executes a batch UPDATE keyed on <c>[PrimaryKey]</c>. Returns total rows affected.</summary>
    /// <remarks>
    /// For entities with a <c>[Version]</c> column, an entity whose UPDATE affects 0 rows (version
    /// mismatch or row deleted) throws <c>ConcurrencyConflictException</c>. Entities processed
    /// before the conflicting one have already been written; run the batch inside a transaction to
    /// make it all-or-nothing. Each successfully updated entity gets its incremented
    /// <c>[Version]</c> written back.
    /// </remarks>
    ValueTask<int> BatchUpdateAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    /// <summary>Builds one or more batch UPSERT statements keyed on <c>[PrimaryKey]</c>.</summary>
    IReadOnlyList<ISqlContainer> BuildBatchUpsert(IReadOnlyList<TEntity> entities,
        IDatabaseContext? context = null);

    /// <summary>Executes a batch UPSERT keyed on <c>[PrimaryKey]</c>. Returns total rows affected.</summary>
    /// <remarks>
    /// With a <c>[Version]</c> column, a stale version on an existing row is detected where the
    /// generated SQL carries a version guard: <c>MERGE</c> dialects (except Firebird) and
    /// <c>INSERT ... ON CONFLICT DO UPDATE ... WHERE</c> dialects. MySQL/MariaDB-family
    /// <c>ON DUPLICATE KEY UPDATE</c> and Firebird <c>UPDATE OR INSERT</c> have no version guard and
    /// cannot detect a stale version: the row is overwritten and no exception is thrown.
    /// Where it is detected, a statement that affects fewer rows than it contains entities throws
    /// <c>ConcurrencyConflictException</c>. Statements executed before the conflicting one have
    /// already been written; run the batch inside a transaction to make it all-or-nothing.
    /// </remarks>
    ValueTask<int> BatchUpsertAsync(IReadOnlyList<TEntity> entities, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);

    // =========================================================================
    // HELPERS
    // =========================================================================

    /// <summary>
    /// Appends a WHERE clause to <paramref name="sc"/> using <c>[PrimaryKey]</c> column values
    /// from each entity in <paramref name="listOfObjects"/> (one AND-ed key clause per entity,
    /// OR-ed together). Throws <see cref="ArgumentException"/> if the list is null or empty.
    /// </summary>
    void BuildWhereByPrimaryKey(IReadOnlyCollection<TEntity>? listOfObjects, ISqlContainer sc,
        string alias = "");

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
