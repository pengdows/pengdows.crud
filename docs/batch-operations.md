# Batch Operations

`pengdows.crud` 2.0 exposes batch APIs on both gateway types. The implemented surface is smaller and more concrete than some older design notes in this repo.

## Cheatsheet

### `TableGateway<TEntity, TRowID>`

```csharp
int affected = await gateway.BatchCreateAsync(entities);
int affected = await gateway.BatchUpdateAsync(entities);
int affected = await gateway.BatchUpsertAsync(entities);
int affected = await gateway.BatchDeleteAsync(ids);
int affected = await gateway.BatchDeleteAsync(entities);
```

Convenience overloads:

```csharp
await gateway.CreateAsync(entities);
await gateway.UpdateAsync(entities);
await gateway.UpsertAsync(entities);
await gateway.DeleteAsync(ids);
await gateway.DeleteAsync(entities);
```

Build without executing:

```csharp
IReadOnlyList<ISqlContainer> creates = gateway.BuildBatchCreate(entities);
IReadOnlyList<ISqlContainer> updates = gateway.BuildBatchUpdate(entities);
IReadOnlyList<ISqlContainer> upserts = gateway.BuildBatchUpsert(entities);
IReadOnlyList<ISqlContainer> deletesById = gateway.BuildBatchDelete(ids);
IReadOnlyList<ISqlContainer> deletesByEntity = gateway.BuildBatchDelete(entities);
```

### `PrimaryKeyTableGateway<TEntity>`

```csharp
int affected = await gateway.BatchCreateAsync(entities);
int affected = await gateway.BatchUpdateAsync(entities);
int affected = await gateway.BatchUpsertAsync(entities);
int affected = await gateway.BatchDeleteAsync(entities);
```

Build without executing:

```csharp
IReadOnlyList<ISqlContainer> creates = gateway.BuildBatchCreate(entities);
IReadOnlyList<ISqlContainer> updates = gateway.BuildBatchUpdate(entities);
IReadOnlyList<ISqlContainer> upserts = gateway.BuildBatchUpsert(entities);
IReadOnlyList<ISqlContainer> deletes = gateway.BuildBatchDelete(entities);
```

Notes:
- Execute methods return `ValueTask<int>`; build methods return `IReadOnlyList<ISqlContainer>`.
- Empty input returns `0` or an empty list; single-item batches use the single-row path.
- There is no primary-key-gateway batch delete by surrogate ID, because that gateway has no `TRowID`.

## Implemented API

### `TableGateway<TEntity, TRowID>`

- `BuildBatchCreate(IReadOnlyList<TEntity>, IExecutionContext? context = null)`
- `BatchCreateAsync(IReadOnlyList<TEntity>, IExecutionContext? context = null, CancellationToken = default)`
- `BuildBatchUpdate(IReadOnlyList<TEntity>, IExecutionContext? context = null)`
- `BatchUpdateAsync(IReadOnlyList<TEntity>, IExecutionContext? context = null, CancellationToken = default)`
- `BuildBatchUpsert(IReadOnlyList<TEntity>, IExecutionContext? context = null)`
- `BatchUpsertAsync(IReadOnlyList<TEntity>, IExecutionContext? context = null, CancellationToken = default)`
- `BuildBatchDelete(IEnumerable<TRowID>, IExecutionContext? context = null)`
- `BatchDeleteAsync(IEnumerable<TRowID>, IExecutionContext? context = null, CancellationToken = default)`
- `BuildBatchDelete(IReadOnlyCollection<TEntity>, IExecutionContext? context = null)`
- `BatchDeleteAsync(IReadOnlyCollection<TEntity>, IExecutionContext? context = null, CancellationToken = default)`

Convenience overloads delegate to these batch methods:

- `CreateAsync(IReadOnlyList<TEntity>)`
- `UpdateAsync(IReadOnlyList<TEntity>)`
- `UpsertAsync(IReadOnlyList<TEntity>)`
- `DeleteAsync(IEnumerable<TRowID>)`
- `DeleteAsync(IReadOnlyCollection<TEntity>)`

