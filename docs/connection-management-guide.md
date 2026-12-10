# Connection Management and DbMode

**pengdows.crud** handles connections with a strong bias toward performance, predictability, and safe concurrency.
At the heart of this is **DbMode**, which defines how each DatabaseContext manages its connection lifecycle.

## Overview

The philosophy is simple:
* Open connections late — only when needed
* Close connections early — as soon as possible
* Respect database-specific quirks (see Connection Pooling for SQLite and LocalDB rules)

Advantages:
* Prevents exhausting your connection pool
* Avoids leaking resources or unclosed connections
* Reduces cost in cloud environments by minimizing active resource usage

## DbMode Enum

```csharp
public enum DbMode
{
    Standard = 0,       // Recommended for production
    PreventDatabaseUnload = 1,      // Keeps one sentinel connection open
    SingleWriter = 2,   // Standard lifecycle + single-write-slot governor
    SingleConnection = 4, // All work goes through one pinned connection
    Best = 15           // Resolver hint: the dialect picks the mode (see below)
}
```

## Descriptions

Use the lowest number (closest to Standard) possible for best results. Best, will select the best operation mode for the connected DB.

### Standard
* Recommended for production.
* Each operation opens a new connection from the pool and closes it after use, unless inside a transaction.
* Fully supports parallelism and provider connection pooling.

### PreventDatabaseUnload
* **This is `Standard` mode plus an unused sentinel connection.** The sentinel is never used for database work: it never executes application commands, opens transactions, or serves readers. Every real read and write still follows Standard's open-late/close-early lifecycle on its own ephemeral pooled connection.
* The sentinel exists only to prevent a database from unloading/deactivating when its last real connection closes, avoiding the slow database reload/startup cost on the next operation. `Best` selects it for SQL Server LocalDB, Firebird (embedded and client-server) and Db2 LUW; an explicit `Standard` request is honored there when you intentionally want the sentinel disabled. On SQLite, DuckDB, Access and pengdows.flatfile an explicit request is coerced according to their embedded-engine rules.
* `KeepAlive` is the old name for this mode, retained only as an `[Obsolete]` compatibility alias with the identical underlying value (`1`) — use `PreventDatabaseUnload` in new code. Because both names share the value, `ToString()`, logs and serialized configuration may print `PreventDatabaseUnload` for a mode you set as `KeepAlive`; both names parse back to the same value, but compare the enum value, not its text.

### SingleWriter
* Identical to Standard (no pinned connections); governor profile: writable connections capped at 1 concurrent writer; the read-only pool is not capped by this mode (read-only connections cannot write; see `read-only-enforcement.md`); writer-starvation-prevention turnstile enabled.
* A writer-preference turnstile pauses new readers when a writer is queued, guaranteeing fairness for SQLite/DuckDB workloads.
* Triggered automatically for the file-based embedded engines (SQLite, DuckDB, Microsoft Access, pengdows.flatfile) and shared in-memory pools so writers serialize safely without blocking the entire process (see Connection Pooling).

### SingleConnection
* All work — reads and writes — is funneled through a single pinned connection.
* While a transaction is open, it owns the connection: writes through the context wait for it to
  finish, and a read through the context throws `InvalidOperationException` (read through the
  transaction instead). An open plain reader holds the connection until disposed, so a
  transaction waits for it.
* Used automatically for isolated in-memory SQLite/DuckDB where each `:memory:` connection would otherwise create its own database (see Connection Pooling).

### Which mode fits which database

What each `DbMode` does depends on the database family, because each dialect coerces the requested mode (see `CoerceConnectionMode`). "Coerced" means the context uses a different mode and logs a warning when the mode was requested explicitly, or an Information message when `DbMode.Best` picked the mode automatically. "Warns" means the context logs a `ModeMismatch` warning at startup and keeps the requested mode. "Silent" means it keeps the mode with no log entry.

| Database family | `DbMode.Best` resolves to | `PreventDatabaseUnload` | `SingleWriter` | `SingleConnection` |
|---|---|---|---|---|
| SQL Server LocalDB | `PreventDatabaseUnload` | Honored | Coerced to `PreventDatabaseUnload` | Coerced to `PreventDatabaseUnload` |
| SQL Server (non-LocalDB), PostgreSQL, MySQL/MariaDB, Oracle and other client-server engines | `Standard` | Honored (silent; no warning) | Honored; warns | Honored; warns |
| Firebird, Db2 LUW | `PreventDatabaseUnload` | Honored (silent; intended here) | Honored; warns | Honored; warns |
| SQLite file, DuckDB, Access, pengdows.flatfile | `SingleWriter` | Coerced to `SingleWriter` | Honored | Honored |
| SQLite or DuckDB isolated `:memory:` | `SingleConnection` | Forced to `SingleConnection` | Forced to `SingleConnection` | Honored |

