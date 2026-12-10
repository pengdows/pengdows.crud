# Transaction Management

## Starting a transaction

`TransactionContext` drives every explicit `BeginTransactionAsync` call. The factory invokes `context.GetConnection` with the resolved `ExecutionType` so the configured connection strategy (Standard/PreventDatabaseUnload/SingleWriter/SingleConnection) can pick the right physical connection, and the connection is opened before the transaction starts. CockroachDB always moves to `IsolationLevel.Serializable`, DuckDB begins with the provider default (its ADO.NET provider rejects explicit levels; the resolved level is still reported), and read-only contexts are prohibited from opening write transactions (`NotSupportedException` if the caller requests `ExecutionType.Write` while the context is read-only; requesting `ExecutionType.Read` on a write-only context throws `InvalidOperationException`). A dedicated `SemaphoreSlim` user lock (wrapped by `ReusableAsyncLocker`) serializes operations on the pinned connection, and a separate completion `SemaphoreSlim` serializes commit/rollback.

### Async signatures (all return ValueTask)

```csharp
// By IsolationProfile (portable, cross-database):
await using var tx = await context.BeginTransactionAsync(
    IsolationProfile.StrictConsistency,
    ExecutionType.Write,
    cancellationToken);

// By native IsolationLevel:
await using var tx = await context.BeginTransactionAsync(
    IsolationLevel.Serializable,
    ExecutionType.Write,
    cancellationToken);
```

`ExecutionType` defaults to `ExecutionType.Write` on every overload (and `IsolationLevel?` defaults to `null`): pass `ExecutionType.Read` explicitly for read-only transactions. In `SingleWriter` mode this determines whether the write-slot governor is acquired. Synchronous `BeginTransaction(...)` overloads with the same parameters (minus the token) also exist.

## ITransactionContext properties and methods

| Member | Description |
|--------|-------------|
| `WasCommitted` | `true` after a successful `CommitAsync` call. |
| `WasRolledBack` | `true` after rollback (explicit or disposal-triggered). |
| `IsCompleted` | `true` when the transaction is no longer open (committed, rolled back, or failed). After a commit/rollback failure, this is `true` because the connection has already been released; `Dispose` will not attempt a second rollback. |
| `IsolationLevel` | The `IsolationLevel` active for this transaction. |
| `CommitAsync(CancellationToken)` | Commits the transaction. Returns `ValueTask`. |
| `RollbackAsync(CancellationToken)` | Rolls back the transaction. Returns `ValueTask`. |
| `SavepointAsync(string name, CancellationToken)` | Creates a named savepoint. Throws `NotSupportedException` if the dialect does not support savepoints (`SupportsSavepoints == false`, i.e. `SavepointCapabilities` lacks `Create`). Returns `ValueTask`. |
| `RollbackToSavepointAsync(string name, CancellationToken)` | Rolls back to a named savepoint without ending the transaction. Throws `NotSupportedException` if the dialect does not support savepoints (`SupportsSavepoints == false`). Returns `ValueTask`. |
| `ReleaseSavepointAsync(string name, CancellationToken)` | Explicitly releases a savepoint before the transaction ends. Throws `NotSupportedException` if the dialect's `SavepointCapabilities` lacks `Release` (SQL Server, Sybase, Oracle — none have an explicit release statement). Returns `ValueTask`. |

## Error handling — TransactionException

`BeginTransaction`, `Commit`, and `Rollback` (sync and async) throw `TransactionException` if the driver-level operation fails. `TransactionException` inherits `DatabaseOperationException → DatabaseException` — a `catch (DatabaseException)` block will catch it.

**Critical behavior after failure:** `IsCompleted` is set to `true` because the underlying connection has already been released by the time the exception propagates. `Dispose` / `DisposeAsync` will not attempt a second rollback. This prevents "rollback on a dead connection" errors.