### `PrimaryKeyTableGateway<TEntity>`

- `BuildBatchCreate(IReadOnlyList<TEntity>, IExecutionContext? context = null)`
- `BatchCreateAsync(IReadOnlyList<TEntity>, IExecutionContext? context = null, CancellationToken = default)`
- `BuildBatchUpdate(IReadOnlyList<TEntity>, IExecutionContext? context = null)`
- `BatchUpdateAsync(IReadOnlyList<TEntity>, IExecutionContext? context = null, CancellationToken = default)`
- `BuildBatchUpsert(IReadOnlyList<TEntity>, IExecutionContext? context = null)`
- `BatchUpsertAsync(IReadOnlyList<TEntity>, IExecutionContext? context = null, CancellationToken = default)`
- `BuildBatchDelete(IReadOnlyCollection<TEntity>, IExecutionContext? context = null)`
- `BatchDeleteAsync(IReadOnlyCollection<TEntity>, IExecutionContext? context = null, CancellationToken = default)`

## Runtime Behavior

- Empty input returns `0` for execute methods and an empty list for build methods.
- Single-item execute calls take a fast path through the single-row method.
- Batch methods execute chunk-by-chunk and return the total affected-row count.
- Build methods return `IReadOnlyList<ISqlContainer>` so callers can inspect or execute the generated statements themselves.
- Chunking is driven by the current dialect's parameter limits and maximum rows per batch.
- Audit values are resolved once per batch, not once per entity.
- Version columns are prepared during batch create (null/zero numeric versions are set to `1`). Batch update's version handling depends on the path — see below.

### Batch update and `[Version]` conflicts

`BatchUpdateAsync` on both gateways throws `ConcurrencyConflictException` when a versioned entity
is stale, the same as single-entity `UpdateAsync`:

- A `[Version]` entity is always updated through the per-entity UPDATE, even on dialects with
  `SupportsBatchUpdate`, because the multi-row form can neither increment nor check a version per
  row. Each container carries `version = version + 1` in SET and `version = @currentVersion` in
  WHERE, so a stale (or deleted) row affects 0 rows and throws. On `PrimaryKeyTableGateway<T>` the
  message names the entity by its `[PrimaryKey]` values.
- Entities processed before the conflicting one have already been written. Wrap the batch in
  `BeginTransaction()` when it must be all-or-nothing.
- Unversioned entities never throw; a 0 in the total just means nothing matched.
- Each successfully updated entity gets its new numeric version written back (`current + 1`), so
  the same instances can go through another `BatchUpdateAsync`. When a conflict throws, entities
  updated before it carry their new version and the conflicting entity keeps the one it had.

### TiDB: `UInt64`, `Int64` and `Binary` columns

TiDB's `VALUES(col)` in `ON DUPLICATE KEY UPDATE` returns a `BIT(64)` value byte-reversed (a TiDB
defect, confirmed on v8.5.7), whether the value is bound as `ulong`, `long` or `byte[]`. So a
`UInt64`, `Int64` or `Binary` column in the update list is upserted safely unless pengdows knows it
isn't `BIT`: a single-row upsert sets it from its own bound parameter (no extra cost), and a batch
upsert of an entity with such a column runs one statement per row (TiDB has no row alias, so a
multi-row statement can only use `VALUES()`).