Rules of thumb:

* `PreventDatabaseUnload` is meaningful only for a server that unloads when idle (LocalDB, Firebird, Db2 LUW). On other client-server engines it is accepted without a warning, so check the table before setting it.
* `SingleConnection` serializes every operation through one connection. Use it only for isolated in-memory databases, tests and scratch data. On a client-server engine it is accepted and logged as a warning, not refused.
* If you need a configuration refused rather than warned about, check the mode against this table in your own startup code.

## Best Practices

* **Use Standard in production** for scalability and correctness.
* PreventDatabaseUnload and SingleWriter are production modes for the engines they fit (LocalDB, Firebird, Db2 LUW; the file-based embedded engines). SingleConnection is for isolated in-memory databases, tests and ephemeral scratch data.
* Each DatabaseContext can be safely used as a singleton (via DI or subclassing).

## Shared connection locking & timeouts

The SingleConnection pin relies on a `RealAsyncLocker` backed by a `SemaphoreSlim` to serialize all operations through the shared connection. PreventDatabaseUnload's sentinel is a persistent connection that keeps the database loaded but is never used for work — actual operations use ephemeral connections with no serialization overhead. The lock includes a default `ModeLockTimeout` of 30 seconds (`DatabaseContextConfiguration.ModeLockTimeout` / `IDatabaseContextConfiguration.ModeLockTimeout`); exhausting that window throws `ModeContentionException`, which includes a `ModeContentionSnapshot` describing the number of waiters and timeouts. The same timeout also bounds the single-connection transaction gate (also `ModeContentionException`) and a transaction's completion lock (`InvalidOperationException`: "Transaction completion timed out waiting for internal lock."). It must be greater than zero when specified; `null` waits indefinitely. Tune the timeout (or set it to `null`) to trade between waiting for transient contention and failing fast when the pool is saturated, and monitor `ModeContentionStats` through logs/metrics if you need to understand which operations are queuing.

## Pool governors & acquisition windows

The context installs read and write `PoolGovernor` instances in every mode except `SingleConnection`, gating access to each database provider’s connection pool. Each governor issues `PoolSlot` tokens with a default `PoolAcquireTimeout` of 5 seconds (`DatabaseContextConfiguration.PoolAcquireTimeout`) before opening a connection. Each PreventDatabaseUnload sentinel (one per enabled pool) grabs a slot from its own pool during initialization so the pool accounts for the pinned connection; a sentinel repaired after breaking swaps its slot rather than leaking it. SingleWriter mode enforces `MaxConcurrentWrites = 1`, `MaxConcurrentReads = N`, and, when configured, a writer-preference turnstile so readers stop entering while a writer waits. If a governor cannot deliver a slot within the timeout, a `PoolSaturatedException` is raised along with statistics for the queue depth and slot usage so you can scale the pool or reduce concurrency. Governors are sized automatically from the connection string's pool-size setting (or the dialect's default); override `MaxConcurrentReads`/`MaxConcurrentWrites` to set a different limit. Configuration wins over the connection string, and the winning size is used for both the governor and the provider pool; see [`connection-pooling.md`](./connection-pooling.md) for the full priority order.

## Benefits

* Avoids connection starvation and excessive licensing costs (per active connection).
* Plays well with provider-managed pooling (see Connection Pooling).
* Handles embedded/local DB quirks without manual intervention.

## Integration with Transactions

* Inside a TransactionContext, the pinned connection stays open for the life of the transaction.
* Outside transactions, in Standard, PreventDatabaseUnload and SingleWriter, each operation acquires a connection from the provider pool and releases it when the operation completes. A plain reader or container holds its connection only while it runs (or until a reader is disposed).
* In SingleConnection there is no per-operation connection: every operation uses the one persistent connection, and the context never reconnects it.

## Observability

* Tracks current and max open connections with thread-safe `Interlocked` counters.
* Useful for tuning pool sizes and spotting load issues.

## Timeout Recommendations

* Set connection timeouts as **low as reasonable** to avoid hanging on transient failures.
* In Standard, PreventDatabaseUnload and SingleWriter, each operation checks a connection out of the provider pool, so long connection timeouts are rarely needed. SingleConnection keeps one persistent connection and does not reconnect it. Transactions pin one connection for their whole lifetime.

## Related Documentation

* [CONNECTION-MODES.md](CONNECTION-MODES.md) - Technical invariants and implementation details
* [Read-Only Enforcement](read-only-enforcement.md) - Detailed enforcement matrix and strategies
* [Connection Pooling](connection-pooling.md) - Database-specific pooling behavior
* [Transactions](transactions.md) - Transaction management patterns
* [Supported Databases](supported-databases.md) - Database provider support matrix
* [Primary Keys and Pseudokeys](primary-keys-pseudokeys.md) - Entity key patterns