```csharp
try
{
    await tx.CommitAsync(ct);
}
catch (TransactionException ex)
{
    // ex.InnerException = original driver exception
    // tx.IsCompleted == true here — connection already released
    // No need to call tx.Rollback(); Dispose will skip it
    logger.LogError(ex, "Commit failed on {Database}", ex.Database);
    throw;
}
```

## Committing, rolling back, and savepoints

`CommitAsync`/`RollbackAsync` (and the sync `Commit`/`Rollback`, which block on them) route through `CompleteTransactionWithWaitAsync`, which serializes completion behind a semaphore (bounded by `ModeLockTimeout`; `null` waits indefinitely) so commits/rollbacks never overlap; a second completion throws `InvalidOperationException`. `SavepointAsync` and `RollbackToSavepointAsync` fail fast with `NotSupportedException` when the dialect's `SupportsSavepoints` is `false`, and `ReleaseSavepointAsync` does the same when `SavepointCapabilities` lacks `Release`, rather than silently doing nothing — a caller only discovers non-support once, at the first unsupported call, instead of after later destructive work it believed was protected. When the capability IS present, the dialect's SQL is executed on the same transaction so you can create, roll back to, or explicitly release a savepoint without leaving the context. Every completion closes the tracked connection and notifies the metrics collector (`TransactionCommitted` or `TransactionRolledBack`). A commit or rollback that throws is recorded as abandoned (`TransactionAbandoned` on the metrics collector): it leaves the active count and is counted in neither the committed nor the rolled-back total. No public `DatabaseMetrics` field exposes the abandoned count.

**Open readers block nothing — they make the next call fail fast.** A reader opened on the transaction (`ExecuteReaderAsync`, `LoadStreamAsync`, `RetrieveStreamAsync`) holds the transaction's user lock until it is disposed. While it is open, another command, `Commit`/`Rollback` (sync or async), or any savepoint call on the same transaction throws `InvalidOperationException` ("…while a reader opened on it is still active…") instead of waiting — waiting would deadlock whenever the caller is the code that must dispose the reader. A `Commit`/`Rollback` that fails this way leaves the transaction uncompleted (`IsCompleted` stays `false`), so dispose the reader and call it again.

## Disposal and cleanup

`TransactionContext` guards against forgotten commits. `Dispose`/`DisposeAsync` try to grab the completion lock without waiting, roll back the transaction if it is still open, and log an error (skipping the explicit rollback) if another thread currently holds the lock. Every path calls `CompleteTransactionMetrics` to ensure the metrics delta is recorded even when the transaction rolls back automatically. The provider transaction is disposed by whichever call completes it (commit, rollback or the automatic rollback), exactly once. The user-lock semaphore is disposed unless a reader still holds it, and the completion semaphore is disposed unless another thread still holds it. If a reader opened on the transaction is still open, `Dispose` does not throw and does not roll back at once (the reader owns the connection). It defers the rollback, the connection release, the user-lock disposal and the metrics record until the reader releases the transaction's lock (`DeferRollbackUntilActiveReaderReleases`). Dispose readers before the transaction anyway so the rollback happens promptly.

## Usage patterns

```csharp
// Recommended: await using for automatic async disposal
await using var tx = await context.BeginTransactionAsync(
    IsolationProfile.StrictConsistency, ExecutionType.Write, ct);
try
{
    var order = await gateway.RetrieveOneAsync(orderId, tx);
    order.Status = OrderStatus.Cancelled;
    await gateway.UpdateAsync(order, tx);
    await tx.CommitAsync(ct);
}
catch
{
    if (!tx.IsCompleted) // after a failed commit the transaction is already completed
    {
        await tx.RollbackAsync(ct);
    }
    throw;
}

// Savepoints
await tx.SavepointAsync("checkpoint1", ct);
// ... some work ...
await tx.RollbackToSavepointAsync("checkpoint1", ct);
// ...or, if the work succeeded and the checkpoint is no longer needed (dialect permitting —
// check ctx.Dialect.SavepointCapabilities for Release; SQL Server/Sybase/Oracle don't have it):
await tx.ReleaseSavepointAsync("checkpoint1", ct);
```