The async gateway methods learn those columns' declared types once per table and context (a
zero-row `SELECT`), so a `BIGINT`, `BIGINT UNSIGNED` or `VARBINARY`/`BLOB` column keeps the
multi-row statement; only a column declared `BIT` (any width: the driver doesn't report it) or one
whose type couldn't be read takes the per-row path. The `Build*` methods never query, so
`BuildBatchUpsert` called before any async gateway operation on that context runs per row for every
such column. Key columns aren't in the update list, so a `long` `[Id]` or `[PrimaryKey]` alone
doesn't trigger any of this.

### Batch upsert and `[Version]` conflicts

`BatchUpsertAsync` on both gateways throws `ConcurrencyConflictException` when a
version-guarded statement affects fewer rows than it contains entities; statements executed before
it have already been written. Only some upsert shapes
carry a version guard:

| Batch upsert shape | Version guard | Stale `[Version]` on an existing row |
|---|---|---|
| Multi-row `INSERT ... ON CONFLICT DO UPDATE ... WHERE` (dialects with `SupportsOnConflictWhere`: PostgreSQL family, SQLite, DuckDB) | yes | row skipped, throws |
| Per-entity `MERGE` fallback (SQL Server, Oracle, Db2, Snowflake, SAP HANA, pengdows.flatfile) | yes | row skipped, throws |
| Informix per-entity `MERGE` | not expressible (its `MERGE` has no conditional matched clause) | upsert of a `[Version]` entity throws `NotSupportedException` |
| Multi-row `INSERT ... ON DUPLICATE KEY UPDATE` (MySQL, MariaDB, TiDB, SingleStore, Aurora MySQL) | **no** | **row overwritten, no exception** |
| Firebird `UPDATE OR INSERT ... MATCHING` | **no** | **row overwritten, no exception** |
| Sybase ASE per-entity `MERGE` | yes | **row skipped, no exception** (ASE still reports 1 row affected) |

The MySQL-family and Firebird rows are a real limitation, not an oversight: `ON DUPLICATE KEY
UPDATE` has no conditional-update predicate, and MySQL reports 0 affected rows for an upsert that
changed nothing, so a rows-affected shortfall can't be told apart from an ordinary no-op. On those
databases, use `UpdateAsync`/`BatchUpdateAsync` (which do check the version) when a stale write
must be rejected. Sybase ASE's `MERGE` does honor the guard (the stale row is left untouched),
but its rows affected counts the guard-skipped row as affected, so the skip is silent there too.

A multi-row `ON CONFLICT` chunk can't say which of its entities were stale (no `RETURNING` is used
for batch operations), so re-read the whole batch before retrying.

## Architecture

### Entry Points

The implementation is split across:

- `pengdows.crud/TableGateway.Batch.cs`
- `pengdows.crud/TableGateway.Core.cs`
- `pengdows.crud/PrimaryKeyTableGateway.Delete.cs`
- `pengdows.crud/PrimaryKeyTableGateway.Update.cs`
- `pengdows.crud/PrimaryKeyTableGateway.Upsert.cs`

There is no separate batch coordinator type. The gateway itself owns validation, chunking, SQL generation, and execution.

### Execution Flow

1. Validate input and short-circuit empty collections.
2. Resolve the effective `IExecutionContext`.
3. Detect the dialect and capability flags from the context.
4. Prepare entities for the batch:
   - assign writable IDs when needed
   - resolve audit values once for the batch
   - populate audit fields
   - initialize version values for create paths
5. Split the input into chunks based on parameter limits and dialect row caps.
6. Build one `ISqlContainer` per chunk.
7. Execute containers sequentially and sum the affected-row count.

### Chunking Model

Chunking is based on:

- columns/parameters consumed per row
- `IExecutionContext.MaxParameterLimit`
- dialect-specific `MaxRowsPerBatch`

This keeps generated statements within provider limits without exposing a user-configurable batching API.

### Dialect Strategy / Fallback Rules

