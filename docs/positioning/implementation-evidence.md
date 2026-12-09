# pengdows.crud — Implementation Evidence

This document is the companion to [`product-thesis.md`](./product-thesis.md). The thesis
states the architectural *why* and is meant to stay stable; this document tracks the
volatile *current status* — exact numeric limits, package versions, publish state,
instrument names, and internal wiring details — that changes independently of the
architecture and would otherwise make the thesis go stale every time an implementation
detail shifts. Treat everything here as a snapshot verified against source as of the date
below; re-verify against current code before quoting it externally. For the deeper,
per-guarantee concurrency contract behind principles 2 and 5, see
[`concurrency-contract.md`](./concurrency-contract.md).

Last verified: 2026-10-13, against branch `2.0.6` — a source-level re-check of every API
name, value, file path, and test citation below (the 2026-09-24 pass, with the analyzer list, the named-parameter
flags and the testbed/integration-suite description corrected). This document deliberately records no
test-run totals or testbed pass/fail counts; run the suites yourself before quoting results.

## Ecosystem package status

| Package | Purpose | Relationship to the core architecture |
|---|---|---|
| `pengdows.crud` | Core DAL: gateways, `ISqlContainer`, dialects | The architecture itself (principles 1–10) |
| `pengdows.crud.abstractions` | Public interfaces/enums | The coordinated boundary's contract surface |
| `pengdows.crud.fakeDb` | Fake ADO.NET provider | Falsifiability for principle 10 |
| `pengdows.crud.analyzers` | Roslyn rules PGC001/008/025/026/028/029 | Compile-time enforcement, principle 9 |
| `pengdows.poco.mint.cli` + Dockerized web UI | Schema-first POCO generation | Genuinely reuses `IExecutionContext`/`ISqlDialect` for schema inspection (verified in `DatabaseInspector.cs`) — see principle 1 |
| `pengdows.hangfire` | SQL-first Hangfire job storage | A real downstream consumer: depends on `pengdows.crud` and `pengdows.crud.analyzers`, showing the architecture generalizes past CRUD to background-job storage |
| `pengdows.stormgate` | ADO.NET connection admission control (prevents "connection storm" thundering-herd opens) | Ships from the same repository/solution as `pengdows.crud` but is a standalone, separately-adopted package — not wired into `DatabaseContext`'s own connection governance (the `SingleWriter` turnstile governor is a distinct, internal mechanism) |
| `pengdows.threading` | `ConvergeWait` + adaptive throttling | A separate general-purpose concurrency library from the same author/namespace; no dependency relationship with `pengdows.crud` exists in source as of this writing |
| `pengdows.crud.opentelemetry` | OpenTelemetry metrics adapter | Genuinely built and tested (`PengdowsMetricsObserverTests.cs`): bridges `MetricsUpdated` into `System.Diagnostics.Metrics` without adding an OTel dependency to the core package, auto-discovers both DI-registered and per-tenant contexts via `ITenantContextRegistry` events, and emits per-pool (Reader/Writer) gauges — reinforcing principle 10's Emergent Capabilities metrics claim externally. Exposes **both** naming schemes side by side: the original `pengdows.db.client.*` instruments (unchanged, so no existing consumer breaks) and, additively, OTel semantic-convention names — `db.client.operation.duration` (a real Histogram, derived from the same `ActivitySource("pengdows.crud")` spans `SqlContainer` already emits for tracing, filtered to `Track()`ed contexts via a `pengdows.context_id` Activity tag so concurrent unrelated activity is never recorded) and the connection-pool counters `db.client.connection.count`/`.max`/`.pending_requests`/`.timeouts`. Still open: the semconv pool-side histograms (`create_time`/`wait_time`/`use_time`) would require new event hooks inside `PoolGovernor`'s concurrency-critical code, deliberately deferred rather than rushed; and the OTel bridge still exposes only aggregate command/connection/transaction counts, not the `DatabaseMetrics.Read`/`.Write` per-role split. **Not yet published to NuGet** as of this writing. `docs/opentelemetry-metrics.md` has the full design rationale and current instrument/tag detail |

`pengdows.poco.mint` maintains its own separate test suite (`core.tests`, `api.tests`,
`IntegrationTests`, with distinct CLI/web coverage baselines) verifying schema-generation
correctness — a real testing discipline, but a separate repository's, not part of
`pengdows.crud`'s own suite described in thesis principle 10.