**CRITICAL:** Do not use `TransactionScope`. It is incompatible with pengdows.crud's open-late/close-early connection management and will cause MSDTC promotion or broken transactional guarantees.

## Isolation profiles (portable)

`IsolationProfile` maps to a per-database `IsolationLevel` (each dialect's `GetIsolationProfileMapping`, applied by `IsolationResolver`):

| Profile | Intent |
|---------|--------|
| `SafeNonBlockingReads` | MVCC/snapshot-style reads without dirty reads (Snapshot, RepeatableRead, or ReadCommitted depending on the database) |
| `StrictConsistency` | Serializable |
| `FastWithRisks` | ReadUncommitted (dirty reads) where supported — almost never recommended |

Isolation **fails up, never down**:

- **Explicit `IsolationLevel`:** used as-is if the database supports it; otherwise the weakest supported level that is at least as strong is used (ReadUncommitted < ReadCommitted < RepeatableRead < Serializable; Snapshot sits above ReadCommitted and is satisfied only by Snapshot or Serializable; RepeatableRead is satisfied only by Serializable). For example, `ReadCommitted` on CockroachDB or DuckDB runs as `Serializable`. If nothing at or above the requested level exists (e.g. `Serializable` on TiDB, Snowflake, SingleStore, Access or FlatFile), `BeginTransaction` throws `InvalidOperationException`.
- **`IsolationProfile`:** throws `TransactionModeNotSupportedException` (a `NotSupportedException`) rather than run below the profile's guarantee — e.g. `StrictConsistency` on TiDB, Snowflake, SingleStore, Access, or FlatFile; `SafeNonBlockingReads` on SQL Server with neither snapshot isolation nor READ_COMMITTED_SNAPSHOT enabled. On PostgreSQL/YugabyteDB `SafeNonBlockingReads` runs as `RepeatableRead` (an MVCC snapshot: non-blocking, no non-repeatable reads).
- **`BeginTransaction` with no level and no profile** (`isolationLevel: null`) asked for nothing, so it never throws and logs nothing: a read (`ExecutionType.Read`) uses the `SafeNonBlockingReads` mapping when the engine honors it, otherwise a read and a write alike take ReadCommitted, else Serializable, else the first level the product supports. No unset level is ever sent to the provider.
- **Write `BeginTransaction` with no level:** `ReadCommitted` if supported, else `Serializable`.

### Per-database isolation and savepoint support

Read from each dialect's `GetSupportedIsolationLevels`, `GetIsolationProfileMapping` and `SupportsSavepoints`/`SavepointCapabilities` (RU = ReadUncommitted, RC = ReadCommitted, RR = RepeatableRead, Ser = Serializable, Snap = Snapshot). "throws" means the profile's guarantee cannot be met, so an `IsolationProfile` request throws `TransactionModeNotSupportedException`. Savepoint columns: `C` create, `R` rollback-to, `Rel` release.

**Snapshot isolation and RCSI are read once when the context is created.** The context is a singleton and does not probe the database on every transaction, so changing `ALLOW_SNAPSHOT_ISOLATION` or `READ_COMMITTED_SNAPSHOT` while the application runs is not noticed: restart the application (or create a new context) after changing either. The refusal message for `SafeNonBlockingReads` on SQL Server names both settings.

**One refusal contract.** Asking for an `IsolationProfile` that cannot be met always throws `TransactionModeNotSupportedException` (no mapping for the profile, a mapped level the database lacks, or a mapping weaker than the profile guarantees); it derives from `NotSupportedException`, so a handler written for that type still catches it. Asking for an explicit native `IsolationLevel` that nothing at or above satisfies throws `InvalidOperationException`. Pinned by `IsolationRefusalContractTests`.

**SQL Server needs row versioning for `SafeNonBlockingReads`:** `ALLOW_SNAPSHOT_ISOLATION` or `READ_COMMITTED_SNAPSHOT` (RCSI). With snapshot isolation on the profile resolves to Snapshot. With only RCSI on it resolves to ReadCommitted, which then reads row versions: readers never block on writers and never see dirty data, the same statement-level MVCC the profile already accepts as ReadCommitted on Oracle and MySQL (it is not a transaction-wide snapshot; use Snapshot or `RepeatableRead` for that). With neither, `SafeNonBlockingReads` throws `TransactionModeNotSupportedException`. A consumer that uses the profile on SQL Server (pengdows.hangfire does) has to enable one of the two on the database; pinned by `AuditClaimsTests`. The two settings are read once, when the context is created. If a DBA changes them later, the context keeps its startup view until it is recreated.

**Read transactions with no requested level** (`BeginTransaction(executionType: Read)`, no `IsolationLevel` or profile): the context uses the `SafeNonBlockingReads` mapping when the product can honor it. When it cannot, the transaction runs at ReadCommitted when the product supports it, else Serializable, else the first level the product supports. This is silent: nothing was requested, so nothing is refused and nothing is logged. Pass an explicit level or profile to make the guarantee a requirement.

| Database | Supported levels | SafeNonBlockingReads / StrictConsistency / FastWithRisks | Savepoints |
|---|---|---|---|
| SQL Server | RU, RC, RR, Ser, plus Snap when `ALLOW_SNAPSHOT_ISOLATION` is on | Snap when snapshot isolation is on, RC when only RCSI is on, else RC (throws) / Ser / RU | C, R (no release) |
| PostgreSQL (Aurora PostgreSQL, Citus, TimescaleDB), YugabyteDB | RC, RR, Ser | RR / Ser / RC | C, R, Rel |
| CockroachDB | Ser | Ser / Ser / Ser | C, R, Rel |
| Spanner | RR, Ser | RR / Ser / RR | none |
| MySQL (Aurora MySQL, Percona), MariaDB | RU, RC, RR, Ser | RR / Ser / RU | C, R, Rel |
| TiDB | RC, RR (accepts `SERIALIZABLE` syntax but does not enforce it, so it is not offered) | RR / RR (throws) / RC | C, R, Rel |
| SingleStore | RC | RC / RC (throws) / RC | none |
| Oracle | RC, Ser | RC / Ser (throws) / RC | C, R (no release) |
| SQLite | RC, Ser | RC / Ser / RC | C, R, Rel |
| DuckDB | Ser (the provider rejects an explicit level, so the transaction begins with its default) | Ser / Ser / Ser | none |
| Firebird | RC, Snap, Ser | Snap / Ser / RC | C, R, Rel |
| InterBase | RU, RC, RR, Ser, Snap | Snap / Ser / RC | C, R, Rel |
| Snowflake | RC | RC / RC (throws) / RC | none |
| Db2 (LUW) | RU, RC, RR, Ser | RC / Ser / RU | C, R, Rel |
| SAP HANA | RU, RC, RR, Ser | RC / Ser / RU | C, R, Rel |
| Informix | RU, RC, RR, Ser | RC / Ser / RU | C, R, Rel |
| Sybase ASE | RU, RC, RR, Ser | RR / Ser / RU | C, R (no release) |
| pengdows.flatfile | RU, RC, RR | RR / RR (throws) / RU | C, R, Rel |
| Access | RU, RC | RC / RC (throws) / RU | none |
| Unknown (SQL-92 fallback dialect) | RC, RR, Ser | RC / Ser / RC | none |

## Connection sharing inside transactions

In `DbMode.SingleConnection` the transaction's connection is the context's only connection. Until
the transaction completes, a read through the context (not the transaction) throws
`InvalidOperationException` — on that connection it would otherwise run outside the transaction or
be silently enlisted in it, depending on the provider — and a write through the context waits for
the transaction to finish.

All commands issued with the same `ITransactionContext` share the single physical connection pinned when the transaction started, regardless of `DbMode`. Reads and writes inside the transaction are not split across read/write pools.