- Batch insert uses a multi-row statement only when the dialect advertises `SupportsBatchInsert`; otherwise the gateway falls back to one container per entity. `SupportsBatchInsert` is `false` for Firebird, InterBase, Informix, SAP HANA, Sybase ASE and Access (each rejects or lacks the multi-row `VALUES` form). The multi-row shape is dialect-owned (`BuildBatchInsertSql`): most dialects emit `INSERT ... VALUES (...), (...)`; Oracle overrides it to emit `INSERT ALL INTO ... VALUES (...) ... SELECT 1 FROM DUAL`. **Oracle is a third case** (BP-309): it uses neither shape for `BuildBatchCreate`/`BatchCreateAsync` — an internal `SupportsArrayBinding` flag takes priority over `SupportsBatchInsert` there, producing one parameterized, single-row-shaped `INSERT` per chunk with each column bound to an array of per-row values (`OracleCommand.ArrayBindCount`), not the `INSERT ALL ... SELECT 1 FROM DUAL` multi-row-literal shape (Oracle's `BuildBatchInsertSql` override remains for other callers, e.g. `PrimaryKeyTableGateway`'s batch upsert fallback). An internal execution-strategy choice; the public contract is unchanged.
- Batch update uses dialect-specific SQL only when the dialect advertises `SupportsBatchUpdate`; otherwise it falls back to one update statement per entity. As of this writing, `SupportsBatchUpdate` is `true` for PostgreSQL/CockroachDB/YugabyteDB (`UPDATE ... FROM (VALUES ...)`; not Spanner, which inherits PostgreSQL's dialect but sets it to `false`), SQL Server (`MERGE ... USING (VALUES ...)`), Snowflake (`UPDATE ... FROM (VALUES ...)`, no target alias), and Oracle (`MERGE ... USING (SELECT ... FROM DUAL UNION ALL ...)` — Oracle has no `VALUES(...)` row-constructor table literal, so the MERGE source is built the same row-per-`SELECT ... FROM DUAL` shape as Oracle's own batch INSERT). All other dialects (MySQL family, SQLite, DuckDB, Firebird, InterBase, Db2, SAP HANA, Informix, Sybase ASE, pengdows.flatfile, Access, Spanner) fall back to one update per entity. `PrimaryKeyTableGateway<TEntity>` batch update always builds one update container per entity.
- `TableGateway<T,TId>` batch update keys its WHERE/match condition on the `[Id]` column on every path, exactly like single-row `UpdateAsync`; `[PrimaryKey]` columns are ordinary updateable SET columns, and `[CreatedBy]`/`[CreatedOn]` are never written. An entity with no `[Id]` throws `NotSupportedException` — use `PrimaryKeyTableGateway<TEntity>` for `[PrimaryKey]`-only entities.
- Batch upsert uses multi-row `ON CONFLICT` or `ON DUPLICATE KEY` only when the connected product advertises those capabilities; otherwise it falls back to one `BuildUpsert(...)` container per entity.
- Batch delete by IDs uses chunked `WHERE ... IN (...)`.
- Batch delete by entity collection matches on the `[PrimaryKey]` columns. `TableGateway<TEntity, TRowID>` chunks the entities like batch delete by IDs, one `DELETE ... WHERE (pk1 = ... AND pk2 = ...) OR (...)` per chunk, and throws `InvalidOperationException` for an entity with no `[PrimaryKey]` (use batch delete by IDs there). `PrimaryKeyTableGateway<TEntity>` builds one `DELETE` per entity, comparing a null key part with `IS NULL`.

### Important Constraints

- Batch APIs are SQL-container based, not data-loader based.
- Batch execution is sequential over the generated containers.
- There is no partial-success result object.
- There is no retry, compensation, or per-row error reporting layer.
- There is no diff-based `BuildUpdateAsync(original, updated)` batch path in the public API.

## Compatibility Matrix

