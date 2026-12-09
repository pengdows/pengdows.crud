# SQL Container Composition Guide

`ISqlContainer` is the low-level building block for custom SQL: a query-text builder bound to a
dialect, plus its parameters. This guide covers the fluent composition helpers
(`SqlContainerExtensions`, `pengdows.crud/SqlContainerExtensions.cs`) and the execution-overload
selection rules for running the container once it's built. For the two other things you can do
with a container — reuse it as a template (`Clone()`/`Clone(context)`) or call a stored procedure
(`WrapForStoredProc`) — see [`sql-container-templates.md`](./sql-container-templates.md) and
[`stored-procedures.md`](./stored-procedures.md) respectively; this guide doesn't repeat either.

## Identifier and parameter placeholder helpers

All of these write directly into `container.Query` and return the container for chaining. Every
one delegates to the container's own dialect so the output is always correctly quoted/formatted
for whichever database the container is bound to — never hand-write quote characters or parameter
prefixes yourself.

```csharp
using var sc = context.CreateSqlContainer();
sc.AppendQuery("SELECT ")
  .AppendName("p", "post_date")   // → "p"."post_date"  (dialect-quoted, dot-split)
  .AppendQuery(" FROM ")
  .AppendName("posts")            // → "posts"
  .AppendQuery(" p")
  .AppendWhere()                  // → " WHERE "
  .AppendName("p", "status")
  .AppendEquals()                 // → " = "
  .AppendParam("status");         // → the dialect's placeholder for parameter "status"

sc.AddParameterWithValue("status", DbType.String, "published");
```