Download counts and latest versions (including `pengdows.poco.mint.cli`'s current release)
change continuously and are intentionally not baked into this document as fixed values —
pull current numbers from nuget.org before using them in external-facing material (sales
collateral, onboarding decks).

## Per-dialect capability flags (principle 6)

`MaxOutputParameters` per-dialect cap, as currently implemented: SQL Server/Oracle 1024,
MySQL/Snowflake 65535, Firebird 1499, PostgreSQL 100.

Other stored-procedure capability flags, as currently implemented:
- `SupportsNamedParameters` — `false` for the generic ANSI fallback dialect (`Sql92Dialect`)
  and for Informix, SAP HANA, and Access; `true` for every other dialect (FlatFile included).
- `SupportsRepeatedNamedParameters` — defaults to the dialect's `SupportsNamedParameters`
  value; Oracle is the one dialect that supports named parameters but explicitly overrides
  this to `false` (no reusing a bind-variable name within one statement).
- `RequiresStoredProcParameterNameMatch` — `true` for PostgreSQL and Oracle.

## MySQL vs. MariaDB read-only session SQL (principle 4)

PostgreSQL: `SET default_transaction_read_only = on`. SQLite: `Mode=ReadOnly` in the
connection string. DuckDB: `access_mode=READ_ONLY`.

MySQL and MariaDB differ despite `MariaDbDialect` inheriting from `MySqlDialect`: MySQL
uses `SET SESSION transaction_read_only = 1`, MariaDB uses `SET SESSION tx_read_only = 1`.
Per `MariaDbDialect.cs`'s own version-history comment: MariaDB never adopted MySQL's
`transaction_read_only` alias, and MySQL 8.0.3 removed the older `tx_read_only` name — so
the two forks need distinct SQL, not a shared implementation, even though one dialect class
inherits from the other.

**Verified 2026-11-17: every database in the read-only enforcement matrix now has a
regression test pinning which layer actually protects it**, not just the databases already
named in principle 4's three-layer explanation. The precision that explanation already
drew between "the library sent the right thing" and "the database acted on it" is what the
tests below enforce at the unit level, so that distinction can't quietly erode as the code
changes — `pengdows.crud.Tests/ReadOnlyConnectionRejectsWriteTests.cs`,
`ReadOnlySessionSqlProvidersRejectWriteTests.cs`, and
`ReadOnlyEnforcementRemainingProvidersTests.cs`:

| Database(s) | Layer 2/3 result | Pinned by |
|---|---|---|
| PostgreSQL, CockroachDB, YugabyteDB, AuroraPostgreSql | Enforced (connection string) | `ReadOnlyConnectionRejectsWriteTests.cs`, `ReadOnlyEnforcementRemainingProvidersTests.cs` |
| SQLite, Access, FlatFile | Enforced (connection string) | `ReadOnlyConnectionRejectsWriteTests.cs` |
| MySQL, AuroraMySql, MariaDB, Oracle, Informix, SAP HANA | Enforced (session/transaction SQL) | `ReadOnlySessionSqlProvidersRejectWriteTests.cs` |
| Spanner, SQL Server, SingleStore | Marker/SQL genuinely sent, database does not act on it — layer 1 only | `ReadOnlyEnforcementRemainingProvidersTests.cs` |
| Firebird | SQL genuinely sent (folded into the connection's first-open session-settings batch, not a standalone statement), database does not act on it — layer 1 only. This one needed a correction mid-pass: the first version of this test assumed Firebird enforces, reasoning from `FirebirdDialect.TryClassifyProviderException`'s *ability* to classify error 335544361 rather than checking whether this specific mechanism actually triggers it; `docs/read-only-enforcement.md`'s already-recorded live result said otherwise | `ReadOnlyEnforcementRemainingProvidersTests.cs` |
| TiDB | No session SQL sent at all (`TiDbDialect.ReadOnlyTransactionSql => null`) — layer 1 only | `ReadOnlyEnforcementRemainingProvidersTests.cs` |
| Snowflake, Db2, Sybase ASE, InterBase | No mechanism defined at all — layer 1 only | `ReadOnlyEnforcementRemainingProvidersTests.cs` |

## Complete analyzer rule list (principle 9)

The `pengdows.crud.analyzers` Roslyn package currently defines seven rules:

- **PGC001** — DI registrations of `DatabaseContext`/`TableGateway`/`PrimaryKeyTableGateway`
  as `AddScoped`/`AddTransient` are errors; these types must be singletons.
- **PGC008** — raw/interpolated value injection into SQL `WHERE`/`JOIN ON`/`HAVING`/`AND`/`OR`
  is an error; values must be parameterized (`IS NULL`/`IS NOT NULL` are exempt).
- **PGC025** — gateway execution/build methods must resolve and use the execution context
  parameter (see thesis principle 3).
- **PGC026** — warns on the split `WrapObjectName("alias") + "." + WrapObjectName("column")`
  pattern in favor of the single-call `WrapObjectName("alias.column")` form.
- **PGC028** — an error on any use of the API kept public only for 2.x binary compatibility
  (`DataSource`, the SQL-standard-level heuristics, internal bookkeeping types, the inert type
  attributes), and on assigning `DatabaseContext.ReadWriteMode`/`ProcWrappingStyle`, which are
  fixed at construction (the setters are no-ops; 3.0 makes them `init`).
- **PGC030** — an error: application code must not call `WrapForStoredProc` directly (an implementation
  detail); execute the container with `CommandType.StoredProcedure` instead (`DirectStoredProcedureWrapperAnalyzer`).
- **PGC029** — an error, opt-in (`<PengdowsMultiTenancy>true</PengdowsMultiTenancy>`): every call to a
  gateway execution/build method must supply a non-null `IExecutionContext`/`ITransactionContext`
  instead of relying on the gateway's default context (`GatewayCallSiteContextAnalyzer`).

## BenchmarkValidation mechanism (principle 10)

`BenchmarkValidation` asserts the target index actually exists and captures
`SET STATISTICS XML`/`SHOWPLAN` output to fail the benchmark run if the captured query plan
doesn't actually use that index — catching the case where a benchmark claims to measure an
indexed-lookup path but the query planner silently chose a different plan.

## `IExecutionContext.DataSource` exposure (principle 5)

`IExecutionContext.DataSource` (an obsolete compatibility-only `DbDataSource?`,
`pengdows.crud.abstractions/IExecutionContext.cs`)
was introduced in the 2.0 rewrite (commit `d89b369`) and is still public on this branch;
`ITransactionContext` forwards its parent context's value. It returns the writer-side data
source the context was built with — a caller-supplied `DbDataSource` (e.g. `NpgsqlDataSource`)
or one the context created internally — or `null`. Any caller can use it to call
`DataSource.CreateConnection()` for a raw provider connection, outside governor accounting,
session settings, and disposal tracking. It is the one public raw-provider accessor on the
execution surface: there is no public `DbConnection` accessor (`GetConnection` is `internal`),
and `ISqlContainer`/`ITrackedReader` expose no connection. Application use is rejected by `PGC028`;
use the context execution APIs instead.

Tests that need to verify which `DbDataSource` a constructor actually wired up (including the
reader-side data source, which has no public accessor) read the private field via reflection
(`pengdows.crud.Tests/DatabaseContextTestExtensions.cs`, `GetInternalDataSource()`).

## Internal metrics wiring status

`DatabaseMetrics` now surfaces cumulative request and contention attribution. Request counts
come from `AttributionStats`, pool waits/timeouts come from the authoritative pool governors,
and mode waits/timeouts come from `ModeContentionStats`.

## Test coverage backing specific thesis claims

Principle 10 says every claim has a specific proof rather than a general assurance. The
table below is the volatile half of that promise — exact test file names, which will
rename/move/split over time — for the claims that got a source-level audit:

| Claim (product-thesis.md) | Proof |
|---|---|
| Non-lease execution paths self-clean on every outcome, including exception paths (principle 5) | `pengdows.crud.Tests/ExecuteReaderWriteConnectionLeakTests.cs` — asserts the connection is disposed when `ExecuteReaderAsync` fails before a `TrackedReader` is created |
| MySQL and MariaDB use different read-only session SQL (`transaction_read_only` vs `tx_read_only`) (principle 4) | `pengdows.crud.Tests/ReadOnlySessionSettingsTests.cs` and `pengdows.crud.Tests/dialects/MariaDbDialectTests.cs` — the latter explicitly asserts `Assert.DoesNotContain("transaction_read_only", settings)` for MariaDB |
| A transaction acquires its governed connection exactly once, not once per command inside it (principle 2) | `pengdows.crud.Tests/TransactionGovernorAcquisitionTests.cs` — asserts `PoolGovernor.TotalAcquired` moves by 1 for 5 commands inside one transaction, vs. by 5 for 5 sequential non-transactional commands (the contrast rules out a vacuous pass) |

This table itself needs re-verification if any of the referenced test files are renamed,
merged, or deleted — it's evidence of a point-in-time audit, not a standing contract that
the tests will always exist under these names.

### Additional claim-to-test mappings

| Claim (product-thesis.md) | Proof |
|---|---|
| Two tenant contexts sharing one singleton gateway each get their own dialect-correct SQL, including two versions of the same engine (principle 3) | `pengdows.crud.Tests/TableGatewayMultiTenantDialectCacheTests.cs` (fakeDb) and `pengdows.crud.IntegrationTests/Core/MultiTenantDialectVersionTests.cs` — `SharedGateway_TwoRealMySqlVersions_GeneratesCorrectSqlPerTenant` (two real MySQL containers) |
| `SingleWriter` mode's turnstile prevents writer starvation under sustained concurrent readers (principle 5) | `pengdows.crud.Tests/SingleWriterFairnessTortureTests.cs` — 16 continuous readers vs. 20 writers against a real file-backed SQLite context; also `PoolGovernorFairnessTests.WriterWithTurnstile_BlocksNewReaders` at the deterministic unit level |
| `PreventDatabaseUnload` sentinel repair (reconnecting a broken sentinel) does not leak the replacement connection when the context is disposed mid-repair, and a healthy sentinel is not needlessly reconnected (principle 5) | `pengdows.crud.Tests/PreventDatabaseUnloadSentinelReconnectTests.cs` — `GetConnection_ContextDisposedWhileSentinelRepairIsInFlight_DoesNotLeakTheReplacementConnection`, `GetConnection_SentinelHealthy_DoesNotReconnect` |
| A generated id is read on the connection that ran the INSERT: `CreateAsync` pins one connection for the INSERT and the session-scoped id query (and every plan's fallback id query), released exactly once, and only Informix, SAP HANA and Access use `SessionScopedFunction` (principle 5) | `pengdows.crud.Tests/GeneratedKeySameConnectionTests.cs` (Standard, SingleConnection, a caller's transaction, a failing INSERT); `pengdows.crud.Tests/GeneratedIdConnectionAffinityTests.cs` — `CreateAsync_GeneratedIdFallback_UsesTheSamePhysicalConnectionAsTheInsert` (CompoundStatement, ReaderInsertedId, Returning); `pengdows.crud.Tests/dialects/GeneratedKeyPlanReachabilityTests.cs` over every `SupportedDatabase`; live: `InsertReturningTests.CreateAsync_NonReturningProviders_InsertsSuccessfully` on Informix |
| Concurrent commit/rollback on one transaction has exactly one winner, and `Dispose` racing a held lock neither throws nor breaks the later release (principle 2) | `pengdows.crud.Tests/TransactionContextTests.cs` — `CommitAndRollback_RaceOnlyOneSucceeds`; `pengdows.crud.Tests/TransactionContextDisposeRaceTests.cs` |
| `OperationCanceledException` is never wrapped, even when a provider's own driver gets this wrong (principle 8) | **A real bug, found live and fixed, not a hypothetical.** `Microsoft.Data.SqlClient` reports a server-cancelled SQL Server command as its own `SqlException` ("...Operation cancelled by user."), not `OperationCanceledException` — confirmed against a real SQL Server container (`WAITFOR DELAY`, verified stopped server-side via `sys.dm_exec_requests`). PostgreSQL's equivalent (`pg_sleep`, verified via `pg_stat_activity`) was unaffected. Fixed in `SqlContainer.cs` (`IsCancellation`/`DbExceptionTranslationSupport.LooksLikeCancellation`, mirroring the existing timeout-shaped-but-mistyped-exception handling), gated on the caller's own token actually being canceled so an unrelated exception with similar wording is never misreported. `pengdows.crud.IntegrationTests/ErrorHandling/CommandCancellationStopsServerExecutionTests.cs` and `...SqlServerTests.cs` (real containers); `pengdows.crud.Tests/ProviderReportedCancellationTranslationTests.cs` pins the fix at the unit level via `fakeDbConnection.CancellationThrowsAs` so the regression doesn't need Docker to catch again |
| A pool acquire timeout expressed as "wait as long as it takes" (`TimeSpan.MaxValue` or `Timeout.InfiniteTimeSpan`) behaves as advertised rather than failing almost instantly (principle 5) | **Another real bug, found via deliberately adversarial input, not a hypothetical.** `PoolGovernor`'s internal tick-conversion math handled `TimeSpan.MaxValue` correctly but collapsed `Timeout.InfiniteTimeSpan` (.NET's other "no timeout" idiom) to a roughly one-tick budget — a caller asking to wait forever would instead time out in about a microsecond. A pre-existing unit test had pinned that exact behavior as intended; it was wrong and has been corrected along with the fix. `pengdows.crud.Tests/PoolGovernorInfiniteTimeoutTests.cs`, `PoolGovernorTimeoutConversionTests.cs` |
| A context whose construction was still in flight when `ITenantContextRegistry` was disposed is still disposed once construction completes — never an orphaned, untracked instance (principle 3) | `pengdows.crud.Tests/TenantTests.cs` — `Dispose_RacingWithInFlightCreate_DisposesTheOrphanedContextOnceConstructionCompletes`; lease/invalidate exactly-once disposal in `pengdows.crud.Tests/TenantContextLeaseTests.cs` — `AcquireLease_ConcurrentReleaseAndInvalidateHammer_DisposesExactlyOnce` (the bare-reference `GetContext`-vs-`Invalidate` race remains open by design — see `docs/connection/multitenancy-architecture.md`) |

## Provider/version evidence

The maintained integration suite is the executable source of "verified database support" claims. The testbed
(`testbed/`, run via `dotnet run -c Release -f net10.0 --project testbed`; see `testbed/readme.md`) starts each
database through Testcontainers (or a local file/in-memory provider), creates the shared test table, runs the
idle-unload probe and the container-level checks; the CRUD, transaction, stored-procedure and error-mapping checks run
against the same databases as xUnit tests in `pengdows.crud.IntegrationTests` (see its README), both through the public
pengdows.crud surface. The always-on set is SQLite, DuckDB, FlatFile, PostgreSQL, Spanner, MySQL, MariaDB, SQL Server,
CockroachDB, Firebird, TiDB, YugabyteDB, Oracle, Db2 LUW, SingleStore, Sybase ASE and Informix
(`ParallelTestOrchestrator.GetTestConfigurations()`); the PostgreSQL and MySQL entries run a version
matrix that includes the compatible forks Citus, TimescaleDB, Fujitsu Enterprise Postgres and Percona
Server. Snowflake (`INCLUDE_SNOWFLAKE=true`, cloud-only credentials), SAP HANA (`INCLUDE_SAPHANA=true`,
16-32GB RAM), InterBase (`INCLUDE_INTERBASE=true`, node-locked license) and the Aurora variants
(`INCLUDE_AURORA=true`) are opt-in, and Access runs automatically on Windows only. `AuroraMySql` and
`AuroraPostgreSql` are managed-AWS variants detected at runtime and covered by the MySQL/
PostgreSQL paths (see CLAUDE.md's "Aurora variants" section), with an opt-in suite against real
clusters.

This document does not record a per-engine pass/fail/skip table or tested version list — those
are properties of a specific run. Regenerate them from a fresh testbed run before quoting them.

**What this does not claim:** a database not covered by the testbed is not "unsupported" in the
sense of being rejected — an unrecognized product falls back to `Sql92Dialect` (generic ANSI
behavior, see `docs/capability-discovery.md` and `docs/connection/dynamic-provider-loading.md`'s
"Recognized dialect vs. wholly-unknown engine" section) rather than throwing. The distinction
drawn here is specifically **verified support** (testbed-covered, executable proof) vs.
**generic provider compatibility** (any other ADO.NET-loadable engine, unverified, ANSI-only
behavior).