| Operation | Uses dialect capability | Fallback when unsupported |
|---|---|---|
| Batch create | `SupportsBatchInsert` (or Oracle's internal `SupportsArrayBinding`, which takes priority — see above) | one `BuildCreate(...)` container per entity |
| Batch update | `SupportsBatchUpdate` | one update container per entity |
| Batch upsert | `SupportsInsertOnConflict` / `SupportsOnDuplicateKey` | one `BuildUpsert(...)` container per entity |
| Batch delete by IDs | always available on `TableGateway<TEntity, TRowID>` | n/a |
| Batch delete by entities | always available (needs `[PrimaryKey]` columns) | `TableGateway`: one chunked `DELETE ... WHERE (...) OR (...)`; `PrimaryKeyTableGateway`: one container per entity |

### Upsert Shape Used Today

| Product family | Batch upsert shape |
|---|---|
| PostgreSQL-compatible products with `SupportsInsertOnConflict` | multi-row `INSERT ... ON CONFLICT ...` |
| MySQL-compatible products with `SupportsOnDuplicateKey` | multi-row `INSERT ... ON DUPLICATE KEY UPDATE ...` |
| Products without either flag | per-entity `BuildUpsert(...)` fallback |

That means SQL Server, Oracle, Firebird, Snowflake, Db2, SAP HANA, Informix, Sybase ASE, pengdows.flatfile and similar engines still support batch upsert through the batch API, but the batch is executed as a sequence of per-entity upsert containers rather than a single multi-row upsert statement. InterBase and Access have no upsert statement at all, so a batch upsert (like a single upsert) throws `NotSupportedException`.

### Per-database summary (all 23 `SupportedDatabase` values)

Read from each dialect's capability flags (`SupportsBatchInsert`, `SupportsBatchUpdate`, `SupportsMerge`, `SupportsInsertOnConflict`, `SupportsOnDuplicateKey`):

| Database | Multi-row batch create | Multi-row batch update | Batch upsert |
|---|---|---|---|
| SQL Server | yes (at most 1000 rows per statement) | yes (`MERGE ... USING (VALUES ...)`) | per-entity `MERGE` |
| PostgreSQL (and Aurora PostgreSQL) | yes | yes (`UPDATE ... FROM (VALUES ...)`) | multi-row `ON CONFLICT` |
| CockroachDB, YugabyteDB | yes | yes | multi-row `ON CONFLICT` (no `MERGE`) |
| Spanner (PostgreSQL interface) | yes | no | multi-row `ON CONFLICT` (primary-key target only) |
| MySQL (and Aurora MySQL), MariaDB, SingleStore | yes | no | multi-row `ON DUPLICATE KEY UPDATE` |
| TiDB | yes | no | multi-row `ON DUPLICATE KEY UPDATE` (per row for a `BIT`-risk column, see above) |
| Oracle | yes (array binding, one statement per chunk) | yes (`MERGE ... USING (SELECT ... FROM DUAL ...)`) | per-entity `MERGE` |
| SQLite, DuckDB | yes | no | multi-row `ON CONFLICT` |
| Firebird | no | no | per-entity `UPDATE OR INSERT ... MATCHING` |
| InterBase | no | no | not supported (no upsert statement) |
| Snowflake | yes (at most 16384 rows) | yes (`UPDATE ... FROM (VALUES ...)`) | per-entity `MERGE` |
| Db2 (LUW) | yes | no | per-entity `MERGE` |
| SAP HANA | no | no | per-entity `MERGE` |
| Informix | no | no | per-entity `MERGE` (not for `[Version]` entities) |
| Sybase ASE | no | no | per-entity `MERGE` |
| pengdows.flatfile | yes | no | per-entity `MERGE` |
| Access | no | no | not supported |
| Unknown (SQL-92 fallback dialect) | yes | no | not supported |

`PrimaryKeyTableGateway<TEntity>` builds one update container per entity on every database (see above).

## What Is Not Implemented

The current codebase does not expose:

- `CreateManyAsync`, `UpdateManyAsync`, or `UpsertManyAsync`
- `BatchResult`, `BulkResult`, or `ContinueOnError`
- progress callbacks
- resumable/checkpointed batches
- provider-native bulk loaders such as `COPY` or `SqlBulkCopy`
- provider-native bulk copy pipelines
- concurrent chunk execution
- partial-success reporting
- user-selectable batch strategies

None of these are part of the current public API. Provider-native bulk loaders/pipelines in
particular (`SqlBulkCopy`/`COPY`/`MySqlBulkCopy`/DuckDB's `Appender`) aren't semantically uniform
across providers, so a caller-facing API built on them would break this library's
provider-independence guarantee.