| Helper | Appends |
|---|---|
| `AppendQuery(string)` | The literal string as-is — the deliberate escape hatch. Values must still go through `AddParameterWithValue`/`AppendParam`, never string-interpolated into this. |
| `AppendName(string)` | A dialect-quoted identifier. Splits on `.` internally (`"p.col"` → two quoted, separator-joined tokens) so a dotted name still quotes correctly. |
| `AppendName(alias, name)` | Equivalent to `AppendName("alias.name")`, written as two arguments for clarity. |
| `AppendParam(DbParameter)` | The dialect-formatted placeholder for an *already-created* parameter (from `CreateDbParameter`/`AddParameterWithValue`'s return value) — does not add the parameter to the container itself. |
| `AppendParam(string name)` | The dialect-formatted placeholder for a parameter by name — same non-adding behavior. |
| `AppendWhere()` / `AppendAnd()` / `AppendEquals()` / `AppendIn()` / `AppendComma()` / `AppendCloseParen()` | Common SQL fragments (` WHERE `, ` AND `, ` = `, ` IN (`, `, `, `)`) — small helpers so call sites don't hand-write spacing around these tokens inconsistently. |

`AppendParam` never adds a parameter to the container's parameter list — you still need to call
`AddParameterWithValue`/`CreateDbParameter`/`AddParameter` yourself. `AppendParam` only writes the
*placeholder text* into the query for a parameter that either already exists on the container or
that you're about to add with the same name.

## Choosing an execution overload

Every `ISqlContainer` execution method comes in overloads that add `ExecutionType`,
`CommandType`, and `CancellationToken` selection (some on the interface itself, the rest as
`SqlContainerExtensions` extension methods that call the concrete `SqlContainer` overloads when
available):

```csharp
// Explicit execution intent (Read/Write) + cancellation — the fully-specified form:
var count = await sc.ExecuteScalarRequiredAsync<int>(
    ExecutionType.Write, CommandType.Text, cancellationToken);

var reader = await sc.ExecuteReaderAsync(
    ExecutionType.Read, CommandType.Text, cancellationToken);

// CommandType + cancellation, no explicit ExecutionType (uses the container's own default):
await sc.ExecuteNonQueryAsync(CommandType.Text, cancellationToken);
```

- **`ExecutionType`** — pass `ExecutionType.Write` for any statement that mutates data or must land
  on the writable connection/pool (this includes `INSERT ... RETURNING`/`OUTPUT` scalar reads —
  see the `ExecuteScalarRequiredAsync` remarks in code: using the wrong intent for a
  generated-ID read routes it to the wrong connection/pool). Pass `ExecutionType.Read` for
  ordinary queries. Omitting it entirely uses whichever default the specific method documents —
  check the method's own doc comment rather than assuming, since `ExecuteScalarOrNullAsync()`'s
  parameterless overload hardcodes `ExecutionType.Read`.
- **`CommandType`** — `Text` (default) for ordinary SQL, `StoredProcedure` to invoke
  `WrapForStoredProc` automatically before execution (see `docs/stored-procedures.md`).
- **`ExecuteReaderSingleRowAsync`** — requests `CommandBehavior.SingleRow` where the concrete
  `SqlContainer` type supports it (falls back to an ordinary reader for other `ISqlContainer`
  implementations, e.g. test doubles). Use it when you know the query returns at most one row —
  some providers can apply a real optimization for this hint.

## Gateway and context diagnostics

A few useful, easy-to-miss members outside the three-tier Build/Load/convenience API surface
(`ClearCaches()` lives on the concrete `BaseTableGateway<TEntity>`):

- **`BuildWhereByPrimaryKey(...)`** (on `ITableGateway`/`IPrimaryKeyTableGateway`) adds a parameterized natural-key
  predicate to an existing container — useful when composing custom SQL that still needs to filter
  by an entity's `[PrimaryKey]` columns.
- **`ClearCaches()`** clears a gateway's compiled reader plans, column lists, cached query text, and
  cached WHERE parameter names. It does not clear the per-dialect SQL templates, pre-built containers or compiled binders: those are `ConditionalWeakTable`s keyed by dialect instance and are reclaimed with it. This is gateway-lifetime state, intentionally not tied to any one
  operation context (see `docs/entity-mapping.md`) — call this only after a schema or mapping
  change you know invalidates the cached shapes, not as routine housekeeping.
- **`IExecutionContext.GetSupportedIsolationLevels()`**, **`GetBaseSessionSettings()`**, and
  **`GetReadOnlySessionSettings()`** expose the dialect's raw isolation/session-setting data for
  diagnostics and provider-specific integration checks — see
  [`capability-discovery.md`](./capability-discovery.md) for the broader capability-inspection
  story these fit into.
- **`GetPoolStatisticsSnapshot(PoolLabel)`** reports slot usage, queue depth, turnstile waits,
  timeouts, cancellations, and whether a pool is disabled or forbidden — see
  [`connection-pooling.md`](./connection-pooling.md) and
  [`connection/ownership-and-shutdown.md`](./connection/ownership-and-shutdown.md) for the
  admission-control model this reports on.
- **`MaxQueuedReads`/`MaxQueuedWrites`** (on `DatabaseContextConfiguration`) independently bound
  admission queues — callers beyond the cap are rejected immediately with
  `PoolSaturatedException` instead of waiting out `PoolAcquireTimeout` (`0` disables queueing for
  that role; `null`, the default, sets no cap on 2.0.x, as in 2.0.5, so a waiting caller is bounded
  only by `PoolAcquireTimeout`).
- **`EnforceUniqueConnectionString`** (on `DatabaseContextConfiguration`, default `false`, 2.0.6)
  turns the always-on duplicate-connection-string warning into an `InvalidOperationException` at
  construction — see [`connection-pooling.md`](./connection-pooling.md).

## A related but separate mapper: `DataReaderMapper`

`IDataReaderMapper`/`DataReaderMapper` (`DataReaderMapper.Instance`) are public and usable — see
[`data-reader-mapper.md`](./data-reader-mapper.md) — but they are **not** part of the gateway
hydration path documented above. Gateway hydration uses a separate, attribute-driven compiled-plan
path (`GetOrBuildRecordsetPlan`/`MapReaderToObjectWithPlan`); `DataReaderMapper` is for mapping an
arbitrary SQL result (e.g. a stored procedure with no corresponding entity) to any POCO by
column-name matching instead. `TypeCoercionOptions.TimePolicy` is read internally but not
externally configurable through the normal gateway/context path.
