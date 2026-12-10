# Future Work

This document tracks features that have been designed or partially specified but are not yet
implemented. Items here are not roadmap commitments — they are recorded so the design thinking
is not lost and can be picked up when the need arises.

---

## Decisions pending (maintainer, recorded 2026-09-28; state as of 2026-10-04)

**2026-10-18: 2.0.6 is the last 2.0 release.** Every design item still open (SESSION-001, SQLITE-006, SQLITE-007, POISON-001,
POOL-001, POOL-002, POOL-003, VAR-002) and everything in "Left out of 2.0.6, for 3.0" below is a 3.0 item; nothing is deferred to a
later 2.0.x. Only SQLITE-008 (the WAL writer turnstile) is decided for 2.0.6, after measuring.

Each open item below is blocked on a maintainer decision, usually "fix in 2.0.x now, or move to 3.0".
Defaults are proposals only. Rows marked **Done** or **Decided** are kept for the record.

**Rule (maintainer, 2026-09-28): 3.0 = 2.0 + the cleanups that break semver.** Anything on 3.0
that doesn't break semver belongs on 2.0.x too, and everything on 2.0.x belongs on 3.0. In detail:

3.0 includes everything 2.0.6 has: every bug fix, performance
enhancement, unit test, integration test, testbed check and benchmark. 3.0 exists only because 2.0
made things public that never should have been, which needs breaking changes. So "3.0 only" below
means "not in 2.0.x as well"; nothing in 2.0.6 is optional for 3.0.

**Shared-projects rule (maintainer, 2026-09-28):** every solution project other than
`pengdows.crud` and `pengdows.crud.abstractions` (fakeDb, opentelemetry, unit and integration tests,
testbed and the driver-version matrix, benchmarks, analyzers, tools, stormgate) is the same code on
2.0.x and 3.0: the best of both. Measured 2026-09-28 (`2.0.6` vs `3.0-backports`): Tests 332 files
differ, IntegrationTests 66, testbed 40, benchmarks 36, analyzers + tests 12, fakeDb 11, a few
elsewhere; 3.0 also has `CrudBenchmarks.Tests` and nine `testbed.DriverVersionMatrix*` projects.
Code that must differ because the core API differs goes in one clearly marked branch-specific
folder per project; everything else is byte-identical, checked by a drift script (maintainer choice
"1a", 2026-09-28).

| ID | Project(s) | Status |
|---|---|---|
| UNIFY-001 | `tools/pengdows.crud.analyzers` + `.Tests` | **Done** on both branches (2.0.6 239dc91, 3.0-backports 61409dc; byte-identical). Best of both: 3.0's shared `GatewayAnalysisHelpers`, multitenancy call-site rule and packed `build/pengdows.crud.analyzers.props`, and its option-aware test verifier; 2.0.6's compatibility rule and tests, and net8.0+net10.0 test targets. PGC027 had meant a different rule on each branch; both got new IDs so each rule is reported on both branches (maintainer, 2026-09-28): compatibility rule **PGC028**, multitenancy call-site rule **PGC029**. `DiagnosticIdTests` pins both and fails if two rules share an ID |
| UNIFY-002 | drift check script (shared paths vs the other branch) | Open |
| UNIFY-003 | `pengdows.crud.fakeDb`, `pengdows.crud.opentelemetry`, `pengdows.stormgate*`, `tools/verify-novendor` | **Done on 2.0.6** (2026-10-01; 3.0 takes these files in the post-release forward-port). 2026-09-28: Byte-identical on 2.0.6 and 3.0-backports: `pengdows.crud.fakeDb`, every `pengdows.stormgate*` project, `tools/verify-novendor/Program.cs`. 2.0.6 already held everything 3.0 had, so 3.0 took 2.0.6's files; fakeDb's project file took 3.0's `TreatWarningsAsErrors` (2.0.6's `<WarningsAsErrors>true</WarningsAsErrors>` was a no-op). The new fakeDb turned 3.0's `MinPoolSize_GreaterThanMaxPoolSize_ClampsToMax` red, so 2.0.6's core fix 79dec0a was ported with it. Also fixed three StormGate tests that failed on Windows (temp SQLite file deleted while pooled handles were open). **2026-10-01:** 2.0.6 got 3.0's reader-lifecycle metrics (56a6cda9/7ef5abd2) as `init` properties on `DatabaseMetrics`/`DatabaseRoleMetrics` (BP-303 pattern, positional shapes unchanged; DEC-003), TDD-first, plus the three OTel gauges and the observability-guide section (time-to-first-row corrected: it includes the caller's delay before the first `Read`). opentelemetry's project file took `TreatWarningsAsErrors`; `DbSystemNameMapper` and the `OnActivityStopped` comment keep 2.0.6's text (3.0's points to a note that doesn't exist). `verify-novendor.csproj` keeps 2.0.6's `net8.0;net10.0`. Found on the way: `pengdows.crud` and `pengdows.crud.abstractions` carry the same no-op `<WarningsAsErrors>true</WarningsAsErrors>` (4 nullable warnings in core today) — see UNIFY-007 |
| UNIFY-004 | `benchmarks` (+ 3.0's `CrudBenchmarks.Tests`), `testbed.DriverVersionMatrix*` | **Done on 2.0.6** (2026-10-01, redone here; the separate session's work was never pushed): 3.0's benchmarks, `CrudBenchmarks.Tests` (16/16) and the 9 driver-version-matrix projects, 3.0's solution file. `SentinelHotPathBenchmarks` keeps 2.0.6's `CreateSentinelConnection` (core API differs). The matrix projects target net8.0 only (CLAUDE.md wants net8.0;net10.0; same on 3.0) |
| UNIFY-005 | `testbed`, `pengdows.crud.IntegrationTests` | **Done on 2.0.6** (2026-10-01): 3.0's split (testbed keeps container-level checks: table creation, UDFs, the BP-206 idle-unload probe, per-database `RunAdditionalTestsAsync`; every other check is an IntegrationTests `[SkippableFact]`), 3.0's image-version matrix (40 configurations), named check results, container reuse; 2.0.6's fixes kept throughout (BP-206 probe, Informix UTF-8/pool sizing, Sybase model retry, failures-not-skips, capability checks). Checks the split had dropped are ported (stored procedures on every proc-capable database, register-named columns, parameter markers, reader EOF disposal, connection health). Images pinned: Firebird 5.0.2, SQL Server 2025-CU9 defaults. Validation: IntegrationTests 385/0/1 (baseline 289/0/1), testbed 40/40 configurations 85 checks 0 failures. MySQL/MariaDB containers use MySqlConnector (TiDB keeps MySql.Data) |
| UNIFY-006 | `pengdows.crud.Tests` | **Done on 2.0.6** (2026-10-01, maintainer's choice "take all applicable"): every 3.0 unit test that compiles and passes against 2.0.6 (112 new methods), every 2.0.6 test kept; 10943/0 on net8.0 and net10.0. Not identical by design where the core libraries differ: ~370 3.0 test names are 3.0-only API/behavior or sit in files reverted to 2.0.6 (some salvageable one by one) |
| UNIFY-007 | `pengdows.crud`/`pengdows.crud.abstractions` project files: `<WarningsAsErrors>true</WarningsAsErrors>` is a no-op (the property takes warning codes), so CLAUDE.md's "WarningsAsErrors=true" isn't enforced on the core; switching to `TreatWarningsAsErrors` first needs the 4 existing nullable warnings fixed (`DatabaseContext.Initialization.cs` 158/175/438, `TypeCoercionHelper.cs` 483) | Fixed 2026-10-04: pengdows.crud and pengdows.crud.abstractions use TreatWarningsAsErrors; the five nullable warnings (DatabaseContext.Name, the post-detection _dialect uses, TrackedConnection's StateChange sender, TryUnwrapProviderVector's out) fixed with no behavior change |

**Reverse rule (maintainer, 2026-09-28):** every bug fix found on 3.0 comes back to 2.0.6 unless
that would break semver (a binary or API change against 2.0.5, or a removal; package validation
decides). Additive public API is not a fix; those stay per-item decisions (Tier 3 below).

| ID | Decision | Options | Notes | Status |
|---|---|---|---|---|
| DEC-001 | **`ConnectionFailedException` vs the `DatabaseException` hierarchy.** `pengdows.crud.exceptions.ConnectionFailedException : Exception` (with `Phase`/`Role`) is what `DatabaseContext` construction throws when its first connect or read-only validation fails. At runtime the same kind of failure is a `ConnectionException : DatabaseOperationException : DatabaseException`, and a server at its connection limit is a `TooManyConnectionsException : ConnectionException` (IsTransient). So `catch (ConnectionException)` misses a failure at construction, and a connection-limit refusal at construction is not a `TooManyConnectionsException` at the top level | (a) 2.0.x: reparent `ConnectionFailedException` under `ConnectionException`. That changes a public base type, so run package validation/ApiCompat against 2.0.5 first; `catch (Exception)` and `catch (ConnectionFailedException)` keep working. (b) 3.0 only: merge it into `ConnectionException` (carry `Phase`/`Role` there or on a subclass) and throw the translated type, e.g. `TooManyConnectionsException`, at construction too. (c) Both: (a) in 2.0.x, then (b) in 3.0 | Throw site: `DatabaseContext.Initialization.cs`; tests: `ConnectionFailedExceptionTests`. The 2.0.x rule is to stay binary compatible with 2.0.5 | **Decided and done** (maintainer, 2026-09-30: reparent): `ConnectionFailedException : ConnectionException`, constructors/`Phase`/`Role` unchanged, carries the inner failure's `Database`/`SqlState`/`ErrorCode`/`IsTransient` (`ConnectionFailedExceptionHierarchyTests`; live `TransientErrorTests` on 6 providers). Only source-level edge: a `catch (ConnectionException)` placed before `catch (ConnectionFailedException)` in one try no longer compiles (CS0160). Same change goes to 3.0 | **Done** |
| DEC-002 | **POOL-003 adaptive pool limit**: 2.0.x or 3.0 | 3.0 (proposed: new behavior plus a resizable `PoolGovernor`), or 2.0.x as opt-in | Design and constraints in "Pool capacity tuning" (POOL-003), with POOL-001/002 already targeting 3.0 | **Decided** (maintainer, 2026-09-30): POOL-003 waits for 3.0 |
| DEC-003 | **Tier 3 backports BP-301..BP-311** (additive public API: unique-connection-string enforcement, read-only exception subtypes, metrics properties, DI provider loading, public `DataReaderMapper`, `MaxTenantCount`, multitenancy analyzer, `JoinParenthesization`, Oracle array-bound `BatchCreate`, Oracle batch UPDATE via MERGE, async context creation) | Per item: 2.0.6 (a patch release with new public API, as `TooManyConnectionsException` and the new fakeDb switches already are), or leave in 3.0 only. There is no 2.1 (maintainer, 2026-09-28: "2.1 is dead") | Table "Tier 3: additive public API" in the backport audit below. BP-311 (async creation, about 1000 lines of init rewrite) is the highest risk | **Decided** (maintainer, 2026-09-30): 2.0.6 takes every item that doesn't break semver (additive only); 3.0 takes everything. Per-item outcome in "Tier 3" below | **Done** (2026-09-30): every Tier 3 item is on 2.0.6 (BP-311 last) |
| DEC-004 | **VAR-001** Aurora values documented as detection labels | 2.0.6 docs now, or fold into VAR-002 (3.0) | See "Database variants" below | **Decided** (maintainer, 2026-09-30): document in 2.0.6 now (VAR-001, docs only); 3.0 still folds them in (VAR-002) |
| DEC-006 | **Db2 `DbMode.Best`** (NEW-007): a cold connection after Db2 deactivates the database took ~1.13 s live vs ~3.6 ms with a PreventDatabaseUnload sentinel | — | **Decided and done**: 2.0.6 9f1fb1c (2026-09-26) makes `Best` select PreventDatabaseUnload on a positively detected Db2 LUW server (topology probe `SYSPROC.ENV_GET_INST_INFO()`), Standard on any other Db2 server; every explicit mode is honored; f8e3344 limits support to LUW with a warning otherwise, 18a4db1 keeps Standard when the pool maximum is below 2. Ported to 3.0-backports (2f35f6b, 4412c1c, 370adae; local, not yet pushed) | **Done** |
| DEC-007 | **`CreateAsync` leaves a database-generated `[Id(false)]` at 0 and returns `true`** when the dialect can't return the id and the entity has no `[CorrelationToken]` column (GEN-001: Informix, SAP HANA, Snowflake, FlatFile). The code does this on purpose ("skip ID population", `TableGateway.Core.cs` `PopulateGeneratedIdAsync`) | (a) throw a clear `NotSupportedException` naming the fix (add a correlation column, or use a client-generated id); (b) keep it, documented, with a dialect capability the tests assert; (c) reject such an entity at gateway construction | Behavior change for (a)/(c). **Narrowed 2026-09-29 to Snowflake only:** GEN-001's pinned connection fixed Informix, SAP HANA and Access, and FlatFile now prefetches from its `<table>_seq` sequence. Snowflake (opt-in, not in CI) has no last-id mechanism | **Decided** (maintainer, 2026-09-30): throw a clear `NotSupportedException` from `CreateAsync` naming the fix (add a `[CorrelationToken]` column or use a client-generated id) | **Done** 2026-09-30: `SqlDialect.RequiresCorrelationTokenForGeneratedIds` (Snowflake only; the generic Unknown dialect keeps the old behavior so working code on unrecognized databases doesn't break); `CreateAsync` throws before writing (`CorrelationTokenRequiredTests`); Snowflake integration tests updated (opt-in, not run here) |
| DEC-005 | **Forward-port of 2.0.6-only work to 3.0** (list in "Forward-port to 3.0" below) | — | **Scope decided (2026-09-28): everything** (see the rule above). **Timing decided (2026-09-29): now**, then merge `3.0-backports` into `3.0` (maintainer). Done: `3.0-backports` merged (fast-forward) into `origin/3.0` at 08d3755a; remaining test-project work rides on UNIFY-005/006, see "Forward-port to 3.0" | **Done** |
| DEC-008 | **Invalid JSON in a `[Json]` column** (REV-042). A `[Json]` property whose column holds text that isn't valid JSON reads as `null`/default with no error (`CompiledMapperFactory` catches `JsonException`, kept "to match old behavior" since 2.0). That is the silent default TYPE-008 forbids everywhere else | (a) 2.0.6: throw `DataMappingException` naming the column (reads that succeed on 2.0.5 start failing in a patch). (b) 2.0.6 logs a warning naming the column and keeps the default; 3.0 throws. (c) Leave it; 3.0 throws | **Proposed: (b).** A patch release shouldn't turn successful reads into exceptions, but the silent default should at least be visible. Behavior change either way, so not done without a decision | **Decided** (maintainer rule 2026-10-04: semver-compatible on 2.x, then most correct, then most performant): (a), throw `DataMappingException` naming the column on 2.0.6 (same class of fix as TYPE-008's overflow). **Done** 2026-10-04: the compiled mapper no longer swallows `JsonException`; the gateway reports it like any unreadable value (`ValueOutOfRangeMappingTests`, `TableGatewayConverterTests`); `docs/entity-mapping.md` says so |
| DEC-009 | **fakeDb defaults tightened in a patch release** (REV-064). The published fakeDb on 2.0.6 changed defaults: `CreateDataSource` throws unless opted in, a second `Open()` throws, `GetOrdinal(missing)` throws, `ConnectionTimeout` is 15, `Database` is "", pool sizes are validated, Sybase `GetSchema` is emulated. ApiCompat passes (binary-compatible), but users' tests that relied on the lenient 2.0.5 behavior can fail after upgrading | (a) Ship as is with a release-notes section listing each change and how to restore the old behavior. (b) 2.0.6 keeps 2.0.5's lenient defaults and adds opt-in switches for each strict behavior; 3.0 makes them the default. (c) Mix: keep only the changes that fix real emulation bugs (e.g. `GetOrdinal(missing)` throwing, as every real provider does), gate the rest | **Proposed: (c),** with release notes for the kept changes. fakeDb is a testing product: catching a bug a real provider would raise is its job, but a patch shouldn't break users' passing tests for policy reasons | **Decided** (maintainer rule 2026-10-04: semver-compatible on 2.x, then most correct, then most performant): (c), each changed default kept only where it matches what real providers do (checked per item), the rest back to 2.0.5's behavior, with release notes. **Done** 2026-10-04, checked against Microsoft.Data.Sqlite, DuckDB.NET, Npgsql and SqlClient: kept double-`Open()` throwing (except SQLite, which returns: now emulated), `GetOrdinal(missing)` throwing, `ConnectionTimeout` 15, min/max pool validation; `CreateDataSource` back to .NET's default data source (opt-in `SupportsNativeDataSource` unchanged) and `DatabaseContext` no longer counts that default as provider-native; `Database` reports what each provider does (SQLite "main", DuckDB its data source). `FakeDbProductFidelityTests`, `DataSourcePromotionTests`; `docs/release-notes-2.0.6.md` (new) |
| DEC-010 | **Move `IsolationResolver`'s per-database mapping into the dialects** (REL-001), the one sanctioned exception to "no `SupportedDatabase` branching outside dialects" (REV-039). Maintainer, earlier: "changing isolationresolver will likely break things" and "ideally it should do the resolution in the dialect" | (a) 2.0.6: pin every current output with a characterization test (every database × level × profile), then move. (b) 2.0.6 adds only the characterization tests; the move happens in 3.0. (c) Leave it | **Proposed: (b).** The characterization tests are cheap, risk-free and make the later move safe; the move itself changes no behavior, so it gains a patch release nothing | **Decided** (maintainer rule 2026-10-04: semver-compatible on 2.x, then most correct, then most performant): (a), characterization tests pinning every current output first, then the mapping moves into the dialects on 2.0.6 (internal, no API change). **Done** 2026-10-04: `IsolationResolverCharacterizationTests` pins every SupportedDatabase × snapshot × RCSI output (960 lines) and passes unchanged after the move; the dialects own `GetSupportedIsolationLevels`/`GetIsolationProfileMapping` (3.0's names) and SQL Server's `IsDegradedForProfile`; `IsolationResolver` takes the dialect and has no `SupportedDatabase` branching left. SingleStore keeps the generic mapping it always had (its real isolation support is unverified: follow-up). CLAUDE.md checklist item 7 updated |
| DEC-011 | **Integration-test opacity** (REL-002), test infrastructure only. Proposed pieces: (1) always-on `TestResults/integration/progress.log` with per-database start/finish lines; (2) a once-a-minute heartbeat naming the running test and database; (3) container start/ready/failed lines; (4) an end-of-run `summary.md` (pass/fail/skip per database, slowest tests, first line of each failure); (5) a preflight in `run-integration-tests.sh` (Docker, Informix/Db2 native libraries, InterBase license, Snowflake credentials) that prints what will run or be skipped | (a) All five. (b) 1, 2 and 4. (c) None now | **Proposed: (b)** first: they answer "is it hung, and what failed" for every run; 3 and 5 can follow | **Decided** (maintainer rule 2026-10-04: semver-compatible on 2.x, then most correct, then most performant): (a), all five. **Done** 2026-10-04: `IntegrationProgress` (always on): `TestResults/integration/progress.log` with container starting/ready/failed and per-database test start/pass/FAIL/skip lines, a once-a-minute heartbeat of what is running, `summary-<tfm>.md` at fixture disposal/process exit (`IntegrationProgressTests`, live smoke run); `run-integration-tests.sh` preflight (Docker, Db2 libxml2, Informix native client, InterBase library and container, Snowflake credentials, SAP HANA memory; `PENGDOWS_EXTRA_LIB_DIRS`, `PREFLIGHT_ONLY=1`; exercised by hand, no automated test for the shell script). Documented in `pengdows.crud.IntegrationTests/README.md` |
| DEC-012 | **TiDB BIT(64) upsert** (WRT-009, a TiDB defect probed live on v8.5.7): `VALUES(col)` in `ON DUPLICATE KEY UPDATE` returns a BIT(64) value byte-reversed for every binding; BIT(8/16/32), plain INSERT and `col = @param` are correct. TiDB has no row-alias syntax, so batch upserts can only use `VALUES()` | (a) Single-row upserts reuse the parameter (correct); batch upserts touching a BIT(64) column on TiDB throw `NotSupportedException` naming the defect. (b) Single-row reuse only; batch stays silently wrong. (c) Refuse every TiDB upsert touching BIT(64). (d) Report upstream only. Never encode a byte reversal: it would corrupt data once TiDB is fixed | **Proposed: (a)** plus an upstream report: correct where it can be, loud where it can't | **Decided** (maintainer rule 2026-10-04: semver-compatible on 2.x, then most correct, then most performant): (a) as refined by the rule: BIT(64) is indistinguishable from BIGINT UNSIGNED (both `DbType.UInt64`), so throwing would refuse valid batches; the more correct choice keeps every case working. **Done** 2026-10-04: `SqlDialect.UpsertIncomingValueUnreliable` (TiDB: `UInt64`); single-row upserts set such a column from its own parameter, batch upserts with one run per row (both gateways; `TiDbBit64UpsertTests`); live TiDB type matrix 40/40 (was 39), MySQL 49/49; `docs/batch-operations.md`. Upstream report still to file |
| DEC-013 | **SQL Server hydration with `SequentialAccess`** (REL-007, measured live 2026-10-04). Against Dapper's async read, pengdows hydration is +4%/+14%/+11% at 100/1,000/5,000 rows. The whole difference is SqlClient's: `ReadAsync` without `CommandBehavior.SequentialAccess` allocates ~100 B of `byte[]` per row (raw SqlClient, no pengdows code); Dapper passes `SequentialAccess`. pengdows' own hydration allocates nothing per row beyond the entity | (a) 2.0.6: gateway hydration (`LoadListAsync`/`LoadSingleAsync`/`LoadStreamAsync`, which read each column once in ordinal order) executes with `SequentialAccess` where the dialect asks for it (SQL Server), keeping `Default` for readers handed to callers; the mapping-failure path names the column from the plan instead of re-reading, and the learned GetValue→GetBytes fallbacks are checked live under sequential reads. (b) Same, in 3.0 only. (c) Leave it, documented | **Proposed: (a),** gated on the SQL Server type matrix and hydration tests passing live with it; internal change, no API. If any fallback can't work sequentially, fall back to (b) | **Decided** (maintainer rule 2026-10-04: semver-compatible on 2.x, then most correct, then most performant): (a), `SequentialAccess` for gateway hydration where the dialect asks for it, readers handed to callers keep `Default`; correctness first, so any path that can't read sequentially keeps `Default`. **Done** 2026-10-04: `SqlDialect.HydratesWithSequentialAccess` (SQL Server); `LoadListAsync`/`LoadSingleAsync`/`LoadStreamAsync` open their reader through `SqlContainer.ExecuteReaderForHydrationAsync`; the compiled mapper tags a conversion failure with the ordinal it was reading (`ColumnReadException`), so `DataMappingException` still names the column without re-reading the row; fakeDb enforces SequentialAccess as SqlClient does (`EnforceSequentialAccess`). `SequentialHydrationTests`; live SQL Server suite 351/0, type matrix 34/34; hydration now 4-9% faster than Dapper's async read with about half the allocation (results/sqlserver-hydration-hotpath-run-2026-10-04.md) |
| DEC-014 | **`CreateAsync`'s pinned connection** (PERF-016). After the cached returning template (2026-10-04), most of `CreateAsync`'s remaining cost over `BuildCreate` + execute on SQLite is inherent (reading the RETURNING row ~3.5 µs, preparing the longer statement ~2.5 µs). The pengdows-side remainder is the `PinnedConnectionLease` taken for every create so the rare fallback id query (when RETURNING yields no id) runs on the same connection (CORE-016) | (a) Redesign: keep the connection only when the fallback is actually needed (e.g. the execution returns the lease to the caller instead of releasing it). (b) Leave it: correctness of the fallback first, cost is a few µs | **Proposed: (b)** for 2.0.6; reconsider in 3.0 if profiles show it matters | **Decided** (maintainer rule 2026-10-04: semver-compatible on 2.x, then most correct, then most performant): (a), drop the pinned connection where it can be done without losing the same-connection fallback; measure first. **Done** 2026-10-04: see PERF-016 |
| DEC-015 | **Release 2.0.6** (REL-008): final gate (unit suite on net8 and net10, API baseline, package validation against 2.0.5), tag, publish. Decisions DEC-008..014 may change what ships | Release after DEC-008..014 are decided, or release now with them deferred (each has a no-change option) | Every open 2.0.6 item that needs no decision is closed (2026-10-04); 2.0.6 is pushed to origin | **Decided** (maintainer rule 2026-10-04: semver-compatible on 2.x, then most correct, then most performant): release once DEC-008..014 are implemented. **Open** |

DuckDB.NET 1.5.6 (released 2026-09-29) has the fix; validated 2026-09-29: the 1.5.6 package's
`Close()` disposes the result enumerator before `CloseConnection()`; our upstream regression test
(merged as Giorgi/DuckDB.NET#357, plus the deterministic StateChange test 2e3d164) passes 5/5 at the
1.5.6 release commit e28f086 and fails 3/3 with the old order put back. pengdows.crud.Tests now references
1.5.6.1, where `ProviderHasCloseConnectionBug` is false and readers use `CloseConnection` again: full
DuckDB integration suite 206/206 and the concurrent read/write tests 10/10 runs on net8.0 and
net10.0; full testbed matrix 22 databases, 502 checks, 14 capability skips.

---

## Testbed skip audit (2026-09-25, branch 2.0.6)

**Rule:** a testbed skip is legitimate **only** when the database genuinely lacks the
capability being tested (e.g. no stored procedures, no savepoints). Anything else — a hardcoded
per-database list, a driver quirk the library could work around, a dialect flag that under-reports
what the engine can do, or "no test written for X" — is a gap to fix, not a skip.

Every skip must be gated on a real capability (an `ISqlDialect` / `IDataSourceInformation`
property or the isolation resolver), never on a `SupportedDatabase` switch in the testbed.

Baseline run (net8.0 and net10.0 identical): 19/19 databases, 378 checks passed, 0 failed,
**56 skipped**. After SKIP-001/002: **24 skipped**. After all items: **434 checks, 0 failed, 10 skipped** (net8.0 and net10.0), every one a capability skip. Skip output is now prefixed `[SKIP:<Product>]` so every skip is attributable. Work each item TDD-first (unit test red → fix → testbed re-run), then mark it
done here with the commit.

### Legitimate capability skips (keep)

| Skip | Databases | Why legitimate |
|---|---|---|
| `[StoredProc]` | SQLite, DuckDB, TiDB, Spanner | Engines have no stored procedures |
| `[Capabilities] Paging` | Sybase ASE | Engine has no row-skipping paging form (SKIP-012) |
| `[ParamBinding] Binary equality` | InterBase, SAP HANA, Informix | Engines cannot compare BLOB/BYTE values |
| `[RoundTrip] Trailing whitespace` | Sybase ASE, Informix | `PreservesTrailingWhitespace = false` (engine strips / provider trims; SKIP-006) |
| `[ExtendedTx] Savepoints` | Spanner, DuckDB | Engines have no savepoints (DuckDB verified live, SKIP-010) |

### Items to fix

| ID | Skip(s) | Databases | Problem | Planned fix | Status |
|---|---|---|---|---|---|
| SKIP-001 | `[ParamBinding] Guid binding`, `[RoundTrip] Guid` | MySQL (+Percona), MariaDB, TiDB, Db2, Sybase ASE, Spanner | Gated on a hardcoded `SupportsGuidBinding(product)` list; the library owns GUID storage, so not a capability. | Removed the list; every database now runs both checks with a real column type (`GetGuidType`). Sybase ASE: the testbed first used `CHAR(36)`, where AdoNetCore.AseClient writes a `DbType.Guid` as 16 raw bytes-as-characters; switching the dialect to `GuidStorageFormat.String` was then found (live, against 2.0.5 behavior) to **break `BINARY(16)`/`VARBINARY(16)` columns that 2.0.5 handled correctly**, so it was reverted: Sybase stays pass-through and the testbed uses `BINARY(16)`. | **Done** (live: all databases pass) |
| SKIP-002 | `[ParamBinding] DateTimeOffset binding`, `[RoundTrip] DateTimeOffset` | MySQL (+Percona), MariaDB, TiDB, Db2, Sybase ASE, Spanner, SQLite, Firebird | Gated on a hardcoded `SupportsDateTimeOffsetBinding(product)` list. | Removed the list; every database now runs both checks (`GetDateTimeOffsetType`, UTC-instant storage where the engine has no offset type). Exposed a real bug: `SybaseAseDialect` passed `DateTimeOffset` straight to AseClient, which rejects it → now coerced to a UTC `DateTime` like Db2/Firebird/InterBase (unit-tested). | **Done** (live: all databases pass) |
| SKIP-003 | `[StoredProc]` | Informix | Dialect reported `ProcWrappingStyle.None`. | New `ProcWrappingStyle.Informix` (`InformixProcWrappingStrategy`): `EXECUTE PROCEDURE name(args)`, parentheses always, reads and writes alike. Informix documents `EXECUTE PROCEDURE`/`EXECUTE FUNCTION` as the stand-alone statements and `CALL` as SPL-only; a first pass used the existing `Call` style because 15.0 happens to accept a top-level `CALL`, and was corrected to the documented form. Verified live (15.0.1.0.3): `EXECUTE PROCEDURE` runs procedures with and without `RETURNING` and `CREATE FUNCTION` routines; `EXECUTE FUNCTION` cannot run a no-return procedure; `SELECT * FROM name(args)` and a parenthesis-less `EXECUTE PROCEDURE name` are syntax errors. The testbed creates and calls an Informix SPL procedure (read and write, one positional arg). | **Done** (live) |
| SKIP-004 | `[Capabilities] Upsert` | Informix | `SupportsMerge => false`. | Verified live: `MERGE INTO t USING (SELECT CAST(? AS type) AS c, ... FROM sysmaster:sysdual) s ON ... ` works; the `USING (VALUES ...)` shape and untyped `? AS c` are syntax errors. Added `RenderMergeSource` + a live-verified `DbType`→cast map (`GetMergeSourceCastType`; unverified types throw), `UpsertIncomingColumn`. Informix MERGE has no conditional matched clause (`WHEN MATCHED AND`/`UPDATE ... WHERE` both fail), so upsert of a `[Version]` entity now throws `NotSupportedException` in both gateways (new internal `SupportsMergeMatchedCondition`). | **Done** (live) |
| SKIP-005 | `[Capabilities] Paging` | Informix | Dialect claimed no paging. | Verified live: `SELECT SKIP n FIRST m` (and `FIRST m`, ahead of `DISTINCT`) works; OFFSET/FETCH and `LIMIT m OFFSET n` fail. `AppendPaging` override inserts SKIP/FIRST after the leading SELECT. New internal `IInternalSqlDialect.SupportsPaging` (default `SupportsOffsetFetch \|\| SupportsLimitOffset`, binary compatible) gates the testbed check. | **Done** (live) |
| SKIP-006 | `[ParamBinding] Type matrix`, `[RoundTrip] Fidelity` | Informix | Skipped wholesale, blamed on TEXT/BYTE binding. | Verified live: the testbed's binary column fell through to `BLOB` (smart LOB: rejects a plain binary parameter and needs an sbspace); a `BYTE` column binds `DbType.Binary` and round-trips byte-for-byte. Both checks now run. They exposed a real library bug: Informix.Net.Core has no `DbType.DateTimeOffset` mapping, so `InformixDialect` now coerces to a UTC `DateTime` (unit-tested). Remaining genuine limits, now narrow capability skips: `BYTE` values cannot be compared (`WHERE b = ?`: "Blobs are not allowed in this expression"), and trailing blanks don't round-trip (new internal `IInternalSqlDialect.PreservesTrailingWhitespace`: false for Informix, whose .NET provider trims them on read with no option to stop, per IBM APAR IC63704; and for Sybase ASE, whose engine strips them on storage. Sybase used to be exempted silently by a product check). | **Done** (live) |
| SKIP-007 | `[Quoting] 'user' column` | Informix | Hardcoded product skip. | Verified live: unqualified `"user"` resolves to the USER special register, but alias-qualified `"q"."user"` resolves to the column. The check now uses the qualified form on every database; no skip. | **Done** (live) |
| SKIP-008 | ~~`[ExtendedTx] Savepoints`~~ | ~~Sybase ASE~~ | Misattributed in the first pass: `SybaseAseDialect` already has `SupportsSavepoints => true`, and Sybase runs the savepoint checks. The savepoint skips are DuckDB (SKIP-010), Spanner (legitimate) and Informix (SKIP-013). | — | **Void** |
| SKIP-009 | `[ParamBinding] Duplicate param` | Informix (not Sybase; misattributed in the first pass) | The check used `MakeParameterName()` twice, which is a bare `?` on positional providers, so it could only work where the driver resolves repeated names. | The library already supports a repeated logical parameter portably via the `{P}name` token (one marker + one bound copy per use on positional providers, deduplicated names on Oracle). The check now uses `{P}name` with a row reachable only through the second use, and runs on every database; Oracle's override (which used two different names and recorded no check) was removed. Pinned by a unit test; documented in `docs/parameter-naming-convention.md`, CLAUDE.md, llms-full.txt and all three skill trees. | **Done** (live: 19/19) |
| SKIP-010 | `[ExtendedTx] Savepoints` | DuckDB | The dialect comment gave a driver-reliability reason. | Verified live on DuckDB 1.3.2 and 1.5.5: `SAVEPOINT`/`ROLLBACK TO SAVEPOINT`/`RELEASE SAVEPOINT` are parser errors, so the engine lacks the capability. Comment corrected. | **Legitimate** |
| SKIP-011 | `[InvalidTxType]` | MySQL, MariaDB, SQL Server, Sybase ASE, Informix, Db2, Spanner | Gated on a hardcoded `_context.Product switch` of known-unsupported levels. | Replaced with `GetSupportedIsolationLevels()`: every unsupported standard level is now checked against the documented fail-up contract (weakest supported level at least as strong, else rejected). Skips only if the engine supports every level. | **Done** (live: 0 `[InvalidTxType]` skips; 406 checks, 16 skipped) |
| SKIP-012 | `[Capabilities] Paging` | Sybase ASE | Dialect reports no paging. | Verified live on ASE 16.0 SP02: `LIMIT/OFFSET`, `OFFSET ... FETCH`, `ROWS LIMIT` and `ROW_NUMBER() OVER` are all syntax errors; only `TOP n` exists, which cannot skip rows. | **Legitimate** |
| SKIP-013 | `[ExtendedTx] Savepoints` | Informix | Inherited `SupportsSavepoints => false`. | Verified live: base `SAVEPOINT`/`ROLLBACK TO SAVEPOINT`/`RELEASE SAVEPOINT` SQL works with quoted names. `SupportsSavepoints => true`. | **Done** (live) |
| SKIP-014 | (found while fixing SKIP-002) | Firebird 4+ | A `DateTimeOffset` could not be written to a `TIMESTAMP WITH TIME ZONE` column, and such columns read back as `FbZonedDateTime`, which the mapper could not convert. 3.0 only documents this as a driver constraint. | Verified live (Firebird 5.0.4, FirebirdClient 10.3.3): the driver rejects `DbType.DateTimeOffset`, but an `FbZonedDateTime(utcInstant, "UTC")` sent with `DbType.Object` is encoded against the server-described column type, so a zoned column stores the instant and a plain `TIMESTAMP` column stores the UTC wall time (byte-for-byte the previous behavior, under any session time zone). `FirebirdDialect` now sends that on Firebird 4+ (reflection via `FirebirdZonedDateTimeInterop`; falls back to the UTC-`DateTime` coercion on Firebird 3, before detection, or without the driver type). Re-created parameters stay zoned (the driver reports them as `Binary`; that broke cached-template cloning, found live). `TypeCoercionHelper` maps `FbZonedDateTime` reads to `DateTimeOffset`/UTC `DateTime`. The testbed covers both column types through a gateway. | **Done** (live) |
| SKIP-015 | (found while fixing SKIP-007) | Informix | Unqualified register-named columns in generated SQL (`user`, `today`, `current`, `sitename`, ...) resolved to the special register: `DELETE FROM "t" WHERE "user" = ?` deleted **every row** when the value equalled the session user name (verified live), and unaliased retrieves returned the register value. | New internal `QualifiesColumnReferences` (Informix only): the gateways table-qualify every column reference inside an expression (UPDATE/DELETE predicates, the version-increment right-hand side, unaliased SELECT lists and WHERE clauses, count helpers). SQL for every other database is unchanged. Pinned by `InformixSpecialRegisterColumnTests` (14 of 17 go red with the capability off) and a live testbed check on every database. | **Done** (live) |
| SKIP-016 | `[Spanner.GeneratedAlwaysIdentity]` | Spanner | Skipped because Spanner has no `GENERATED ALWAYS` (so no `OVERRIDING SYSTEM VALUE` path). | The caller-facing behavior (upsert with a client-supplied id into an identity column, then update by upsert) is now tested against Spanner's `GENERATED BY DEFAULT` identity instead. | **Done** (live) |
| INT-SKIP-001 | `ConcurrencyTests.ConcurrentReadsAndWrites_Consistent` (silent `return`) | DuckDB | "turnstile contention with serialized writes causes reader timeout": a pengdows behavior, not a missing capability. | Remove the skip, reproduce, fix in the library. | **Done**: passes with the skip removed; there was nothing behind it |
| INT-SKIP-002 | `ConcurrencyTests` bulk read/write (silent `return`) | DuckDB | "WAL replay instability": not a capability. | **Done**: real, and a DuckDB.NET bug. `DuckDBDataReader.Close()` with `CommandBehavior.CloseConnection` closed the connection (and so the database, when it was the file's last connection) before releasing the reader's native objects, corrupting the database under concurrent reads and writes. Fixed upstream (f94d52b) and released in DuckDB.NET 1.5.6, validated 2026-09-29 (see "Decisions pending" note); our regression tests were merged upstream (Giorgi/DuckDB.NET#357, c696e3a, plus the cherry-picked deterministic test 2e3d164). With DuckDB.NET 1.5.5 or older, pengdows no longer asks DuckDB for `CloseConnection` (`docs/bug-backlog-2.0.6.md` at `695f9f61`); re-verify when the next DuckDB.NET release ships. The test also used two extra contexts on the same file, which is unsupported (one `DatabaseContext` per connection string); it now uses the one context |
| INT-SKIP-003 | `ConcurrencyTests` concurrent writes (silent `return`) | SQLite | "limited concurrent write support", but SingleWriter exists to make exactly this work. | Remove the skip, reproduce, fix. | **Done**: passes with the skip removed |
| INT-SKIP-004 | `BatchOperationTests.LargeTransaction_5000Operations_Commits` (silent `return`) | SQLite | "might have transaction size limits": SQLite has none; never verified. | Remove the skip. | **Done**: passes with the skip removed |
| INT-SKIP-005 | `DiagnosticsTests`, `CompositeKeyTests`, `ConstraintViolationTests` setup (silent `return`) | Snowflake | Keyed on `provider == Snowflake` although the `EnforcesConstraints` capability exists. | Key on the capability flag. | **Done**: all three key on `Dialect.EnforcesConstraints` |
| INT-SKIP-006 | `InsertReturningTests` | MySQL, TiDB, Snowflake, ... | Hardcoded RETURNING/non-RETURNING provider lists, which also silently excluded every database in neither list (MariaDB, CockroachDB, DuckDB). | Key on a dialect capability. | **Done**: both tests key on `Dialect.SupportsInsertReturning` and every enabled database runs them (MariaDB and CockroachDB table DDL added; DuckDB's DDL used an identity column DuckDB doesn't support and never ran; it now uses a sequence). The expectation test lists every database explicitly. The stale duplicate `DatabaseSpecific/InsertReturningTests.cs` was removed |
| INT-SKIP-007 | `DbModeTests` isolation test (silent `return`) | SQLite, DuckDB, FlatFile, SQL Server without RCSI | Keyed on database type. | Key on a capability (concurrent write transactions / RCSI), or run what can be run. | **Done**: the first transaction only reads, so it is now a read transaction; single-writer engines run the test (it passes on SQLite, DuckDB, FlatFile), and SQL Server without RCSI is covered by the test's existing blocked-read path |
| INT-SKIP-009 | Tests opening a second `DatabaseContext` on a file-based database's own file (`MergeConflictTests` on every provider, `EmbeddedQuoteIdentifierIntegrationTests` and `WrappedTableNameMultiTenantIntegrationTests` on SQLite) | SQLite, DuckDB, FlatFile, Access | One `DatabaseContext` per connection string is required, especially for file-based databases. | Give any second context its own randomly named file. | **Done**: the SQLite tests use `IsolatedSqliteDatabase` (own random file, deleted on dispose); `MergeConflictTests` needs the same data, so it uses the one context (the conflict is detected by the version column in SQL) |
| INT-SKIP-010 | `DbModeTests` transaction connection-count assertion | Snowflake | Skipped with `provider == Snowflake` ("opens connections lazily"). | Verify whether pengdows or the driver opens lazily and key on that, or assert it. | **Done** (a866eca, 1fc965b): the driver, not pengdows. Snowflake.Data 4.8.0 never raises `StateChange`, so pengdows' counts stayed at zero; `TrackedConnection` now reports unreported opens/closes itself and the assertion runs on Snowflake. The all-database verification run then found Sybase ASE disposal throwing (AseClient refuses `StateChange` access after dispose), fixed in 1fc965b. Affected classes on every database, both TFMs: 100 passed, 0 skipped, 1 failed (INT-SKIP-016) |
| INT-SKIP-011 | `MySqlFamilyStringEscapingRoundTripTests` JSON half | TiDB | The JSON-column part is skipped with `provider != TiDb`. | Find what TiDB lacks and key on that, or run it. | **Done**: TiDB lacks nothing; exemption removed, passes live on both TFMs |
| INT-SKIP-012 | `TransactionTests.Transaction_IsolationProfile_StrictConsistency_Works` | TiDB, Snowflake, Access, FlatFile | Hardcoded list of databases that must refuse `StrictConsistency`. | Key on the capability. | **Done** (live, every database, net8.0 and net10.0): keys on `GetSupportedIsolationLevels()` lacking `Serializable` (the rule `IsolationResolver` applies) |
| INT-SKIP-013 | `RoundTripTests` DateTimeOffset assertion and input | MySQL, MariaDB, Firebird, Snowflake, Oracle, Sybase ASE, Informix, SQLite | Hardcoded provider list choosing exact vs 1 ms comparison; Firebird alone got a UTC input value. | One portable assertion. | **Done** (live, every database incl. Firebird with the -05:00 input, net8.0 and net10.0): every database must keep the instant to the millisecond (`DateTimeOffset` equality compares instants, so the "exact" branch never checked the offset); every database gets the -05:00 input. Firebird's zoned-value conversion (SKIP-014) should handle the non-UTC input; if not, fix `FirebirdDialect` |
| INT-SKIP-014 | `RoundTripTests`/`TypeHydrationTests` `NormalizeBinaryForProvider` | MySQL, MariaDB, TiDB | Rewrote backslash-escaped or one-byte-longer binary results back to the expected bytes, masking any binary corruption on the MySQL family. | Compare the bytes directly; fix the library if they differ. | **Done** (live, net8.0 and net10.0): with the normalization removed, MySQL, MariaDB and TiDB binary round-trips byte-for-byte; nothing was being masked any more (BP-115 fixed the escaping) |
| INT-SKIP-015 | `BatchOperationTests.BulkUpsert_MixedNewAndExisting_HandlesCorrectly` | none | Gated on a `SupportsUpsert(provider)` helper that always returned true. | Remove the dead gate. | **Done** (live, net8.0 and net10.0) |
| GEN-001 | `InsertReturningTests.CreateAsync_NonReturningProviders_InsertsSuccessfully` (the id assertion it never made) | Informix, Snowflake, FlatFile, SAP HANA (opt-in; confirmed live 2026-09-28, net8.0 and net10.0); InterBase (opt-in) fixed | The test said "ID may or may not be populated" and never checked it. Asserting it (2026-09-28): MySQL, MariaDB, TiDB, SingleStore and Sybase ASE populate the id; **Informix, Snowflake and FlatFile return `true` with `Id = 0`**. Their dialects fall back to `CorrelationToken`, which needs a `[CorrelationToken]` column; without one the gateway runs a plain INSERT and skips the id. Informix: the last serial is readable only on the same connection (`DBINFO`, CASE form verified live, recorded in `InformixDialect`); `INSERT; SELECT` in one command is rejected by Informix.Net.Core, and the driver exposes no serial value. SAP HANA is the same (`CURRENT_IDENTITY_VALUE()`, compound rejected; see `HanaDialect`). Snowflake and FlatFile have no last-id mechanism at all. InterBase (opt-in, first run 2026-09-28 via the new `INCLUDE_INTERBASE` fixture flag) had a different bug: its PrefetchSequence plan fetched the id but left the column out of the INSERT, so it failed with NOT NULL; fixed (see bug backlog), passes live. | **Fixed 2026-09-29 (2.0.6, uncommitted at time of writing):** Informix, SAP HANA and Access use `GeneratedKeyPlan.SessionScopedFunction`; the gateway pins one connection (`PinnedConnectionLease`) for the INSERT and the id query outside a transaction (see "GEN-001 design"). FlatFile uses `PrefetchSequence` (`VALUES (NEXT VALUE FOR "<table>_seq")`, pengdows.flatfile 0.2.1-preview.2). Live 2026-09-29, net10.0: the test passes on Informix and FlatFile. It also exposed two more bugs, now fixed: TYPE-012 (Informix BIGSERIAL read) and GEN-002 (sequence prefetch on a read-only connection). SAP HANA not run live (opt-in); Access untestable here (Windows only). Snowflake: DEC-007 | **Done** except Snowflake (DEC-007) |
| INT-SKIP-016 | `InsertReturningTests.VerifyDialect_SupportsInsertReturning_MatchesExpectation` | MariaDB | The expectation list (INT-SKIP-006) put MariaDB under RETURNING, but `MariaDbDialect.SupportsInsertReturning` was hardcoded false (the id came from the INSERT's own reply). MariaDB has had `INSERT ... RETURNING` since 10.5. | Make it a version capability like the dialect's other gates (`IsAtLeast(10, 5)`), with the generated-key plan following it (RETURNING from 10.5, the INSERT reply before), as SQLite does for 3.35. | **Done** (live MariaDB, net8.0+net10.0): `SupportsInsertReturning => IsInitialized && IsAtLeast(10, 5)`, key plan Returning from 10.5 else ReaderInsertedId. That exposed a second cause: the base `RenderInsertReturningClause` picked the clause from a database list and returned nothing for any dialect not on it; it now follows `SupportsInsertReturning` (SQL Server's OUTPUT INSERTED moved into `SqlServerDialect`), so no other database's SQL changed |
| INT-SKIP-008 | Single-database tests (stored procedures per database, SQLite audit restore, Snowflake AUTOINCREMENT) | all others | Silent `return` for every other database inflates the pass count. | Declare the database through `GetSupportedProviders` instead. | **Done**: new `RunTestAgainstProvidersAsync(providers, ...)` (runs the listed available databases, skips only when configuration excluded all of them, fails when a listed enabled one is unavailable; unit-tested). The SQL Server return-value test's hidden all-database check (non-Exec styles must refuse `captureReturn`) is now its own test |
| HARN-001 | Integration harness | all | `DatabaseTestBase` turned an enabled provider that failed to start into skipped tests (all failed) or silently dropped it (some failed), so a broken SQL Server could still report a green run. `CommandTimeoutTests`/`SerializationConflictTests` did the same for their standalone containers. | Enabled-provider failures now fail the test (`EnsureProvidersInitialized`, unit-tested); only configuration exclusions skip. This exposed that SQL Server had been silently dropped from full runs. | **Done** |
| HARN-002 | Integration harness | SQL Server | SQL Server could not start within its wait under full-suite load, because six test classes that start their own containers (including `IntegrationMatrixTests`, the whole testbed matrix) had no `[Collection]` and ran in parallel with the fixture's startup. | They now share `StandaloneContainerCollection` (`DisableParallelization = true`), which runs alone after the parallel collections. SQL Server's startup wait was also raised to 180s in the testbed and in `CommandTimeoutTests`. | **Done** |
| HARN-003 | testbed | Sybase ASE | Intermittent "The model database is unavailable" at setup: ASE rebuilds tempdb from model on boot, and `CREATE DATABASE` could race it right after the SIGSEGV-workaround restart. | `CREATE DATABASE` is retried while model is busy (120s deadline). | **Done** |
| HARN-004 | CI coverage | all | 2.0.6's `deploy.yml` never runs `pengdows.crud.IntegrationTests`: the unit step filters it out and the integration step runs only the testbed. So integration tests (including the ported Firebird Embedded and live-provider tests) only run locally via `run-integration-tests.sh`. | Decide whether CI should run the integration project (about 11 minutes, Docker) and, if so, add the `scripts/install-firebird-embedded.sh` step before it (3.0 has that step). | **Done** (maintainer: both TFMs): CI's integration step runs `./run-integration-tests.sh` (Firebird Embedded provisioning, pengdows.crud.IntegrationTests on net8.0+net10.0, then the testbed on both) |
| HARN-005 | Integration fixture coverage | Db2, Informix, SybaseASE, Spanner, SingleStore | `IntegrationTestFixture.BaseProviders` never starts these, so every `pengdows.crud.IntegrationTests` class excludes them by configuration, although `ParallelTestOrchestrator.CreateContainerAsync` already starts Db2/Informix/SybaseASE/Spanner always-on for the testbed. Only capability skips are legitimate. | Add them to `BaseProviders`, give each test class's setup DDL for them, fix what fails in the library. SingleStore first needs a 2.0.6 testbed container (3.0 has one). | **Done** (bf71d09..49d2d77): Db2, Informix, SybaseASE, Spanner and SingleStore (new always-on testbed container) run in the integration fixture; every skip keys on a dialect capability flag. Found and fixed 11 library bugs: Sybase 547 FK classification, Sybase ANSI NULL comparisons, Sybase MERGE stale-version upsert (new MergeUpsertReportsSkippedVersionRow flag), Sybase NULL bool stored as 0, Min Pool Size above Max before detection, Db2 reader/writer pools merged after credential-keyword renames, positional-dialect RetrieveAsync with 2 ids, Informix constraint classification by native error code, NULL parameters keeping the unconverted type, provider errors during row reads not translated, Informix int.MinValue binding. CI/local run needs LD_LIBRARY_PATH, INFORMIXDIR, INFORMIXSQLHOSTS for Informix (run-integration-tests.sh sets them). The SybaseASE test context caps each pool at 5, as Informix's does: ASE Developer Edition hard-limits "number of user connections" to 25, and AseClient reports the refused login as "Pool timed out trying to reserve a connection" (its connection factory turns any non-ASE login failure into OperationCanceledException) |

## Database variants: when a variant gets its own `SupportedDatabase` value (2026-09-26)

**Rule (maintainer decision):** a database variant gets its own `SupportedDatabase` value and dialect
when it has **different real features** — SQL generation, capabilities, or behavior pengdows.crud must
handle. Being detectable separately is only the means of telling variants apart; if the features don't
differ, the detection difference is irrelevant. Variants that differ only in lifecycle/topology (SQL
Server LocalDB, Firebird embedded) stay a detected topology flag under their parent.

Why this came up: the Aurora values carry identity only (detection returns them, then `SqlDialectFactory`
builds a plain `MySqlDialect`/`PostgreSqlDialect` tagged with the Aurora value), and that cost a real bug
(a `DatabaseType` switch without an `AuroraPostgreSql` arm dropped RETURNING — see the comment in
`PostgreSqlDialect`). Db2's LUW / z/OS / i variants are the opposite case: separate IBM products with
real differences (LUW's implicit-activation lifecycle was confirmed live).

| ID | Item | Release | Status |
|---|---|---|---|
| VAR-001 | Document `AuroraMySql`/`AuroraPostgreSql` as detection labels that behave exactly like `MySql`/`PostgreSql` (enum XML docs, `docs/supported-databases.md`). They are in 2.0.5's public enum, so they stay in 2.x | 2.0.6 | **Done** 2026-09-30 (DEC-004): documented (enum XML docs, `docs/supported-databases.md`), and the claim made true first: isolation levels, advanced-type mappings, read coercion and `HasSessionScopedLastIdFunction` were keyed on `MySql`/`PostgreSql` only; now `SqlDialect.TypeMappingProvider` and Aurora isolation arms (`AuroraBehavesAsItsEngineTests`) |
| VAR-002 | Fold Aurora into `MySql`/`PostgreSql`: keep "is Aurora" as internal detection information, replace any product-equality switches with capability checks, and add a migration note for code that checks `Product == AuroraMySql` or uses family masks such as `MySql \| AuroraMySql` | 3.0 | Open |
| VAR-003 | **Decision (maintainer, 2026-09-26): Db2 for z/OS and Db2 for i get their own `SupportedDatabase` values and dialects** — separate IBM products with real differences beyond the common SQL subset (e.g. z/OS catalogs/versioning/function levels; IBM i system naming, journaling-dependent commitment control, QSYS2 catalogs, release+PTF versioning — to be confirmed by testing). `SupportedDatabase.Db2` keeps meaning LUW, matching IBM's own naming ("IBM Db2" for LUW vs "Db2 for z/OS" / "Db2 for i"). Add the values (e.g. `Db2ForZOS`, `Db2ForI`) only when each can be built and tested against a real server: first capture what IBM's .NET driver reports for each (on LUW: `ServerType`/`DataSourceProductName` = `DB2/<platform>`; PRDID not exposed; `GET DIAGNOSTICS … DB2_PRODUCT_ID` is z/OS-only syntax) and replay it in fakeDb. Until then only Db2 LUW is supported (maintainer decision, 2026-09-26 — transactions differ between the products); a Db2 server not recognized as LUW logs a warning and Best selects PreventDatabaseUnload only on a positively detected LUW server. When the values arrive, those users' `context.Product` changes from `Db2` (acceptable: they are documented as unsupported until then) | Future | **Deferred indefinitely** (maintainer, 2026-10-01): not scheduled; needs a z/OS / IBM i connection |

## 3.0 → 2.0.6 backport audit (2026-09-25, branch 2.0.6)

**Question audited:** does 2.0.6 contain every non-breaking change from `3.0`, and does it enforce
(rather than remove) everything 3.0 removed as "should never have been public"? **Answer: no, not
yet.** This section is the work list.

**Method:** `origin/3.0` (f6f56bf) vs `2.0.6` (8adcf3e), forked at 2.0.5 (c883579). 396 commits are
3.0-only; 196 of them touch shipped code (`pengdows.crud`, `.abstractions`, `.fakeDb`, analyzers).
Each of the 196 was classified against the actual 2.0.6 code (not commit messages): about 85 are
already present (cherry-picked or hand-ported), about 45 have no 2.0.6 effect (docs, dead code,
RetryContext internals, reverted work), about 20 are inherently 3.0-only (breaking), and the rest are
listed below. The public-API diff was also computed with ApiCompat in both directions.

**Rules for every item:**
- 2.0.6 must stay binary compatible with 2.0.5. Package validation enforces this on `dotnet pack`.
  A new interface member needs a default implementation; no public signature may change or disappear.
- TDD: re-verify the claim with a red test before fixing. The classifications came from triage and
  are evidence, not proof.
- Port the matching 3.0 integration/testbed test together with each fix.
- Before changing any stored/wire format, probe the previous release's behavior live for every
  natural column type (see the Sybase Guid lesson: a format change broke `BINARY(16)` users and was
  reverted).
- RetryContext (4a0d8ec and follow-ups) is **out of scope** for 2.0.x (maintainer decision).

### Enforcement (things 3.0 removed or locked down)

| ID | Item | 3.0 commit | Plan | Status |
|---|---|---|---|---|
| BP-E01 | `pengdows.crud.tenant.ITenantConfiguration`: empty public marker, nothing implements or consumes it | b96ea22 (made internal) | Added to PGC028 (then PGC027) `BlockedTypes` + `[Obsolete(false)]` (analyzer test `TenantConfigurationMarker_IsReported`) | **Done** |
| BP-E02 | `AuditCreationPolicy` setter on `ITableGateway`/`IPrimaryKeyTableGateway`/`BaseTableGateway`: mutable shared state on a singleton gateway | 6f01a9a (`init`) | Now `set`, not `init` (set-once by documentation in `ITableGateway.cs:36-43`; the accessor is `set` in `BaseTableGateway.Core.cs:134-138`); `init` is 3.0-only. New in 2.0.6, so no 2.0.5 impact (package validation clean) | **Partly done**: set-once by documentation, not enforced; the setter is still mutable |
| BP-E03 | `IDatabaseContextConfiguration.SessionInitializationFailureMode` is non-nullable on 2.0.6, nullable on 3.0 | ba8268f (CORE-039) | Now `SessionInitializationFailureMode?`, default `null`, matching 3.0's type. On 2.0.x `null` still means BestEffort for **every** context (2.0.5 behavior); 3.0's FailClosed-for-read-only default stays 3.0-only (behavior change). Tests pin both | **Done** |
| — | `TransactionModeNotSupportedException` | f045677 (removed) | **Keep.** Still thrown on 2.0.6 (`IsolationResolver.cs:85,141,158`), so blocking it would be wrong | Decided |
| — | DataSource, SqlStandardLevel family, EphemeralSecureString, ConnectionLocalState, ILockerAsync, TypeCoercionOptions, EnumStorage, inert attributes, ReadWriteMode/ProcWrappingStyle setters | various | Already `[Obsolete]` + PGC028 (then PGC027) on 2.0.6 | Done |

### Tier 1: bug fixes, no public-API change (low risk)

| ID | Bug on 2.0.6 | 3.0 commit | Status |
|---|---|---|---|
| BP-101 | **Security:** `DbProviderLoader` symlink escape: assemblies can be loaded from outside the provider directory (`DbProviderLoader.cs:206-222`) | 4399d3a | **Done** (e253343): real-symlink red test |
| BP-102 | Reader plan cache keyed by a bare 64-bit hash, so a collision reuses the wrong mapper (`BaseTableGateway.Core.cs:111`, `DataReaderMapper.cs:142`) | 4399d3a, 350e437 (RecordsetShape key) | **Done** (16f4ebc): internal `RecordsetShape` key; red via a real in-process hash collision |
| BP-103 | `TrackedConnection` dispose retries with an unbounded `WaitAsync()`, so Dispose can hang forever (`TrackedConnection.cs:559`) | bbb2ef8 | **Partly fixed** (bb24803): the sync-path waits are bounded, but one unbounded `_semaphoreSlim!.WaitAsync()` remains in `DisposeSharedConnectionAfterLockAsync` (`wrappers/TrackedConnection.cs:597`) |
| BP-104 | `PoolGovernor.TryAcquire/TryAcquireAsync` leak turnstile interest on a pre-cancelled token (no try/catch, `PoolGovernor.cs:410-470`) | 5e6b244 | **Done** (c2142c6) |
| BP-105 | `TenantContextRegistry`: `Invalidate` racing `Dispose` can double-dispose and double-fire `ContextRemoved` (no `TryClaimDisposal`) | bbb2ef8 | **Done** (93df999): `ContextRemoved` fired twice before the fix |
| BP-106 | `TransactionException` drops the inner exception's `IsTransient` at commit/rollback (`TransactionContext.cs:858/909`), so a commit deadlock looks non-transient | 923a02b (IsTransient part only; `Phase` would need a new ctor overload) | **Done** (2454128) |
| BP-107 | `CommitAsync`/`RollbackAsync` call the sync `_transaction.Commit()/Rollback()`, ignoring the token and provider async (`TransactionContext.cs:624-647`) | 317d303 (TransactionContext part) | **Done** (e725e0c) |
| BP-108 | `ParseVersion` mis-parses 5-part versions: Oracle "23.26.2.0.0 … 26ai" becomes major 26, breaking version gates (`SqlDialect.cs:2381-2393`) | 5d80b5c | **Done** (4d2db38): on 2.0.6 the parse returned null, not 26; truncates to 4 parts |
| BP-109 | SingleConnection + `FailClosed`: a session-settings failure during construction leaks the PersistentConnection (`Initialization.cs:409`) | 91225cd | **Done** (870c59f) |
| BP-110 | `TrackedReader.Close()` doesn't release the lease; reader dispose stops at the first failure; `CreateSqlContainer` after Dispose isn't guarded; data sources are disposed even when a governor fails to drain | c5083b0 | **Done** (ee0f710): 4 sub-bugs, each red first. 2.0.6 has no unique-connection-string registry, so (d) covers data sources only |
| BP-111 | PostgreSQL HStore round-trip broken on Npgsql 9 (writes a string with `Hstore` type; reads only strings) (`ProviderParameterFactory.cs:142`) | 11c3c6c | **Done** (live PG red→green) |
| BP-112 | PostgreSQL MacAddr8: always sent as `MacAddr`, so 8-byte EUI-64 values fail | 1187d9d + rest of cb8a514 | **Done** (live PG): every PG MacAddress write failed on 2.0.5/2.0.6, so no format to preserve |
| BP-113 | Firebird DDL resets only the writer pool; reader connections can see stale metadata (`SqlContainer.cs:1168`) | 7e87fad | **Done**: unit red; the live DDL failure did not reproduce on 2.0.6 |
| BP-114 | SingleStore: SAVEPOINT rollback is a silent no-op (data meant to be discarded survives); FK/UNIQUE/CHECK DDL rejected; PREPARE mis-parses (missing `MySqlDialect` SingleStore overrides) | f92350b | **Done** (no SingleStore container on 2.0.6) |
| BP-115 | TiDB `NO_BACKSLASH_ESCAPES` in session settings corrupts strings/JSON with MySql.Data | 81eef2b | **Done** (live): also MySQL/AuroraMySql/MariaDB/SingleStore on MySql.Data (3.0 has the MySQL half of this bug, hidden by its MySqlConnector test container). 2.0.5 had identical flags, so this is a fix, not a format change |
| BP-116 | YugabyteDB/CockroachDB inherit PostgreSQL's `ANY(@array)` set-valued parameters (`SupportsSetValuedParameters` should be false); PG set-valued parameters should use a typed Npgsql array | 81eef2b | **Done** (live): single-id RetrieveAsync failed on PG/CRDB/YB. `SupportsSetValuedParameters=false` for CRDB/YB not ported: multi-id `= ANY` passed live |
| BP-117 | Batch upsert never emits `OVERRIDING SYSTEM VALUE`; YugabyteDB never gets it (product switch, `Upsert.cs:232`); PG<10 gate missing | c58cb96, a7ae9ef | **Done** (live PG/YB/CRDB) |
| BP-118 | CockroachDB: `MergeStartupOptions` overwrites a caller's explicit `lock_timeout` (`PostgreSqlDialect.cs:533`) | c58cb96 | **Done** (live, writer); reader half fixed separately (d35c929) |
| BP-119 | MySQL error 1295 ("not supported in prepared statement protocol") doesn't trigger the disable-prepare fallback; CockroachDB inherits PG proc wrapping (should be None); TiDB VALUES() upsert override missing (defensive) | 3eb997c | **Done** (1295 fallback unit-only; TiDB VALUES() live). CRDB proc wrapping=None **not** ported: CREATE PROCEDURE/CALL work live on CRDB v25.1 |
| BP-120 | Provider factory can't be found by its ADO.NET invariant name (`DbProviderLoader.cs:63` registers only the section key) | 335c5d0 | **Done** (d683dac) |
| BP-121 | FlatFile uses the resolver's default isolation mapping (no ReadUncommitted; SafeNonBlockingReads→ReadCommitted instead of RepeatableRead) | 15feeb2 | **Done**: verified against ~/prj/pengdows/pengdows.flatfile (0.2.1-preview.1). Levels RU/RC/RR; SafeNonBlockingReads→RR, StrictConsistency throws (no Serializable), FastWithRisks→RU. Live FlatFile testbed 22 checks (1 capability skip: stored procs) on both TFMs |
| BP-122 | Metrics: percentiles sort up to 2048 doubles on every operation when a `MetricsUpdated` subscriber (the OTel observer) is attached (no memoization) | d0bc060 | **Done** (1a9efc1): recompute every 32nd call |
| BP-123 | Explicit `ReadOnlyConnectionString` equal to `ConnectionString` disables SingleWriter turnstile sharing | d5b24e3 | **Done** (e1c41fa) |
| BP-124 | UNSURE, needs a red test first: type-coercion dispatch still gated on `AdvancedTypes.IsMappedType` (`SqlDialect.cs:1387`); `NeedsCommonConversions` opt-in for DuckDB/Firebird/Oracle/Snowflake | ed71269, 81eef2b | **Done** (df02754, c3e01b9): targeted fixes (Stream/TextReader write binding, Oracle interval format/read, template-clone DbType fallback, DuckDB reader-owned BLOB streams on all 4 read paths). 3.0's full coercion-registry rewrite and the `NeedsCommonConversions` opt-ins were **not** ported: a probe showed no mis-conversion on 2.0.6. Live: Oracle interval + DuckDB portable round trips green |
| BP-125 | UNSURE: FlatFile named `:` parameters and capability flags; depends on which pengdows.flatfile version 2.0.6 targets | 9f0299e | **Done**: named `:` parameters, SingleWriter mode policy, savepoints, read-only transactions, OFFSET/FETCH paging, MERGE, namespaces and more, all verified against the provider source plus live probes. FlatFile added to the testbed and integration fixture via a conditional ProjectReference to the sibling repo |

### Found during the Tier 1 backport: bugs 3.0 still has

- **3.0 async dispose ignores a governor drain timeout.** `DatabaseContext.DisposeManagedAsync` ends with
  `await base.DisposeManagedAsync()`, which re-runs the sync `DisposeManaged()`. On that second pass the
  governors are null and report "drained", so data sources and unique-connection-string claims are
  released anyway. CORE-026 only holds for sync `Dispose()`. 2.0.6 fixes it with a sticky
  `_sharedResourceDisposalDeferred` flag (BP-110 (d), test `DisposeAsync_GovernorDrainTimesOut_DoesNotDisposeOwnedDataSources`).
- **MySQL + MySql.Data stores `"` as `\"`.** The session `sql_mode` includes `NO_BACKSLASH_ESCAPES`, but
  MySql.Data (no server-side prepare) backslash-escapes text-protocol parameters. 3.0 only removes the flag
  for TiDB, and its MySQL test container switched to MySqlConnector, which hides the bug. Fixed on 2.0.6 (b66871e);
  ported to 3.0-backports (bb9b2c2, local).
- **PostgreSQL-family read connections drop the caller's `Options`.** The read-only connection string
  appended a second `Options=` key, replacing e.g. `-c lock_timeout=120s` on every read connection.
  Red live on PG/CRDB/YB; fixed on 2.0.6 (d35c929) by merging into the existing Options and forcing
  `default_transaction_read_only=on`. Ported to 3.0-backports (7c4a85d, local).
- **FlatFile.** 3.0's `FlatFileDialect` declares Serializable (provider rejects it since d333c99) and maps
  FastWithRisks→RC (RU is supported); stores Guid as String although the provider has native Guid/UUID; says
  no user-defined types (CREATE TYPE works); lacks savepoints, read-only transactions, `SupportsLimitOffset=false`,
  FETCH FIRST natural-key lookup, namespaces, JSON_TABLE/SQL-JSON constructors. Its testbed hard-references the
  sibling flatfile repo, which CI doesn't check out.
- **Firebird Embedded Best-mode test** asserts Best → PreventDatabaseUnload while both branches' FirebirdDialect
  resolve Best → Standard by policy; 3.0's `SentinelPreventsUnload` probe measures the wrong thing (see BP-206).
- **DuckDB BLOB → `Stream` reads zeros.** 3.0 fixes the compiled mapper and coercions but not `DataReaderMapper`'s
  own setter path; 2.0.6 covers all four (c3e01b9).

### Found during Tier 2 and the new mode rules (2026-09-25)

| ID | Finding | Status |
|---|---|---|
| NEW-001 | Firebird `Best` → PreventDatabaseUnload; explicit `Standard` honored wherever `Best` picks PreventDatabaseUnload (LocalDB, Firebird); DuckDB honors explicit `Standard` (maintainer rules found testing 3.0; LocalDB/DuckDB from 3.0 b356af1) | **Done** (3156d2c); on 3.0 too (316d004b) |
| NEW-002 | Firebird DDL fails ("object TABLE ... is in use") under PreventDatabaseUnload: sentinel attachments, even freshly reopened ones, block DDL | **Done** on 2.0.6 (c5d1c3d): sentinels closed before the pool reset, kept closed during the DDL, reopened after. Reimplemented on 3.0 (91606cd2) |
| NEW-003 | Data sources created before BP-204's `MinPoolSize=2` was applied, so working connections never got the minimum | **Done** on 2.0.6 (c5d1c3d) and 3.0 (316d004b) |
| NEW-004 | Spanner inherited `SupportsOverridingSystemValue` from PostgreSQL after BP-117 (live: "Statements with OVERRIDING clauses are not supported"); fakeDb never answered the Spanner detection probe | **Done** (5f5cf51); 3.0 already had Spanner's `SupportsOverridingSystemValue => false` |
| NEW-005 | Npgsql type cache stale on the reader data source after CREATE EXTENSION/TYPE/DOMAIN | **Done** (7ef48b7): reload types on every owned data source. Ported to 3.0 (03a46035) |
| NEW-006 | Db2 "Value cannot be null." (ArgumentNullException from IBM's `DB2ConnPool.ReplaceConnStrPwd`) in the full testbed run, twice (net10 then net8) | **Resolved (harness)**: caused by the testbed's idle-unload probe calling `DB2Connection.ReleaseObjectPool()` right before the concurrency test. A standalone repro (no server) shows ReleaseObjectPool followed by concurrent ConnectionString assignment segfaults the IBM driver. The library never calls it; the Db2 probe no longer runs (reported "not measured") |
| NEW-007 | Db2 idle-unload probe rebuilt on a dedicated database (9c8c944): cold connection after deactivation ~1.13 s, with a PreventDatabaseUnload sentinel ~3.6 ms. The earlier ~2 ms result was an artifact (shared database never deactivated) | **Done**: Db2 LUW `Best` selects PreventDatabaseUnload (9f1fb1c; see DEC-006) |
| FF-DEF | pengdows.flatfile provider defects (read-only/writer-contention/missing-location errors not DbException; VARCHAR = Guid parameter threw raw ArgumentException; stale README isolation text) | **Done**: fixed in pengdows.flatfile 92969c3 (pushed to its `main`): `FlatFileException` with SQLSTATE 25006 / HYT00 / 08001 / 08004; Guid compared by its character form; docs corrected. crud side: e3fe81f maps 25006 → `ReadOnlyViolationException`, HYT00 → `CommandTimeoutException`, 08xxx → `ConnectionException`; ported to 3.0-backports (39981e5, local) |
| HARN-006 | A test that targets a specific provider (e.g. `TransactionRollbackOnKilledConnectionTests`, Firebird Embedded) fails instead of skipping when `INTEGRATION_ONLY` excludes that provider | **Done**: `EnsureTargetedProviderAvailable` skips a targeted provider excluded by configuration and still fails one that is enabled but unavailable; Firebird Embedded tests use it too |
| HARN-007 | Spanner Omni DDL occasionally never returns: a class setup's DDL (a DROP TABLE batch in `DatabaseSchemaHelper.DropSpannerTablesAsync`, and in another run a CREATE TABLE in `TestTableCreator`) waited 20+ minutes in `NpgsqlDataReader.NextResult` although the server had applied it; PGAdapter showed idle connections closing every 5 minutes. Seen 3 times on 2026-09-29 (once in the full run, twice Spanner-only, including a run without the new TYPE-001 tests), so it is independent of those changes; raw Npgsql DDL against the same container did not reproduce it. The connection string's `CommandTimeout=60` does not stop it, so a stalled schema change hangs the whole suite instead of failing | **Done** (2.0.6 567ea863, 3.0 14ba2762): per-provider cleanup/setup (5 min) and test body (10 min) run under a timeout that fails the provider with a message naming the stall; `INTEGRATION_SETUP_TIMEOUT_SECONDS`/`INTEGRATION_TEST_TIMEOUT_SECONDS` override. The underlying Spanner Omni stall is not fixed (not reproducible outside the suite); a clean Spanner-only run afterwards passed 214/214 |
| GEN-002 | `TableGateway.CreateAsync` fetched a `PrefetchSequence` id with `ExecutionType.Read`, so it ran on a read-only connection; live, pengdows.flatfile rejected it ("NEXT VALUE FOR requires a writable connection or transaction"). Advancing a sequence is a write. InterBase shares the code path | **Fixed** 2026-09-29 (2.0.6): `ExecutionType.Write` in both overloads; `FlatFileGeneratedKeyTests` asserts the sequence query never runs on a `readonly=true` connection; live FlatFile passes |
| FAKE-001 | `fakeDbFactory.EnqueueReaderResult` staged its connection through `CreateConnection`, which recorded it, so `CreatedConnections` listed that instance twice once a caller took it | **Fixed** 2026-09-29 (2.0.6), test-first (`FakeDbFactoryCreatedConnectionsTests`) |
| HARN-008 | Filtered local runs (`INTEGRATION_ONLY` without Db2) crashed the test host: IBM.Data.Db2 can't load `libdb2.so` on this host (Ubuntu 26.04 ships `libxml2.so.16`, the clidriver links `libxml2.so.2`), and two tests loaded it although Db2 was excluded: `Db2SessionSettingsTests` (starts its own container, ignored the run's provider selection) and, on 2.0.6, `IntegrationMatrixTests` (read only `TESTBED_ONLY`, not `INTEGRATION_ONLY`). The crash also hid every later test in the standalone collection (10 tests never ran locally). CI (Ubuntu 24.04, Db2 enabled) was unaffected | **Fixed** 2026-09-30 on 2.0.6 and 3.0: `Db2SessionSettingsTests` skips only when configuration excludes Db2 (HARN-006 rule); the matrix test falls back to `INTEGRATION_ONLY` as 3.0's already did. Verified: the standalone collection completes (10 passed, 2 skipped). Running Db2 itself locally still needs `libxml2.so.2` (maintainer's call) |
| HARN-009 | `DbModeTests.IsolationLevel_ReadCommitted_PreventsDirtyReads` fails on Oracle in every Oracle-only run (`INTEGRATION_ONLY=Oracle`) with ORA-01466 "unable to read data - table definition has changed", before and after BP-311 (3/3 at HEAD, 2/2 at 3d772477), yet passes in full runs. Its `ExecutionType.Read` transaction is Oracle `READ ONLY` and reads a table the per-test setup created moments earlier; Oracle refuses a read-only (snapshot) read of a table whose DDL is that recent. In a full run other providers' work delays it. Decide: make the test (or the read-only transaction start) tolerate a just-created table, e.g. classify ORA-01466 as retryable, or create the table outside the per-test setup . **Fixed 2026-10-01:** `OracleDialect` classifies ORA-01466 as `SerializationFailure` (a retryable `SerializationConflictException`; Oracle's remedy, like ORA-08177's, is to rerun the transaction), and `DbModeTests` setup waits (bounded, 30 s) until a read transaction can read the just-created table; red→green Oracle-only, then 3/3 clean `INTEGRATION_ONLY=Oracle` suites (226/0). Snapshot behavior documented in supported-databases.md | **Fixed** |
| HARN-010 | `ConcurrencyTests.StressTest_ManySmallTransactions_NoLeaks` failed once on CockroachDB with 40003 "result is ambiguous ... context canceled" on commit while 7 databases ran in parallel (2026-10-01); 3/3 clean alone. CockroachDB reports ambiguous commits under contention by design (`AmbiguousResultException`); decide whether the stress test should retry or tolerate them | Fixed 2026-10-04: an AmbiguousResultException on commit is resolved by reading the row back (present = committed, absent = retry), not tolerated blindly; the leak assertions are unchanged. ConcurrencyTests pass on CockroachDB, PostgreSQL and Spanner. The race itself can't be reproduced on demand |
| HARN-011 | The general integration suite has never run on SAP HANA or InterBase (both opt-in). InterBase (2026-10-02, 192 passed / 133 failed): the same 95 `TestTableCreator` setup failures plus about 35 "Dynamic SQL Error"s from per-test DDL (InterBase has no `BIGINT`), in AuditField, CompositeKey, MergeConflict, VersionedUpsertConflict, SmallAndUnsigned, ValueOutOfRange and PortableAdvancedType tests. SAP HANA: `TestTableCreator` has no SAP HANA case, so 95 tests fail at setup ("Database SapHana not supported"), and `TransientErrorTests.ConnectionFailure_UnreachableEndpoint_ThrowsConnectionFailedException` gets `NotSupportedException` (found 2026-10-02 with `INTEGRATION_ONLY=SapHana INCLUDE_SAPHANA=true`; the type tests pass). Add the DDL (from `TypeHydrationTableCreator`'s live-confirmed HANA types) and rerun the whole suite | Fixed 2026-10-04: full integration suite now passes on both opt-in databases — InterBase 331/0 (54cd92ae), SAP HANA 335/0 (20c91394 + HANA-001 library fixes 7aa8e0db); every skip in those runs is the INTEGRATION_ONLY filter. Testbed ONLY/EXCLUDE names now match SupportedDatabase-style names. Regression across all databases: 411/416, only the known matrix items |
| HARN-012 | Brittle fakeDb setup: `FakeDbFactoryTestExtensions.SetIdPopulationResult` pre-seeds a fixed 7 connections to outlast `DatabaseContext` initialization, so an extra init step (a version check, a session setting, a declared-type probe) makes tests run out of queued connections. Move to command-aware results (`ScalarResultsByCommand`, a persistent handler for init queries), and prefer `DbMode.SingleConnection` where the connection strategy isn't under test. (From `docs/TEST_SETUP_ISSUES.md`, removed 2026-10-05.) | **Done 2026-10-18**: `fakeDbFactory.ConnectionInitializer` scripts every connection the factory creates (however many a context opens), and `SetIdPopulationResult` uses it instead of seven pre-seeded connections; `ConfigureConnections` layers a test's own setup on top. `SetIdPopulationResult_ServesMoreOperationsThanAFixedNumberOfConnections` (20 creates) was red against the old helper. |
| HARN-013 | `TableGatewayBatchTests` enables `FakeDataStore` persistence but only asserts non-negative row counts and never reads back, so a batch that writes the wrong columns passes. Add a retrieve-after-write round trip to the batch, upsert and create tests. | **Done 2026-10-18**: `TableGatewayBatchRoundTripTests` (batch create, create list, single-entity batch, batch update, batch upsert) read back every column of every row through `FakeDataStore` (with a declared unique key so `ON CONFLICT` updates). A mutation that made the batch value extraction write each column's neighbor turned all four red. The old `TableGatewayBatchTests` weak assertions are left as they are. |
| HARN-014 | `run-integration-tests.sh` ran the whole suite in one process with every enabled database's container up at once (18 on a full run); the host load let Oracle Free (200 processes, 84 its own) run out of server processes, failing `ConcurrentReadsAndWrites_Consistent` with ORA-12516 | **Fixed** 2026-10-05: one test process per database, at most two at a time (`INTEGRATION_PARALLEL`), the queue longest first by expected seconds (seeded from the testbed's `StartupWeightSeconds`) so the slow databases start at once and short ones fill the other slot; a per-database timing table is printed to tune the weights; each process has its own Informix sqlhosts file and summary (`IntegrationProgress.RunLabel`). The script's database list is checked against `BaseProviders` (`RunScriptBatches_AreTheAlwaysOnProviders`). `IntegrationMatrixTests` skips ("Informix is run by the testbed") when the run leaves it nothing: it always leaves Informix to the testbed, so an Informix-only process failed on an empty result; Informix alone then 345 passed, 0 failed |
| HARN-015 | Spanner's integration suite took 58 minutes, 40 of them between tests: the per-test reset dropped and recreated each class's tables, and every Spanner DDL statement is a schema change of seconds (measured live: DROP TABLE 3.6 s, CREATE TABLE 2.1 s, TRUNCATE under 0.1 s) | **Fixed** 2026-10-05: `SpannerSchemaReuse` lets a class's later tests empty its tables with one multi-table TRUNCATE (Spanner refuses to truncate a parent alone while child rows reference it) instead of dropping and recreating them, while the catalog (columns and indexes) still matches what its setup left; a changed schema gets the full reset. Classes whose setup inserts rows or creates sequences opt out (`ReusesSchemaAcrossTests`). Spanner: 1025 s, 346 passed / 0 failed. Queue weights now the measured seconds per database |
| HARN-016 | Oracle full suite failed (ORA-50201 / connection limit) after the type matrix gained per-type variants. Not a pengdows connection leak: every connection is returned. ODP.NET's `OracleDataSource` owns a private pool even for an identical connection string, and disposing the data source leaves that pool's idle connections open until the process exits (live, ODP.NET alone: 10 data sources created and disposed, +10 sessions; plain `OracleConnection`s, +1). A context creates one for writes and one for reads, so each disposed context kept up to two server sessions; the matrix's few hundred contexts filled Oracle Free's 200 processes (88 are Oracle's own). Any app that creates and disposes contexts (tenant registries) leaked the same way | **Fixed** 2026-10-06: `SqlDialect.ClearOwnedDataSourcePool` (default nothing), called before a context disposes each data source it created (never one passed in); `OracleDialect` calls `OracleDataSource.ClearPool()`, which closes only that pool's idle connections, and a connection still checked out keeps working until disposed (all live). Unit: `DataSourcePoolClearOnDisposeTests`; live: `OracleDataSourcePoolReleaseTests` (20 contexts: +40 sessions before, +0 after), full Oracle suite 355 passed, 0 failed |
| HANA-001 | Found by HARN-011's first full SAP HANA run (2026-10-04): (1) upsert of VARBINARY/BINARY failed ("invalid character encoding"): HANA types an untyped `? AS col` in the MERGE source as text; (2) upsert of ST_GEOMETRY/ST_POINT failed ("The geometry data is corrupt", even for a new row): WKB bytes go in from a plain INSERT but not from the MERGE source; (3) that failure surfaced as `ReadOnlyViolationException`, because NativeError 129 is HANA's generic "transaction rolled back by an internal error" | **Fixed** 2026-10-04: `HanaDialect.RenderMergeSource` writes `CAST(? AS BLOB)` for binary columns and `ST_GeomFromWKB(?)` for spatial ones (live probes: both round-trip insert and update; BLOB has no VARBINARY 5000-byte cap); 129 is a read-only violation only when its message says read-only. Unit-tested; live: HANA type matrix 27/27 |

### Tier 2: fixes that change visible behavior (decide per item)

| ID | Change | 3.0 commit | Status |
|---|---|---|---|
| BP-201 | PK gateway `UpdateAsync`/`BatchUpdateAsync`/`BatchUpsertAsync` don't throw `ConcurrencyConflictException` on a `[Version]` mismatch (`PrimaryKeyTableGateway.Update.cs:56/78`) | 5e6b244 | **Done** (live 11/11 providers) |
| BP-202 | `BatchUpsertAsync` silently swallows a stale `[Version]` (except the ON DUPLICATE KEY path, which can't detect it) | 21ccbca, 89db70d | **Done**: MySQL-family ON DUPLICATE KEY and Firebird UPDATE OR INSERT can't detect a stale version (documented). The live run also found every MySQL 8.0.19+ versioned upsert failing with an ambiguous `version` column; fixed |
| BP-203 | After `UpdateAsync`/`BatchUpdateAsync` the entity keeps the old `[Version]`, so reusing the instance always conflicts (`WriteBackIncrementedVersion`) | 04719e7, 21ccbca | **Done**: fakeDb taught `col ± n` SET arithmetic so persisted versions advance |
| BP-204 | `MaxConcurrentWrites=0` means read-only only in SingleWriter; PreventDatabaseUnload pool capacity ≥2; config-vs-connection-string mismatch warning | d506a74 | **Done**: `MaxConcurrentWrites=0` → ReadOnly in every mode; PreventDatabaseUnload pools ≥2 (mode-guarded); config vs connection-string mismatch warning |
| BP-205 | DuckDB read-only safety check runs after the explicit `ReadOnlyConnectionString` check (`DatabaseContext.cs:261`); native batch UPDATE keys on `[PrimaryKey]`, not `[Id]` (`TableGateway.Batch.cs:264`) | 5e6b244 | **Done**: DuckDB read-only check order; native batch UPDATE keys on `[Id]` |
| BP-206 | PreventDatabaseUnload sentinel never repaired when Broken/Closed; no per-pool (reader) sentinel; sentinel replacement and permit accounting | 5e6b244, 61201f6, cd74c28 | **Done**: Broken/Closed sentinel replaced via compare-and-swap; one sentinel per pool; read-only sentinel takes a reader permit. The testbed `SentinelPreventsUnload` probe was also rewritten: 3.0's version compared a cold sample with a warm pooled one and failed live on SQL Server/Firebird. The Firebird Embedded 5th method was ported with PreventDatabaseUnload requested explicitly, because Best resolves to Standard by policy (3.0's version contradicts its own dialect) |
| BP-207 | `TenantContextRegistry.DisposeManagedAsync` fire-and-forgets in-flight construction instead of awaiting it (3.0 hit a `Lazy<Task>` deadlock here) | 7743c19 | **Done**: DisposeAsync awaits a per-entry construction signal (no pool thread parked, unlike 3.0's Task.Run) |
| BP-208 | Read-only violations throw inconsistent types (`InvalidOperationException` on the reader write path vs `NotSupportedException` elsewhere) | 7db5f4c (with BP-302) | **Partial** (9eec794; only `DatabaseContext.Transactions.cs:111` is verified; the reader path itself is not checked: `SqlContainer.cs:1209` throws `ReadOnlyContextException`, a `NotSupportedException`, and `TransactionContext.cs:548` throws `ReadOnlyAccessException`, an `InvalidOperationException` kept for transactions by design): reader-path write on a read-only context now throws `NotSupportedException` like every other write path (3.0 semantics; read-only *transaction* writes keep `InvalidOperationException`, as in 3.0) |
| BP-209 | PostgreSQL/YugabyteDB `SafeNonBlockingReads` throws `TransactionModeNotSupportedException`; 3.0 maps it to RepeatableRead (behavior part of 1cbd073 only; the signature change is 3.0-only) | 1cbd073 | **Done** (7cedda9): live `SHOW transaction_isolation` = repeatable read on PG/YB |

### Tier 3: additive public API (minor-bump question)

| ID | Feature | 3.0 commit | Status |
|---|---|---|---|
| BP-301 | Opt-in `EnforceUniqueConnectionString` + warning on duplicate connection strings + hashed pool key + dispose-on-reject (one package, all or nothing) | 8c2d22b, 5aa33b7, 91225cd, 21ccbca | **Done** on 2.0.6 (2026-09-30, DEC-003): opt-in flag (interface member with a default implementation), always-on warning, credential-distinct pool-key hashing, release on dispose and on failed construction (`EnforceUniqueConnectionStringTests`, 17, ported from 3.0); tenant resolver copies the flag |
| BP-302 | `ReadOnlyContextException` / `ReadOnlyAccessException` + `IReadOnlyViolation` (subclasses of the types thrown today) | 28cff9c | **Done** on 2.0.6 (2026-09-30, DEC-003): additive; the new types subclass the ones thrown before, so existing catch blocks still work (only exact-type test assertions such as xUnit `Assert.Throws<NotSupportedException>` see the subtype). 2.0.6's BP-208 reader write path uses `ReadOnlyContextException` too |
| BP-303 | Metrics: percentile-availability and contention-attribution `init` properties on `DatabaseMetrics`/`DatabaseRoleMetrics`, `PoolStatisticsSnapshot.TotalWaits` (additive `init` props only; the positional-record changes are 3.0-only) | c3e61b1, 1a11ce3 | **Done** on 2.0.6 (2026-09-30, DEC-003): init properties only, positional shapes unchanged. Found while testing: `ReadRequests`/`WriteRequests` were counted only at pool-slot acquisition, so `SingleConnection` (no governor) never counted; now counted at the context's connection entry point (`MetricsAttributionExposureTests`). **3.0 has the same counting bug** (forward-port) |
| BP-304 | `AddDbProviderLoading` DI entry point (the loader ctor is internal, so the feature is unreachable today) | ee13db6 | **Done** on 2.0.6 (2026-09-30, DEC-003): additive DI extension |
| BP-305 | Public `DataReaderMapper` | be7756b | **Done** on 2.0.6 (2026-09-30, DEC-003): additive (`internal` → `public`); `docs/data-reader-mapper.md` already described 2.0.6's API and is now true; skills document the 2.0.6 overloads |
| BP-306 | `MultiTenantOptions.MaxTenantCount` wired through DI | 4399d3a | **Done** on 2.0.6 (2026-09-30, DEC-003): additive `MultiTenantOptions.MaxTenantCount`; `AddMultiTenancy` passes it to the registry (unset = unbounded, as before) |
| BP-307 | Opt-in multitenancy call-site analyzer. **Needs a new diagnostic ID** (PGC027 was CompatibilityLeakAnalyzer on 2.0.6) | f34d7bf | **Done** (2026-09-28, UNIFY-001): the analyzer project is now identical on 2.0.6 and 3.0; the compatibility rule is PGC028 and the multitenancy call-site rule PGC029 on both |
| BP-308 | `ISqlDialect.JoinParenthesization` (with a default implementation; nothing consumes it yet) | 70d3b99 | **Done** on 2.0.6 (2026-09-30, DEC-003): the new internal `IInternalSqlDialect.JoinParenthesization` member has a default implementation on 2.0.6 (3.0 has none), so existing `ISqlDialect` implementations stay binary compatible |
| BP-309 | Oracle array-bound `BatchCreate` (ArrayBindCount instead of INSERT ALL) | b30c970 | **Done** on 2.0.6 (2026-09-30, DEC-003): internal only (flags on `SqlDialect`, not `ISqlDialect`); fakeDb already had the `CommandFactory` hook. Live on Oracle: `OracleArrayBindingRoundTripTests` and the batch tests pass |
| BP-310 | Oracle batch UPDATE via MERGE | e639f9a | **Done** on 2.0.6 (2026-09-30, DEC-003): Oracle batch UPDATE via MERGE with a `SELECT ... FROM DUAL UNION ALL` source; on 2.0.6 `[Version]` entities keep the per-row path (the batch SQL there has no version parameters), so 3.0's version-increment follow-up (679c6c1) doesn't apply. Live: `BatchOperationTests.BulkUpdate_500Records_AllUpdated` on Oracle |
| BP-311 | Async `DatabaseContext.CreateAsync` + `ITenantContextRegistry.GetContextAsync`/`AcquireLeaseAsync` (+ its review fixes: re-entrancy guard, OperationCanceledException wrapping, logger race). About 1000 lines of init rewrite; high risk | eca20ec, 8693e5f | **Done** on 2.0.6 (2026-09-30, DEC-003): additive. `DatabaseContext.CreateAsync` (one overload per public constructor); every constructor and `CreateAsync` share one `InitializeCoreAsync` whose `useAsync` flag picks the blocking or async call at each I/O step, so 2.0.6 behavior (NEW-001..003, Db2 LUW, `DbMode.Best`, DEC-001) is not duplicated; detection (`DatabaseDetectionService`, `SqlDialectFactory`) and strategy `HandleDialectDetectionAsync` likewise share cores (the constructor path keeps synchronous probes). `IDatabaseContextFactory.CreateAsync`, `ITenantContextRegistry.GetContextAsync`/`AcquireLeaseAsync` have default implementations for 2.0.5 implementers. `TenantContextRegistry` entries hold `Lazy<Task<IDatabaseContext>>`; the admitting caller picks sync or async construction (no sync-over-async on `GetContext`), the shared construction takes no caller token, disposal defers on in-flight construction. Cancellation is never wrapped; a second initialization throws; `TypeCoercionHelper.SetLoggerIfUnset` closes the logger race. Already on 2.0.6: sync `AcquireLease`, `DataReaderMapper` plan pooling. Tests: 3.0's `DatabaseContextAsyncCreationTests`, `TenantContextRegistryAsyncTests`, `TypeCoercionHelperLoggerRaceTests`, strategy cancellation test; new live `AsyncContextCreationTests` (CreateAsync matches the constructor on all 16 non-Db2 CI providers) |

### Integration tests to port with the fixes

3.0 has 81 integration test methods that 2.0.6 lacks, in 19 3.0-only files; 2.0.6 has 14 of its own.
- **Port with the matching BP item:** `VersionedUpsertConflictTests` (BP-201..203), `TransactionTests` (5 new), `StoredProcedureTests` (4), `MergeConflictTests`, `AuditFieldTests`, `DiagnosticsTests`, `NpgsqlEnumNameLivenessTests`, `PostgreSqlAdvancedTypeRoundTripTests` (BP-111/112), `OraclePoolIsolationAndBooleanDbTypeTests`, `OracleIntervalRoundTripTests`.
- **Port as coverage for existing 2.0.6 behavior (verify each applies):** `FirebirdEmbeddedConnectionTests`, `SqliteModeIsolationTests`, `TransactionRollbackOnKilledConnectionTests`, `SqlServerOddTypeRoundTripTests`, `PortableAdvancedTypeRoundTripTests`.
  - 2026-09-25: ported `FirebirdEmbeddedConnectionTests` (4 of 5 methods; `BestModeUsesPreventDatabaseUnloadAndRealWorkAttachments` waits on BP-206), with `scripts/install-firebird-embedded.sh` provisioned by `run-integration-tests.sh`; a missing engine now fails instead of skipping.
- **Only with their feature:** `RetryContextTests` (out of scope), `CapabilityProbeTests`, `FirebirdPureKeyUpsertTests`.
- **3.0 harness self-tests (need 3.0 testbed infrastructure first):** `DatabaseTypeCatalogTests`, `ProviderMatrixCompletenessTests`, `ParallelTestOrchestrator*Tests`, `ProcessReexecHelperTests`, `IntegrationTestConfigurationTests` additions.
- **Testbed:** 3.0 has `DbMode.IdleUnloadProbe` / `DbMode.SentinelPreventsUnload` (pair with BP-206), SingleStore and FlatFile containers, and named per-provider checks (`Db2.FinalTableInsert/Retrieve/TypedMergeParams`, `DuckDb.ReturningClause`, `SqlServer.PagingWithoutOrderBy/TriggerIdentityReturn`, `PostgreSql.GeneratedAlwaysIdentity`). 2.0.6 prints some of these to the console without recording a check.

### Forward-port to 3.0 (2.0.6-only work)

**Paused (maintainer, 2026-10-01): no 3.0 work until 2.0.6 is released; then everything is
forward-ported in one pass.** At the pause, `origin/3.0-backports` (45702730) carries 20 unvalidated
forward-port commits through TYPE-015/016/017; `origin/3.0` is unchanged (a6335aac). Still to port
then: BP-311's 2.0.6 fixes and `AsyncContextCreationTests`, the net8 flaky-test fixes, the Db2
binding fixes, and anything after. 3.0's testbed pins Firebird 3.0.9 and SQL Server 2022, too old for
the TYPE-005 Firebird and TYPE-015 SQL Server live tests; choose newer pins then.

**From the 2.0.6 bug backlog.** The B/T IDs refer to `docs/bug-backlog-2.0.6.md` as of `695f9f61`.
That file was removed on 2026-10-05, once every item in it was closed; read it from git history.

- Same bugs still on 3.0: B01, B05, B09, B10, B11, B12, B13, T03, T04; enum names for
  `AnsiString`/fixed-length columns; isolation fail-up (profiles degrade with a warning, and an
  unsupported explicit level throws instead of resolving up); `ProviderParameterFactory` numbers
  (live on 3.0).
- Intervals: 3.0 writes `ToTimeSpan()` (drops months) and can't read an interval with months
  (Npgsql throws reading it as `TimeSpan`); port B06's `NpgsqlInterval` write and
  `IntervalFieldReader` read. `docs/advanced-types.md` on 3.0 also shows `DbType.String` for
  value-object columns (use `DbType.Object`).
- `ConnectionStringNormalizationCache` on 3.0 hashes only the connection string, not the
  read-only key/value, application name and suffix that shape the cached map — port B08's key.
- 3.0's `Uuid7OptimizedTests.NewUuid7*_ThrowsWhenCounterExhausted_*` are racy: a millisecond tick between
  setup and the call resets the counter so nothing throws. 2.0.6 pins `LastMs` a minute ahead; also put the
  `Uuid7Optimized` static-state test classes in one serial collection (`Uuid7StaticStateSerial`).
- `TotalConnectionsReused`: remove. `ConnectionPoolEfficiency` is computed from it (reused ÷
  created), so it is always 0 on both branches too — decide whether it goes with it.
- Stale comments that 2.0.6 has corrected but 3.0 still carries: the Oracle, PostgreSQL,
  CockroachDB and Snowflake dialect headers, Spanner's "EVERY constraint violation", SQL Server's
  "forced ON", and several abstractions docs (`IMapperOptions`, `DbMode`, `ModeLockTimeout`, the
  `BuildUpdateAsync` reload note).

**Status: library work done and merged (2026-09-29).** Maintainer asked (2026-09-29) to bring every fix
into 3.0 and then merge `3.0-backports` into `3.0`. Triage: of 2.0.6's 154 library-touching commits not
on 3.0 by patch-id, most were already on 3.0 in substance (backports *from* 3.0, or hand-ported in
bundled commits), and some are 2.0.x-only compatibility work that must not go to 3.0 (restoring 2.0.5
binary compatibility, obsolete markers and PGC028 enforcement, the enum-value realignment, the Sybase
rename revert, the 2.0.5 Guid pass-through for Sybase ASE, the `TotalConnectionsReused` obsolete
marker).

`3.0-backports` was fast-forwarded into `origin/3.0` at 08d3755a. It carries:
- Connection-limit mapping and `TooManyConnectionsException`; the DuckDB.NET <= 1.5.5 workaround and
  the 1.5.6 test update; StateChange-less connection counting; the Sybase dispose fix; MariaDB 10.5+
  RETURNING; the InterBase prefetched-id fix; the unified analyzers (UNIFY-001) and fakeDb/stormgate
  (UNIFY-003).
- BP-115 `NO_BACKSLASH_ESCAPES` on MySql.Data, PostgreSQL-family read-connection Options, BP-202 MySQL
  upsert version qualification, Npgsql type reload after type-catalog DDL (NEW-005), Db2 LUW `Best`
  mode and LUW-only support, FlatFile SQLSTATE classification, `Best` below a 2-connection pool.
- Sybase 547, ANSI nulls, stale-version claim (`MergeUpsertReportsSkippedVersionRow`), empty binary
  (`PreservesEmptyBinary`), NULL bools and DateTimeOffset; Db2 reader/writer pool split; positional
  `RetrieveAsync` with two ids; NULL parameter types; row-read error translation.
- Informix: constraint classification, `int.MinValue`, DateTimeOffset binding,
  `SupportsSupplementaryCharacters`, savepoints, SKIP/FIRST paging, MERGE (`SupportsMergeMatchedCondition`
  false, so a `[Version]` upsert is refused), `ProcWrappingStyle.Informix`, `QualifiesColumnReferences`;
  public `ISqlDialect.SupportsPaging` and `PreservesTrailingWhitespace`.
- Spanner limits (`SupportsSpacesInIdentifiers`, `SupportsOnConflictOnSecondaryUniqueKey`); Firebird 4+
  zoned DateTimeOffset; PostgreSQL spatial SRID preservation and invalid-interval rejection (3.0's
  `TableGateway.Update` rule kept).
- NEW-001 (Firebird `Best` -> PreventDatabaseUnload), NEW-002 (DDL sentinel suspension) and NEW-003
  (data-source rebuild), reimplemented on 3.0's sentinel code. **Policy note:** this replaces 3.0's
  older "LocalDB only" `Best` text; 3.0's docs now match 2.0.6 (LocalDB, Firebird, Db2 LUW).
- The library side of the skip audit (0dde303), and a docs pass (CLAUDE/AGENTS/GEMINI, llms-full,
  skills, connection-modes, supported-databases, advanced-types, architecture).

Verification: 3.0 unit suite 10235/10235 on net10; net8 had one timing-sensitive failure that passed
when run alone (see "Timing flakes" below). 3.0 integration run for Informix, SybaseASE, Firebird,
PostgreSQL and MariaDB passed on net10 and net8, apart from two SQL Server tests that fail instead of
skipping when `INTEGRATION_ONLY` excludes SQL Server (HARN-006 is not on 3.0 yet; comes with UNIFY-005).

**Still open on 3.0:**
- BP-311 found on 3.0 (not fixed there): `TenantContextRegistry.GetOrCreateEntry` passes the admitting caller's `CancellationToken` into the shared `CreateDatabaseContextAsync`, so that one caller cancelling fails the construction every concurrent waiter shares (contradicting `ITenantContextRegistry`'s own docs), and sync `GetContext` blocks on `CreateAsync` (sync-over-async). 2.0.6 runs the shared construction without a caller token and lets the admitting caller pick sync or async construction. 3.0 also duplicates its sync and async initialization (`InitializeInternals`/`InitializeInternalsAsync` etc.); 2.0.6 shares one core. Port both, and `AsyncContextCreationTests`.
- Shared test projects: test conflicts kept 3.0's side during the port (e.g.
  `PostgreSqlFamilyReaderOptionsTests` was held back). UNIFY-005/006 bring over 2.0.6's tests, the
  testbed harness (HARN-001..003, HARN-006), the 26-method testbed check suite and the INT-SKIP-001..016
  integration-test changes.
- 3.0's skill API references (`skills/*/pengdows-crud/*api-reference.md`) lost six sections in
  df6a3404 (2026-08-16; the commit message doesn't mention it): Supported Databases,
  IAuditValueResolver/IAuditValues, ScalarResult, EnumParseFailureMode, Exception Hierarchy,
  ITenantContextRegistry. Restore them on 3.0, updated for 3.0's API (2.0.6's copies are partly
  stale, e.g. the SupportedDatabase listing).
- 3.0's `docs/planning/future-work.md` has not been reconciled with this file.

**Timing flakes (net8, found while porting).** On full net8 unit-suite runs, about every other run
fails one timing-sensitive test, a different one each time; each passes when run alone. The threading
code was not touched by the port. Not yet investigated; worth checking on 2.0.6 as well.

## Native types: the database layer owns every type (TYPE-*, started 2026-09-29, both branches)

**Goal (maintainer, 2026-09-29):** "the users should never have to write hooks to handle oddball
types from the DB ... so lets just do it in the DB layer." Every column type a supported database
can hold must read and write through a plain entity property, with no converter, hook or
`DbType.Object` workaround in the application. A type that can't is a library bug. Fixed on 2.0.6
first; 3.0 takes each fix in the same pass.

**Target types:** .NET's own types first (`DateOnly`, `TimeOnly`, `Int128`/`UInt128`, `BigInteger`,
`T[]`, `Dictionary<,>`, `JsonDocument`/`JsonElement`, `XDocument`, `BitArray`, `float[]`). A
pengdows value object only where .NET has none (`HierarchyId`, possibly `DecFloat`; the existing
network/range/interval/hstore/spatial/rowversion objects). Never a provider type (`OracleDecimal`,
`NpgsqlRange`, `FbDecFloat`, `MySqlDateTime`, ...) in an entity; the library converts to and from
those inside, by reflection as it already does for `FbZonedDateTime`. No third-party dependency
(NetTopologySuite, Microsoft.SqlServer.Types, Pgvector) in the core.

| ID | Item | Status |
|---|---|---|
| TYPE-001 | `DateOnly`/`TimeOnly` were rejected by `DbTypeValidator` and had no read coercion on every database (the `TypeCoercionHelper` header claimed otherwise) | **Fixed** (2026-09-29): `DateOnlyCoercion`/`TimeOnlyCoercion`; `CreateDbParameter` binds them as the equivalent midnight `DateTime`/`TimeSpan` unless the dialect's driver takes them natively (`BindsDateOnlyAndTimeOnlyNatively`, FlatFile). Live testing found and fixed bugs that also hit plain `DateTime`/`TimeSpan` properties: Snowflake.Data binds `TIME` only from a `DateTime`; Microsoft.Data.Sqlite stored a `TimeSpan` bound as `DbType.Time` as `''`; date strings with an offset (SQLite's stored `...Z`) were converted through local time and read a day early; Oracle has no `TIME` and ODP.NET rejects `DbType.Time` (now `INTERVAL DAY TO SECOND`, NULLs included: ODP.NET turns `DbType.Time` into `TimeStamp` and Oracle type-checks a NULL bind, ORA-00932); FlatFile rejects `DateTime`/`TimeSpan` for `DATE`/`TIME` columns; SingleStore rejects MySqlConnector's typed `TIME` literal (now text). Also found: DuckDB `DataSource=:memory:` (DuckDB.NET's own spelling, and what its builder normalizes every alias to) was not detected as in-memory, so `Best` chose SingleWriter and every connection got its own empty database. Tests: `DateOnlyTimeOnlyTests` (every dialect), `DateOnlyTimeOnlyRealProviderTests` (real SQLite and DuckDB), `TimeOfDayBindingTests`, `DuckDbInMemoryDetectionTests`, live `DateOnlyTimeOnlyRoundTripTests` (passes on all 18 container databases except FlatFile `TimeOnly`, see TYPE-010). **On 3.0** (forward-ported 2026-09-29): 3.0's unified dispatcher sets `DateTime`/`TimeSpan` parameters itself, so the per-driver fixes use a new internal `SqlDialect.AdjustTemporalParameter` hook instead of `PrepareParameterValue`; porting found a 3.0-only bug, DuckDB.NET binding `DbType.Time` only from `TimeOnly` (plain `TimeSpan` properties failed there). The live `DateOnlyTimeOnlyRoundTripTests` is held for UNIFY-005 (3.0's harness lacks `RunTestAgainstProvidersAsync`) |
| TYPE-002 | Catalog-driven live type matrix: extend testbed's `DatabaseTypeCatalog` (3.0 has it for 7 databases) to all 23 with each type's natural CLR type, then round-trip every declarable type through the gateway and `DataReaderMapper` (write, read, WHERE) | **Done** 2026-10-03, live on every database except Aurora (it shares the MySQL/PostgreSQL dialects and has no image) and Access (Windows only: run live 2026-10-02, not re-run since REV-053, DRY-018, DRY-021 and DRY-025 changed its binding; needs a Windows run). 2026-10-07: every `DateTimeOffset` sample now has a −05:00 offset; six had +00:00 (Access, MySQL family, Firebird `TIMESTAMP WITH TIME ZONE`, Snowflake `TIMESTAMP_LTZ`, SingleStore), where a value stored as its local wall time (DRY-025) reads back identical to the right answer. Live after the change: MySQL 49/49, MariaDB 51/51, TiDB 40/40, Firebird 22/22, Snowflake 26/26, SingleStore 42/42. Started 2026-10-01: `DatabaseTypeCatalog` entries now carry Declaration/ClrType/DbType/Sample/Comparable; `TypeRoundTripMatrixTests` declares each type, writes it through the gateway with its natural DbType, reads it back through the gateway and `DataReaderMapper`, and matches it with `WHERE v = @p`, reporting every failure per database. **PostgreSQL done: 27/27** after fixing three bugs it found: UTC `DateTime` with `DbType.DateTime2` refused by Npgsql for `timestamp` (now sent Unspecified, same instant); `DataReaderMapper` read an `NpgsqlRange` as `Range.Empty` (range coercions now use `PostgreSqlRangeConverter`); `inet` read back without its netmask because Npgsql's `GetValue` returns `IPAddress` (new `InetFieldReader` reads `NpgsqlInet`, PostgreSQL/CockroachDB/YugabyteDB live). **SQL Server done: 33/33** (2026-10-02) after two fixes: a JSON column declared `DbType.Object` was sent as `sql_variant`, which a `json` column refuses (the compiled binders now apply the JSON parameter marking, and the base marking binds text); `Geometry`/`Geography` needed `Microsoft.SqlServer.Types`, whose validation is Windows-only native code. They are now written as SRID-prefixed WKB that the gateway SQL builds into the instance with `STGeomFromWKB`, so the server validates it and keeps the SRID, on every single-row and batch path. They are read by decoding SQL Server's stored encoding (`SqlServerSpatialFormat`). The stored encoding can't be written, because SQL Server trusts its validity flag (all confirmed live, `SqlServerSpatialRoundTripTests`). Also found by the Snowflake integration run (2026-10-02): Snowflake.Data reports every scale-0 `NUMBER` as `Int64` and overflows beyond it, so `ulong.MaxValue` was written but unreadable. A column reported as `Int64` whose value overflows is now read from its text as a `BigInteger` (`WideIntegerFieldReader`, gateway, `DataReaderMapper` and `ITrackedReader.GetValue`). The same work fixed two coercion bugs. A registered coercion's fallback (e.g. `decimal`'s) skipped the checked wide-integer casts. `BigInteger` → `double` truncated the last digit instead of rounding (also affected DuckDB `HUGEINT`). **MySQL family done** (2026-10-02): MySQL 49/49, MariaDB 51/51, TiDB 40/40, after two fixes. `DataReaderMapper` resolved conversions without the database, so MySQL spatial values kept the SRID prefix; tracked readers now carry their dialect's coercion options. A `Guid` declared `DbType.Binary` was refused, and 16-byte columns always decoded in .NET order. Guids now use the database's own byte order (`SqlDialect.StoresGuidBytesBigEndian`): RFC 4122 by default, .NET order on SQL Server/Oracle/Sybase ASE. User decision: change it in 2.0.6, documented as a read change. **SQLite 21/21, DuckDB 26/26** (2026-10-02) after three fixes. SQLite bound a decimal as a double (now exact text; the "driver stores 0" comment was disproved live). Pooled parameters' explicit Size 0 made Microsoft.Data.Sqlite store a string bound as `DbType.Object` (a JSON value) as ""; every string is now sized to fit. Decimal text with an exponent and DuckDB `LIST` → `T[]` now convert through `DataReaderMapper`. Seen once in a full unit run and not reproduced in 3 isolated runs: `TypeCoercionHelperLoggerRaceTests.SetLoggerIfUnset_CalledConcurrentlyByManyDistinctLoggers_ExactlyOneWinsAndNoneAreLost` (shared static logger). **PostgreSQL family done** (2026-10-02): PostgreSQL 59/59 (now with every built-in type plus hstore and enums), CockroachDB 43/43 and YugabyteDB 58/58, plus PostGIS (`PostGisRoundTripTests`, new) and pgvector live. Fixes:
- PostGIS `geometry`/`geography` and `vector` couldn't be read without NetTopologySuite/pgvector, because Npgsql has no handler. The dialect now reads them through `GetBytes`, and decoding unresolved columns is owned by each dialect.
- WKT/GeoJSON spatial values were sent as text typed `bytea`. WKT is now encoded to EWKB; GeoJSON-only values are refused.
- `ExtractSridFromEwkb` never stripped the SRID, so values built from EWKB carried the SRID flag into MySQL/SQL Server writes.
- Geometry was mapped only for PostgreSQL and Geography for none; HStore was mapped only for PostgreSQL.
- `pg_lsn` needed a named type.
- `timetz` binds from `DateTimeOffset` + `DbType.Time`.
- CockroachDB can't prepare multi-statement commands ("unknown portal"); they now run unprepared.
- JSON parameters were never marked in batch updates.
- A C# enum into a PG `ENUM` column is now sent untyped (user decision for 2.0.6).

Open for 3.0 (TYPE-020 below). Another intermittent, seen once in a full unit run and not in 3 isolated runs: `PoolGovernorFairnessTests.WriterWithTurnstile_BlocksNewReaders`. **Oracle 35/35, Firebird 22/22** (2026-10-02). ODP.NET:
- It rejected `DbType.DateTime2`/`DbType.Xml`; both are now remapped.
- It bound doubles as NUMBER, which overflowed beyond 1e126; doubles now bind as `BINARY_DOUBLE`/`BINARY_FLOAT`.
- It read LONG/LONG RAW as empty without the key in the select list; commands now set `InitialLONGFetchSize = -1` (new `SqlDialect.ConfigureCommand`).
- It couldn't read a NUMBER beyond `decimal`; double properties now fall back to `GetDouble`.

FirebirdClient reports BINARY/VARBINARY as string; byte[] properties now read the value. `TIME WITH TIME ZONE` takes a `DateTimeOffset` + `DbType.Time` (FbZonedTime, UTC). **Db2 31/31, Informix 27/27, Sybase ASE 35/35, SingleStore 42/42, Spanner 19/19** (2026-10-02). Fixes:
- SingleStore: spatial now binds WKT (it was unmapped); `VECTOR` is written as text and read from packed float32.
- Spanner: Guids are sent untyped; uuid is read from bytes; arrays Npgsql refuses as non-nullable elements are read with nullable ones (`ProviderValueFieldReader`).
- The Informix test container now creates its smart-blob space, so BLOB/CLOB work.

Informix TEXT/BSON/BOOLEAN-in-WHERE join TYPE-020; driver defects are TYPE-022. **FlatFile 16/16, Snowflake 22/22** (2026-10-02):
- Snowflake: `VARIANT`/`OBJECT`/`ARRAY` are written as `PARSE_JSON(:p)` (Snowflake.Data can't bind them). Snowflake refuses that inside `INSERT ... VALUES`, so when a column renders an argument the gateways take the values from a `SELECT` (`SqlDialect.AllowsColumnArgumentsInValues`): single-row and batch inserts (`UNION ALL`), the MERGE source and batch updates.
- Snowflake spatial binds EWKT text (EWKB hex or GeoJSON without WKT), and the session sets `GEOGRAPHY_OUTPUT_FORMAT`/`GEOMETRY_OUTPUT_FORMAT = 'EWKT'`. `TIMESTAMP_LTZ`/`TZ` read as the exact `DateTimeOffset`. `VECTOR` joins TYPE-020.
- FlatFile uses strict ISO declarations. Its `DOUBLE` is compared on write/read only, because pengdows.flatfile compares a `WHERE` on `DOUBLE` through `decimal` (an upstream bug).

**SAP HANA (HANA Express 2.0, Sap.Data.Hana.Net 2.29) 27/27** (2026-10-02):
- **Silent data corruption, fixed for every dialect:** a decimal whose own scale carried trailing zeros beyond the parameter's Scale was mis-sent. On HANA, `12345678901234567.00m` (Precision 18, Scale 0) was stored as `2345678901234567` with no error. `SqlDialect.CreateDbParameter` now sends decimals without trailing zeros. `SqlContainer.SetParameterValue` does the same, and raises Precision/Scale when a re-bound value needs more (before, a larger value failed with "Unable to convert from .NET Decimal value").
- `DataReaderMapper` reads `decimal` columns with `GetDecimal` (HANA's `GetValue` returns `HanaDecimal`).
- HANA leaves `DbType.Object` unset (`AssignsObjectDbType`, as Informix does; `HanaParameter` rejects it). Spatial values bind as WKB.
- HANA widens `sbyte`/unsigned (`BindsSByteAndUnsignedNatively`; `HanaParameter` rejects them) and rejects a `TimeSpan` outside a day for `TIME`, which stored 1.00:00:00 as 00:00:00 (`TimeColumnHoldsOnlyATimeOfDay`).
- `TIMESTAMP` loses its 7th digit in the driver (TYPE-022). `REAL_VECTOR` isn't in HANA Express.

**InterBase 15 (Developer Edition, InterBaseSql.Data.InterBaseClient 10.0.3) 13/13** (2026-10-02), no library changes needed. Charsets (database default NONE): plain `CHAR`/`VARCHAR` round-trip any Unicode with the default connection charset; `NCHAR` (ISO8859_1) takes only ASCII there ("Cannot transliterate"), while `Charset=ISO8859_1` writes Latin-1 but breaks non-ASCII in NONE columns; the driver's `Charset=UTF8` works for `UTF8` columns but can't read non-ASCII back from `NONE` ones (re-probed 2026-10-05, TYPE-022). Host setup: `libgds.so` and a `libdl.so` symlink on `LD_LIBRARY_PATH` (Ubuntu ships only `libdl.so.2`). Every database's catalog now runs live.

**Remaining types closed (2026-10-03):**
- DuckDB `BIT` ↔ `BitArray`: written as the bit string; read with a new `BitArrayCoercion`.
- SQL Server `sql_variant` ↔ `object`.
- InterBase one-dimensional `ARRAY` ↔ `T[]`: `InterBaseDialect` sets `IBDbType.Array` before the value. Reads go through a typed `ProviderValueFieldReader.ReadArray<T>`, which copies non-zero-based arrays and replaces a per-row reflection fallback (488 → 96 + 48 B/row).
- Informix `LIST`/`SET`/`MULTISET` ↔ `T[]`: written as `LIST{...}`, read by parsing the literal (`CollectionLiteralFormat`, one allocation per value). This sits behind the new `SqlDialect.ReturnsCollectionsAsLiteralText`.
- Found by the matrix: InterBase stored non-Latin-1 text as `?` whenever SQL Server (or anything registering .NET code pages) ran first. The driver's `NONE` charset is now pinned to UTF-8 (`DriverCharsetPin`, maintainer decision 2026-10-03).
- Also fixed: the gateway copied only two fields of `TypeCoercionOptions.For(dialect)`, so dialect read flags added later never reached hydration; it now uses the whole options.
- Not declarable: Sybase `XML` (XML Services store XML in text columns).
- Moved to TYPE-020: HANA `ARRAY` and Informix `ROW`.

Live: SQL Server 34/34, DuckDB 27/27, InterBase 14/14 (with SQL Server in the same process), Informix 30/30, Sybase 35/35 |
| TYPE-003 | No cross-database round trip for `byte`, `sbyte`, `ushort`, `char`, `TimeSpan`; `uint`/`ulong` only on MariaDB | **Done** 2026-09-30: new live `SmallAndUnsignedTypeRoundTripTests` (min/max/mid of each, exact) found three bugs, all fixed: the PostgreSQL family, SQL Server, Oracle and Informix rejected `DbType.SByte`/unsigned outright (now widened: `SqlDialect.BindsSByteAndUnsignedNatively`); SQLite stored `ulong.MaxValue` as -1 (now exact text) and a `char` as "" (a char is now sent as a one-character string everywhere); reading "" into a `char` threw NullReferenceException (now exactly one character or `DataMappingException`). Passes on the 16 non-Db2 CI providers. **Db2 (first run, 2026-10-01, once the local Db2 driver loaded again):** IBM's driver rejects the unsigned DbTypes and treats `DbType.Byte` as binary (`byte[]` cast), and stored a 1.01:00:00 `TimeSpan` in TIME as 01:00:00; Db2 now widens (`BindsSByteAndUnsignedNatively` false, new `BindsByteAsBinary`) and rejects an out-of-day TIME (`TimeColumnHoldsOnlyATimeOfDay`). Db2-only integration suite 223/0 |
| TYPE-004 | JSON, binary and stream round trips (`PortableAdvancedTypeRoundTripTests`) don't run on Spanner, Sybase ASE, Informix, SingleStore, FlatFile, SAP HANA, InterBase, Snowflake | **Done** 2026-09-30: `PortableAdvancedTypeRoundTripTests` now lists every database (Spanner, Sybase ASE, Informix, SingleStore, FlatFile added; SAP HANA, InterBase, Snowflake DDL added, opt-in and not run here). Found: Informix rejected `DbType.Object`, so a `Stream`/`TextReader` property couldn't build its templates; Informix now leaves that DbType unset (`SqlDialect.AssignsObjectDbType`) and materializes streams/readers. Passes live on the 16 non-Db2 CI providers |
| TYPE-005 | Candidates to verify live: DuckDB `HUGEINT`/`UHUGEINT`/`LIST`/`STRUCT`/`MAP`, Firebird `INT128`/`DECFLOAT`, Db2 `DECFLOAT`, Oracle `NUMBER` beyond `decimal`, MySQL zero dates, SQL Server `hierarchyid`/`sql_variant`/vector, PostgreSQL arrays/enums/bit/`numeric` NaN, Snowflake `VARIANT`/`OBJECT`/`ARRAY`, Informix `INTERVAL`, Oracle 23ai `VECTOR`, pgvector | **Done** 2026-09-30 for every candidate runnable here. Probed live: DuckDB `HUGEINT`/`UHUGEINT` and Firebird `INT128` came back as `BigInteger` and failed into `Int128`/`UInt128`; DuckDB `LIST` (`List<T>`) failed into `T[]`; Firebird `DECFLOAT` (`FbDecFloat`) failed into `decimal`; a MySQL zero date escaped as `MySqlConversionException`; SQL Server `hierarchyid` without `Microsoft.SqlServer.Types` broke the compiled mapper (`GetFieldType` null → `ArgumentException`). **Writes:** DuckDB.NET and FirebirdClient both rejected a raw `Int128`; DuckDB.NET's `BigInteger` binding stops at ±(2^127 − 1); FirebirdClient binds `DECFLOAT` only from `FbDecFloat`, rejects `FbDecFloat` for `NUMERIC`, and its own `(FbDecFloat)decimal` throws for every integral value. The non-strict `DataReaderMapper` silently left 0/null for every one of those read failures (logged, per its contract). **Fixes:** `TypeCoercionHelper` converts `BigInteger`/`Int128`/`UInt128` with checked casts and coerces sequences element-wise into `T[]`/`List<T>`; `Int128`/`UInt128` parameters bind as `BigInteger`, or exact text where `SqlDialect.BindsWideIntegersAsText` (DuckDB); new `dialects/FirebirdDecFloat.cs` converts `FbDecFloat` exactly by reflection (reads keyed on the value's type, so `DataReaderMapper`, which has no provider options, converts it too), and `DbType.VarNumeric` marks a Firebird `DECFLOAT` column; new `SqlDialect.IsUnreadableStoredValue` (MySQL `MySqlConversionException`, SQL Server missing `Microsoft.SqlServer.Types`) makes `TrackedReader` getters throw `DataMappingException` naming the column; `TrackedReader`/`DataReaderMapper` treat a null field type as `object`; the mapper's `IsDBNull` moved inside its per-column try. Already correct: DuckDB `MAP`/`STRUCT` → `Dictionary`, PostgreSQL `INTEGER[]`/`BIT(n)`, PostgreSQL `numeric` NaN (→ `DataMappingException`), SQL Server `sql_variant`, Informix `INTERVAL`; PostgreSQL enums (`NpgsqlEnumNameLivenessTests`) and Oracle `NUMBER` beyond `decimal` (TYPE-008) were already covered. fakeDb: `UnresolvedFieldTypeColumns`. Tests: `ExoticStoredValueMappingTests`, live `DuckDbWideAndListTypeRoundTripTests`, `FirebirdInt128DecFloatRoundTripTests`, `UnrepresentableStoredValueTests`. **Not run here:** Db2 `DECFLOAT` (Db2 driver can't load locally), Snowflake (opt-in cloud), pgvector (the `postgres` image has no extension); vectors and `hierarchyid` as a value object move to TYPE-015/016; dead gateway coercion options are TYPE-017 |
| TYPE-006 | Spanner has no time-of-day column type (no `TIME`; `INTERVAL` is query-only), so a `TimeOnly` property has no native home there; decide the storage (e.g. a string `HH:mm:ss.fffffff` column) | **Decided** (maintainer, 2026-09-30): fixed-width text `HH:mm:ss.fffffff`, converted both ways by the dialect | **Done** 2026-09-30: `SpannerDialect` binds `DbType.Time` as fixed-width text `HH:mm:ss.fffffff` (and rejects a `TimeSpan` outside a day); `SpannerTimeOnlyTextTests`; `DateOnlyTimeOnlyRoundTripTests` now include Spanner (`VARCHAR(16)`), live green including the WHERE filter |
| TYPE-007 | `TypeHydrationTableCreator` has no SAP HANA or InterBase case, so `TypeHydrationTests` throw `NotSupportedException` when those opt-in databases are enabled | **Done** 2026-09-30, **not run here**: SAP HANA and InterBase DDL added to `TypeHydrationTableCreator` from testbed's live-confirmed type choices; both are opt-in and can't run in this environment (HANA 16-32 GB, InterBase node-locked license), so the first real run is still pending |
| TYPE-008 | A value a column type can't hold (e.g. Oracle `NUMBER(38)` above `decimal.MaxValue`, DECFLOAT beyond `decimal`) must throw `DataMappingException`, never truncate or default | **Done** 2026-09-30: probed live (9e28 into a `decimal`): no provider truncated, but each failed differently (Overflow/InvalidCast/Format, Informix `null` from `GetValue`, FirebirdClient in `Read`, AseClient in `ExecuteReader`). Gateway hydration now throws `DataMappingException` naming the column; `TrackedReader` reports decode failures in `Read` the same way; Informix's `null` becomes an `OverflowException` (`ReportsOutOfRangeDecimalAsNull`); Sybase's execute-time decode is declared (`DecodesResultRowsAtExecute`). fakeDb: `ColumnReadExceptions`, `OutOfRangeReturnsNullColumns`, metadata no longer read through `GetValue`. Live: `ValueOutOfRangeTests` pass on the 16 non-Db2 CI providers (FlatFile rejects the value at INSERT) |
| TYPE-009 | PostgreSQL-family ranges: only `Range<int>`/`Range<long>`/`Range<DateTime>` are registered; `daterange` (`Range<DateOnly>`), `numrange` (`Range<decimal>`) and `tstzrange` (`Range<DateTimeOffset>`) have no coercion, though `PostgreSqlRangeConverter`'s doc comment advertises `Range<DateOnly>` | **Done** (de9b0bcc, with TYPE-001): `daterange`/`numrange`/`tstzrange` registered for the PostgreSQL family; `PostgreSqlDateNumTzRangeRoundTripTests` pass live (re-verified 2026-09-30 on PostgreSQL, CockroachDB, YugabyteDB) |
| TYPE-015 | Vector columns: SQL Server 2025 `VECTOR(n)`, Oracle 23ai `VECTOR`, pgvector `vector` → `float[]` (the target-types note above); probe what each driver returns and accepts, then round-trip | **Done** 2026-09-30. Probed live: SQL Server 2025 `VECTOR` reads as text through SqlClient 6.0.2 (`[1.5000000e+000,...]`) and as `SqlVector<float>` (`Memory`) through 6.1; both reject a `float[]` parameter and convert text. Oracle 26ai (`gvenzl/oracle-free:slim`) `VECTOR` reads as `float[]`, converts text, and takes `float[]` only as `OracleDbType.Vector` (ORA-50028 otherwise). pgvector: Npgsql 9 binds `float[]` as `real[]` (assignment cast stores it) but can't read or compare `vector` without the `Pgvector.Npgsql` plugin. **Fixes:** `SqlDialect.BindsVectorsAsText` (SQL Server, Oracle) sends `float[]`/`double[]` as exact round-trip text; `TypeCoercionHelper` reads a numeric JSON array, `SqlVector<T>`, `Pgvector.Vector` and `ReadOnlyMemory<T>` into `T[]`/`List<T>`. **Limits (documented, not ours to fix):** SqlClient 6.0's text has 8 significant digits, so 69 of 4011 random floats came back one bit off (and `-0` as `0`); 6.1+ is exact. pgvector reads need `col::real[]` or the plugin via a caller-built `NpgsqlDataSource`. Oracle's harness user (SYSTEM) can't hold VECTOR tables (ORA-43853), so the live test uses `TABLESPACE USERS`. Tests: `VectorMappingTests`, live `VectorRoundTripTests` (SQL Server, Oracle, incl. Oracle array-bound batch create and `VECTOR_DISTANCE`), `PgvectorRoundTripTests` (own `pgvector/pgvector:pg17` container) |
| TYPE-016 | SQL Server `hierarchyid` as a pengdows `HierarchyId` value object (no `Microsoft.SqlServer.Types` dependency; parse the OrdPath binary or read `ToString()` server-side); today it throws `DataMappingException` unless cast to `nvarchar` in SQL | **Done** 2026-09-30 (DEC-003, additive): new public `HierarchyId` value object (`types/valueobjects/HierarchyId.cs`): parse/format, `Level`, `GetAncestor`, `IsDescendantOf`, and SQL Server's OrdPath encoding both ways (`FromSqlServerBytes`/`ToSqlServerBytes`), with `CompareTo` comparing encodings so it orders exactly as SQL Server does. Probed live (SQL Server 2025, SqlClient 6.0.2, no `Microsoft.SqlServer.Types`): `GetFieldType` null, `GetValue` throws `FileNotFoundException`, `GetDataTypeName` `master.sys.hierarchyid`, `GetBytes` returns the stored encoding; nvarchar and varbinary both convert to `hierarchyid` implicitly. Unit vectors (46 paths across all 13 label ranges, and the server's ORDER BY) come from that server; they caught three misremembered negative-range prefixes and the 48-bit layout. Writes: `SqlDialect.CreateDbParameter` sends the text form (the encoding when declared `DbType.Binary`). Reads: `SqlDialect.GetUnresolvedColumnType` (SQL Server: `hierarchyid` → `HierarchyId`) plus a type-keyed `UnresolvedColumnReader`, used by `TrackedReader` and `DataReaderMapper` (which now resolves such columns through the tracked reader); `HierarchyIdCoercion` also takes text, bytes and `SqlHierarchyId`. `geometry`/`geography` without the assembly still throw `DataMappingException` (live test moved to `geometry`). fakeDb: `UnloadableUdtColumns`. Tests: `HierarchyIdTests`, `HierarchyIdMappingTests`, live `SqlServerHierarchyIdRoundTripTests` |
| TYPE-018 | MySQL spatial (`Geometry`/`Geography` value objects) cannot be written through the gateway: MySql.Data fails server-side, MySqlConnector refuses the parameter client-side (`NotSupportedException`, "Parameter type Geometry is not supported"), escaping unwrapped. `MySqlSpatialRoundTripTests` characterizes the failure. Fix: bind WKB with `ST_GeomFromWKB(?, srid)` (or the dialect's equivalent) so neither driver sees a spatial parameter type | **Fixed** (2026-10-01) test-first: MySQL/MariaDB/Aurora MySQL had no spatial mapping, so the value object reached the driver; Geometry/Geography now bind and read the server's internal format (4-byte little-endian SRID + WKB) via MySQL-family coercions and `SpatialConverter`, with a new 2D `WellKnownTextEncoder` (Point...GeometryCollection; Z/M refused). `MySqlSpatialBindingTests` (8), seven stale unit tests that asserted the UTF-8-WKT bug updated; `MySqlSpatialRoundTripTests` now round-trips live on MySQL and MariaDB |
| TYPE-019 | Reading a PostgreSQL `jsonb` column back into a `JsonValue` property does not reproduce the written JSON (3.0's `PostgreSqlAdvancedTypeRoundTripTests` line 182, after REV-023 fixed the write). The rest of that test (ranges, network types, interval, hstore round trips) is unverified on 2.0.6 until this passes; TYPE-002's live type matrix should cover all of them | **Fixed** (2026-10-01) test-first: the compiled mapper deserialized jsonb text into the JsonValue struct (no settable properties), giving an empty default; it now constructs `new JsonValue(text)`, and `TypeCoercionHelper.CoerceJsonValue` does the same (`JsonValueColumnReadTests`, 4 databases). 3.0's `PostgreSqlAdvancedTypeRoundTripTests` is back in IntegrationTests and passes live (JSON, arrays, ranges, inet/cidr/macaddr, interval, hstore) |
| TYPE-020 | PostgreSQL user-defined `ENUM` columns (3.0): 2.0.6 sends a C# enum property untyped, which covers INSERT/UPDATE. Still failing: a `string` property, a MERGE upsert on PostgreSQL 15+ (its `VALUES` list types the value as text) and `WHERE` in user SQL. Proposal: an optional type name on the column (e.g. `[Column(..., ProviderTypeName = "mood")]`) that the PostgreSQL dialect sets as the parameter's `DataTypeName` (or `CAST`s to), so every path works. Informix needs the same: `TEXT` binds only from an `IfxType.Text` parameter (a VARCHAR refuses it), `BSON` needs `::JSON::BSON` on write and `::JSON` on read, and a `BOOLEAN` column compares only with `'t'`/`'f'` text while `bool` binds as SMALLINT (all confirmed live). Snowflake `VECTOR` too: Snowflake.Data can't bind it and Snowflake accepts only `PARSE_JSON(:p)::VECTOR(FLOAT, n)`, which needs the declared type. Also Informix `ROW` (reads as literal text; a structure needs the declared fields) and HANA `ARRAY`, whose only write is an `ARRAY(?, ?, ...)` constructor with one parameter per element: the driver refuses array parameters and HANA converts no text or binary (confirmed live 2026-10-03). | **Done** 2026-10-05 (was Open (3.0); user decision 2026-10-02). **PostgreSQL MERGE/batch case fixed** 2026-10-04 without a type name (WRT-007); a `string` property, `WHERE` in user SQL and the Informix/Snowflake/HANA cases remain. **2026-10-05**: declared column types, learned by a once-per-table zero-row probe (`SqlDialect.NeedsDeclaredType`/`DeclaredTypeOf`, `BaseTableGateway.EnsureDeclaredTypesAsync`; Build* never query; a failed probe changes nothing; fakeDb gained `fakeDbColumn`/`fakeDbDataReader.Columns`). Consumers so far: PostgreSQL `string` into a non-text column (live PG 60/60, CockroachDB 44/44, YugabyteDB 59/59) and C# enum values in user SQL sent by name (`DeclaredColumnTypesTests`, `PostgreSqlEnumParameterTests`); Informix `TEXT` (`IfxType.Text`), `BSON` (`::JSON::BSON` / `::JSON`), `BLOB`/`CLOB`/`BYTE` (WRT-006) and `HOUR TO FRACTION(n)` (TYPE-022), live type matrix 35/35. HANA `ARRAY` (2026-10-05, live: HANA type matrix 34/34, suite 339 passed): JSON text through `ARRAY(SELECT V FROM JSON_TABLE(?, ...) ORDER BY O)`, a null array rewritten to `NULL` in `HanaDialect.PrepareCommandAsync`, reads decoded by `HanaArrayCoercion` (`HanaArrayTests`). Snowflake `VECTOR` (2026-10-05, live type matrix): `PARSE_JSON(:p)::VECTOR(FLOAT|INT, n)` with `n` set from each value in `SnowflakeDialect.PrepareCommandAsync`, since the driver reports no dimension (`SnowflakeVectorTests`). Informix `ROW` closed as documented (2026-10-05, live): the driver reports a ROW column only as `ROW`, with no fields, so no structure mapping is possible from metadata; string literals read and write (advanced-types.md). Remaining: nothing in 2.0.6 — `WHERE` in user SQL needs no library change beyond what's documented (PostgreSQL enums by name, Informix `BOOLEAN` with `'t'`/`'f'`) |
| TYPE-021 | Oracle `SDO_GEOMETRY`: an Oracle object type that ODP.NET reads only through a custom UDT class (`OracleCustomTypeMappingAttribute`); `Geometry`/`Geography` aren't mapped there. Options: write with `SDO_UTIL.FROM_WKBGEOMETRY(@p)` via `RenderColumnArgument`, read by selecting `SDO_UTIL.TO_WKBGEOMETRY(col)` (gateway SELECT lists would need a per-column read expression), or ship a UDT class behind a reflection bridge. | **Done** 2026-10-04. Probed live on Oracle Free 23ai (the full image; slim has no Spatial, ORA-00902): `FROM_WKBGEOMETRY` and `SDO_GEOMETRY(blob, srid)` were no more exact than text (every path keeps 15 significant digits), so values go as EWKT, bound as a CLOB (as VARCHAR2 a long one is ORA-01461). The value is built by `SDO_GEOMETRY(wkt, NULLIF(srid, 0))` in a scalar subquery (one positional marker) and read as `'SRID=' \|\| JSON srid \|\| ';' \|\| TO_WKTGEOMETRY` (no table alias needed). **Changes:** `OracleDialect.RenderColumnArgument`/`NullParameterDbType`, a new internal `SqlDialect.RenderColumnSelect` used by gateway SELECT lists, the Oracle `SpatialConverter` arm and `OracleDialect.CreateDbParameter` (EWKT through the new `ExtendedWellKnownText`/`WellKnownBinaryDecoder`, bound as a CLOB), EWKT parsing in `GeometryCoercion`/`GeographyCoercion`. It also fixed two Oracle gaps that any rendered column would hit: the array-bound batch insert and the batch MERGE source ignored `RenderColumnArgument`, and a NULL in the MERGE source's UNION ALL is typed as text. Tests: `OracleSpatialTests`, `WellKnownBinaryDecoderTests`; the catalog has `SDO_GEOMETRY` (both types) and the integration fixture uses `gvenzl/oracle-free:23.26.2-full-faststart`; Oracle type matrix 37/37 live |
| TYPE-022 | Driver defects found by the type matrix, worked around nowhere because the driver gives no exact path: Informix.Net.Core truncates a `TimeSpan` bound to `DATETIME HOUR TO FRACTION(n)` to whole seconds (an `IfxDateTime` writes it exactly but then never matches in `WHERE`; text with a fraction errors on `HOUR TO SECOND`); re-probed 2026-10-04: an `IfxDateTime` parsed HOUR TO FRACTION(5) also never matches in `WHERE`, even with a whole-second value; `CAST(text AS DATETIME HOUR TO FRACTION(5))` writes exactly and truncates into HOUR TO SECOND, but it reaches only gateway SQL, so exact writes would stop matching the plain (truncated) `TimeSpan` parameters existing queries use — **gateways fixed 2026-10-05**: with the declared type (TYPE-020) the gateways write `CAST(? AS DATETIME HOUR TO FRACTION(n))` from `'hh:mm:ss.'` + n digits (truncated), live matrix exact; a `TimeSpan` parameter in user SQL is still truncated by the driver (documented: bind the same CAST of text); AdoNetCore.AseClient 0.19 truncates `BIGDATETIME` to milliseconds on write, decodes it a few microseconds off on read (`.123456` reads as `.1229952`) and can't read `BIGTIME` ("Unsupported data type 188"); — **worked around 2026-10-04** (probed live): `DateTime2`/`DateTimeOffset` parameters bound as microsecond text (implicit conversion into BIGDATETIME exact and into DATETIME as before, writes and WHERE alike); `DbType.Time` columns written as `CONVERT(BIGTIME, text)` (a TIME column accepts it the same); gateway reads select `CONVERT(VARCHAR(26), col, 140)` / `CONVERT(VARCHAR(15), col, 137)` through `RenderColumnSelect`; new `SqlDialect.MarksColumnParameter` lets the compiled binder mark time columns. Remaining: a plain `TimeSpan` parameter in user SQL is still truncated by the driver (BIGTIME refuses implicit text). `SybaseAseBigTemporalTests`; live ASE matrix 36/36, ASE suite 339 passed; Sap.Data.Hana.Net 2.29 truncates `TIMESTAMP` (7 digits in HANA) to microseconds on write and read; — **worked around 2026-10-04** (probed live): `DbType.DateTime`/`DateTime2` parameters bound as 7-digit text (TIMESTAMP exact, SECONDDATE/DATE as before, writes and WHERE alike) and gateway reads select `TO_VARCHAR(col, 'YYYY-MM-DD HH24:MI:SS.FF7')`; `HanaTimestampPrecisionTests`, catalog sample now 7 digits, live HANA suite 339 passed; DuckDB.NET 1.5.6 can't read a negative INTERVAL back as a `TimeSpan` ("total days value is larger than 2147483647"; found with WRT-008, 2026-10-03) — **worked around 2026-10-04**: the driver's `GetProviderSpecificValue` returns the stored `DuckDBInterval` (Months, Days, signed Micros as `ulong`), which `DuckDbDialect` converts exactly through the new `SqlDialect.ReadsResolvedColumnsByDataTypeName` (months fail as `DataMappingException`; the driver silently drops negative months); fakeDb's `fakeDbInterval` emulates the driver, `DuckDbIntervalReadTests`, catalog `INTERVAL (negative)`, live DuckDB 340/340; InterBaseSql.Data.InterBaseClient 10.0.3 resolves `NONE` to the system code page when .NET code pages are registered first (worked around: `DriverCharsetPin`). **`Charset=UTF8` re-probed 2026-10-05** (live, raw ADO.NET and the gateways; 10.0.3 is still the newest driver): it and `UNICODE_FSS` round-trip `UTF8` and `ISO8859_1` columns and `UTF8` text BLOBs exactly. The earlier "fails for every column charset" record was wrong. What fails is non-ASCII text in a `NONE` column, whose fetch the server rejects ("string truncation"; the default charset, pinned to UTF-8, takes any text there), and a `CHAR(n)` value too long in bytes, which the driver reports as an `ArgumentException` from `Buffer.BlockCopy` rather than a truncation error. Both documented in advanced-types.md; the second is for the upstream report. | **Done** 2026-10-05 as far as pengdows reaches. Driver limits left, documented: Informix and ASE `TimeSpan` parameters in user SQL, the InterBase `CHAR(n)` overflow error. Upstream reports drafted, not filed |
| TYPE-017 | `BaseTableGateway._coercionOptions` (provider = dialect's `TypeMappingProvider`) is computed but never reaches the compiled mapper, which calls `TypeCoercionHelper.Coerce` with `null` options, so provider-scoped `CoercionRegistry` entries never apply during hydration (none are registered today). Either thread the options through or delete the dead field and the provider-scoped registry path | **Done** 2026-09-30: threaded through. `CompiledMapperFactory.Create` takes the gateway's `TypeCoercionOptions`, so hydration now coerces with the same provider as `SqlContainer`'s scalar reads and parameter writes (before, a provider-scoped entry applied to `ExecuteScalar` but not to an entity property). No behavior change today: nothing registers a provider-scoped coercion, `TimePolicy` is the default on both paths, and every advanced converter's read ignores the provider. `DataReaderMapper` has no dialect and still coerces provider-neutrally. Test: `GatewayProviderScopedCoercionTests` |
| TYPE-010 | **pengdows.flatfile bug:** `TimeOnly` was written as `HH:mm` (seconds lost) and `DateTime` as `G` (fractional seconds lost; a UTC value also came back local) | **Done** (2026-09-29): fixed in pengdows.flatfile 9b7a2ba (round-trip `O` format, `DateTime` read with `RoundtripKind`), published as 0.2.1-preview.2 through the repo's new Trusted Publishing workflow. testbed references 0.2.1-preview.2 on both branches (3.0's testbed switched from a ProjectReference to the sibling repo to the same package as 2.0.6); FlatFile type tests pass live on both, `TimeOnly` included |
| TYPE-011 | Moved to HARN-007 (not a type issue) | Moved |
| TYPE-013 | **MySQL rounds fractional seconds a column can't hold** (its documented default): `TimeOnly` 23:59:59.9999999 was stored in `TIME` as 24:00:00, which no `TimeOnly` can read back, and a `DATETIME` crossed into the next day. TiDB does the same | **Fixed** 2026-09-29 (2.0.6, maintainer decision): MySQL/Aurora MySQL 8.0.8+ sessions add `sql_mode` `TIME_TRUNCATE_FRACTIONAL`, so writes truncate like MariaDB, PostgreSQL, Firebird and SQL Server (live: 23:59:59; `DATETIME(3)` 23:59:59.999). **TiDB rejects the mode** (ERROR 1231, live on v7.5.1) and keeps rounding: declared as `SqlDialect.RoundsFractionalSecondsOnWrite` (also MySQL before 8.0.8); the test asserts the read-back fails loudly there. Tests: `MySqlFractionalSecondTruncationTests`; fakeDb gained `fakeDbFactory.ServerVersion` (version queries honor it) and a SingleStore detection answer |
| TYPE-014 | **A `TimeSpan` outside a day into `TIME` became a different value**: Sybase ASE stored -01:00:00 as 23:00:00, Informix stored 24:00:00 as 00:00:00 (live), and pengdows.flatfile stored -01:00:00 then couldn't read it back | **Fixed** 2026-09-29 (2.0.6): `SqlDialect.TimeColumnHoldsOnlyATimeOfDay` (Sybase ASE, Informix, FlatFile) rejects such a value with `ArgumentOutOfRangeException` before binding (`TimeOfDayWrapGuardTests`). Other engines reject it themselves (PostgreSQL, Firebird, DuckDB, Oracle, SQL Server via `OverflowException`) or hold it (MySQL `TIME` is ±838 h). Upstream: pengdows.flatfile should validate TIME on write (FF-DEF) |
| TYPE-012 | **Informix.Net.Core bug:** `IfxDataReader.GetInt64` throws `InvalidCastException` for a BIGSERIAL column, although `GetFieldType` reports `Int64` and `GetValue` returns an `Int64` (SERIAL8, INT8 and BIGINT read fine; probed live 2026-09-29 against the 15 developer image). The compiled mapper calls `GetInt64` for an `Int64` field, so any entity keyed by BIGSERIAL (Informix's usual id type) failed to load | **Fixed** 2026-09-29 (2.0.6): `SqlDialect.ReadsInt64ThroughGetValue` (internal; Informix only), so `TrackedReader.GetInt64` unboxes `GetValue`; fakeDb emulates the quirk (`fakeDbDataReader.GetInt64RejectedColumns`); live Informix passes |

## PostgreSQL types the core doesn't have (TYPE-023 to TYPE-029, listed 2026-10-30)

**Goal:** the core should handle every PostgreSQL type a column can hold, so these are gaps in pengdows.crud, not only in the
EF provider (`pengdows.efcore.adonet`). Found by the shared EF Core 10 conformance suite against PostgreSQL 17 (1,274 cases; each
native type is a probe case). Checked against the core sources on 2026-10-30: the names below appear nowhere in
`pengdows.crud` or `pengdows.crud.abstractions`, and the core does already handle ranges (`int4range`, `int8range`, `numrange`,
`daterange`, `tsrange`, `tstzrange`), `bit` (`BitArray`), `cidr`, `inet`, `macaddr`, `pg_lsn`, `timetz`, and `money`.

| ID | Item | Status |
|---|---|---|
| TYPE-023 | Geometric types `point`, `lseg`, `path`, `box`, `line`, `circle`, `polygon`, and their arrays. Npgsql's `NpgsqlPoint` and related types are the CLR side, but the core has no mapping. Each type fails its probes (6 to 8 cases each) | Open |
| TYPE-024 | Text-search types `tsvector` and `tsquery`, and their arrays (`NpgsqlTsVector`, `NpgsqlTsQuery`). 6 to 8 cases each | Open |
| TYPE-025 | Object-identifier types `oid`, `regtype`, and `regconfig` read as `uint`. The core reads them as `Int64`, which Npgsql refuses (6, 6, and 4 cases). System-column types `tid` and `cid` (8 and 6 cases) need the same decision | Open |
| TYPE-026 | `xid8` (`ulong`) and `jsonpath` (`string`), written with the parameter typed as the column. The EF provider already does this (`PostgreSqlNamedTypeMapping`); the core has neither type | `xid8`: **Done** 2026-11-05 (a declared `NativeType`, PostgreSQL family; YugabyteDB excepted, see the upstream defect in advanced-types). `jsonpath`: Open |
| TYPE-027 | Multirange types `int4multirange`, `int8multirange`, `nummultirange`, `datemultirange`, `tsmultirange`, `tstzmultirange` (6 cases each) | Open |
| TYPE-028 | Arrays of types the core already handles: `int4range[]` and the other scalar range arrays (6 each), `cidr[]` (6). Arrays of ranges are where EF's model finalization refuses a range element mapping, so the core needs the element mapping first | Open |
| TYPE-029 | `bit varying` (`varbit`) and its arrays. The core maps `bit` to `BitArray` but nothing for `varbit` (6 cases each, including `bit[]` and `bit varying[]`) | Open |
| TYPE-030 | Oracle VARRAY (`SQL array`) written and read through the library (JSON_TABLE / COLLECT / CAST; JSON_ARRAYAGG RETURNING CLOB). Closed 2026-11-09. | Done |
| TYPE-031 | MySQL 9 and MariaDB 11.7 `VECTOR` round-trip through the library (STRING_TO_VECTOR / VECTOR_TO_STRING; VEC_FromText / VEC_ToText). The default images are now mysql:9.7 and mariadb:11.8, and the fidelity matrix declares the cells. Closed. | Done |
| TYPE-032 | pgvector and PostGIS on Aurora PostgreSQL: declared from Aurora's own probe, verified on a live cluster. The default PostgreSQL image still lacks both extensions. Open: a second testbed entry or a switch of the default. | Open (decision) |
| TYPE-033 | SAP HANA `REAL_VECTOR` (cross-reference B71, V). Out of scope: no HANA Express build we can pull has the type (2.00.076, 2.00.082, 2.00.088), and the vector-capable HANA is SAP HANA Cloud, which has no Docker image. Refused, documented in docs/advanced-types.md, "Refused by design". | Out of scope (refused) |
| TYPE-034 | SAP ASE native `POINT` / `LINESTRING` / `POLYGON` (cross-reference N). The ASE 16 probe refuses all three ("Can't find type"). The refusal is validated against SAP ASE documentation (confirmed 2026-11-11) and the probe. | Refused (validated: SAP ASE documentation and probe) |
| TYPE-035 | Db2 12.1 native JSON (cross-reference R) and the Db2 / Informix security labels (need an access policy). Not tested. | Open |
| TYPE-036 | Application converters (escape hatch): `IProviderValueConverter<T>` and `ProviderValueConverters.Register<T>`. Drafted during 2.0.6 and removed before release: users never write type hooks (maintainer goal, 2026-09-29). Composite types (DuckDB `STRUCT`, Informix `ROW`) are a gap, not an application hook. | Removed (not shipped) |

**Already in the core, failing only in the EF provider:** `bit`, `pg_lsn`, `timetz`, `money`, the scalar range types, `cidr`,
`inet`, `macaddr`/`macaddr8`. The EF provider needs its own mappings for those; the core already has the CLR side and the
binding rules, so the EF provider should copy them from here rather than from another source.

## Type-handling performance review (PERF-*, 2026-10-02, branch 2.0.6)

Three read-only reviews (parameter binding, gateway hydration, DataReaderMapper and coercion) found 27 candidates. Each fix below has a red test first. The "before" and "after" numbers are per value, measured with a fakeDb PostgreSQL BenchmarkDotNet run (scratch, not in the repo). Each suspect cell is paired with its typed fast path.

| ID | Finding | Status |
|---|---|---|
| PERF-001 | **Correctness:** the gateway's hot plan slot stored the plan and its recordset shape in two fields. A load racing a load of another shape could get the other shape's plan, so values landed in the wrong properties, silently when the column types matched (gateways are singletons) | **Fixed:** the plan carries its shape, one reference. `RecordsetPlanConcurrencyTests` failed within 150 ms before the fix |
| PERF-002 | DataReaderMapper: `BigInteger`/`Int128`/`UInt128` into `decimal` threw and caught an exception per value (`DecimalCoercion` → `Convert.ToDecimal`) | **Fixed:** per-value cost dropped sharply (figures removed: scratch run, not committed). `WideIntegerDecimalCoercionCostTests` counts first-chance exceptions |
| PERF-003 | DataReaderMapper: string-stored enums used reflection per value (`MakeGenericType` + `MethodInfo.Invoke`) | **Fixed:** a parser delegate is cached per enum type (figures removed: scratch run, not committed) |
| PERF-004 | Every decimal parameter: `DecimalHelpers.Infer` allocated (`GetBits`) and divided once per digit; the trailing-zero trim added another `GetBits` and a second box | **Fixed:** `Infer` works on the integer mantissa with no allocation (checked against the old algorithm on 5,000 random values), and the value is trimmed before boxing. figures removed: scratch run, not committed |
| PERF-005 | TYPE-002 regressions on every provider: a decimal column into `double` (ODP.NET fallback) and, in DataReaderMapper, a `DateTime` column into `DateTimeOffset` (Snowflake fallback) boxed every value through the general coercion | **Fixed:** `NumericFieldReader.ReadDouble` is typed (`GetDecimal`); the DateTimeOffset branch is gated on `SqlDialect.ReportsOffsetTimestampsAsDateTime` (Snowflake). Gateway gap to its twin narrowed (figures removed: scratch run, not committed) |
| PERF-006 | Provider metadata stamped by uncached reflection per parameter/command: PostgreSQL enum, JSON and Guid (`AdvancedTypeRegistry.SetEnumProperty` also allocated a `params` array), Spanner Guid, Oracle `BinaryDouble`/`BinaryFloat` and `InitialLONGFetchSize` | **Fixed:** new `ProviderPropertySetter` compiles one setter per (type, property, value), allocation-free. PostgreSQL Guid parameter cost reduced (figures removed: scratch run, not committed). fakeDb gained `EmulatesOracleParameterMetadata` |
| PERF-007 | Gateway: a `long` column into a `decimal`/`double` property (Snowflake beyond-Int64 fallback) boxed through `GetValue` and the general coercion for every provider | **Fixed:** typed `WideIntegerFieldReader.ReadDecimal`/`ReadDouble`. Gap to twin closed (figures removed: scratch run, not committed) |
| PERF-008 | fakeDb: every `GetValue`/typed getter copied the row's keys into a new array, which polluted allocation tests and benchmarks | **Fixed:** keys cached per row (`FakeDbDataReaderAllocationTests`) |
| PERF-009 | `TrackedReader.Read`/`ReadAsync`: a clock read and two interlocked operations per row, though only the first row's timestamp is used | **Fixed** (2026-10-03): `TrackedReader.Read`/`ReadAsync` use plain fields (one consumer) and read the clock only until the first row is timestamped; rows-read and time-to-first-row stay pinned by `TrackedWrapperTests`/`DatabaseMetricsTests` |
| PERF-010 | Spanner arrays/uuid: an exception per row (`GetValue` refused, then a reflection fallback with an `object[]` and boxed elements) | Fixed: each plan column learns the provider's refusal once (GuidColumnReader, ValueArrayColumnReader<T> with typed GetFieldValue<T?[]>, no reflection); 50 rows went from 100 caught exceptions to 2. Live probe: Npgsql on Spanner refuses GetValue for int8[] even with no nulls; InterBase also reports System.Array but GetValue works, so the field type alone can't decide. Live: Spanner 19/19, InterBase 14/14 |
| PERF-011 | Vector/sequence coercion (`TryCoerceSequence`): `MakeGenericType`, `Activator`, provider-vector reflection and a full coercion per element, per row (a 1536-dimension embedding pays about 1.5k string allocations) | **Fixed** (2026-10-03): a typed builder per element type replaces the Activator-built List + boxed IList.Add + copy; elements already of the target type are copied as-is (what Coerce returns for them; DateTime/DateTimeOffset/object excluded). 1536 floats `List<float>`→`float[]` got much cheaper (figures removed: scratch run, not committed). Cross-type (`List<double>`→`float[]`) is still one `Coerce` per element, kept on purpose, since a hand-typed numeric loop would bypass the coercion registry and TYPE-008 range rules. Results pinned element-wise against `Coerce` (`SequenceCoercionTests`) |
| PERF-012 | Batch create/update extract each cell twice (once to build SQL, once to bind), so JSON is serialized twice; `AppendBatchValue` allocates a marker per cell | **Fixed** (2026-10-03): batch create/update read each chunk's cells once (`BaseTableGateway.ExtractBatchCells`; the dialect's SQL builder and the binding loop share them), on both gateways (`BatchCellExtractedOnceTests`: 6 → 3 reads for 3 rows; batch upsert already read once); `AppendBatchValue` appends marker pieces instead of building a 56 B string per cell (`BatchValueMarkerAllocationTests`) |
| PERF-013 | `BuildCreate`'s fast path clones the template's parameters, then discards them and the cached command text; INSERT/UPSERT text is rebuilt per call | **Fixed** (2026-10-03): the template path copies only the query (`SqlContainer.CloneQueryOnly`), the per-dialect template/binder caches take an allocation-free `TryGetValue` path before `GetValue` (whose closures were allocated on every hit, for every gateway operation), and the binder fills a thread-static scratch list. BuildCreate time and allocation for 5 columns roughly halved (figures removed: scratch run, not committed); no more than the same INSERT built by hand (`BuildCreateAllocationTests`) |
| PERF-014 | Per call: the unresolved-column path throws twice per column (`GetFieldType` asked twice); DataReaderMapper's plan lookup allocates arrays and a closure; `new T()` compiles to `Activator.CreateInstance<T>` | **Fixed** (2026-10-03): `DataReaderMapper` finds a cached plan without allocating (the `GetOrAdd` closure is built only on a miss; `DataReaderMapperPlanLookupAllocationTests`) and creates rows through a compiled constructor instead of `Activator.CreateInstance<T>`. The "asked twice" item did not reproduce at HEAD on cached-plan calls (raw reader, tracked reader, gateway: one ask per call, `UnresolvedColumnFieldTypeTests`); the second ask happens only when a plan is built |
| PERF-015 | Smaller: the pooled parameter reset uses `PropertyInfo.SetValue`; `IsParameterTimingEnabled` reads an environment variable per parameter when Debug logging is on; `EnumMappingCache` does two dictionary lookups per enum value; `ParameterNamePattern` builds a new `Regex` per access | **Fixed** (2026-10-03): provider-specific resets are compiled typed assignments (figures removed: scratch run, not committed; behavior pinned by `SqlDialectParameterPoolingTests`, incl. a refused setter); the parameter-timing flag is read once per dialect; `EnumMappingCache` uses a per-enum static holder (one lookup); `ParameterNamePattern` returns one cached Regex instead of compiling a new one per access |

## Code review of 2.0.6 vs `main` (2026-09-29, Abrash/Schneier/Martin/Holub/Carmack rubric)

Reviewed as a whole against `main` (merge base c8835796), not per commit. Every finding was fixed
test-first on 2.0.6 (uncommitted at time of writing) unless marked withdrawn. 3.0 takes the same
fixes (DEC-005 rule), adapted where 3.0 differs.

| ID | Finding | Outcome |
|---|---|---|
| REV-001 | P0: CI red, `CreateAsync_NonReturningProviders_InsertsSuccessfully` fails on FlatFile and Informix (GEN-001) | **Fixed**: GEN-001 (see its row); live green on both |
| REV-002 | P0: a cancelled write skipped its compensating ROLLBACK (it ran with the caller's cancelled token), leaving Firebird's implicit transaction and row locks on the pooled connection | **Fixed**: the rollback runs with `CancellationToken.None` (`FailedWriteRollbackCancellationTests`) |
| REV-003 | P0: hidden per-operation cost under `PreventDatabaseUnload`: every checkout and release locked and copied the sentinel list (`IsSentinel` also ran LINQ with a closure) | **Fixed**: copy-on-write sentinel array read with `Volatile.Read`, allocation-free `IsSentinel` loop (`SentinelSnapshotAllocationTests`); `benchmarks/CrudBenchmarks/SentinelHotPathBenchmarks.cs`: figures removed (no committed results artifact; see the table below) |
| REV-004 | P0: silent failure paths: lock-release failures ignored in `SqlContainer`; bare catches in the pooled-parameter reset, sentinel/persistent disposal, data-source disposal, tenant shutdown, dialect detection | **Fixed**: lock-release failures log at Warning, and locks release after rollback and cleanup (`SqlContainerLockReleaseTests`); best-effort disposal logs at Debug (`BestEffortDisposalLoggingTests`, `TenantRegistryShutdownLoggingTests`); the pooled-parameter reset is tried once per dialect and logged (`SqlDialectPooledParameterResetTests`); detection failure logs a Warning (`PreventDatabaseUnloadDetectionFailureTests`). A later sweep of dialect code found one more, `FirebirdDialect.ResetConnectionPoolForDdl`, now logged (`FirebirdPoolResetLoggingTests`) |
| REV-005 | P1: `SavepointAsync` now throws `NotSupportedException` where 2.0.5 returned silently | **Withdrawn**: 2.0.5 silently no-op'd `RollbackToSavepointAsync` too, so callers believed work was undone when it wasn't; the throw is the bug fix |
| REV-006 | P1: `DatabaseType == Db2` branch in `TableGateway.Core.cs` | **Fixed**: internal `SqlDialect.InsertReturningWrapsEntireStatement` (`InsertReturningWrapsStatementTests`) |
| REV-007 | P1: the `PoolGovernor` queue cap became the default in a patch release (callers beyond max(8 x slots, 32) rejected at once, where 2.0.5 waited up to `PoolAcquireTimeout`) | **Fixed** on 2.0.6: no cap unless `MaxQueuedReads`/`MaxQueuedWrites` is set (`DatabaseContextQueueCapDefaultTests`); 3.0 keeps the cap as its default |
| REV-008 | P2: dead `useAsyncDisposal` branch (sync-over-async) in `ScheduleBackgroundShutdownDisposal` | **Fixed**: parameter and branch removed |
| REV-009 | P2: `DateOnly`/`TimeOnly` conditions relied on `is ... or` precedence | **Fixed**: parenthesized |
| REV-010 | P2: data-source rebuild compares strings with Ordinal but decides reader/writer sharing with OrdinalIgnoreCase | **Withdrawn**: the sharing decision matches construction's own OrdinalIgnoreCase comparison; see the threat note |
| REV-011 | P2: context lock released before the failed-write rollback in both `finally` blocks | **Fixed** with REV-004 (release order) |
| REV-012 | P2: `_sentinelRepairAsyncLock` disposed while a repair may hold it | **Withdrawn**: unreachable, the context never disposes the strategy; `SentinelRepairDisposalRaceTests` kept as a guard |
| REV-013 | P2: sentinel state split between `DatabaseContext` and the strategy | **Fixed** in part: sentinel membership (`IsSentinel`) now lives with the list in `DatabaseContext`; the repair locks stay in the strategy |
| REV-014 | P2, carried over from `main`: public test-only constructor, static mutable test hook, test extensions in the production assembly | **Fixed**: constructor `internal`, hook per instance, extensions moved to `pengdows.crud.Tests` |
| REV-015 | P2: eleven single-line control-flow statements in tests/testbed | **Fixed**: braced |
| REV-016 | Missing evidence: benchmark for the sentinel hot path | **Done**: `SentinelHotPathBenchmarks` (numbers below) |
| REV-017 | Missing evidence: threat note for connection-string handling (data-source rebuild, DDL pool reset) | **Done**: below; new test `SecurityRegressionTests.ConnectionString_AfterPreventDatabaseUnloadRebuild_IsStillRedacted` |
| REV-018 | Missing evidence: adversarial type mapping (`DateOnly.MinValue`/`MaxValue`, 7-digit `TimeOnly` fractions, negative and 24 h+ `TimeSpan` in `TIME`) | **Done**: three live tests in `DateOnlyTimeOnlyRoundTripTests` (round-trip exactly or reject clearly, never a different value). They found TYPE-013/014; all pass live on the 16 CI providers except Db2 (not runnable locally, HARN-008) |
| REV-019 | Follow-up from the dialect sweep (not a review finding): bare `catch` fallbacks that return a default without logging: connection-string parse fallbacks in `ConnectionPoolingConfiguration`, `PoolingConfigReader`, `SqliteDialect.ExtractDataSourcePath`, and probes `SqlServerDialect` compatibility level, `SqliteDialect.GetProductNameAsync`. A malformed string passes through unchanged and the provider reports it; a failed probe falls back to a default | **Decided** (maintainer, 2026-09-30): keep the fallbacks, log the swallowed exception at Debug | **Done** 2026-09-30 (maintainer: log at Debug): the fallbacks stay; each logs the swallowed exception at Debug — the pooling helpers through the calling context's logger (new optional `logger` parameter), `PoolingConfigReader` through the dialect, the SQL Server and SQLite probes through their dialect (`FallbackCatchLoggingTests`) |
| REV-020 | P1: database-type checks in the gateway layer (found 2026-10-01 during UNIFY): `TableGateway`/`PrimaryKeyTableGateway` upsert compared `Product` with `SupportedDatabase.Firebird` (3 sites) and `TableGateway.Core` compared `DatabaseType` with Oracle/SQL Server for generated-key retrieval (4 sites) | **Fixed** test-first: internal `IInternalSqlDialect` capabilities with 3.0's names (`EmitsAnsiMergeSyntax`, `SupportsPureKeyUpsert`, `RequiresOutputParameterForReturning`, `RenderOutputInsertClauses`; 3.0 has the first three public on `ISqlDialect`, not semver-safe here), overridden by Firebird/Oracle/SQL Server; `MergeUpsertCapabilityTests.Gateways_NeverCompareTheDatabaseProduct` fails on any new product comparison in a gateway file. Forward-port: 3.0 already uses the capabilities; take the guard test |
| REV-021 | P1: `ProviderParameterFactory` set `NpgsqlDbType` from hard-coded numbers that no longer match Npgsql (`string[]` went out as Range\|Polygon, `int[]` and int ranges and JSONB wrong too), and MySQL `bool` got `DbType.Byte` with a raw C# `bool` value. 3.0 fixed both (22d46fb5 says "backported from 9e4bec2", but that commit never touched this file on 2.0.6) | **Fixed** test-first (found 2026-10-01 by 3.0's `ProviderParameterFactoryNpgsqlTests`, which checks the real `NpgsqlParameter`): members set by name (`SetNpgsqlDbType`), MySQL bool value converted with its DbType; unit stubs now name-matched. Live: PostgreSQL/CockroachDB/YugabyteDB/MySQL/MariaDB/TiDB/SingleStore suite 265/1 (the 1 is HARN-010) |
| REV-022 | P1: an entity with a `JsonElement` column could never be inserted: the gateways read a default-constructed entity while building their SQL templates, and serializing `default(JsonElement)` (`ValueKind.Undefined`) throws, so `BuildCreate`/`CreateAsync` failed with `TemplateInitializationException` on every database | **Fixed** test-first: `ColumnInfo` writes an undefined `JsonElement` as SQL NULL (`JsonElementColumnCreateTests`). Found 2026-10-01 by 3.0's `PostgreSqlAdvancedTypeRoundTripTests` (3.0 has the same bug: forward-port) |
| REV-023 | P0/P1: advanced value types written wrong or not at all (found 2026-10-01 by 3.0's `PostgreSqlAdvancedTypeRoundTripTests`): (a) **every `JsonValue` column was written as `{}`** on every database (silent data loss: the insert binder and `ColumnInfo` ran `JsonSerializer.Serialize` on the struct, which has no public properties); a `JsonDocument` likewise went through property serialization in the binder; (b) `default(Inet)`/`default(RowVersion)` threw while the gateways built their templates from a default entity, so no entity with such a column could be inserted; (c) `Inet`/`Cidr` on the PostgreSQL family were sent as strings with `NpgsqlDbType.Inet/Cidr`, which Npgsql rejects | **Fixed** (f2a79a3e) test-first: binder writes the JSON a JsonValue/JsonDocument/JsonElement holds, and an empty default as NULL (3.0's `SerializeJsonValue`, extended for defaults); Inet/Cidr/RowVersion defaults bind NULL; Inet/Cidr bind `NpgsqlInet`/`NpgsqlCidr` (3.0's converters, plus YugabyteDB). `JsonValueColumnWriteTests`, `DefaultValueObjectColumnCreateTests` (14 types x 5 databases), `JsonElementColumnCreateTests`. Live PostgreSQL/SQL Server/SQLite 269/0. 3.0 has (b) for Inet/RowVersion and the JsonValue `ColumnInfo` path: forward-port |

**Benchmark (REV-003/016)**, `SentinelHotPathBenchmarks`, BenchmarkDotNet short job, in-process,
net10.0, fakeDb Firebird under `Best` (PreventDatabaseUnload), 2026-09-29. HEAD be1ad024 ran the
same benchmark with its own `IsSentinel` shape (locked copy + LINQ `Any`):

| Per operation | HEAD be1ad024 | After |
|---|---|---|
| Health-check read (every checkout) | figures removed (no committed artifact) | figures removed (no committed artifact) |
| `IsSentinel` (every release) | figures removed (no committed artifact) | figures removed (no committed artifact) |

Uncontended, single-threaded; HEAD also took `_sentinelLock` on each call, so the difference under
contention is larger but was not measured.

**Threat note: connection-string handling (data-source rebuild, DDL pool reset).**
- *Entry points:* `DatabaseContextConfiguration.ConnectionString`/`ReadOnlyConnectionString` (the
  application's configuration); the library's own rewrites (application-name suffix, read-only
  parameter, pool discriminator, and under `PreventDatabaseUnload` the raised provider minimum
  pool size, after which `RebuildOwnedDataSourcesForChangedConnectionStrings` creates new data
  sources); `SqlContainer`'s DDL path, which reads the raw writer and reader strings through
  `InternalConnectionStringAccess` to suspend sentinels and reset pools; `FirebirdDialect.ResetConnectionPoolForDdl`.
- *Trust boundaries:* connection strings are operator configuration, never end-user input. The
  boundaries are library → provider (raw strings go only to the provider factory/data source) and
  library → logs, exceptions, metrics (redacted forms and hashed pool keys only).
- *Assets at risk:* credentials in the raw strings; the separation of the read-only and read-write
  roles (a read path must not get the writer's data source); other contexts' pools in the process
  (Firebird's `ClearAllPools` is process-wide).
- *Attacker goals:* read credentials from logs, exception text or metric labels; make the reader
  share the writer's data source to write through a read path; degrade other tenants by forcing
  pool churn.
- *Mitigations and tests:* raw strings have no public accessor (`GetConnection` and
  `InternalConnectionStringAccess` are internal); the public `ConnectionString` is recomputed after
  every rewrite and masks password/pwd/token keys (`SecurityRegressionTests.ConnectionString_PublicSurface_ReturnsRedactedValue`,
  `...AfterPreventDatabaseUnloadRebuild_IsStillRedacted`); governor pool keys are hashes
  (`ComputePoolKeyHash`); retired data sources are disposed with the context
  (`BestEffortDisposalLoggingTests.Dispose_DisposesRetiredDataSources`/`DisposeAsync_...`). The
  reader shares the writer's data source only when the two strings are equal ignoring case,
  the same rule construction uses; a pair differing only in the letter case of a credential would
  share. Accepted as 2.0.x behavior; a candidate for Ordinal in 3.0. `ClearAllPools` runs only before
  DDL and is process-wide (documented in `FirebirdDialect`); by the ADO.NET pool contract it
  discards idle connections and lets in-use ones finish (not separately verified against
  FirebirdClient's source), so the cost to other Firebird contexts is a reconnect.

## Code review of 2.0.6 vs `main`, second pass (2026-10-03)

Full review of `c8835796..HEAD` (all slices). The user asked for every finding to be fixed
test-first, recorded here as each lands so the work can resume from this table. Status values:
**Open** (not started), **Red** (failing test written, verified red), **Fixed** (green, full unit
suite passed on net10 and net8). 3.0 takes the same fixes after 2.0.6 ships.

| ID | Finding | Status |
|---|---|---|
| REV-024 | P0: `PreventDatabaseUnloadConnectionStrategy.RepairSentinelAsync` → `CreateSentinelConnection` → `AcquireSentinelSlot` → blocking `governor.Acquire()` inside an async path | **Fixed**: new `DatabaseContext.CreateSentinelConnectionAsync` takes the permit with `AcquireAsync`; `RepairSentinelAsync` uses it (`KeepAliveSentinelReconnectTests.GetConnectionAsync_SentinelLost_NoFreePermit_WaitsAsynchronously`) |
| REV-025 | P0: `TransactionContext.CompleteTransactionMetrics` only decrements active transactions on commit/rollback; a transaction ending neither way stays counted forever | **Fixed**: new `MetricsCollector.TransactionAbandoned()` (propagates to the parent) decrements active without counting an outcome (`TransactionContextCommitMetricsBugFixTests.CommitAsync_WhenCommitThrows_NoLongerCountsAsActive`) |
| REV-026 | P1: `TransactionContext` constructor/`CreateAsync` open the connection and take the gate outside any `try`; a gate failure (timeout/cancel) leaks the open connection and the permit | **Fixed**: open and gate acquisition wrapped; on failure the connection is released through the context (the SingleConnection strategy never disposes its persistent connection) (`TransactionBeginFailureLeakTests`, sync + async) |
| REV-027 | P1: disposing a transaction while a reader on it is active: `CompleteTransaction`'s `_reusableLocker.Lock()` throws, `DisposeManaged` only logs, so no rollback and the pinned connection is never released | **Fixed**: Dispose/DisposeAsync with an active reader now defer the rollback via `ReusableAsyncLocker.TryDeferUntilActiveReaderReleases` (sync work on the reader's Dispose, async on DisposeAsync); the deferred rollback releases the connection and records the metrics (`TransactionCompletionReaderGuardTests.Dispose_WhileReaderOpen_RollsBackAndReleasesWhenTheReaderIsDisposed` x4, `ReusableAsyncLockerTests.TryDefer*`) |
| REV-028 | P1: deferred data-source disposal (governor did not drain) skips `ReleaseUniqueConnectionStringRegistrations`, so the connection string can never be registered again in the process | **Fixed**: governors that miss the drain deadline are kept; `DisposeSharedResourcesWhenDrainedAsync` waits (no thread) for the last lease, then disposes them and the data sources and releases the claim. The CORE-026 test now asserts the claim holds only while the lease is out (`EnforceUniqueConnectionStringTests.Dispose_WithOutstandingLease_ReleasesTheClaimWhenTheLeaseReturns` sync+async, `..._WhileFirstDisposalsLeaseIsOutstanding_Throws`) |
| REV-029 | P1: DuckDB's serialized-open lock is one shared `ReusableAsyncLocker`; its held flag is per instance, so a cancelled/timed-out caller's dispose releases the semaphore held by another caller | **Fixed**: `GetConnectionOpenLock` returns a new `RealAsyncLocker` per caller over the shared gate; the shared `ReusableAsyncLocker` field is gone (`ConnectionOpenLockSharingTests`) |
| REV-030 | P1: `TenantContextRegistry` create paths: a throwing `ContextCreated` handler leaks the new context | **Fixed**: `RaiseContextCreated` disposes the context, then rethrows (`TenantContextEventFailureTests.ContextCreatedHandlerThrows_TheNewContextIsDisposed` sync+async); docs updated |
| REV-031 | P1: `TenantContextRegistry.DisposeEntry` raises `ContextRemoved` on a thread-pool work item without a catch; a throwing handler crashes the process | **Fixed**: `RaiseContextRemoved` logs a throwing handler at Error and never rethrows (`ContextRemovedHandlerThrows_OnInvalidate_IsLoggedNotUnhandled`; red was a test-host crash) |
| REV-032 | P1: `TenantContextRegistry` shutdown paths share one `try` between dispose and `ContextRemoved`, so a throwing handler is reported as a dispose failure (and vice versa) | **Fixed**: shutdown disposes in its own try, then raises `ContextRemoved` (`Shutdown_ContextDisposeThrows_ContextRemovedStillRaised`, `Shutdown_ContextRemovedHandlerThrows_IsLoggedAsAHandlerFailure`, sync+async) |
| REV-033 | P1: a gateway reads through a tenant context with its *own* dialect's coercion options (Informix LIST literals, Guid byte order, Snowflake offsets) and caches read plans by recordset shape only | **Fixed**: read plans keyed by (shape, the reader's coercion options); a context-less reader (options `Default`) falls back to the gateway's; `TypeCoercionOptions.For` returns one instance per dialect so the hot slot compares by reference (`GatewayTenantDialectReadTests`) |
| REV-034 | P1: an array/`List<T>` property read from non-array text throws a raw `JsonReaderException`, not `DataMappingException` (TYPE-008) | **Fixed**: `ParseNumericJsonArray` turns a `JsonException` into `FormatException`, which hydration reports as `DataMappingException` (`ValueOutOfRangeMappingTests.RetrieveOneAsync_TextThatDoesNotParse_*`) |
| REV-035 | P2: trailing whitespace: `CoercionBoundaryTests.cs:14`, `InterfaceDefaultMethodBehaviorTests.cs:76`, `TableGateway_RealSqliteTests.cs:247` | **Fixed**: trailing whitespace removed (`git diff --check` against `main` clean outside docs) |
| REV-036 | P2: "useAsync: false never awaits anything incomplete" is false for `SqlDialectFactory.CreateDialectCoreAsync` (always awaits `DetectDatabaseInfoAsync`) | **Fixed** (comments): the strategies' and the factory's sync wrappers now say they block on async-only version detection; the real fix is REV-044 |
| REV-037 | P2: `CreateMappingException` re-coerces with default options, so it can name the wrong column for dialect-specific reads | **Fixed**: the failing-column search uses the plan's options, and `TypeCoercionHelper.Coerce` reads collection literals when the options say so (reflection wrapper unwrapped) (`ValueOutOfRangeMappingTests.RetrieveOneAsync_DialectSpecificColumnBeforeTheFailingOne_NamesTheFailingColumn`, `Coerce_MalformedCollectionLiteral_ThrowsFormatException`) |
| REV-038 | P2: dead `BuildUpdateByKey` helpers ("not currently called") | **Fixed**: `BuildUpdateByKey`, its string `BuildSetClause` overload and `GetVersionIncrementClause` removed, with the two reflection-only tests that exercised them |
| REV-039 | Rule (user, 2026-10-03): no `SupportedDatabase` comparison or switch outside `dialects/` except the dialect-creating switch in `SqlDialectFactory` (and `DatabaseDetectionService`, which produces its input). Guard: a source-scan unit test. Sites: `TransactionContext`, `DatabaseContext`, `DatabaseContext.Initialization`, `AdvancedTypeRegistry`, `ProviderParameterFactory`, `AdvancedCoercions`, `SpatialConverter`, Interval/Inet/Cidr/Range converters, `IsolationResolver`, `DbExceptionTranslatorRegistry`, `CoercionRegistry` provider keys | **Done** 2026-10-04. Earlier: guard `NoDatabaseTypeBranchingTests`; context checks became dialect capabilities (`DialectOwnedCapabilityTests`); unreachable `ProviderParameterFactory`/`ParameterBindingRules` removed; `IsolationResolver` moved by DEC-010. Last pass: the per-database knowledge that is needed without a dialect instance now lives in an internal `DatabaseTraits` (`dialects/DatabaseTraits.cs`) that each dialect class declares through a static `Create<Name>Traits()` (families share helpers: `PostgreSqlDialect.RegisterPostgreSqlFamilyTypeMappings`/`RegisterHStoreMapping`, `MySqlDialect.RegisterJsonMapping`/`RegisterInternalFormatSpatialMappings`/`RegisterInternalFormatSpatialCoercions`, each called with the database value, so every mapping stays on exactly the databases it had: e.g. hstore on PostgreSQL+YugabyteDB, ISO interval text on PostgreSQL+CockroachDB only, nothing on Aurora PostgreSQL/Spanner). `SqlDialectFactory.CreateTraits` maps each value to its factory beside the dialect-creating switch; `DatabaseTraits.For(value)` is one array read (Unknown, combined flags and unlisted values get the Sql92 fallback, as before). The traits carry the exception translator (`DbExceptionTranslatorRegistry.Get` reads it), the `AdvancedTypeRegistry` mappings (the registry iterates `DatabaseTraits.All` once at construction; lookups unchanged), the provider-specific read coercions (`AdvancedCoercions.RegisterAll`), and wire formats the converters ask instead of naming databases (`SpatialWireFormat`, `IntervalWireFormat`, `BindsNpgsqlValueTypes`). Provider property-name constants moved to their dialects (`NpgsqlNames`, `OracleNames`, `SqlServerNames`, `MySqlNames`, `OleDbNames`). `SqlDialect.AdvancedTypes` now reads `AdvancedTypeRegistry.Shared` on access so no static initializer can capture it mid-construction. No behavior change: a before/after snapshot of every mapping key + DbType, every `TryConfigureParameter` result (generic, Npgsql and Oracle fake parameters), every converter output and every translator, for all databases, was identical. `NotYetMoved` is gone; `AllowedFiles` holds only `DatabaseDetectionService`. New `DatabaseTraitsTests` pin one traits entry per database. CLAUDE.md checklist items 2/11 updated |
| REV-040 | Flake seen once (2026-10-03, full net10 run under load): `TransactionContextDisposeRaceTests.Rollback_ConcurrentDispose_*` and `RollbackAsync_ConcurrentDisposeAsync_*` failed after 5 s; both passed alone and on the next full run (net10 and net8). Likely thread-pool start latency against the tests' 5 s `Wait`; investigate | **Fixed**: the race steps run on dedicated threads (`TaskCreationOptions.LongRunning`), so the 5 s start waits no longer depend on thread-pool injection; two clean full runs on net10 and net8 |
| REV-041 | P1 (found 2026-10-03 while reviewing REV-027 after the user flagged the locker): the transaction hands every caller one shared `ReusableAsyncLocker`; `SqlContainer` assigned it before `LockAsync` and released it in `finally`, so a command rejected behind an active reader released the *reader's* lock and the next command ran on the reader's connection (and, with REV-027, would have run the deferred rollback under the reader) | **Fixed**: `SqlContainer` keeps the context locker only after `LockAsync` succeeds (non-query and reader paths); single-owner rule documented on the class (`TransactionCompletionReaderGuardTests.SecondCommand_RejectedBehindActiveReader_DoesNotReleaseTheReadersLock` x2, `DisposedTransaction_RejectedCommandBehindReader_DoesNotRollBackUnderTheReader`) |
| REV-042 | Decision needed (found with REV-034): a `[Json]` column holding text that isn't valid JSON reads as `null`/default with no error (`CompiledMapperFactory` catches `JsonException`, "to match old behavior" since 2.0). That is the silent default TYPE-008 forbids, but throwing would make reads that succeed on 2.0.5 fail in a patch release | Fixed 2026-10-04 (DEC-008): invalid JSON fails the read with DataMappingException naming the column |
| REV-043 | Flaky under full-suite load (2026-10-03, each passes alone): `TenantRegistryShutdownLoggingTests.DisposeAsync_TenantConstructionFailure_IsLogged`; allocation comparisons `GatewayReadAllocationTests.LongColumnIntoDoubleProperty_*` (97 vs 96 B/row) and `DataReaderMapperAllocationTests.DateTimeColumnIntoOffsetProperty_*` (96 vs 87 B/row) | **Fixed**: allocation comparisons take the lowest of 5 passes (`AllocationMeasurement`); the shutdown-logging flake was a library ordering bug: `DisposeAsync` returned before the background task logged a failed construction, and now awaits it. Two clean full runs on net10 and net8 |
| REV-044 | Pre-existing (same on `main`): dialect version detection (`DetectDatabaseInfoAsync`, `GetDatabaseVersionAsync`/`GetProductNameAsync` and their overrides in about ten dialects) is async-only, so the synchronous constructor path (`SqlDialectFactory.CreateDialect`, strategies' `HandleDialectDetection`) blocks on it. Fix: a `useAsync` core like BP-311's detection probes | Fixed: DetectDatabaseInfo/GetDatabaseVersion/GetProductName take a useAsync core; the sync constructor path issues only synchronous commands (SynchronousVersionDetectionTests, every database) |

## Code review of 2.0.6 vs `main`, third pass (2026-10-03)

Fresh review of `c8835796..HEAD` (8 parallel slice reviews plus a measured de/serialization
performance pass; every P0/P1 below re-checked against the code, several reproduced). Every row is now
Fixed or Done (see its Status column); the pass opened with all of them Open.
"Live" = reproduced against the real database in the integration environment.

| ID | Sev | Finding | Status |
|---|---|---|---|
| REV-045 | P0 | Translators now route every provider error through `SqlDialect.ClassifyException`, whose message fallbacks (`Contains("deadlock")`, `Contains("serializ")`) match identifiers: PostgreSQL `column "serialized_payload" does not exist`, MySQL 1054, SQL Server 207, ORA-00904 on such names become `SerializationConflictException`/`DeadlockException` (`IsTransient=true`) where 2.0.5 threw `DatabaseOperationException` (reproduced against the 2.0.5 package). Retry loops spin on permanent errors | **Fixed**: message heuristics apply only when the provider gave no SQLSTATE and no error number other than the HRESULT (`MessageFallbackMisclassificationTests`, sync classifier and end-to-end); InterBase now classifies ISC 335544336/335544451 by code (it relied on the message fallback) |
| REV-046 | P0 | Silent integer wrap on reads (F-01): `CompiledMapperFactory.BuildConversionExpression` (gateway) and `DataReaderMapper.BuildNumericConversion` narrow with unchecked `Expression.Convert`: BIGINT 5,000,000,000 into `int` reads 705,032,704; DOUBLE 3.9e10 reads 2,147,483,647 (reproduced). Violates TYPE-008. Pre-existing on main | **Fixed**: both mappers narrow with `Expression.ConvertChecked`, so overflow raises `DataMappingException` (gateway, strict DataReaderMapper; non-strict logs and leaves default per its contract) (`ValueOutOfRangeMappingTests.*NumberTooWideForTheProperty*`) |
| REV-047 | P0 | `[Json] string` written raw by single-row writes (`CompiledBinderFactory.SerializeJsonValue` `string text => text`, REV-023) but JSON-quoted by batch/PK paths (`ColumnInfo` → `JsonSerializer.Serialize`); the raw form fails `Deserialize<string>` on read and silently reads `null` (REV-042 swallow). New | **Fixed**: the binder JSON-encodes a `[Json] string` and binds a null reference as SQL NULL, matching `ColumnInfo` (batch/PK) and the read side (`JsonColumnWritePathParityTests`); also closes REV-065's null-`[Json]` item |
| REV-048 | P0 | testbed: `CheckFail` is never counted: `ParallelTestOrchestrator` sets `Success = true` after `RunTest` returns and the JSON derives `checksFailed` from `Success`, so a failed Access/SQLite check still exits 0. New | **Fixed**: `ParallelTestOrchestrator.ApplyChecks` fails the database on any failed check, JSON reports real counts (`ParallelTestOrchestratorOutcomeTests`) |
| REV-049 | P0 | Percentile metrics: `PercentileRing.CreateSnapshot` memoizes by call count and caches an empty snapshot, so polls 2-32 report `CommandPercentilesAvailable=false`, P95 0 after commands ran (probe). New | **Fixed**: recompute only when samples changed, and then if the cache is empty, 32 new samples arrived, or 32 calls passed (`MetricsCollectorBranchTests.Percentiles_*`, existing memoization tests still green) |
| REV-050 | P1 | Read-only violations not translated (live, 2026-10-03): PostgreSQL/CockroachDB/YugabyteDB SQLSTATE 25006; MySQL/MariaDB 1792 (read-only transaction) and 1290 (`--super-read-only`); TiDB 1836; SQL Server 3906 (read-only database); Oracle ORA-01456; Informix -878; Firebird 335544361 (and InterBase, same ISC code family, unverified); Spanner `P0001 ... not allowed for read-only transactions`. All surface as plain `DatabaseOperationException`. Translated today: SQLite, DuckDB, FlatFile, Access, HANA | **Fixed**: read-only refusals classified per dialect (live-captured codes; documented ones marked) → `ReadOnlyViolationException` (`ReadOnlyViolationTranslationTests`; live `ReadOnlyRefusalTranslationTests` incl. SQL Server read-only database, MySQL/TiDB read-only modes, Firebird read-only transaction); docs/read-only-enforcement.md table |
| REV-051 | P1 | A read-intent transaction is not read-only at the database on Informix (its dialect runs `SET TRANSACTION READ ONLY`, yet the write was accepted, live) — bug. Not enforced by design/ability on Db2, DuckDB, Firebird, InterBase, SingleStore, Snowflake, Spanner, SQL Server, Sybase ASE, TiDB (writes accepted, live): document the guarantee is app-level there | **Fixed**: the read-only session statement now runs inside the transaction (it was rejected and swallowed; Informix now enforces, live), entry/reset failures log a Warning, new `SqlDialect.EnforcesReadOnlyTransactions` states where the database enforces read intent (live test asserts both outcomes on all 19 databases); fakeDb `fakeDbCommand.Transaction` now reflects a transaction set through `IDbCommand` (`ReadOnlyTransactionEntryTests`, `FakeDbCommandTransactionTests`) |
| REV-052 | P1 | `SqlDialect.ParseVersion` takes the *last* dotted number: Ubuntu MySQL `8.0.35-0ubuntu0.22.04.1` → 0.22.4.1, Aurora MySQL v3 → 3.4.0, Ubuntu MariaDB → 0.22.4.1, SQL Server on Windows → 10.0. Disables the new TIME truncation fix (>= 8.0.8), MariaDB RETURNING/OFFSET FETCH gates, SQL Server JSON support. Parse pre-existing; new features depend on it | **Fixed**: MySQL/MariaDB parse the leading version (MariaDB `5.5.5-` prefix skipped, Aurora releases mapped to their MySQL base: v3 8.0.23, v2 5.7.12), SQL Server the `- N.N.N.N` build; TiDB keeps the trailing TiDB release (its gates are keyed to it) (`ServerBannerVersionParsingTests`) |
| REV-053 | P1 | Access binds any non-`long` value declared `DbType.Int64` (e.g. `int`) as NULL (`AccessDialect.cs:350-361`). New | **Fixed**: integral values (and whole decimals) declared `Int64` bind their value; null stays NULL; others go to base validation (`AccessDialectTests.Int64_DeclaredForAnotherIntegralValue_BindsTheValue`). Unit-tested only: Access needs Windows |
| REV-054 | P1 | Compiled binder writes string enums with `ToString()`, ignoring `[EnumLiteral]` (batch/`ColumnInfo` honor it); a null nullable string-enum throws `NullReferenceException` in `BuildCreate`. Pre-existing | **Fixed**: insert and update binders write enums as ColumnInfo does (literal text for any string column type, underlying number otherwise, null → SQL NULL) (`EnumColumnWritePathParityTests`) |
| REV-055 | P1 | Failed `DatabaseContext` construction (e.g. unreachable `ReadOnlyConnectionString`) leaves the init-probe connection open and checked out (probe). Pre-existing; the new failure-cleanup contract doesn't cover it | **Fixed**: the detection connection is hoisted out of the try and disposed in the failure path (`DatabaseContextConstructionFailureCleanupTests.Construction_FailsAfterDetection_DisposesTheDetectionConnection`, sync+async) |
| REV-056 | P1 | Sync `Commit()`/`Rollback()` now run `CommitAsync().GetAwaiter().GetResult()` over the provider's real async commit: sync-over-async on every sync commit. New | **Fixed**: sync `Commit()`/`Rollback()` call the provider's sync `Commit()`/`Rollback()` through `CompleteTransactionWithWait` instead of blocking on the async path (TransactionSyncCompletionTests) |
| REV-057 | P1 | `WrapObjectName` cache moved from `ConcurrentDictionary` to `BoundedCache`, which writes shared state on every hit: 15→286 ns at 8 threads, 565 ns at 16 (measured). New | **Fixed**: `BoundedCache` hits no longer write shared state (only a miss advances the clock; a hit stamps its entry at most once per miss). WrapObjectName on 8 cores: 1/8/16 threads 31/288/571 → 13/26/46 ns (BoundedCacheLruTests) |
| REV-058 | P1 | SQLite binds `decimal` as invariant text: comparisons against expressions with no affinity (`price * qty > @min`, `SUM(x) > @t`) never match (SQLite affinity rules; not run live). New | **Fixed**: a decimal binds as a REAL when a double holds it exactly, else exact text (TYPE-002 kept); a reassigned decimal re-types the parameter, since System.Data.SQLite binds by DbType (probed live). Red→green on real Microsoft.Data.Sqlite (SqliteDecimalBindingTests); live SQLite integration identical before/after (329/1/82, the 1 = pre-existing Aurora config test) |
| REV-059 | P1 | `CoerceDateTimeFromString` tries `DateTimeOffset.TryParse` first, which assumes *local* time for an offset-less string: `"2024-01-02T03:04:05"` reads as 09:04Z on a UTC-6 host, 03:04Z on UTC (measured with TZ). Every other path treats Unspecified as UTC | **Fixed** (2026-10-03): timestamp text is parsed once with `DateTimeStyles.AssumeUniversal` (a stated offset keeps its instant; none means UTC) at all four sites: `Coerce` to DateTime and DateTimeOffset, and the typed `CoerceDateTimeFromString`/`CoerceDateTimeOffsetFromString`; the DateTimeOffset path had the same local-time bug. `OffsetlessTimestampTextTests` pin the host to America/Chicago so they fail on any machine; docs/advanced-types.md |
| REV-060 | P1 | `PostgreSqlIntervalConverter.ParseVerbose` loses the sign of negative clock text: `-01:30:00` → -30 min, `-00:30:00` → +30 min (probe). New | **Fixed** (2026-10-03): the verbose clock regex captures the sign separately and applies it to the whole clock (`-01:30:00` = −90 min, `-00:30:00` = −30 min; days keep their own sign). `PostgreSqlIntervalNegativeClockTests`; live check with the PostgreSQL batch |
| REV-061 | P1 | IntegrationTests `BaseProviders` lists FlatFile and Spanner twice (no `Distinct`): a second Spanner Omni container starts and the first leaks | **Fixed** (2026-10-03): the duplicate FlatFile and Spanner entries are gone; `IntegrationTestConfigurationTests` asserts each database is listed once, with and without every opt-in |
| REV-062 | P1 | Hidden skips / tests that can't fail: `TransactionTests` unsupported-isolation test returns green for most databases; `TypeRoundTripMatrixTests` returns green on an empty catalog; `DateOnlyTimeOnlyRoundTripTests.IsRejectedAsync` accepts any `DatabaseException` as "rejected"; `CoercionTests.AllCoercions_ShouldHandleNullValues`, `DatabaseContextModeBranchTests.WarnOnModeMismatch_ExecutesBranches`, `KeepAlive_OpenConnectionFailure_DisposesCleansUp` assert nothing | **Fixed** (2026-10-03): the isolation test checks all five levels on every database from the dialect's supported set (no early return; the historical list is kept as an extra check), live on SQLite/PostgreSQL/SQL Server/MySQL/DuckDB; the type matrix fails on an empty catalog and `DatabaseTypeCatalogTests` checks every integration database has entries; `IsRejectedAsync` accepts only value refusals (not connection/timeout/transaction/constraint/read-only/transient errors) and asserts no row was written; the mode-mismatch test asserts each warning; the null-coercion test asserts no value is invented; the KeepAlive open-failure test asserts a ConnectionException and that the connection is disposed |
| REV-063 | P1 | testbed treats any `TimeoutException` (container start or inside `RunTest`) as "unavailable" and exits 0, for always-on databases too. Pre-existing | **Fixed**: only a container-start `TimeoutException` is "unavailable", and it counts as a failure in `ExitCode` (`ParallelTestOrchestratorOutcomeTests.ExitCode_AStartupTimeout_IsAFailure`) |
| REV-064 | P1 | fakeDb (published) defaults tightened in a patch: `CreateDataSource` throws unless opted in, double `Open()` throws, `GetOrdinal(missing)` throws, `ConnectionTimeout` 15, `Database` "", pool-size validation, Sybase `GetSchema`. Decide: release notes, or gate behind 2.0.x opt-ins | Fixed 2026-10-04 (DEC-009): see DEC-009; release notes in docs/release-notes-2.0.6.md |
| REV-065 | P2 | Correctness/robustness, smaller: DuckDB classifies any message containing "read only" as `ReadOnlyViolation` (a syntax error echoing `SET TRANSACTION READ ONLY` did, live); Firebird 335544332 (bad transaction handle) → `ConnectionException` (live); `CompleteTransaction` finally steps not isolated (a throwing provider `Dispose` skips connection/gate/metrics release); version write-back stays N+1 after an enclosing rollback (document); `RestoreBatchAuditFields` O(N x chunk); null `[Json]` reference writes text `null` on single-row paths but SQL NULL in batch; SQL Server `AppendPaging` requires literal `ORDER BY`; detection probes log server errors (`SHOW SPANNER...`, `@@memsql_version`); `ConfigureSetValuedParameter` defaults unknown element types to `integer[]`; Oracle forces BINARY_DOUBLE/FLOAT (can bypass NUMBER indexes); Snowflake hybrid tables do enforce constraints; InterBase has no update-conflict classification; DuckDB translator checks open-file messages before constraints; `FirebirdZonedDateTimeInterop.TryGetTime` throws for negative offsets; DataReaderMapper unresolved setter turns NULL into default struct; `CollectionLiteralFormat.Parse` accepts `LIST{'a'x,'b'}` dropping data, `DateTime[]` literals lose milliseconds; ISO interval fraction truncation; `LargeObjectParameter` rewinds and buffers any seekable stream; `UniqueConnectionStringRegistry` roots every context; pool-key digest derived from secrets appears in exception text; stale docs (`IsolationProfile`, `TransactionModeNotSupportedException`, `ITenantContextLease`); `DbMode` value 1 may now print `PreventDatabaseUnload` | **Fixed** (2026-10-03), each test-first unless noted: DuckDB read-only matching (b2f94ec9, 50a7ccf6) and constraint-before-file-open order (ea8b39fa); Firebird 335544332 not a ConnectionException; transaction completion steps isolated (8470f41b); batch audit restore by identity (afd2badb); SQL Server ORDER BY across whitespace (964f0dcf); detection probes that don't raise server errors, live on 11 databases (4641de39); PostgreSQL arrays of unlisted element types inferred (5d359f0b); Firebird negative-offset TIME WITH TIME ZONE (b4e64f18); DataReaderMapper unresolved NULL (b108eebe); Informix collection literals (6aa9e15b); ISO interval fractions (cdbdc0c8); MemoryStream copied once + stream semantics documented (cfe2ce05); registry doesn't root contexts (5b43a98b); pool-key digest keyed per process (56061d56); Snowflake hybrid-table PK/unique/FK classification, from Snowflake's docs, not live (22ead5ce); docs: version write-back vs rollback, Oracle BINARY_DOUBLE kept (NUMBER binding truncates to 15 digits, live) with the decimal workaround, StrictConsistency on FlatFile, lease caveat, async tenant APIs, DbMode text. Earlier: InterBase classification (REV-045), null [Json] (REV-047) |
| REV-066 | P2 | Tools/CI: `TreatWarningsAsErrors` now real in fakeDb/opentelemetry/stormgate (a NuGet advisory fails the build); `id-token: write` granted workflow-wide; PGC028 per-identifier string building; Firebird runtime dir never cleaned; A/B benchmark summary drops arms missing in one run silently; analyzer package ships Roslyn as real dependencies (pre-existing) | **Fixed** (2026-10-03): NuGet advisories (NU1901-1904) stay warnings under warnings-as-errors, verified with a vulnerable package (5b4730fe); write permissions and the OIDC token only for the publish job (54503399); PGC028 resolves only identifiers that can name a blocked symbol, incl. global aliases (0b76c72f); Roslyn is a private dependency of the analyzer package (91c12980), and the analyzers were fixed rather than suppressed: code fixes in their own assembly (RS1038), release tracking (RS2008), both suppressions removed (0668804d); run-integration-tests.sh removes the Firebird runtime it provisions (9757cdb7, not executed in-session); the A/B summary lists one-arm benchmarks (verified on synthetic runs) |
| REV-067 | P2 | Tests: six near-verbatim duplicate test files (`*EdgeCaseTests` vs `CoverageGapTests_*`); fixed-delay races (`FailedWriteRollbackCancellationTests`, metrics notification `Task.Delay(50)`, testbed SQLite 500 ms); Spanner DDL "Duplicate name" accepted for CREATE TABLE | Fixed: duplicates removed (74870752); delays replaced by signals (6e9be057); SQLite probe + Spanner CREATE INDEX-only (006e0793). Live: SQLite testbed x2, Spanner/PostgreSQL DDL tests 19/19 |

**Measured de/serialization performance (this pass).** Added to the PERF list above: PERF-009 measured
23.7 ns/row (0.25 ns guarded). PERF-013: `BuildCreate` 4.99 µs / 3,064 B for 10 columns, half of it a
template `Clone` that is then discarded. PERF-011: `List<double>[1536]` → `float[]` 240 µs / 133 KB per
value (a typed loop: 1.1 µs). PERF-015: about 30 ns per provider property per pooled parameter. PERF-012:
`[Json]` batch cell about 1.2 µs (serialized twice). New: numeric-enum batch cell +225 ns/+145 B;
string → `DateTime` column +230 ns (see REV-059); public `MapReaderToObject` re-derives the plan per row
(about 275 ns); non-primitive parameters (DateTime/bool/Guid/byte[]) about 15 ns slower than int;
`WrapObjectName` contention (REV-057).

## Code review of the 2026-10-04 changes (`9be016d7..HEAD`, fourth pass)

Review per REVIEW_POLICY.md of the 34 commits since `9be016d7` (four parallel slice reviews; every
P0/P1 re-checked against the code). Verdict when written: MERGE NO until REV-068/069 are fixed; both are Fixed
(2026-10-04), as is every other row below (see its Status column). Live
integration at the end of the day: 419/424 passed, only the tracked type-matrix items failed
(WRT-001/004-007/010).

| ID | Sev | Finding | Status |
|---|---|---|---|
| REV-068 | P0 | Hard ban (explicit parentheses) on new lines: `wrappers/TrackedReader.cs:405` `ex is InvalidCastException or NotSupportedException && UnreadableValue(i, ex) is null`; `SqlContainer.cs:2162` `a != null && b == c ? x : y`; `dialects/SqlDialect.cs:416-418` unparenthesized `??=` in both arms of `?:`. Behavior correct today | **Fixed** 2026-10-04: parenthesized; `GetReadFailureTranslator` is now an if/return (no behavior change) |
| REV-069 | P0 | Hard ban (braces, one statement per line) in new tests: `ReaderDelegateAllocationTests.cs:74` unbraced `for`; `TypedValueReadAllocationTests.cs:95-96,250-253` `{ var v = ...; return ...; }` on one line, unbraced `if (...) throw`, `var i = _row; return ...` | **Fixed** 2026-10-04: braces, one statement per line; a rescan of every line added since `9be016d7` (library, fakeDb, tests) finds no brace, one-statement, precedence or else-after-exit violation |
| REV-070 | P1 | `[Flags]` validity (COR-005/DRY-003) computes bits with `Convert.ToInt64`, which overflows for a `ulong`-backed enum member above `long.MaxValue`; `EnumMappingCache.Cache<TEnum>.AllFlags` is a static initializer computed for every enum, so the whole enum's cache fails: `Throw` rows raise `TypeInitializationException`, `SetDefaultValue`/`SetNullAndLog` rows silently read the default even for valid stored values (worked before 2026-10-04). Same in `EnumMappingCache.IsValid(Type, object)` (`CompiledMapperFactory.cs:501,503,527`), reached unguarded from `TypeCoercionHelper.CoerceEnum`'s string path | **Fixed** 2026-10-04: bits by the underlying type's signedness (`EnumMappingCache.Bits`); `AllFlags` computed only for `[Flags]` enums; `CoerceEnum` takes an integer as itself (`Enum.ToObject`) instead of through `Convert.ToInt64`, which overflowed the same way (`ReadPathParityTests`, `Wide : ulong` cases) |
| REV-071 | P1 | Gateway enum failures in `Throw` mode escape as bare `ArgumentException` (from `EnumMappingCache.ValidateEnumValue`/`GetEnumFromString`, the latter widened today: string `"999"` now fails): not in `IsConversionFailure` (`CompiledMapperFactory.cs:374`) nor the gateway catch (`BaseTableGateway.Reader.cs:44-49`), so no `DataMappingException`, no column name; `DataReaderMapper` wraps the same failure, so the paths still disagree | **Fixed** 2026-10-04: `EnumValueException : ArgumentException` (internal) from `EnumMappingCache` and `CoerceEnum`, listed in both conversion-failure filters; `GetEnumFromString` uses `TryParse`. Seven tests that pinned the exact `ArgumentException` updated (gateway → `DataMappingException` with an `ArgumentException` inner; direct calls → any `ArgumentException`). Release notes say so |
| REV-072 | P1 | COR-008 fixed in only one branch: the numeric-enum branch (`CompiledMapperFactory.cs:140`) still reads with `GetReaderMethod`, i.e. `GetValue` for `uint`/`ulong`/`sbyte`/`ushort` columns, then unboxes as the enum's underlying type: MySQL `INT UNSIGNED` into an `int`-backed enum throws `InvalidCastException` (or silently reads the default under lenient modes); `WholeNumber` is skipped there too (`value.Type != sourceType`) | **Fixed** 2026-10-04: one `ReadColumn` (typed getter, `TypedFieldReader` for the no-getter value types, else `GetValue`) serves both the numeric-enum branch and the general branch (`ReadPathParityTests`: uint/ulong/ushort/sbyte columns into an int-backed enum) |
| REV-073 | P1 | Flaky test: `ReadPathParityTests.Gateway_SetNullAndLog_LogsTheUnreadableEnum` asserts exactly one warning on the process-global `TypeCoercionHelper.Logger`, but `TableGatewayEnumParseModeTests` and `TypeCoercionHelperTests` log the same warning outside the `TypeRegistry` collection and can run concurrently | **Fixed** 2026-10-04 (test-only; no deterministic red exists for a race): the counting logger counts only warnings naming the test's own enum type |
| REV-074 | P1 | `docs/release-notes-2.0.6.md` misses four user-visible changes: COR-001 (`RowsAffectedTotal` was double-counted in 2.0.5, now halves), COR-004 (a provider failure reading a byte[] column surfaces as the provider's exception, not `InvalidValueException`), PERF-027 (SQLite/DuckDB don't prepare by default; prepare metrics read 0), DEC-013 (SQL Server gateway reads use `SequentialAccess`) | **Fixed** 2026-10-04: COR-001 (Metrics), COR-004 (reads), PERF-027 and DEC-013 (new "How commands run" section) |
| REV-075 | P1 | Stale docs: `llms-full.txt:736` (old CLAUDE.md item 7), `docs/transactions.md:105` and `llms-full.txt:4820` still send readers to `IsolationResolver.BuildSupportedIsolationLevels`/`BuildProfileMapping`, which DEC-010 replaced with dialect overrides (`GetSupportedIsolationLevels`/`GetIsolationProfileMapping`/`IsDegradedForProfile`); `llms-full.txt` also lacks the 2026-10-04 additions to `entity-mapping.md` (invalid `[Json]` fails), `batch-operations.md` (TiDB `UInt64` upsert) and the IntegrationTests README (preflight, progress log) | **Fixed** 2026-10-04: isolation references point at the dialect overrides; every block inlined in `llms-full.txt` checked against its source (zero drift after the fix). Two went the other way: `product-thesis.md` and `multitenancy.md` lacked sentences that commits 602564ad and 71055baf had added only to `llms-full.txt`, now in the sources |
| REV-076 | P2 | COR-011's test (`TypeCoercionAndCompiledMapperEdgeCaseTests` `ResolveCoercer_DateTimeIntoDateTimeOffset_HonorsTheTimePolicy`) uses `DateTimeKind.Local`; on a UTC host (CI) local and UTC offsets coincide, so it passed before the fix too | **Verification gap documented** 2026-10-04: the policy only changes Local-kind values, identical to UTC on a UTC host; switching the process time zone would race parallel tests. The test fails on any non-UTC host (it did, red, on the UTC-5 dev machine); the gap is noted in the test |
| REV-077 | P2 | Tests coupled to internals or fragile: `ReaderDelegateAllocationTests` reflects on private `_readFailureTranslator`/`_isUnreadableStoredValue` and invokes private `AddParametersToCommand`; `DataReaderMapperAllocationTests` new cases compare single passes (others use least-of-3); `DatabaseMetricsTests.Metrics_SubMillisecondOpenAndClose_AreRecorded` asserts `AvgConnectionOpenMs < 1`, which a loaded host can exceed | **Partly fixed** 2026-10-04: the metrics test now runs 200 operations so a slow first open fades (the `< 1` ms bound stays: it is what makes COR-010's test red, since the old code never averaged below 1 ms). Not changed: `DataReaderMapperAllocationTests` already measures least-of-5 (`AllocationMeasurement.LowestAsync`), a false positive; `ReaderDelegateAllocationTests` keeps its internal checks, because delegate identity and per-bind bookkeeping are invisible through the public API (the per-execution allocation of the whole read path hides them) |
| REV-078 | P2 | Boundary inputs missing for the new numeric rules (policy section 7): ±infinity, `decimal.MaxValue`, `2.0000000000000000000000000001m`, `-0.0`, subnormal doubles into integers/bool; byte-, ulong- and nullable-enum targets and out-of-range/undefined decimals for COR-013 | **Fixed** 2026-10-04: 26 boundary rows in `ReadPathParityTests` (all three paths agree) and 20 pinned outcomes (`BoundaryValue_ReadsAsExpected`): infinities, `decimal.MaxValue`, tiny fractions, `-0.0`, subnormals, out-of-range wholes, byte-/ulong-/nullable-enum targets. No defect found |
| REV-079 | P2 | `BooleanCoercion.TryRead` (`types/coercion/BasicCoercions.cs:590`) now throws (`NumericTruth`) for text `"NaN"` instead of returning false, breaking the Try contract for `CoercionRegistry.TryRead` callers | **Fixed** 2026-10-04: `BooleanCoercion.TryRead` declines NaN (text or float/double) instead of throwing; `CoerceCore` fails it through `NumericTruth.Check` before its `Convert.ChangeType` fallback, which would read NaN as true (`ReadPathParityTests.BooleanCoercion_NaNText_ReadsAsFalse`; parity unchanged) |
| REV-080 | P2 | XML doc blocks orphaned by inserted members: `BaseTableGateway.Core.cs:247` (`<inheritdoc/>` of `LoadSingleAsync` now on private `OpenHydrationReaderAsync`), `:462-475` (`BatchUpsertCanDetectVersionConflict`'s summary sits on `ReuseParametersForUnreliableIncoming`), `SqlContainer.cs:2481` (`CloneQueryOnly`'s summary on `RenderCommandText`), `SqlDialect.cs:~433` (`ReadUnresolvedColumn`'s summary on the `_unresolvedColumnReader` field) | **Fixed** 2026-10-04: each summary moved back onto its member; `OpenHydrationReaderAsync`'s nested `?:` became an if/return |
| REV-081 | P2 | Comments made false or stale: `CompiledMapperFactory.cs:72-73` (JSON/byte[] branches no longer wrap their own try-catch), `:331-332` ("exceptions bubble up naturally"; conversion failures are now wrapped in `ColumnReadException`), `:447` (names deleted `CoerceBoolean`), `SqliteDialect.cs:12` header ("Prepared statements enabled") | **Fixed** 2026-10-04 |
| REV-082 | P2 | Hidden cost: `PrimaryKeyTableGateway.Upsert.cs:361-363` `parameters.ConvertAll(p => p.ParameterName)` allocates a list on every single-row PK upsert for every MySQL-family dialect; only TiDB `UInt64` needs it | **Fixed** 2026-10-04: an overload takes the parameters and reads a name only for an unreliable column; primary-key `BuildUpsert` on MySQL 1,376 → 1,280 B (least of 5 runs of 5,000) |
| REV-083 | P2 | TiDB: `UpsertIncomingValueUnreliable` (`TiDbDialect.cs:62`) is true only for `DbType.UInt64`; the code's own comment says `VALUES(col)` byte-reverses BIT(64) for every binding, so BIT(64) mapped as `long` (`DbType.Int64`) or `byte[]` may still upsert byte-reversed. Not reproduced live | **Fixed** 2026-10-04 (probed live on v8.5.7 with MySqlConnector 2.6.2 and MySql.Data 9.4.0: `VALUES(v)` reverses BIT(64) bound as ulong, long or byte[], single- and multi-row; BIGINT/BIGINT UNSIGNED are fine; TiDB has no row alias): `UpsertIncomingValueUnreliable` covers `UInt64`, `Int64` and `Binary`. Single-row: own parameter, free. Batch: one statement per row when such a column is in the update list (keys aren't). Follow-up PERF-029: make that fallback one round trip |
| REV-084 | P2 | `SqlDialect.GetReadFailureTranslator` maps every non-Query kind to `Unknown`; only Query and Unknown reach it today (`SqlContainer.cs:1602`), but a future caller passing Insert would silently get Unknown classification | **Fixed** 2026-10-04: `Debug.Assert(kind is Query or Unknown)` at the cache |
| REV-085 | P2 | Perf evidence form: PERF-017..027 are recorded as harness/allocation before-after numbers; REVIEW_POLICY section 7 prefers BenchmarkDotNet with warmup for hot-path changes (weakest: PERF-017, PERF-024) | **Done** 2026-10-04: `ReadPathMicroBenchmarks` (BenchmarkDotNet, 5 warmups, 15 iterations) run on `9be016d7` and HEAD; `benchmarks/CrudBenchmarks/results/readpath-micro-run-2026-10-04.md`. Governor acquire+release 110.4 → 83.6 ns, 144 → 48 B. Row hydration 160 → 80 B but 165.9 → 169.4 ns (+2%, outside the noise): PERF-030 |
| REV-086 | P2 | Housekeeping: PERF-028 row in this file is garbled ("…container clone PostgreSQL, same day…": the end of the first sentence was lost); double blank line at `PoolGovernor.cs:1030-1031` | **Fixed** 2026-10-04 |
| REV-087 | P1 | Pre-existing, found in passing: SingleStore uses the generic isolation mapping (RepeatableRead/Serializable reported supported; StrictConsistency → Serializable, not degraded), while SingleStore documents READ COMMITTED only | **Fixed** 2026-10-04 (raised to P1: a silent guarantee violation). Probed live on SingleStore 9.1.1: RU/RC/RR/Serializable are all accepted and reported back, yet each showed a non-repeatable read, so every transaction runs as READ COMMITTED. `MySqlDialect` reports only ReadCommitted for SingleStore and maps every profile to it, so stronger requests and StrictConsistency throw (`IsolationLevelSupportTests`, characterization re-pinned: only SingleStore's rows changed; live SingleStore transaction/isolation tests 42/42) |

### 2.0.6 release checklist: items not tracked elsewhere (2026-10-03)

Everything else open for 2.0.6 is a REV, WRT or PERF row above. Items for other repositories live in those
repositories (pengdows.hangfire `FUTURE_WORK.md`, pengdows.messaging `ROADMAP.md`); 3.0-only items are deferred.

| ID | Item | Status |
|---|---|---|
| REL-001 | Decide whether `IsolationResolver`'s per-database mapping moves into the dialects (the one sanctioned exception to REV-039). Proposed: first pin every current output with a characterization test, then move | Done 2026-10-04 (DEC-010) |
| REL-002 | Integration-test opacity, proposed (test infrastructure only): (1) an always-on `TestResults/integration/progress.log` with per-database start/finish lines as they happen; (2) a once-a-minute heartbeat naming the running test and database; (3) container start/ready/failed lines; (4) an end-of-run `summary.md` (pass/fail/skip per database, slowest tests, first line of each failure); (5) a preflight in `run-integration-tests.sh` (Docker, Informix/Db2 native libraries, InterBase license, Snowflake credentials, Db2 compatibility library) that prints what will run or be skipped, and takes local library paths from environment variables | Done 2026-10-04 (DEC-011): all five |
| REL-003 | `AuroraTestConfigurationTests.MySql_FromEnvironment_BuildsIsolatedDatabaseAndConnections` fails: the built connection string lacks `SslMode=Required`. Fails identically before REV-058 (SQLite integration run, 2026-10-03) | Fixed: the configuration was right; MySqlConnector writes the key as "SSL Mode", so the test now parses the string and checks SslMode (3/3) |
| REL-004 | Live verification still owed: MySQL, MariaDB, TiDB and SQL Server after REV-052 (version parsing); the PostgreSQL enum/JSON matrix after REV-047/REV-054; a full testbed run now that REV-048 fails the run on any failed check (watch the SQLite 500 ms fairness check) | Done 2026-10-03: full IntegrationTests run on every database after REV-044 (only known items: TYPE-020, WRT-001, WRT-009, FlatFile upstream, Informix WRT-006, InterBase HARN-011); full testbed incl. Snowflake and InterBase: 41 databases, 86 checks pass, 2 version-capability skips (PostgreSQL 9.5 identity, Firebird 3 TIMESTAMP WITH TIME ZONE); SQLite fairness probe now deterministic (REV-067) |
| REL-005 | Profile one `ReadSingle` and one `Create` call (time and allocations). pengdows spends a fixed 7–13 µs and 4–5 KB per operation beyond Dapper (1.3–1.5x on in-memory SQLite, 4–7% on PostgreSQL), and EF Core with a compiled query / pooled context is about 3% faster than pengdows on PostgreSQL ReadSingle and Create (`PostgreSqlMethodologyBenchmarks`, 2026-10-02). Goal: beat EF Core's best case and close in on Dapper | **In progress** (2026-10-03). Profiled SQLite ReadSingle/Create (CPU sampling + allocation stacks). Fixed: per-checkout prepared-shape collections (480e200a, ~2 KB), WAL pragma per checkout incl. read-only contexts (af25fe78), BuildCreate template clone + per-call cache closures (PERF-013, 4ae853c7), debug message built with logging off (30a9bb3d), three StateChange subscriptions per checkout (98ec028b). SQLite ReadSingle 29.8 µs/6.5 KB → ~26.5 µs/3.8 KB, Create 34.2/8.8 → 28.9/5.6 (Dapper ~21.5 µs, 2.7/3.3 KB). Deliberately kept: `PRAGMA foreign_keys = ON` per checkout (~2 µs; SQLite doesn't reset it on pool reuse; the driver's `Foreign Keys=True` measured slower at 3.1 µs). Measured and ruled out: `Prepare()` (0.25 µs), the write governor (136 ns; profile time was GC suspension). Still to compare: PostgreSQL and SQL Server per-call costs |
| REL-006 | A SQLite counterpart of `PostgreSqlMethodologyBenchmarks` (pooled and compiled EF Core, `RetrieveOneAsync`/`CreateAsync` cells), so the each-framework's-own-API comparison exists on SQLite | Done 2026-10-04: SqliteMethodologyBenchmarks (opt-in) + results/sqlite-methodology-run-2026-10-04.md. RetrieveOneAsync 28.3 µs vs EF compiled 29.3 / LINQ 52.7; CreateAsync 40.7 vs SaveChanges 57.3; raw SQL 1.20x/1.32x Dapper. Found PERF-016 (CreateAsync ~12 µs over BuildCreate+execute) |
| PERF-016 | SQLite `CreateAsync` (returns the generated id through one `INSERT ... RETURNING`) measures 40.7 µs against 28.5 µs for `BuildCreate` + `ExecuteNonQueryAsync` of the same insert (`SqliteMethodologyBenchmarks`, 2026-10-04); find where the 12 µs goes | **Done** 2026-10-04 (with DEC-014); partly fixed 2026-10-04: the returning insert now comes from a cached per-dialect template (everything but Oracle's OUT-parameter form), 6,496 → 6,040 B/op, about 2-3 µs. Trace of the rest (SQLite, Microsoft.Data.Sqlite): executing through a data reader to read the RETURNING row costs ~3.5 µs over ExecuteNonQuery, and Prepare of the longer statement ~2.5 µs — inherent to returning the id in one statement. Remaining pengdows-side candidate: the PinnedConnectionLease CreateAsync takes for its fallback id query (CORE-016) even when RETURNING succeeds; needs a design that keeps the fallback on the same connection (decision: DEC-014). **DEC-014 done** 2026-10-04: no lease up front; the INSERT's `SqlContainer` keeps its connection (`RetainsConnection`, sharing the `PinnedConnection` field so containers don't grow) and `CreateAsync` adopts it as the lease only for the fallback; disposal releases it otherwise (incl. failures). `CreateAsync` is now a synchronous dispatcher over `CreateWithReturningAsync` and `CreateCoreAsync` (the token-less overload, a 200-line duplicate, delegates), and id/version/correlation write-backs use `ColumnInfo.FastSetter`. Measured: fakeDb allocation equal to the INSERT alone (`CreateAsyncIdLeaseTests`; was +72 B), real SQLite 3.13 KB both (was +70 B, `CreateIdLeaseBenchmarks`); time 25.5 µs vs 24.5 µs for the bare statement, unchanged by this (the ~1 µs left is CPU in the gateway, not the lease) |
| PERF-017 | Hydration per-provider audit (2026-10-04, raw driver vs pengdows vs Dapper, 8 columns × 1,000 rows): (1) `SequentialAccess` only helps SqlClient (38% faster, 47% less allocation); MySqlConnector is 15–20% slower with it and the rest unchanged, so it stays a dialect flag (DEC-013); (2) `IsDBNull` before `GetString` costs ~0.12 µs per call on Npgsql; reading a string column once with `GetValue` is 34% faster per row on Npgsql, 8% on SqlClient, ~5% on DuckDB and equal on MySqlConnector, MySql.Data, Oracle, Firebird and SQLite; (3) Oracle `NUMBER(1)` (decimal) into `bool` boxed through `Coerce` (+56 B/row) | **Fixed** 2026-10-04: string columns read once via `GetValue` (non-strings coerced, never dropped); integer and decimal columns into `bool` use a typed non-zero test (same result as `CoerceBoolean`). `GatewayReadAllocationTests`; fakeDb `IsDBNullCallCount` |
| COR-001 | Found by the 2026-10-04 performance review: `ExecuteNonQueryAsync` added rows affected to the metrics twice (`CommandSucceeded` records them, then `RecordRowsAffected` again, at role and parent level); the tests asserted only `>= 1` | **Fixed** 2026-10-04: one record; both loose assertions now exact |
| COR-002 | Blank or whitespace text read into a non-string type (number, Guid, date, bool, nullable or not) became 0/`Guid.Empty`/default/false with no error (`TypeCoercionHelper.CoerceCore`), the silent wrong value TYPE-008 forbids; it also made `CoerceDateTime`'s deliberate throw for blank text unreachable. Every caller is a read (gateway fallback, `DataReaderMapper`, scalar reads, output parameters, Informix collection elements, range bounds) | **Fixed** 2026-10-04: `FormatException` (gateway: `DataMappingException` naming the column); pinning tests flipped. Blank text in `[Json]`/`JsonDocument`/`JsonNode`/`JsonValue` still reads as null (COR-007) |
| COR-003 | `ReadGuidFromBytes` read the first 16 bytes of a longer binary value as a Guid | **Fixed** 2026-10-04: exactly 16 bytes or `InvalidValueException` |
| COR-004 | The mapper's byte[] branch caught every exception (provider errors included) and rethrew an `InvalidValueException` with no inner exception | **Fixed** 2026-10-04: no catch-all; a provider error surfaces as itself, a bad value is a `DataMappingException` naming the column with the cause kept |
| COR-005 | String enum columns went through `Enum.Parse`, accepting a number ("999") as an undefined value, while numeric columns were validated; `[Flags]` combinations were rejected on the numeric path; the validity cache stored invalid values without bound | **Fixed** 2026-10-04: both paths accept defined values and, for `[Flags]`, combinations of defined flags; same `ArgumentException` as before for anything else; only valid values cached (`EnumValidationTests`) |
| COR-006 | `DataReaderMapper`'s static plan cache held a delegate bound to the first `TrackedReader` that mapped a column the provider can't resolve (SQL Server geometry/hierarchyid), keeping that reader and its command alive | **Fixed** 2026-10-04: the delegate is bound to the dialect (`IInternalTrackedReader.UnresolvedColumnReadDelegate`); `DataReaderMapperPlanRetentionTests` |
| COR-007 | Blank text in a JSON column (`JsonValue`, `JsonNode`, `JsonDocument`, `Coerce` with a `[Json]` column) reads as null in five places, while the gateway's `[Json]` path now throws for invalid JSON (DEC-008). Decide one rule | **Done** 2026-10-04 (default decision rule): blank text is the JSON literal `null` on every path (`TypeCoercionHelper.JsonTextOrNullLiteral`, used by the compiled gateway mapper, `CoerceJsonValue`, `ToJsonDocument`, `JsonDocumentConverter`, and blank text into a JSON type without a column); reference/nullable targets read null as in 2.0.5, JsonDocument/JsonElement a JSON-null document, `JsonValue` "null", and a non-nullable value type fails (`DataMappingException` through the gateway; 2.0.5 read `default`, TYPE-008). `Coerce` now deserializes into the declared `Nullable<T>`. `JsonBlankTextTests`; `docs/entity-mapping.md`, release notes |
| COR-008 | An unsigned column (MySQL `INT UNSIGNED` reads as `uint`) mapped into a wider signed property (`long`) threw `InvalidCastException`: the gateway read it with GetValue and unboxed the object as `long` instead of converting it | **Fixed** 2026-10-04 with PERF-020's typed reads: those columns are read as their own type and converted checked (`TypedValueReadAllocationTests.UnsignedColumn_IntoAWiderSignedProperty_IsConverted`) |
| COR-009 | A fractional value into an integer property was silently inexact, differently per path: the gateway truncated (`ConvertChecked`, 2.7 → 2), `DataReaderMapper` and scalar reads rounded to even (`Convert.ToInt32`/`Convert.ChangeType`, 2.7 → 3, 2.5 → 2); `CoerceEnum` rounded a number into an enum member | **Fixed** 2026-10-04 (default rule: most correct): `WholeNumber` requires a whole value on all three paths and in `CoerceEnum`; 2.0 converts, 2.7 fails like an overflow (`FractionalIntoIntegerTests`). Release notes and advanced-types.md say so |
| COR-010 | Connection open/close durations were recorded as `Stopwatch.ElapsedMilliseconds`, whole milliseconds: a pooled open or close (microseconds) recorded 0, which the metric drops, so `AvgConnectionOpenMs`/`AvgConnectionCloseMs` averaged only slow opens. Each open and close also allocated a `Stopwatch` | **Fixed** 2026-10-04: timestamps, recorded as fractional milliseconds (`DatabaseMetricsTests.Metrics_SubMillisecondOpenAndClose_AreRecorded`) |
| COR-011 | The coercer `DataReaderMapper` resolves per column (`ResolveCoercer(Type, Type, ...)`) converted DateTime/DateTimeOffset with `TypeCoercionOptions.Default`, ignoring the caller's `TimePolicy`, which `Coerce` honors for the same options | **Fixed** 2026-10-04: the caller's options are used (`ResolveCoercer_DateTimeIntoDateTimeOffset_HonorsTheTimePolicy`). The library itself always reads with the default policy, so only a caller passing `ForceUtcDateTime` saw a difference |
| COR-012 | `UpdateAsync` on an entity with nothing to write threw an `InvalidOperationException` inside the build and caught it by matching its message text: two first-chance exceptions per no-op update (`loadOriginal` with an unchanged entity is a common case), and any other exception with that text would have been swallowed. The half-built container was never disposed | **Fixed** 2026-10-04: the build returns no statement and `UpdateAsync` returns 0 with no exception; `BuildUpdateAsync` still throws, as documented (`UpdateAsync_NoChanges_ReturnsZeroWithoutThrowingInternally`) |
| COR-013 | A `decimal` column (Oracle `NUMBER` without precision) mapped to an enum property failed while the gateway built its mapper: `Expression.ConvertChecked` has no decimal-to-enum conversion, so the read threw a raw `InvalidOperationException` | **Fixed** 2026-10-04: an enum converts through its underlying integer type (`Gateway_WholeValueIntoAnEnum_Converts`) |
| COR-014 | COR-003's exact-16-bytes check asked for a 17th byte to prove a Guid value had no more; MySql.Data throws `IndexOutOfRangeException` for a read at the end of a value (MySqlConnector, Npgsql, SqlClient and Microsoft.Data.Sqlite return 0, probed live), so every `BINARY(16)` Guid read on MySql.Data (TiDB's integration provider) failed. Found by the all-database run at HEAD | **Fixed** 2026-10-04: the value's length comes from the provider's length query (as `ReadBytes` does); exactly 16 bytes are read. fakeDb gained `fakeDbDataReader.ThrowsReadingPastEnd` to emulate MySql.Data (`ReadGuidFromBytes_ProviderThrowsReadingPastTheEnd_*`) |
| PERF-018 | Every `ExecuteNonQueryAsync` copied the whole statement to classify it (`DetermineOperationKind`), Firebird copied it again for its DDL check (before rendering), the PostgreSQL family again for its type-cache check, and tracing copied it whole before truncating; fakeDb upper-cased every command's text | **Fixed** 2026-10-04: span checks and the rendered text; a 338 KB statement went from 4–5 copies to the one rendering needs (`WriteSqlCopyAllocationTests`) |
| PERF-019 | The insert templates (`InsertTemplate`, `InsertReturningTemplate`) were never rendered, so every `BuildCreate`/`CreateAsync` clone copied and rendered the SQL text again (`CloneQueryOnly`, unlike `Clone`, shared nothing) | **Fixed** 2026-10-04: templates are rendered once while built (single-threaded); clones share the text, parameter order and rendered-name map (`CreateWithReturningTemplateTests`) |
| PERF-020 | Hydration boxed every value of a type IDataRecord has no getter for (DateTimeOffset, TimeSpan, DateOnly, TimeOnly, char, unsigned integers: GetValue, then unbox), and `MapReaderToObject` allocated the plan-building closure on every call, cache hits included (24 B/row) | **Fixed** 2026-10-04: those columns are read with the provider's `GetFieldValue<T>` (`TypedFieldReader`; a provider that refuses falls back to GetValue, unreadable values fail as before); the slow path is its own method. A DateTimeOffset + TimeSpan row went from 128 B to the entity's 48 B (`TypedValueReadAllocationTests`) |
| PERF-021 | Gateway hydration sent DateTime into DateOnly, TimeSpan into TimeOnly and timestamp text (SQLite) into DateTime/DateTimeOffset/DateOnly/TimeOnly through `TypeCoercionHelper.Coerce`, boxing the value and the result each row; the typed helpers `DataReaderMapper` already had went unused | **Fixed** 2026-10-04: `TypedCoercions` makes these conversions typed, with the same results and failures (anything they don't handle goes through Coerce). A row of such columns went from 248 B to the entity's 72 B (`TypedValueReadAllocationTests`) |
| PERF-022 | Per-execution bookkeeping: each reader got a new read-failure translator (a closure, whose display class was allocated on every call of the reader method) and a new unreadable-value predicate; each container kept a dictionary from every bound parameter to its command collection; enumerating the parameters boxed an `IDictionary.Values` enumerator | **Fixed** 2026-10-04: the dialect makes both delegates once; one field holds the collection the parameters were last bound into (a command clears its collection on cleanup); the parameter dictionary is enumerated through its struct enumerator. Sqlite harness: create 4912 → 4304 B/op, `CreateAsync` 5808 → 5040, read 3807 → 3575 (`ReaderDelegateAllocationTests`) |
| PERF-023 | `SnapshotAuditFields` reads up to four audit properties with `PropertyInfo.GetValue` on each audited write, where `ColumnInfo.FastGetter` exists | **Measured, not changed** 2026-10-04: 9 ns reflection against 5 ns compiled per read, about 16 ns on a write of about 30 µs, with the same boxing either way |
| PERF-024 | Every uncontended `PoolGovernor` acquire made a new drain signal (a `TaskCompletionSource` and its Task) and took a lock on acquire and on release, for `WaitForDrainAsync`, which runs at shutdown | **Fixed** 2026-10-04: the signal is made by a drain waiter only; a waiter publishes it and re-reads `_inUse`, a release decrements `_inUse` and completes a published signal, both through full fences, with no lock. Acquire+release 153 ns / 144 B → 111 ns / 48 B (`PoolGovernorAllocationTests`, including a release racing a publishing waiter) |
| PERF-025 | `ReadBytes` (every `byte[]` property) read a value of 256 bytes or less into a rented buffer and copied it into a new exact-size array: the same allocation as reading into that array, plus a copy and a pool round trip | **Fixed** 2026-10-04 (refactor): every value is read straight into its array (`ReadBytes_ProviderReturnsPartialChunks_ReadsWholeValue` covers short reads at both sizes) |
| PERF-026 | `DataReaderMapper` read every column with `GetFieldValue<T>`, which several providers dispatch through a type switch (slow for string): 17% slower than gateway hydration on the same 1,000 SQLite rows | **Fixed** 2026-10-04: the provider's typed getter for int, string, double, bool, DateTime, Guid, short, byte, float (Int64 keeps `GetFieldValue`: Informix rejects `GetInt64` on BIGSERIAL); the gap is now about 3.5% |
| PERF-027 | SQLite and DuckDB prepared every command. Both drivers keep a prepared statement only on its command, and every execution makes a new command, so it bought nothing (driver-level A/B: SQLite 9.95 vs 10.26 µs, DuckDB 235 vs 236 µs) while pengdows' prepare bookkeeping (shape lookup, multi-statement scan, metrics) cost about 1 µs per operation | **Fixed** 2026-10-04: `PrepareStatements` false for both; `PrepareMode.Always` still prepares (`PrepareBehaviorTests.EmbeddedEngines_DoNotPrepareByDefault`). SQLite harness read 28.3 → 27.4 µs |
| PERF-028 | Where the SQLite raw-SQL gap to Dapper goes (2026-10-04, harness, Dapper read 22.6 µs / create 22.8 µs): about 1.8 µs is `PRAGMA foreign_keys = ON` on every checkout, a correctness guarantee Dapper doesn't give (its connections run with foreign keys off); skipping it on a reused physical connection would let user SQL that turned it off leak into later operations, and the `Foreign Keys=True` keyword is slower (the driver runs it on every open). The remaining ~2.5 µs (read) / ~4 µs (create) is governance: tracked connection and reader, governor slot, metrics, container clone. PostgreSQL, same day (local Docker, Npgsql 9.0.3, equal auto-prepare settings, best of 6 interleaved rounds): reused-container read 155.5 vs Dapper 152.7 µs (+2%), `RetrieveOneAsync` 159.9 (+3.5%), `BuildCreate` + execute 282 vs 272 µs (+3.5%), `CreateAsync` 290 µs; allocations equal on create, +470 B on read; explicit Prepare makes no difference there (Npgsql keeps prepared statements on the connection) | Open: the remaining few µs per operation is CPU in governance code; a sampling profile can't attribute it across awaits, so measure it with a synchronous CPU-time harness next |
| PERF-029 | TiDB batch upserts of entities with an updatable `long`/`byte[]`/`ulong` column run one statement (and round trip) per row since REV-083, because TiDB's `VALUES()` corrupts BIT(64) and pengdows can't tell BIT(64) from BIGINT | **Done** 2026-10-07: the async gateways learn each non-key `long`/`ulong`/`byte[]` column's declared type with TYPE-020's once-per-table probe (`TiDbDialect.NeedsDeclaredType`); only a column learned as `BIT` (any width, since the driver doesn't report it) or not learned at all keeps the per-row path, so `BIGINT`/`VARBINARY` batches are one statement again. `Build*` before any async call stays per row. Live: new `MySqlFamilyBit64BatchUpsertTests` (BIT(64) and BIGINT/VARBINARY through the update branch, MySQL/MariaDB/TiDB/SingleStore; on TiDB it fails with the guard removed), TiDB full suite 352/0 on net8.0 and net10.0 |
| PERF-031 | Per-operation overhead against hand-written ADO.NET on in-memory SQLite (2026-10-07, scratch harness, each variant in its own process after a 2.5 s warm-up, so tier-1 code is measured; a 5,000-call warm-up left pengdows partly in tier 0 and read ~5 µs high): Per-operation figures removed (scratch harness, not committed): the governance overhead over a raw read is a few microseconds and about 1.4 KB, and `LoadSingleAsync` adds a further small step. Allocation stacks (EventPipe allocation ticks resolved with TraceEvent) found three avoidable costs | **Done** 2026-10-07: the cached by-id/by-two-ids/delete templates are rendered once like the insert templates (PERF-019), so clones share the text; `OrderedDictionary` small mode starts at 4 entries and doubles to 8 (was 8 on the first add, 216 B) and allocates a requested small capacity exactly, which `SqlContainer.Clone` now requests; `DatabaseContext` makes its `ILogger<ISqlContainer>` once (was a `Logger<T>`, category formatting and the factory lock per container). Before/after (interleaved runs, figures removed: scratch harness, not committed): by-id retrieves and updates got cheaper in time and allocation; `CreateAsync` was within noise. Measurement notes for next time: EventPipe CPU samples land only at GC safe points, so they over-weight lock slow paths and GC polls (the sampled governor cost was not reliable; BenchmarkDotNet is the better measure); `perf` needs `kernel.perf_event_paranoid` ≤ 2 (it is 4 here). Not changed: `BuildBaseRetrieve` builds a ~50 B cache key per call, but caching per alias would cost about what it saves; SQLite's `GetName`/`GetFieldType` allocate on every plan lookup, which Dapper pays too. Live: SQLite, PostgreSQL, SQL Server and Informix suites green |
| PERF-030 | Gateway row hydration got 3.5 ns (2%) slower per row between `9be016d7` and HEAD while halving its allocation (BenchmarkDotNet, `ReadPathMicroBenchmarks.MapRow`). Suspects: the typed-read dispatch (`TypedFieldReader.Read<T>`'s type test plus `TrackedReader.ReadFieldValue`'s try block) and the row-level try/catch that tags conversion failures with the column (DEC-013) | **Not reproduced** 2026-10-04: re-run at `46d240e0` (after TYPE-022's DuckDB check in `TrackedReader.ReadFieldValue`, now gated on a constructor-time flag so only DuckDB pays for it): `MapRow` 165.0 ns ± 0.7, 80 B, against 165.9 ns before the changes and 169.4 ns in the first after-run (`benchmarks/CrudBenchmarks/results/readpath-micro-run-2026-10-04.md`) |
| DRY-001 | 33 unit-test files were copies of another (29 identical but for the class name, 4 near-copies): renames and 3.0 ports (`*Coverage*`/`CoveragePush_*` → `*Behavior*`/`*EdgeCase*`, root → `hygiene/`) that never deleted the original, so 341 tests ran twice | **Fixed** 2026-10-04 on 2.0.6: the descriptive-name copy kept; `DirectoryBuildProps_Version_Is_2_0_6` (the one test only a dropped copy had) moved into `hygiene/BuildPackagesScriptTests.cs`. 11,291 → 10,950 tests, same coverage. **3.0 has the same copies**: delete them in the forward-port pass |
| DRY-002 | Read-path code nothing in the library calls: `TypeCoercionHelper.CoerceGuid`/`CoerceBoolean` (the registry's coercions do that work), `DataReaderMapper.CoerceValue`/`TryHandleEnumFailure`, and four unused `Type` fields; only reflection tests reached them | **Fixed** 2026-10-04: deleted with their 7 reflection-only tests. Still open: `Coerce(IColumnInfo)`/`ResolveCoercer(IColumnInfo)`/`CoerceJsonValue` are reached only by tests too; decide with DRY-003 (one column-read builder) and COR-007 |
| DRY-003 | The gateway mapper, `DataReaderMapper` and `TypeCoercionHelper.Coerce` converted stored values separately and disagreed: DateTime kind (DataReaderMapper Unspecified), NaN into bool (true/false), `ulong` above `long.MaxValue` into bool (scalar overflowed), `[Flags]` combinations and undefined numeric text into enums | **Fixed** 2026-10-04: `ReadPathParityTests` reads 54 (value, property type) cases through all three and requires one answer; `NumericTruth` (number → bool) and `EnumMappingCache.IsValid(Type, object)` are shared; DataReaderMapper normalizes DateTime. Release notes say so. Next: one shared column-read table (getter selection, numeric checks, typed date/time coercions) for both mappers |
| DRY-004 | `DataReaderMapper.TryBuildDirectReadExpression` kept its own copies of the gateway's conversions: text into DateTime through the driver's `GetDateTime` parse, DateTime into DateTimeOffset ignoring the time policy, Guid bytes read into a new array and failing with `ArgumentException` on the wrong length, DateOnly/TimeOnly boxed through the coercer. The gateway read every DateTime column into a DateTimeOffset through boxed `GetValue`, which only Snowflake needs | **Fixed** 2026-10-04: both mappers use `TypedCoercions` (now also DateTime → DateTimeOffset under the time policy, text → Guid) and `ReadGuidFromBytes`; the gateway reads the value only when `ReadsOffsetTimestampsFromValue`. Four DataReaderMapper-only helper fields and `CoerceDateTimeOffsetFromDateTime` deleted (`DataReaderMapperAllocationTests`) |
| DRY-005 | The numeric-type check was written four times (`CompiledMapperFactory.IsNumericType`, `DataReaderMapper.IsNumericType`/`IsIntegralType`, `TypeCoercionHelper.IsNumericClrType`) plus `WholeNumber`'s integral check; three reflection tests pinned the private copies, one asserting nothing | **Fixed** 2026-10-04: `NumericTypes.IsNumeric`/`IsIntegral` (`NumericTypesTests`) |
| DRY-006 | Beyond the whole-file copies (DRY-001), 373 test methods (410 cases) were word-for-word copies of a method in another file: `*Coverage*`/`CoveragePush_*`/`*Boost*` files beside the descriptive file they were ported or renamed to | **Fixed** 2026-10-04 on 2.0.6: removed from the coverage-named copy when name, attributes and body match; 10 files left empty were deleted (one's `Npgsql.FakeConnection` helper moved to `DialectBoundaryTests.cs`, the file that uses it). 11,015 → 10,605 cases; coverage unchanged (94.65% line, 90.3% branch, before and after). Left alone: sibling dialect files whose shared method text runs against different fixtures. **3.0 has the same copies** |
| DRY-007 | `EnumParseFailureMode.SetNullAndLog` meant three things: `TypeCoercionHelper` returned null even for a non-nullable property (DataReaderMapper then failed to unbox it), and the gateway gave the default without logging | **Fixed** 2026-10-04: one rule on every path, null where the property is nullable and the enum's default otherwise, with `LogEnumFailure` logging for `SetNullAndLog`. Two tests that pinned the null for non-nullable properties now expect the default (`ReadPathParityTests.UnreadableEnum_*`, `Gateway_SetNullAndLog_LogsTheUnreadableEnum`) |
| DRY-008 | Two typed-getter tables (`CompiledMapperFactory.GetReaderMethod`, `DataReaderMapper.TypedGetter`, the latter reflecting on every call) and four lookups of `DbDataReader.GetFieldValue<T>` (`DataReaderMapper`, `ProviderValueFieldReader`, `IntervalFieldReader`, `InetFieldReader`) | **Fixed** 2026-10-04 (refactor): `ReaderGetters` holds the table, the cached lookups and `GetValue`; DataReaderMapper still skips Int64 (Informix) and decimal (HANA) |
| DRY-009 | Read-path duplication still open after DRY-001..008, from the 2026-10-04 inventory: (1) `DataReaderMapper` reads the provider's reader, not `TrackedReader`, so it skips its workarounds (Informix `GetInt64`, out-of-range decimals, the Npgsql timestamp fallbacks, unreadable-value translation); the live type matrix covers it on 19 databases, so no wrong value is known; (2) Guid bytes are still decoded in `GuidCoercion` (always mixed-endian, reachable only for `ArraySegment<byte>`), `ConvertWithCache` and `ProviderValueFieldReader.ReadGuidBytes`; (3) a wide integer into `double` rounds in `TypeCoercionHelper` but truncates in `WideIntegerFieldReader.ReadDouble` (Snowflake `NUMBER` beyond Int64 on the gateway); (4) three copies of stream materialization; `InetFieldReader`/`IntervalFieldReader` are near-copies; (5) `Coerce(IColumnInfo)`/`ResolveCoercer(IColumnInfo)`/`CoerceJsonValue` are reached only by tests (decide with COR-007) | **Partly done** 2026-10-04: (2) an `ArraySegment<byte>` Guid is now decoded in the dialect's byte order with the other byte forms (`GuidByteOrderTests`; it fell through to the mixed-endian coercion); (3) `WideIntegerFieldReader.ReadDouble` now parses the digits, rounding to nearest like `TypeCoercionHelper` (it truncated: `ulong.MaxValue` read as 1.844674407370955E+19 on the gateway; `WideIntegerColumnReadTests`); (5) `CoerceJsonValue` is now reached from `CoerceCore` too (COR-007); (4) the byte[] coercion uses `LargeObjectParameter.ReadAll` and `InetFieldReader`/`IntervalFieldReader` became one `NpgsqlTypedFieldReader` with two instances. **Done**: (1) is left by decision: the live type matrix runs `DataReaderMapper` on every enabled database with no wrong value, the getter exclusions it needs (Informix Int64, HANA decimal) are applied since DRY-008, and an out-of-range Informix decimal still fails loudly (`IsDBNull` throws, reported as `DataMappingException` in strict mode); routing every value through `TrackedReader` would add an indirection per value for no observed difference |
| DRY-010 | **One type system** (user directive 2026-10-05: "type coercion really needs to be complete, finished, and centralized"). Today three mechanisms overlap: `CoercionRegistry` (read-only in practice: its write side is never called in production), `AdvancedTypeRegistry` converters (the live write path; their read side is mostly shadowed because `CoerceCore` asks the coercion registry first) and special cases in `TypeCoercionHelper`, re-implemented again in the mappers, value objects, field readers and dialect `CreateDbParameter` overrides. Plan, one commit per stage: (0) pin behaviour with read/write parity tests; (1) delete dead code (coercion write path, `Coerce`/`ResolveCoercer` `IColumnInfo` overloads = DRY-002's remainder, shadowed `IntRange`/`DateTimeRange` coercions, unreachable `DateTimeCoercion`/`DateTimeOffsetCoercion`, test-only 3-argument `ResolveCoercer`); (2) fix the drift bugs DRY-011..015; (3) centralize on `AdvancedTypeRegistry` + `TypeCoercionHelper`: converters own read and write, the remaining coercions fold into them, dialect value quirks become provider mappings in the dialect's traits, one plan-time read resolver for every read path, one numeric expression builder, one helper per primitive (DateTime normalization x4, spatial SRID, binary/Guid reads, value to JSON); (4) a completeness test (every supported CLR type has a read and a write path on every database, or an explicit "not supported" with the reason) and `docs/type-handling.md` | **Done** 2026-10-05, unit-verified; live matrix re-run pending: stage 0 pins (41241abe), 1 dead code (f85f076c), 2 drift fixes (DRY-011..015), 3 one reader per type (4da8c55f) plus the dirty-check, mapper and dialect dedupes (ad5f4b68, a040b9f3, 527fef4b, 462f7fdb), 4 `TypeCompletenessTests` and the generated docs/type-support-matrix.md; its findings are DRY-021..023. (Stage 4's planned `docs/type-handling.md` was not created; `docs/type-support-matrix.md` and `docs/advanced-types.md` carry that content.) |
| DRY-011 | `GeographyConverter.ExtractSridFromEwkb` reads the SRID but returns the EWKB unchanged (flag and SRID still in the WKB); `GeometryConverter`'s copy strips them (TYPE-002). `GeographyCoercion` (`AdvancedCoercions.cs`) and `GeographyConverter.FromBinary` use the broken copy; PostgreSQL calls the Geometry one. The text and GeoJSON SRID helpers are copied too, and the `SRID=` prefix is parsed in three more places | **Fixed** 2026-10-05 (f69d26e2): one SRID helper (GeometryConverter's) serves both spatial types; EWKB read as a Geography is plain WKB with its SRID. `SpatialSridDriftTests` |
| DRY-012 | Value-object parsing copied into converters, drifted: `InetConverter`/`CidrConverter` copy `Inet.Parse`/`Cidr.Parse`; `IntervalYearMonthConverter`/`IntervalDaySecondConverter` copy the value objects' `Parse` but take only upper-case unit letters. Inet/Cidr/MacAddress/RowVersion read logic exists twice (coercion and converter) with different accepted inputs | **Fixed** 2026-10-05 (f69d26e2, ea6ce06d, 4da8c55f): one strict parser per interval type reads every written/returned form to the tick, anything else fails; Inet/Cidr/MacAddress/RowVersion are read by their converters alone. `IntervalParsingTests`, `OneReaderPerTypeTests` |
| DRY-013 | Two range grammars: `Range<T>.Parse`/`ToString` and `PostgreSqlRangeConverter.Parse`/`FormatRange` differ on error (throw vs Empty), element parsing and formatting (", " vs ","). `PostgreSqlRange{Int,DateTime,Long}Coercion` are one class three times | **Fixed** 2026-10-05 (ea6ce06d): one range grammar (`Range<T>.TryParseText`/`ToCanonicalText`), bounds through TypeCoercionHelper, unbounded bounds stay unbounded; the three range coercions deleted. `RangeGrammarTests` |
| DRY-014 | `UnresolvedColumnReader.ReadBytes` copies `TypeCoercionHelper.ReadBytes` but returns trailing zeros on a short read; `ProviderValueFieldReader.ReadGuidBytes` copies `ReadGuidFromBytes` but throws `InvalidCastException` where the helper throws its own type | **Fixed** 2026-10-05 (dca47f91): both readers use `TypeCoercionHelper.ReadBytes`/`ReadGuidFromBytes`. `BinaryReadDriftTests` |
| DRY-015 | JSON documents built three ways (`ToJsonDocument` repeats `ExtractJsonString`'s switch; `DeserializeStreamToDocument` copies `StreamToString`; `JsonDocumentCoercion`/`JsonElementCoercion`/`JsonDocumentConverter` each re-implement value to document). `DataReaderMapper.BuildNumericConversion` and `CompiledMapperFactory.BuildConversionExpression` build the same numeric trees with drift (enum underlying type, float to bool, own integer list instead of `NumericTypes`) | **Fixed** 2026-10-05 (37375451, a040b9f3): one JSON input reader (`ExtractJsonString`/`CarriesJsonText`); `NumericExpressions` builds the numeric trees for both mappers. `JsonInputParityTests`, `NumericExpressionsTests` |
| DRY-016 | Gateways: `TableGateway` and `PrimaryKeyTableGateway` copy batch-container tracking and audit restore (identical), the multi-row INSERT container builder, the `BatchUpsertAsync` loop and conflict messages, the batch execute-and-sum loop (3 copies), upsert entity preparation (4 copies; version write differs: `PropertyInfo.SetValue` vs `SetColumnValue`), the MERGE/ON CONFLICT update fragments, the batch ON CONFLICT/ON DUPLICATE KEY builders, `AppendVersionCondition` (identical), the concurrency-conflict throw (5 copies). Found with it: single-row ON CONFLICT upsert puts the version WHERE on an opaque (`RowVersion`) version column, which every other path excludes; PK `BatchDeleteAsync` skips the entry cancellation check | **Fixed** 2026-10-05 except the single-row upsert builders (each gateway's differs: the TableGateway one uses cached binders): the opaque-version ON CONFLICT guard (an existing row was never updated) uses the template's predicate; a null `byte[]` rowversion no longer fails Create; upserts and batch updates without a resolver stamp time-only audit fields and refuse user ones as create/update do (they left `0001-01-01` and wrote/dropped user fields silently, `AuditWritePathParityTests`); version initialization, conflict exceptions, `AppendVersionCondition`, batch tracking/execution (`ExecuteBatchAsync`) and the batch insert/upsert builders are one copy in `BaseTableGateway`. The PK `BatchDeleteAsync` cancellation claim was stale (pinned by `BatchMethods_CanceledToken_ThrowBeforeAnyWork`) |
| DRY-017 | Execution layer: `SqlContainer.ExecuteNonQueryAsync`/`ExecuteReaderAsyncInternal` repeat the cancel/timeout/provider-failure handling, the execution-mode checks and context-lock acquisition; sync/async session settings in `DatabaseContext.ConnectionLifecycle` (about 70 lines); `TransactionContext` savepoints (3), completion, completion-lock release (4), disposal; `PoolGovernor` acquire preconditions (4) and completion; the serialized open (3); reader/writer connection-string and governor choice (5). Three timeout checks have drifted (`SqlContainer.IsTimeout`, `DatabaseContext.Metrics.IsTimeoutException`, `DbExceptionTranslationSupport.LooksLikeTimeout`), so metrics and the thrown type can disagree | **Fixed** 2026-10-05: one timeout check (`LooksLikeTimeout`) for the thrown type, `CommandsTimedOut` and the connection counters, which now count failed opens (never incremented before); `SqlContainer.CommandTimedOut`/`CommandFailed` for both execute paths; `TransactionContext.ExecuteSavepointCommandAsync`, `TryReleaseCompletionLock`, `MarkCompleted`, `CompletionFailed`; `PoolGovernor.Gates`; session settings share `SessionSettingsToRun`/`Applied`/`Failed`; `DatabaseContext.OpenConnection(Async)` is the one serialized open; `GovernorFor`/`ConnectionStringFor`. The sync/async pairs themselves remain (sync can't call async without blocking) |
| DRY-018 | Exceptions: 59 constraint-violation constructions across 15 translators re-derive sqlState/errorCode/constraintName (factories next to `CreateConnection`/`CreateFallback`; keep each translator's check order); ANSI SQLSTATE 23xxx predicates and the class-23 fallback copied in 5 dialects; `Math.Abs(TryGetProviderErrorCode(ex) ?? 0)` in Db2/Informix, which throws on `int.MinValue`; Spanner re-checks the constraint predicates the base already checked | **Fixed** 2026-10-05: `DbExceptionTranslationSupport.CreateConstraintViolation` builds all four kinds for every translator (the 59 hand-built copies are gone) with every identifier: DuckDB, Firebird, FlatFile, SQLite and Access dropped the SQLSTATE and constraint name (`ConstraintViolationShapeTests`); translators with the standard check order call `TryCreateConstraintViolation`, the others keep their order; `HasSqlState`/`IsIntegrityConstraintSqlState` replace 19 SQLSTATE comparisons and 5 class-23 fallbacks; the SQLCODE `Math.Abs` overflow is fixed (`Magnitude`); Spanner's unreachable constraint re-check is gone |
| DRY-019 | Dialects: Oracle/Firebird batch INSERT builders differ by four tokens; batch cell/SET/key-match blocks repeated in 4-5 dialects; `USING (SELECT ... ) s` MERGE sources in 5 dialects; DateTimeOffset to UTC parameter remap (5); `SqliteDialect.NormalizeUtc` = `TypeCoercionHelper.NormalizeDateTime`; read-only transaction entry pairs (6); `DetermineStandardCompliance` switches that duplicate `GetMajorVersionToStandardMapping` (3); HANA `AppendPaging` = base; paging argument checks (2); isolation tables rebuilt per call (identical groups); uncached reflection in `SetNpgsqlParameterType`; PG-family session strings; InterBase `ParseVersion` = base; `SqlDialectFactory`'s two parallel switches | **Fixed** 2026-10-05: Oracle/Firebird batch INSERT (`AppendStatementPerRowBatchInsert`), the batch value cell in six builders (`AppendBatchCell`), derived-table MERGE sources (`RenderSelectMergeSource` + `MergeSourceValue`; Informix keeps its cast/staged one), the DateTimeOffset remap (`UtcWallTime`, DRY-021), `NormalizeUtc`, HANA/Sybase timestamp text, read-only transaction entry (`ReadOnlyTransactionSql`), three compliance switches (mapping tables), HANA `AppendPaging` and InterBase `ParseVersion` (deleted, equal to the base), paging checks (`ValidatePagingArguments`), `SetNpgsqlParameterType` (cached setters), the CockroachDB/YugabyteDB session suffix, and `SqlDialectFactory`'s parallel switches (one `Registrations` table). Left as is: the isolation tables are built once per context, not per call, and their identical groups are data, not logic |
| DRY-020 | Firebird: FirebirdClient's NONE charset is the ANSI code page when .NET code pages are registered first (another driver in the process does it), so non-Latin text in a NONE column read back wrong ("héllo" as "h\uFFFDllo"); found by the 13-database live type matrix, pre-existing (fails the same way before DRY-010). InterBase's driver had the same defect | **Fixed** 2026-10-05: `InterBaseCharsetPin` became `DriverCharsetPin`, finding NONE by the driver table's own lookup (GetCharset, TryGetByName or DefaultCharset); FirebirdDialect pins NONE to UTF-8 as InterBaseDialect does. `DriverCharsetPinTests`; live matrix 13 databases and InterBase green |
| DRY-021 | Writes: a value declared `DbType.DateTimeOffset` that wasn't a DateTimeOffset was bound five ways. Db2, Informix and Access sent a DateTime or timestamp text as **NULL** (silent data loss: `value is DateTimeOffset ? … : DBNull.Value`); SQL Server, Oracle, DuckDB and Snowflake passed an Unspecified DateTime on for the driver to give the host's local offset; the PostgreSQL and MySQL families, SQLite and Sybase passed text verbatim | **Fixed** 2026-10-05: `SqlDialect.IsDeclaredInstant`/`TryGetInstant` read such a value as its instant (Unspecified is UTC; text through `TryParseTimestampText`) and re-dispatch it, so every dialect binds it as the DateTimeOffset of that instant; `UtcWallTime` is the one remap for the five databases that store the UTC wall time (Db2, Informix, Access, InterBase, Firebird 3). `TypeSystemCharacterizationTests.Writes_NeverBindAValueAsNull`, `Writes_DeclaredDateTimeOffset_BindsAsItsInstant` |
| DRY-022 | Found by the type-completeness matrix: (a) `DbTypeValidator` matched a value's exact runtime type, so a MemoryStream/FileStream declared `DbType.Binary` and any TextReader declared `DbType.String` were refused and a gateway over such an entity failed to build its templates; (b) a Stream/TextReader subclass missed the dialect's Stream/TextReader mapping (SQL Server's MAX size, Oracle's BLOB/CLOB), so it bound differently passed as object than typed, and typed it handed the driver the raw stream (never live-verified); (c) SQLite overflowed writing `decimal.MaxValue`/`MinValue`; (d) SingleStore refused a spatial value built from WKB | **Fixed** 2026-10-05: the validator accepts Stream/TextReader subclasses for their DbTypes; `AdvancedTypeRegistry.WriteType` maps a subclass as Stream/TextReader; the stream converters write the bytes/text (the form `PortableAdvancedTypeRoundTripTests` verifies live); SQLite binds an extreme decimal as exact text; SingleStore writes WKB as WKT through `WellKnownBinaryDecoder`. `LobAndDecimalBindingTests`, `SpatialSridDriftTests` |
| DRY-023 | SAP HANA: a `Geometry` reads back with SRID 0. The driver returns WKB, which carries no SRID. Writes were broken too (found live while fixing): into a column declared with a spatial reference (`ST_GEOMETRY(4326)`), the SRID-0 value was refused by upsert and update ("Spatial value is incompatible with column"). Found by `TypeCompletenessTests`, listed in docs/type-support-matrix.md | **Fixed** 2026-10-06: the converter sends EWKB that always carries the SRID flag (`SpatialWireFormat.SridFlaggedExtendedWkb`; `ST_GeomFromEWKB` refuses EWKB without it, even for SRID 0), `HanaDialect` builds it with `ST_GeomFromEWKB(?)` in INSERT, UPDATE and the MERGE source, and gateway reads select `col.ST_AsEWKB()`. Unit-tested; live: new `ST_GEOMETRY(4326)` catalog entries fail without the fix and pass with it |
| DRY-024 | FlatFile: a NULL written to a `VARCHAR`/`CHAR` column read back as `""` (or the column's padding) in the live type matrix; pre-existing (fails the same way at ac67e7c4) | **Not a defect** 2026-10-05: a CSV field can't tell NULL from `''` unless the table declares `WITH (NULLTOKEN = '...')`, as docs/supported-databases.md states; the matrix's FlatFile table didn't, while every other FlatFile test table does. It does now; FlatFile matrix green |
| DRY-025 | Writes: a `DateTimeOffset` declared `DbType.DateTime`/`DateTime2` (a column with no offset) was handed to the driver as-is on SQL Server, Firebird, Db2, DuckDB, FlatFile, Sybase ASE, Informix, InterBase and Access, and the drivers store its local wall time: 13:45+02:00 was stored as 13:45 and read back as 13:45 UTC, two hours off (confirmed live on SQL Server, Firebird and Db2). Found while checking whether Oracle/Snowflake could keep the offset (they can't safely: a value sent with its offset into a plain `TIMESTAMP` column stores its wall time there too, confirmed live on Oracle, so they keep sending the UTC instant) | **Fixed** 2026-10-06: `SqlDialect.CreateDbParameter` binds it as its UTC `DateTime` on every database (`Writes_DateTimeOffsetDeclaredDateTime_BindsItsUtcInstant`); the live type matrix writes a +02:00 `DateTimeOffset` to every `DateTime` catalog column (red on SQL Server, Firebird and Db2 before the fix). A `DateTimeOffset` declared `DbType.DateTimeOffset` into a column without an offset is a misdeclaration that SQL Server still stores as its wall time: documented in docs/utc-and-time.md |
| DRY-026 | PostgreSQL, CockroachDB, YugabyteDB, Spanner: a `DateTime` with `Kind=Unspecified` (UTC by the library's rule) declared `DbType.DateTime` (Npgsql's `timestamptz`) was refused by Npgsql ("Cannot write DateTime with Kind=Unspecified to PostgreSQL type 'timestamp with time zone'"), and a `Kind=Local` one declared `DateTime2` was sent as its local wall time. Found by the live type matrix, whose `DateTime` samples were all `Kind=Utc` | **Fixed** 2026-10-06: `PostgreSqlDialect.CreateDbParameter` sends the UTC instant with the kind Npgsql takes for each DbType (`PostgreSqlDateTime2KindTests`); the live type matrix now also writes every `DateTime` sample with `Kind=Unspecified` (red on PostgreSQL before the fix) |
| DRY-027 | Oracle: a NULL `IntervalDaySecond`/`IntervalYearMonth` (or a `TimeSpan` declared `DbType.Object`) was bound untyped and ODP.NET refused it ("ORA-50028: Invalid parameter binding", found live) | **Fixed** 2026-10-06: `OracleDialect.NullParameterDbType` binds it as text, as a NULL geometry is (`NullIntervals_OnOracle_AreNotBoundUntyped`; live `OracleIntervalRoundTripTests`) |
| DRY-028 | Fractional seconds a column can't hold are rounded, not truncated, on: SQL Server `DATETIME` and `SMALLDATETIME`, Sybase ASE `SMALLDATETIME`, Oracle `TIMESTAMP(6) WITH LOCAL TIME ZONE` and `INTERVAL DAY TO SECOND(6)` written from a `TimeSpan` (the `IntervalDaySecond` value object is sent with six digits, so it truncates). One tick before midnight read back as the next day (live type matrix with a one-tick-before-midnight sample, 2026-10-06; Db2, DuckDB, Firebird, FlatFile, Informix, MariaDB, MySQL, PostgreSQL family, SingleStore, SQLite, TiDB truncate). Fix: learn each temporal column's declared type and scale with the TYPE-020 probe and floor the value to it before binding | **Fixed** 2026-10-06: the TYPE-020 probe records `name(scale)` from the schema table where the dialect asks (`DeclaredTypeIncludesScale`: SQL Server, Oracle); `SqlDialect.TemporalUnitsPerMinute` gives a column's resolution (SQL Server `smalldatetime`/`datetime`/scale < 7, Oracle `DATE`/`TIMESTAMP*`/`INTERVALDS` scale < 7, Sybase `smalldatetime`) and `MarkColumnParameter` truncates `DateTime`/`DateTimeOffset`/`TimeSpan`/`TimeOnly` to it (Oracle also cuts its interval literal). fakeDb gained `fakeDbColumn.NumericPrecision`/`NumericScale` and a real `GetSchemaTable()`. Unit: `TemporalTruncationTests`, `FakeDbDeclaredColumnsTests`; live: the type matrix writes one tick before midnight to every temporal column (red on SQL Server, Sybase and Oracle before), green on all 17 Docker databases, plus `OracleIntervalRoundTripTests`. Not covered: `Build*` before the first async operation, your own SQL, TiDB, Sybase `DATETIME` (reported like `BIGDATETIME`) |
| DRY-029 | Oracle `TIMESTAMP WITH TIME ZONE` and Snowflake `TIMESTAMP_TZ` keep an offset, but a `DateTimeOffset` declared `DbType.DateTimeOffset` was sent as its UTC instant and read back at `+00:00` (docs/type-support-matrix.md listed Oracle as "normalized to UTC on write" and Snowflake under "no offset-aware type") | **Fixed** 2026-10-06: a parameter is still sent as its UTC instant (any column stores that correctly; a parameter can't tell its column), and the gateways send the offset to a column whose declared type, learned by the TYPE-020 probe, keeps one: the type mapping notes the value (`OffsetParameterValues`) and `MarkColumnParameter` re-binds it (`SendsOffsetToOffsetColumns`, `DeclaredTypeKeepsOffset`, `BindWithOffset`). Oracle re-binds the `DateTimeOffset`; Snowflake ISO 8601 text with the offset, since Snowflake.Data's own `DateTimeOffset` bind is typed `TIMESTAMP_TZ` and refused into `TIMESTAMP_LTZ`/`TIMESTAMP_NTZ` columns (live probe across `VALUES`, `INSERT ... SELECT`, `MERGE`, `UPDATE`, `WHERE`). Two earlier designs failed live and were dropped: sending every parameter with its offset broke Snowflake LTZ writes, plain `TIMESTAMP`/`TIMESTAMP_NTZ` columns (the integration suite's own round-trip table) and custom-SQL comparisons. ODP.NET 3.21 returns a `TIMESTAMP WITH TIME ZONE`'s wall time from `GetValue` (probed live), so `SqlDialect.OffsetTimestampDataTypeName` makes the gateway, `DataReaderMapper` and scalar reads use the reader's `GetDateTimeOffset` (`OffsetTimestampFieldReader`). Oracle array-bound batch inserts marked only row 0 (so DRY-028 truncation skipped later rows); every row is marked now. fakeDb gained `OffsetDroppedByGetValueColumns`. Unit: `OffsetColumnBindingTests`, `OracleFirebirdTypeFixesTests`, `SnowflakeTypeFixesTests`, type pins (bare-parameter pins unchanged from 2.0.5); live: the type matrix checks the offset on `KeepsOffset` entries (SQL Server `DATETIMEOFFSET`, Oracle, Snowflake `TIMESTAMP_TZ`) and the instant on new `TIMESTAMP(n) (DateTimeOffset)`/`TIMESTAMP_NTZ (DateTimeOffset)` entries; an end-to-end check kept the offset through create, read, mapper, update and upsert on ODP.NET 3.21 and 23.26 |
| REL-007 | SQL Server hydration trails Dapper by 2–22% and allocates more (`SqlServerHydrationHotPathBenchmarks`, unchanged since 2026-08-13), while SQLite hydration is about 35% faster than Dapper. Not yet investigated | Done 2026-10-04 (DEC-013): SQL Server hydration now faster than Dapper's async read at every row count, about half the allocation |
| REL-008 | Final gate: unit suite on net8 and net10, API baseline verification, then tag and publish 2.0.6 | Open (decision: DEC-015) Full integration run 2026-10-04 at `fe6b2a2e`: IntegrationTests 417 passed / 5 skipped on net8.0 and net10.0 with the only failures the known open type-matrix items (FlatFile NULL as empty, WRT-010 upstream; Informix BYTE/BLOB/CLOB, WRT-006 blocked by the driver) plus one Oracle ORA-12516 under load (now classified, re-run 10/10); testbed matrix all 40 database images pass on both frameworks (85 checks, 2 version-capability skips). Opt-in, run separately: SAP HANA 339 passed; Snowflake/InterBase not run |
| REL-009 | File the upstream bug reports drafted below (TiDB, DuckDB.NET, Informix.Net.Core, AdoNetCore.AseClient, Sap.Data.Hana.Net, InterBaseSql.Data.InterBaseClient). pengdows works around what it can; the reports are so the drivers get fixed. Filing is the maintainer's call | Open (drafts below, not filed) |

Benchmark record: `benchmarks/CrudBenchmarks/results/sqlite-equal-footing-run-2026-10-03.md`.

### Upstream bug report drafts (REL-009, not filed)

Each was reproduced live on 2026-10-03/04 while building pengdows.crud 2.0.6. pengdows works around
the ones it can; the reports are so the drivers/engines get fixed.

#### 1. TiDB (pingcap/tidb v8.5.7): `VALUES(col)` returns BIT(64) byte-reversed in ON DUPLICATE KEY UPDATE

```sql
CREATE TABLE t (id INT PRIMARY KEY, v BIT(64));
INSERT INTO t VALUES (1, 0) ;
INSERT INTO t (id, v) VALUES (1, 9223372036854775809) ON DUPLICATE KEY UPDATE v = VALUES(v);
SELECT CAST(v AS UNSIGNED) FROM t;  -- 72057594037928064 (bytes reversed); expected 9223372036854775809
```
Same with the value bound as unsigned/signed integer or 8-byte binary, single- and multi-row.
BIT(8/16/32), a plain INSERT and `v = <literal or parameter>` are correct. MySQL 8 returns the
original value. TiDB has no `INSERT ... AS alias` row-alias syntax, so `VALUES()` is the only way to
reference the incoming row in a multi-row upsert.

#### 2. DuckDB.NET (DuckDB.NET.Data 1.5.6): negative INTERVAL can't be read as TimeSpan

**Fixed upstream, not yet released (2026-10-06):** we submitted the fix ourselves as Giorgi/DuckDB.NET#359
(merged, develop 136c4eb), plus #360 (merged, c13a8f4): a `TimeSpan` parameter with no inferred type is
bound as an INTERVAL instead of its `ToString()` text, and `DbType.Time` sends one as a time. pengdows'
read-from-parts workaround stays for DuckDB.NET 1.5.6 and earlier.

```csharp
cmd.CommandText = "SELECT INTERVAL '-90 minutes'";
reader.GetValue(0);  // ArgumentOutOfRangeException: "...total microseconds is larger than 9223372036854775807"
```
`DuckDBInterval.Micros` is the signed value exposed as `ulong`, and the TimeSpan conversion treats it
as unsigned, so every negative interval throws. `INTERVAL '-1 month'` reads as `00:00:00`: negative
months are silently dropped (positive months throw). Binding a negative `TimeSpan` parameter throws
`OverflowException` ("too large or too small for a UInt64").

#### 3. Informix.Net.Core-lnx 4.1501.2.2026 (Informix 15)

a. **Smart LOB API unusable on Linux.** `var b = conn.GetIfxBlob(); b.Open(IfxSmartLOBOpenMode.ReadWrite);`
   throws `IfxException` with an empty message and no `Errors`, in or out of a transaction; the
   process then crashes natively. Without locators, a byte[]/string bound to a BLOB/CLOB fails below
   ~9,000 bytes on INSERT and at every size on UPDATE ("Illegal attempt to use Text/Byte host variable").
   (pengdows 2.0.6 works around it by staging values through a temp table's BYTE/TEXT columns, WRT-006.)
b. **TimeSpan into `DATETIME HOUR TO FRACTION(n)` loses the fraction** (13:45:30.12345 stored as
   13:45:30). (The gateways now write text cast to the column's type; user SQL is still affected.)
c. **`IfxDateTime` parameters never match in WHERE.** `IfxDateTime.Parse("13:45:30.00000", Hour,
   Fraction5)` writes correctly into `DATETIME HOUR TO FRACTION(5)` / `HOUR TO SECOND`, but
   `WHERE col = ?` with the same value matches 0 rows (text cast to the same qualifier matches).

#### 4. AdoNetCore.AseClient 0.19.2 (ASE 16.0)

a. A `DateTime` parameter is sent with millisecond precision; `BIGDATETIME` stores microseconds
   (13:45:30.123456 stored as .123000). Microsecond text converts exactly.
b. `BIGDATETIME` is decoded a few microseconds off: stored `.123456` reads as `.1229952`
   (`CONVERT(VARCHAR, col, 140)` shows the stored value is exact).
c. `BIGTIME` can't be read: "Unsupported data type 188".

#### 5. Sap.Data.Hana.Net.v8.0 2.29.27 (HANA Express)

`TIMESTAMP` stores 7 fractional digits (100 ns), but a `DateTime` parameter is sent with 6 and a
`TIMESTAMP` reads back with 6: `'2026-10-01 13:45:30.1234567'` reads as `.1234560`, and a DateTime
`.1234567` is stored as `.1234560`. `TO_VARCHAR(col, 'YYYY-MM-DD HH24:MI:SS.FF7')` shows all 7.

#### 6. InterBaseSql.Data.InterBaseClient 10.0.3 (InterBase 15)

`Charset=UTF8` itself works for `UTF8`/`ISO8859_1` columns (re-probed 2026-10-05). Defect 1: with a multi-byte connection charset
(`UTF8`, `UNICODE_FSS`), writing a `CHAR(n)` parameter whose UTF-8 encoding exceeds the column's byte
length throws `ArgumentException: Offset and length were out of bounds` from `Buffer.BlockCopy`
instead of the server's string-truncation error. Repro: `CREATE TABLE T (C CHAR(5))`, connect with
`Charset=UTF8`, `INSERT INTO T (C) VALUES (?)` with `"héllo"`. Defect 2: with the default charset, `NONE` resolves to the system
code page when .NET code pages are registered (`Encoding.RegisterProvider(CodePagesEncodingProvider
.Instance)`) before the first connection, so non-Latin text is stored as `?`.

### Write-path type audit (2026-10-03)

`TypeRoundTripMatrixTests` now also checks, per type: null read, update, upsert (existing and new
row), batch create, batch update and null write. Every failing step is reported (not only the
first); each step sets up its own rows. Steps that don't apply are skipped on a capability:
generated columns (WRT-002) and databases with no upsert statement (WRT-003). Second run,
2026-10-03, all databases incl. Snowflake and InterBase (HANA not run): CockroachDb 42/43, Db2
31/31, DuckDB 26/27, Firebird 1/22 (WRT-001), FlatFile 14/16, Informix 17/30, InterBase 14/14,
MariaDb 51/51, MySql 49/49, Oracle 34/35, PostgreSql 58/59, SingleStore 42/42, Snowflake 20/22,
Spanner 19/19, Sqlite 21/21, SqlServer 33/34, SybaseASE 35/35, TiDb 39/40, YugabyteDb 57/58.
Informix SERIAL/BIGSERIAL "upsert (new row)" failures in that run were the harness (an upsert's
update branch writes the SERIAL); upsert steps now skip generated columns too.

| ID | Finding | Status |
|---|---|---|
| WRT-001 | Firebird: after the first type's write paths, every later `DROP/CREATE TABLE` fails "lock conflict ... object TABLE type_rt is in use" | **Fixed** 2026-10-04 (investigated 2026-10-03): reproduced with a plain SQL `UPDATE` then `DROP TABLE` on the Docker Firebird server, in both `Standard` and `PreventDatabaseUnload` mode; the lock lasted over 90 s; `MON$` showed every pengdows attachment idle with no transaction and only the engine's Garbage Collector attachment holding one. Running the writes in a rolled-back transaction did not help, so the old-row-version (GC) explanation is unconfirmed. Results were inconsistent across runs against the same container (earlier runs passed), so state left in the reused server may matter. Next: fresh container per run, compare `GCPolicy`, check whether `ClearAllPools` actually detaches the pooled attachments. **Fixed** 2026-10-04: reproduced on a fresh container (Firebird type matrix 1/22, every DDL after the first type's writes); `MON$` at the failure showed every user attachment idle with no transaction or statement, and only the Garbage Collector system attachment holding one, so it isn't pooling. FirebirdClient's implicit transaction and every `IsolationLevel` transaction are NO WAIT (`LOCK_TIMEOUT` 0, probed); a DROP in a WAIT transaction made the whole matrix pass. `SqlDialect.BeginDdlTransaction` (Firebird: `FbConnection.BeginTransaction(FbTransactionOptions)` by reflection, READ COMMITTED + WAIT, timeout = command timeout); `SqlContainer` uses it for pool-reset DDL outside a caller's transaction, commits it, rolls it back on failure. `FirebirdDdlLockWaitTests`; live Firebird type matrix 22/22 |
| WRT-002 | Harness: SERIAL/BIGSERIAL rows are nulled/updated (PostgreSQL-family NOT NULL; Informix forbids updating a SERIAL). The catalog must mark generated columns and skip those steps | **Fixed** (harness): generated columns skip the NULL and update steps (`IsAutoGenerated`) |
| WRT-003 | Harness: InterBase has no upsert (`NotSupportedException`), so upsert steps must be skipped on the dialect capability, not reported as failures | **Fixed** (harness): upsert steps run only where the dialect supports MERGE, ON CONFLICT or ON DUPLICATE KEY |
| WRT-004 | Informix MERGE upsert throws `NotSupportedException` for Binary, Time, Currency and Object (INTERVAL, LIST/SET/MULTISET) source columns | **Done** 2026-10-05 (BYTE through WRT-006); partly fixed 2026-10-03: Time (`DATETIME HOUR TO FRACTION(5)`) and Currency (`DECIMAL(32)`) now have MERGE-source casts, live: both DATETIME HOUR TO types and MONEY upsert (Informix 11 → 8 failing types). Remaining: Object (INTERVAL, LIST/SET/MULTISET) needs the column's declared type for its cast (TYPE-020, deferred to 3.0); BYTE can't be cast in a MERGE source (no fix without a different upsert strategy). **Object case fixed** 2026-10-04 without a declared type: `SqlDialect.MergeBindsValuesDirectly` (Informix) puts only the key columns in the MERGE source and binds every other value in UPDATE SET and INSERT VALUES as `{P}name` tokens (bound at each use, in order); probed live first. Also fixed a clone bug it exposed: re-binding a duplicated Object parameter on a dialect that leaves its DbType unset gave it the provider default (AnsiString) and failed validation; `CreateParameterClone` now re-creates it as `DbType.Object` (`DbTypeValidator.IsCompatible`). `InformixDirectMergeTests`; live Informix 27/30 (was 22/30). BYTE: Informix refuses a BYTE host variable anywhere in a MERGE (probed), so since 2026-10-05 a BYTE/TEXT value is staged and carried in the MERGE source (WRT-006) |
| WRT-005 | Informix BOOLEAN upsert: "Value does not match the type of column" | **Fixed** 2026-10-04 with WRT-004's direct binding: the SMALLINT-bound bool goes straight into UPDATE SET/INSERT VALUES, which a BOOLEAN column accepts (live) |
| WRT-006 | Informix BLOB/CLOB UPDATE: "Illegal attempt to use Text/Byte host variable"; CLOB upsert also fails "No cast from text to lvarchar" | **Done** 2026-10-05 (live: Informix type matrix 35/35, Informix suite 338 passed, testbed passed): with the column's declared type (TYPE-020), a BLOB/CLOB value is staged in a session temp table `pengdows_lob_stage (k INT, b BYTE, c TEXT) WITH NO LOG` by the new `SqlDialect.PrepareCommandAsync` hook (`SqlContainer` calls it after binding) and the statement reads it back as `(SELECT b::BLOB FROM pengdows_lob_stage WHERE k = ?)`; BYTE/TEXT are staged only for a MERGE (INSERT/UPDATE refuse the subquery, "A blob data type must be supplied within this context"), carried in the MERGE source (new `SqlDialect.MergeSourcesColumn`), since MERGE refuses them as host variables and as subqueries in UPDATE SET. Found on the way: pooled parameters kept `SourceColumn`, now reset on reuse. `InformixDeclaredTypesTests`, `SqlDialectParameterPoolingTests`. History: broader than recorded (2026-10-03, probed live with raw SQL, Informix 15 + Informix.Net.Core): BLOB/CLOB values up to at least 8,000 bytes fail even on INSERT (BLOB: -608 "Illegal attempt to use Text/Byte host variable"; CLOB: "User Defined Routine error. sqlerrm(clobinput)"); from 9,000 bytes the driver binds a BYTE/TEXT host variable, which INSERT accepts and UPDATE refuses (-608) at every size. The type matrix passed BLOB/CLOB INSERT only because its samples are 9,000 bytes. Fix needs locator binding (create an IfxBlob/IfxClob on the connection, write it, bind it), a provider-specific piece of work; BYTE columns insert and update fine. **Investigated 2026-10-04, blocked** (live, Informix 15 + Informix.Net.Core on Linux): locator binding is not usable: `IfxConnection.GetIfxBlob()` then `IfxBlob.Open(ReadWrite)` throws an `IfxException` with no message or errors, in or out of a transaction, and the test host then crashes natively. SQL-only routes that do work: a CLOB through `CAST(CAST(? AS LVARCHAR(32739)) AS CLOB)` (≤32,739 characters), and a BLOB staged in a temp BYTE column then `SET b = (SELECT y::BLOB FROM stage)`; `CAST(? AS BLOB)`, small (<9,000 B) BLOB inserts and BYTE host variables in MERGE all fail. Both workable shapes need to know a column is CLOB/BLOB (the entity says only string/byte[]) and the BLOB one costs extra statements per write, so it stays open: candidate for a declared-type lookup (TYPE-020) or a fixed driver |
| WRT-007 | PostgreSQL/CockroachDB/YugabyteDB custom enum (`pengdows_mood`): upsert source row and batch UPDATE send text without a cast to the enum type | **Fixed** 2026-10-04 (was deferred to 3.0 on 2026-10-03): this is TYPE-020's MERGE/batch case (the PostgreSQL enum needs its declared type name on the column); the user deferred TYPE-020 to 3.0 and 3.0 work is put off **Fixed** 2026-10-04 without a type name: for rows holding a C# enum stored by name, the PostgreSQL dialect's MERGE source and batch-update source are `SELECT <cols> FROM <table> WHERE FALSE UNION ALL SELECT @p, ... UNION ALL ...`, so each value takes its column's type (a VALUES list types it as text first, and a typed template UNIONed with VALUES fails the same way; probed live on PostgreSQL 16.4, CockroachDB 25.1, YugabyteDB 2025.2). Other batches keep VALUES. `PostgreSqlEnumSourceTests`; live type matrices PostgreSQL 59/59, CockroachDB 43/43, YugabyteDB 58/58 |
| WRT-008 | DuckDB INTERVAL upsert: the MERGE source sends a `TimeSpan` as text (`'3.04:05:06.0000070'`), which DuckDB can't cast | **Fixed** (2026-10-03): DuckDB binds an INTERVAL `TimeSpan` (DbType.Object) as DuckDB interval text (`3 days 04:05:06.789007`, µs, truncated), which works in INSERT, MERGE and WHERE; DuckDB.NET sent `TimeSpan.ToString()` when the type wasn't inferable and can't bind a negative TimeSpan natively (probed live, DuckDB.NET 1.5.6). `DuckDbIntervalBindingTests`; live DuckDB 27/27 |
| WRT-009 | TiDB BIT(64) upsert: wrote 9223372036854775809, read 72057594037928064 | Fixed 2026-10-04 (DEC-012): UInt64 columns on TiDB upsert from their own parameter (single row) or one statement per row (batch); live 40/40 |
| WRT-010 | FlatFile: NULL CHAR/VARCHAR reads back as spaces/empty string | **Upstream (pengdows.flatfile)** (2026-10-03): confirmed with the provider alone (0.2.1-preview.2): a delimited table with no NullToken writes NULL and '' as the same empty field and reads it back non-null. Recorded in pengdows.flatfile/ROADMAP.md (Priority 0); nothing to fix in pengdows.crud |
| WRT-011 | Null write of provider-typed columns: SQL Server VECTOR (sent as sql_variant), Oracle VECTOR (ORA-50028), Snowflake GEOGRAPHY/GEOMETRY ("No corresponding Snowflake type for type Object") | **Fixed** (2026-10-03): `MarkColumnParameter` gives a NULL bound as DbType.Object the DbType a value of the column binds with (`SqlDialect.NullParameterDbType`: vectors on text-binding dialects, Snowflake spatial); the compiled binders apply it, decided at compile time. `NullProviderTypedColumnBindingTests`; live SQL Server 34/34, Oracle 35/35, Snowflake 22/22 |

## Code review of the 2026-10-10 changes (`1914dad0..HEAD`, fifth pass) and slimming the public interface

Reviewed against [REVIEW_POLICY.md](../REVIEW_POLICY.md) by the author, two independent read-only reviewer
agents (the second one verified the first one's fixes and hunted afresh) and a separate review pass on
another model; the policy's mechanical hard-ban checks were run over every added production line. Scope: the
concurrency-gate and pool-governor work (allocation-free blocking waits, one admission primitive, one shared
acquire path, no clock reads when metrics are off) and the public-surface audit below.

### Findings and what was done (all test-first, each mutation-checked)

| ID | Sev | Finding | Fix |
|---|---|---|---|
| CR5-001 | P0 | The blocking waiter's deadline was `Ticks * Stopwatch.Frequency` in a `long`: it overflows above 15.4 minutes where the frequency is 1 GHz (Linux, macOS), so a blocking `Acquire` with `PoolAcquireTimeout` of 16 minutes or more threw `PoolSaturatedException` at once. | Deadline computed in floating point and capped. Tests at 16 min, 30 min, 1 h, 24 h, 25 days and `TimeSpan.MaxValue`. |
| CR5-002 | P1 | `PoolGovernor`'s own deadline had the same defect class: `PoolAcquireTimeout = TimeSpan.MaxValue` ("wait as long as it takes"; the config only validates > 0) was a one-tick budget on .NET 8. The gate-level tests had called the gate directly and never reached it. | Conversion capped; governor-level tests (red on net8.0). |
| CR5-003 | P1 | The gate's async wait armed `CancelAfter` for any timeout, which throws above about 49.7 days. | A timeout past what a timer can hold is treated as none (documented in `connection-pooling.md`). |
| CR5-004 | P1 | An interrupted blocked thread left its waiter queued, so a later grant went to a caller that was gone and the permit was lost. A second interrupt while leaving could do the same. | The waiter leaves the queue, a raced grant is given back, and every blocking step of the leaving sequence is retried; deterministic tests hold the gate's lock to force each case. |
| CR5-005 | P1 | A token cancelled between the immediate and the queued probe made `AcquireAsync` throw `OperationCanceledException` instead of `TaskCanceledException`. | Cancellation-aware probe restored in async mode; test uses the `TimeProvider` seam to cancel in exactly that window. |
| CR5-006 | P1 | The stale-registration guard in the cached sync waiter had no test (a mutation survived). | Test-only hook holds a cancellation callback in flight; the mutation is now caught. |
| CR5-007 | P1 | Two methods took five parameters (policy 5B). | The per-attempt flags are one small struct; costs 1-5% (0.3-2.3 ns) on the uncontended acquire. |
| CR5-008 | P2 | The metrics collector read the Stopwatch while the reader's timestamps came from the injected clock. | The reader supplies all three timestamps; `MetricsClock` refuses a clock at another frequency. |
| CR5-010 | P0 as rated by the separate review pass; P1 by the author | `ITrackedReader` publicly inherits `System.Data.IDataReader` (and `IDataRecord`) and is what `ISqlContainer.ExecuteReaderAsync` returns, so a System.Data reader interface is reachable; the new guard checked member outputs only, not base types, and could not see it. | The guard gap is fixed: `NoPublicTypeInheritsARawAdoNetType_ExceptTheGovernedReaderLease` inspects interfaces and base types and allows exactly `ITrackedReader` (mutation-checked: emptying the allowlist fails on it). The policy now says what "raw" means (the provider's own object, or a public type inheriting one) and names the sanctioned form, a governed lease wrapper. Not a leak of the provider's reader: the type documents lease semantics (holds the connection lock until disposed) and the raw reader never leaves the library. Whether it should keep inheriting `IDataReader` was API-010, closed 2026-10-10: it stays. |
| CR5-009 | P2 | Test adequacy: long-timeout tests passed vacuously if the thread started late; timing bounds could flake; a failed writer attempt leaving its writer interest behind was unobserved. | Tests wait for the waiter to be queued; bounds compare against the timeout, then dropped in favour of the timeout counters; new writer-interest test (mutation-checked). |

Also from the separate review pass: a real-PostgreSQL integration test that queues a read with a 60-day
`PoolAcquireTimeout` (it fails when the async timer clamp is removed), and an independent benchmark note.

Evidence: 11,284 unit tests on net8.0 and net10.0; full integration matrix on `306f6957` (17 databases, both
frameworks, 5,861 passed each) with one failure everywhere, **`Db2NativeLibraryBootstrapTests.TheModuleInitializerRegistersOnce_AndRegisteringAgainChangesNothing`**
("expected 1, got 2"). That test is **pre-existing**: the identical single-database run at `1914dad0` fails the same
way, it passes when run alone, and no commit in this range touches it or the Db2 bootstrap. Fixed afterwards by
9a1e3bc8 ("Db2 bootstrap adds clidriver dirs to LD_LIBRARY_PATH only once across assembly copies": it changes
`testbed/Db2/Db2NativeLibraryBootstrap.cs` and adds a case to `Db2NativeLibraryBootstrapTests`); not re-run by the 2026-10-13 audit.

Integration re-run on the final code, after the public-surface pull-back (`d479482b`): 17 databases on each
framework, 5,861 and 5,860 passed, the same counts as before the pull-back; the pre-existing Db2 bootstrap failure on
every database, plus one `ServerConnectionLimitLiveProbeMySqlSqlServerTests.SqlServer_ClampOn_AnUnlimitedServerLeavesThePoolsAtTheProviderDefault`
failure per framework, both with the same `Docker.DotNet.DockerApiException: ... container ... is not running` raised
while the test execs inside the SQL Server container it started. That is infrastructure, not pooling: the whole live-probe
class passes alone, 5 of 5 on net8.0 and net10.0 (also twice earlier), and it failed in 3 of the 4 full matrix runs
with this identical signature, so the container is dying under the matrix's parallel load. Open (test
infrastructure, DEC-011): run the live-probe tests in their own phase, or give that container its own memory limit.
Resolved 2026-10-12: the container's own log shows `sqlservr` dying with a fatal-error core dump while it starts (not OOM,
not the library), so the probe now retries a failed container start up to 3 times on a fresh container.

Performance (uncontended acquire + release, one slot): blocking 66.3 -> 21.8 ns, async 77.2 -> 29.5 ns, same 48 B;
with the writer turnstile 86.9 -> 44.9 ns and 93.4 -> 51.9 ns. A 32-thread blocking storm on a 2-8 slot PostgreSQL
pool is within -4% to +6% of 2.0.5 and allocates about 36% less. Against SemaphoreSlim the strict-FIFO gate is
1.1-1.5x slower at 10-50 us holds on 1-8 slots and level at realistic database holds (docs/connection-pooling.md).

Residual risk: an interrupt landing in the post-wait steps of a normal (non-abandoned) acquire is covered by
structure, not by a test of its own; not run on Windows.

### Slimming the public interface (principle: expose only what needs exposing)

Public is permanent: adding API later costs a minor version, removing it costs a major, so the default is closed
(REVIEW_POLICY.md 4D). Raw ADO.NET objects never appear in public outputs.

**Method.** (1) ApiCompat (`dotnet tool install Microsoft.DotNet.ApiCompat.Tool`) of the 2.0.5 packages against the
build, net8.0 and net10.0, with `--enable-rule-cannot-change-parameter-name`. (2) A reflection dump of every exported
type and its public/protected members for the three shipped assemblies, diffed against 2.0.5. (3) For every member of
every public interface, a count of where it is used (consumer docs, external projects, the core, its tests).

**Semver.** 2.0.6 is compatible with 2.0.5: nothing removed, no signature changed, no abstract member added to a
shipped interface (all 28 additions to existing interfaces have default implementations), no enum renumbered. The
only ApiCompat items are two fakeDb overrides whose parameters were named `_` in 2.0.5 and now carry the base-class
names (`ExecuteDbDataReader(behavior)`, `ReadAsync(cancellationToken)`); decision pending: keep with a suppression,
or revert.

**What 2.0.6 adds, after the pull-back:** `pengdows.crud` 9 types (`DataReaderMapper`,
`DatabaseContextColumnNameExtensions`, `DbProviderLoaderServiceCollectionExtensions`, five exceptions,
`HierarchyId`); `pengdows.crud.abstractions` 5 types (`AuditCreationPolicy`, `SavepointCapabilities`,
`SessionInitializationFailureMode`, `IReadOnlyViolation`, `ITenantContextLease`) and default members on existing
interfaces; `pengdows.crud.fakeDb` 4 types (`CapturedCommand`, `CapturedParameter`, `fakeDbColumn`, `fakeDbInterval`).

**Pulled back before 2.0.6 ships** (unreleased, so no semver cost; pinned by `PublicSurfaceGuardTests`):

| Item | Why it was public | Now |
|---|---|---|
| fakeDb `fakeDbNpgsqlParameter`, `fakeDbOracleParameter`, `fakeDbInformixParameter`, `fakeDbInterBaseParameter`, the four `fake*DbType` enums, `fakeDbProviderDecimal` | So the library's reflection-based provider code (it sets `NpgsqlDbType` and similar by property name) has a target of the right shape. The enums only because a public property needs a public type. | `internal`; tests reach them through `InternalsVisibleTo`; `CapturedParameter` reports the provider type by name. fakeDb stays free to grow, but provider-shaped doubles are internal. |
| `BaseTableGateway<T>.AuditFieldSnapshot` and the protected `SnapshotAuditFields`, `RestoreAuditFields`, `RestoreAuditFieldsIfFailed` | Side effect of the audit-restore bug fix: new protected API for every subclass. | `internal`. |
| `DatabaseContext.CreateAsync(config, DbDataSource, ...)` | Mirror of the constructor that takes a data source; a data source is exactly the object that lets a caller bypass the governor. | `internal` (the shipped constructor stays). |
| `ISqlDialect.IsEmbeddedSingleWriterEngine`, `DetectInMemoryKind`, `GetReleaseSavepointSql`, `CoerceConnectionMode`, `IsClientServerDatabase`, `SupportsPaging`, `SupportsSemicolonStatementSeparator`, `JoinParenthesization`, and the enums `InMemoryKind` and `JoinParenthesization` | Plumbing between the context and its internal dialects; not documented for consumers. | Moved to `IInternalSqlDialect` (existing precedent); reached through extension methods in `InternalSqlDialectExtensions` with the old defaults as the fallback for a non-internal dialect. API baseline regenerated (464 -> 456). |

Kept public on purpose: `RequiresMergeStatementTerminator`, because `docs/capability-discovery.md` tells consumers
to branch on it when writing custom MERGE SQL. **To reconsider** (a SQL-first consumer could plausibly want them, and
adding one back is a minor release): `SupportsPaging` (the public `AppendPaging` throws without paging),
`SupportsSemicolonStatementSeparator` and `JoinParenthesization` (custom batch and join SQL).

**3.0 backlog: shipped in 2.0.5, cannot be removed without a major version.**

| ID | Item | Why |
|---|---|---|
| API-001 | `IDatabaseContext.DataSource` (also on `DatabaseContext` and `TransactionContext`) | Hands out the raw `DbDataSource`: `context.DataSource.CreateConnection()` bypasses the governor, the pools and lifecycle tracking. The only raw ADO.NET outputs in the public surface; `PublicSurfaceGuardTests` allows exactly these three and fails on any new one. |
| API-002 | `ConnectionLocalState.ComputeShapeHash(DbCommand)` | Public static helper on a public class; internal use only. |
| API-003 | `IEphemeralSecureString.Reveal`, `WithRevealed`, `WithRevealedAsync` | A public interface that hands out the plaintext secret; used only inside the core. |
| API-004 | `IConnectionLocalState.MarkSessionSettingsApplied` | Plumbing. **Deprecated on 2.0.6:** the type already was; the member is removed in 3.0. |
| API-005 | `IDataSourceInformation.DefaultPrepareStatements`, `IsUsingFallbackDialect` | Undocumented, unused outside the core. **Deprecated on 2.0.6** (warning); removed in 3.0. |
| API-006 | `IDatabaseProductInfo.ProductName`, `ProductVersion` | Undocumented; only tests use them. **Deprecated on 2.0.6** (warning); removed in 3.0. |
| API-007 | `IIsolationResolver.GetSupportedLevels`, `ResolveWithDetail` | Undocumented, unused outside the core. **Deprecated on 2.0.6** (warning); removed in 3.0. |
| API-008 | `ISqlDialect.ParameterMarkerAt` | Undocumented plumbing. **Deprecated on 2.0.6** (warning); removed in 3.0. |
| API-009 | The 99 public classes and types of `pengdows.crud` shipped in 2.0.5 | Not yet audited: which could be internal. |
| API-010 | `ITrackedReader : IDataReader, IDataRecord` (shipped in 2.0.5, returned by `ExecuteReaderAsync`) | **Closed 2026-10-10 by the maintainer: intentional, stays.** The governed lease is an `IDataReader` on purpose (it feeds `DataTable.Load` and the mappers); the provider's own reader never leaves the library. `PublicSurfaceGuardTests` allows exactly this inheritance. Not a 3.0 candidate. |

**Guards.** All in the build as of 2026-10-10. `PublicSurfaceGuardTests` pins the pull-backs above, ratchets raw ADO.NET *outputs* (allows exactly the three `DataSource` properties) and raw ADO.NET *inheritance* (allows exactly `ITrackedReader`). API-GUARD-1 `Microsoft.CodeAnalysis.PublicApiAnalyzers` runs on the three shipped projects (`Directory.Build.props`); `PublicAPI.Shipped.txt` was seeded from the v2.0.5 tag and `PublicAPI.Unshipped.txt` holds what 2.0.6 added (92 abstractions, 68 core, 189 fakeDb members, plus fakeDb's ADO.NET contract work of 2026-10-23: the overrides the conformance suite required (`fakeDbConnection.DbProviderFactory`, `fakeDbTransaction.Save`/`Rollback(string)`/`Release`) and `fakeDbDriverQuirks` with `DriverQuirks` on the factory and connection, so tests can reproduce the driver defects the suite found now that fakeDb is conformant by default, plus two fakeDb overrides whose parameter names changed from `_` to `behavior`/`cancellationToken` when they started honouring them; both are `*REMOVED*`/re-added, binary compatible). An undeclared public or protected member fails the build (verified by adding a stray public type). RS0026/RS0027/RS0041 are off: they judge designs that already shipped. API-GUARD-2 package validation was already on (`EnablePackageValidation`, baseline 2.0.5; bump to 2.0.6 after release together with moving Unshipped into Shipped); `dotnet pack` is clean for all three. API-GUARD-3, an analyzer rule for raw ADO.NET outputs, was dropped: the guard tests plus RS0016 cover it without a second mechanism. The rules are in REVIEW_POLICY.md 4D and the PR template.

---

## GEN-001 design: same-connection generated-key retrieval (proposed 2026-09-28, implemented 2026-09-29)

**Problem.** Informix (`DBINFO`), SAP HANA (`CURRENT_IDENTITY_VALUE()`) and Access (`@@IDENTITY`)
return the generated id only on the connection that ran the INSERT. pengdows releases the
connection after each command, so the id query lands on another connection and returns 0. None of
their drivers accepts INSERT + SELECT in one command (all confirmed live), and none exposes the value.

**Existing pieces.** A container borrows its connection from its context
(`IInternalConnectionProvider.GetConnection`) and returns it (`CloseAndDisposeConnection`).
`TransactionContext` already pins one connection: its `GetConnection` returns it and
`SqlContainer` skips releasing it (`if (_context is not TransactionContext ...)`).
`GeneratedKeyPlan.SessionScopedFunction` exists in the public enum for this case, but the gateway
has no branch for it (it falls into the default path: insert, release, query on a new lease).

**Proposal (internal only; no public API change, so 2.0.6 and 3.0):**
1. An internal pinned-connection lease: acquire one connection (with its pool slot, and under
   SingleWriter the write permit) for a short sequence of commands, no transaction. Containers
   pinned to it use that connection and skip releasing it (the same rule `TransactionContext` relies
   on). Inside a caller's transaction, the transaction's connection is used as-is.
2. A real `SessionScopedFunction` branch in both `CreateAsync` overloads: INSERT, then
   `GetLastInsertedIdQuery()`, on the lease.
3. Dialects switch to it: Informix (the verified `CASE DBINFO(...)` query recorded in
   `InformixDialect`), HANA (`SELECT CURRENT_IDENTITY_VALUE() FROM DUMMY`), Access (`SELECT @@IDENTITY`).
4. The same lease closes CORE-016: the compound-statement fallback and the default path's
   `PopulateGeneratedIdAsync` have the same different-connection flaw.

**Rejected.** An implicit transaction around the INSERT (extra round trips on every create, changes
the caller's isolation, and an unlogged Informix database rejects `BEGIN WORK`); a compound command
(rejected live by Informix, HANA and Access); provider-specific APIs (none exist).

**Test plan (TDD).** fakeDb tests that the INSERT and the id query ran on the same connection and
the pool slot is released exactly once, including when the INSERT throws, under Standard,
SingleWriter and SingleConnection and inside a transaction; then implementation; then live on
Informix (always-on) and HANA (opt-in) through `CreateAsync_NonReturningProviders_InsertsSuccessfully`.
Access cannot be tested here (Windows only); say so in its dialect rather than claim it works.

**Not covered.** Snowflake and FlatFile have no engine mechanism; DEC-007 decides their behavior.

**As built (2026-09-29).** `connection/PinnedConnectionLease` (internal) acquires one write
connection through the context, and `SqlContainer.PinnedConnection` makes a container use it and
never release it; the lease releases it exactly once. Inside a caller's transaction no lease is
taken. The lease covers every plan whose id query follows the INSERT, which closes CORE-016: the
Returning/OutputInserted, CompoundStatement and ReaderInsertedId fallbacks and the default path.
`SessionScopedFunction` needed no branch of its own; it is the default path, now pinned. The
TEST-010 gate test that locked in the different-connection behavior was rewritten to assert the
same connection for all three fallback plans. Unit tests cover Standard, SingleConnection, a
caller's transaction and a failing INSERT (released once). FlatFile turned out to have ISO
sequences, so it uses `PrefetchSequence` instead (not covered by DEC-007 any more).

---

## Comment-only catch blocks (CATCH-001, listed 2026-10-17, branch 2.0.6)

Review policy 4B: a swallowed failure is a security defect. An external audit of 2.0.6 found no one-line empty catch in
the library (pinned by `LibrarySourceAuditTests.Policy4B_NoOneLineEmptyCatch`), but 25 catch blocks whose whole body is a
comment. Each comment says "ignore" with a reason of varying strength.

**The todo, for each of the comments below:** throw (make the catch rethrow, or remove it), then run the tests to see
what happens, and either put in a better comment, a more narrow catch, or otherwise decide what to do. Record the
decision and the test that pinned it next to the item. When all are decided, add a hygiene test that fails on any new
comment-only or empty catch that has no stated reason, so the list cannot grow back. (Done 2026-10-17, with a throw experiment on every catch: 34 comment-only catches were found, 28 unit tests went red, 11 catches were unpinned and are now pinned by `CatchBlockPinningTests`, narrowed, removed, or recorded as a verification gap;  `Catch001_EveryCommentOnlyCatchStatesAReason`; it also found seven catches the list missed, now commented.)

Line numbers drift: re-locate each by its comment text.

| Strength of the reason today | Where (file:line at 2026-10-17) | Comment today | Decision |
|---|---|---|---|
| none | `DatabaseContext.cs:589` | `ignore` | [x] Removed (both copies): `SemaphoreSlim.Dispose` does not throw. Suites green. |
| none | `DatabaseContext.cs:633` | `ignore` | [x] Removed with :589. |
| none | `dialects/FirebirdDialect.cs:465` | `ignored` | [x] Kept broad, reason sharpened: detection probe, any failure = not this product. Pinned by the Firebird detection tests (throw experiment red). |
| none | `DatabaseContext.Initialization.cs:918` | `/* ignore */` | [x] Removed 2026-10-18: it was dead code, `TrackedConnection.Dispose` already logs a failing provider dispose and never throws. The end behaviour is pinned by `FailedInitialization_ADisposeThatThrows_DoesNotMaskTheOriginalFailure` (needed the new fakeDb `SetFailOnDispose`). |
| none | `SqlContainer.cs:2482` | `/* ignore */` | [x] Kept broad: provider-defined refusals of `Connection = null`. Pinned 2026-10-18 by `ACommandThatRefusesToClearItsConnection_StillExecutesAndIsDisposed` (red under a throw). |
| none | `dialects/PostgreSqlDialect.cs:969` | `/* ignore */` | [x] Kept; cosmetic test-connection normalisation. Throw experiment: `PostgreSqlDialect_AdditionalBranches_AreCovered` red. |
| vague | `SqlContainer.cs:942` | Ignore failures: provider may reject certain values in some states. | [x] Kept broad, comment rewritten: provider property getters/setters throw provider-defined types. Pinned 2026-10-18 by `CopyingProviderProperties_OnePropertyThatRefusesTheValue_DoesNotStopTheOthers` (red under a throw). |
| wrong (a test double) | `BaseTableGateway.Core.cs:403` | Ignore fallback property access failures (e.g., strict mocks). Production code must not swallow a failure for a mock; remove with the Moq removal | [x] Removed earlier (suites green without it). |
| narrow cause, broad catch | `dialects/DuckDbDialect.cs:321` | Ignore; if pragma also fails, return null | [x] Kept broad, reason sharpened (probe). Pinned by `GetProductNameAsync_Should_Return_Null_When_Both_Queries_Fail`. |
| narrow cause, broad catch | `dialects/FirebirdDialect.cs:542` | ignore and try monitor table next | [x] Kept: engine query failure falls through to the monitor table. Pinned by `..WhenEngineQueryThrows_FallsBackToMonitor`. |
| narrow cause, broad catch | `dialects/FirebirdDialect.cs:559` | ignore and fall through | [x] Kept, reason sharpened. Pinned by `..WhenBothQueriesFail_ReturnsEmptyString`. |
| narrow cause, broad catch | `internal/DatabaseDetectionService.cs:617` | Heuristic only - don't fail on parse errors | [x] Narrowed to `ArgumentException`; suites green. |
| narrow cause, broad catch | `types/converters/CidrConverter.cs:143` | Fall through to return false (a TryParse-style method) | [x] Narrowed to `InvalidCastException`/`TargetInvocationException`; `CidrConverter_TryConvert_NpgsqlShim_InvalidNetmaskType_ReturnsFalse` pins it. |
| reasoned | `internal/MetricsCollector.cs:454` | Metrics notification is instrumentation, not execution: it must never turn a successful command into an apparent failure | [x] Kept: pinned by `CommandSucceeded_MetricsChangedSubscriberThrows_DoesNotPropagate` (red under throw). |
| reasoned | `internal/UniqueConnectionStringRegistry.cs:153` | Best-effort diagnostic: a broken logging sink must not stop registration for the remaining keys | [x] Kept: pinned by `DuplicateConnectionString_NotEnforced_LoggerThrows_ConstructionStillSucceeds`. |
| reasoned | `TypeCoercionHelper.cs:726` | Swallow logging failures to avoid breaking enum parse fallbacks | [x] Kept: now pinned by `CatchBlockPinningTests.EnumFailureWarning_BrokenLoggingSink_DoesNotBreakTheRead` (was unpinned). |
| reasoned | `TypeCoercionHelper.cs:738` | Ignore logging failures in debug-only fallbacks | [x] Kept: now pinned by `CatchBlockPinningTests.BadJsonPayload_BrokenLoggingSink_StillThrowsTheJsonException` (was unpinned). |
| reasoned | `infrastructure/PoolGovernorConcurrencyGate.cs:374` (`ThreadInterruptedException`) | Interrupted again while leaving: finish leaving first | [x] Kept: pinned by three `PoolGovernorConcurrencyGateBlockingWaitBoundaryTests` (red under throw). |
| reasoned, waived | `wrappers/TrackedReader.cs:916` | Provider rejected Connection=null after execution: swallowed by design (`REVIEW-POLICY-WAIVER`) | [x] Kept (waiver): pinned by the Snowflake compatibility tests. |
| reasoned | `dialects/PostgreSqlDialect.cs:205` (`ArgumentException`) | Non-Npgsql parameters and old provider versions use normal inference | [x] Kept (already narrow, `ArgumentException`); pinned by `PostgreSqlDialect_AdditionalBranches_AreCovered`. |
| reasoned | `dialects/SqlDialect.cs:2222` | Ignore provider-specific reset failures; pooled parameters should remain usable | [x] Kept: pinned by `CreateDbParameter_ProviderPropertyThatRefusesReset_IsSkipped_OthersStillReset`. |
| reasoned | `dialects/SqlDialect.cs:2248` | Ignore providers that don't support ResetDbType | [x] Kept: a throw experiment made `Firebird_AppendPaging_UsesOffsetFetch` red. |
| reasoned | `dialects/SqlDialect.cs:3114` | Schema may not be available for all connections; fall back to runtime version string | [x] Kept: a throw experiment made `IDataSourceInformation_ExposesParsedVersion` red. |
| reasoned | `DatabaseContext.Initialization.cs:1856` | Ignore process inspection failures and fall back to the library name | [x] Narrowed to `InvalidOperationException`/`NotSupportedException`/`Win32Exception` (the documented `ProcessName` failures). The reader is now a parameter (`ReadProcessName`), so `ProcessNameThatCannotBeInspected_FallsBackToTheLibraryName` makes it fail (red under a throw). |
| reasoned | `DatabaseContext.Initialization.cs:1930` | Ignore parse errors: no application name available | [x] Narrowed to `ArgumentException`; pinned by `MalformedConnectionString_HasNoApplicationName`. |

Found by the hygiene test and the throw experiment, not on the original list: `DatabaseContext.Initialization.cs` `TryGetDataSourcePath`
(narrowed to `ArgumentException`; its old comment was wrong, it returns the raw text, and `NonKeyValueConnectionString_IsItsOwnDataSource`
pins that), `SqlContainer.cs` parameter-owner removal (already narrow), `TrackedConnection.cs` `DetachStateChangeHandler`
(`ObjectDisposedException`, pinned by `DisposedConnectionRefusesStateChangeAccessTests`), and seven in `TrackedReader.cs` (MySql.Data
null-refs and type-name probing; the MySql tests and `TrackedReaderBranchTests` go red under a throw).

## Batch Operations

The current batch implementation (`TableGateway.Batch.cs`) handles chunked multi-row INSERT,
UPDATE, and UPSERT with automatic parameter-limit-aware splitting. The following extensions
were designed but not built.

### Provider-optimized bulk load

For very large datasets (tens of thousands of rows), native bulk-load protocols are 10–100×
faster than parameterized multi-row INSERT.

| Database | Mechanism | Notes |
|----------|-----------|-------|
| PostgreSQL | `COPY … FROM STDIN` (binary or CSV) | Requires `NpgsqlBinaryImporter` or `COPY` command |
| SQL Server | `SqlBulkCopy` | ADO.NET class; bypasses row-by-row binding entirely |
| DuckDB | `COPY … FROM` (CSV/Parquet/Arrow) | Analytical workloads; Arrow appender is fastest |
| Oracle | Array binding via `OracleCommand` | Set `ArrayBindCount`; avoids per-row round-trips |
| MySQL/MariaDB | `LOAD DATA INFILE` | Requires `LOCAL INFILE` server permission |
| Firebird | Batch API (Firebird 4.0+) | `FbBatchCommand`; older versions fall back to multi-row INSERT |

None of these are in scope for the current `BatchCreateAsync` / `BatchUpsertAsync` surface.
When added, they should sit behind the existing `Build`/`Execute` split so callers are not
forced to change call sites.

### `ContinueOnError` / partial-batch error handling

Currently, if any `ExecuteNonQueryAsync` call inside a batch loop throws, the exception
propagates immediately and remaining chunks are not executed. A `ContinueOnError` option
would collect per-chunk failures and return a structured result instead of throwing.

Sketch of the intended API:

```csharp
public record BatchError(int ChunkIndex, int StartRow, int EndRow, Exception Exception);

public record BatchResult(int RowsAffected, IReadOnlyList<BatchError> Errors);
```

The decision on whether to add this depends on whether callers actually need partial success
semantics. Most transactional use cases do not — a transaction wrapping the whole batch is
usually the right answer.

### Progress reporting

For long-running batches an `IProgress<BatchProgress>` callback was sketched:

```csharp
public record BatchProgress(int ChunksCompleted, int TotalChunks, int RowsAffected);
```

Would be passed as an optional parameter alongside `CancellationToken`. Low priority unless
a caller actually needs it — the cancellation token already lets the caller abort.

### Resumable / checkpointed batches

The idea: record which chunks completed successfully so a retry can skip them. Requires
stable chunk boundaries (deterministic ordering) and external state storage. Complex enough
that it probably belongs outside the library, in application code that calls `BuildBatchCreate`
and manages the resulting `IReadOnlyList<ISqlContainer>` directly.

### Streaming batch input

Accept `IAsyncEnumerable<TEntity>` instead of `IReadOnlyList<TEntity>` so callers can
generate entities lazily without materializing the full set first. Chunking would need to
buffer `N` rows at a time rather than pre-splitting the full list.

---

## Session Settings

**Done** (checked 2026-10-13). `SessionSettingsPreamble` is not a member of `IDatabaseContext` on 2.0.5 (tag `v2.0.5`)
or on 2.0.6: only the internal extension `GetSessionSettingsPreamble()`
(`pengdows.crud/internal/InternalSessionSettingsExtensions.cs`) remained at that check. It was removed later as dead code (commit `34a03801`, "remove dead session-settings helpers"), so `GetSessionSettingsPreamble` no longer exists. The public replacement is
`GetBaseSessionSettings()` / `GetReadOnlySessionSettings()` (`PublicAPI.Shipped.txt`). The earlier
tracked usage in `benchmarks/CrudBenchmarks/ViewPerformanceBenchmarks.cs` no longer exists.

---

## Oracle

### Array binding
Oracle's `OracleCommand.ArrayBindCount` allows a single `ExecuteNonQuery` to insert N rows
with array-valued parameters, avoiding multi-row VALUES syntax entirely. More efficient than
INSERT ALL for large row counts. Requires ODP.NET (Managed or Unmanaged); not available via
the generic ADO.NET `DbProviderFactory` abstraction, so would need provider-specific code
paths. **Done on 3.0** (b30c970); on 2.0.6 it is BP-309, part of DEC-003.

### Batch UPDATE strategy
The base `SqlDialect.SupportsBatchUpdate` returns `false`, so batch updates fall back to one
`UPDATE` per entity; `OracleDialect` overrides it to `true` on 2.0.6 (BP-310). PostgreSQL uses `UPDATE FROM VALUES` and SQL Server
uses `MERGE`; Oracle has no direct equivalent without either a global temporary table or
PL/SQL. **Done on 3.0** via MERGE with a UNION ALL/DUAL source (e639f9a); on 2.0.6 it is BP-310,
part of DEC-003.

---

## Metrics integration for batch operations

The existing `MetricsCollector` tracks per-command parameter counts and execution times.
Batch operations currently show up as N individual command records. A batch-aware metrics
event (total rows, chunk count, total duration) would make the dashboards more useful for
diagnosing batch throughput.

---

## Analyzer improvements: multi-tenancy footguns

Motivated by a real integration (a multi-tenant wiki app wiring up `AddMultiTenancy` +
`ITenantContextRegistry` for the first time): the existing analyzers caught one real mistake
(`PGC001`, tried to register `IDatabaseContext` as scoped so it could be resolved per-request)
but only after the wrong design was already half-built, and didn't catch a second, more
dangerous mistake at all (application code calling gateway methods without passing the
per-request `IDatabaseContext`, silently falling back to whatever context the gateway singleton
was constructed with — the bootstrap tenant). `PGC025` (`GatewayMethodContextParameterAnalyzer`)
already enforces `ctx = contextArg ?? Context` threading *inside* gateway subclasses, but has no
opinion about *callers* of those gateways.

Three ideas, roughly in order of how early each would have caught the actual mistakes made:

### 1. Flag `IDatabaseContext` as a direct injection point in multi-tenant projects

The root mistake wasn't the scoped registration — it was designing endpoints/controllers to
take `IDatabaseContext` as a constructor/action/delegate parameter at all, once multi-tenancy is
in play. A directly-injected `IDatabaseContext` always resolves to whatever was registered at
startup; it can never vary per request.

Sketch: a compilation-wide analyzer that, when it detects a call to `AddMultiTenancy` anywhere
in the project, flags any minimal-API delegate parameter, MVC controller constructor/action
parameter, or `[FromServices]` property of type `IDatabaseContext`. Message: *"IDatabaseContext
should not be injected directly in a multi-tenant app — resolve it via
ITenantContextRegistry.GetContext(tenantKey) per request instead."*

This is the earliest possible intervention — it would fire on the very first draft, before
anyone gets as far as writing a (bad) DI registration for it.

### 2. Flag gateway calls that omit the optional context argument, project-wide

**Done** as PGC029 (`GatewayCallSiteContextAnalyzer`), opt-in via `<PengdowsMultiTenancy>true</PengdowsMultiTenancy>`,
on both branches since UNIFY-001 (2026-09-28). The text below is the original motivation.

This is the dangerous one: omitting `contextArg` at a call site doesn't throw, it silently runs
against the wrong tenant's database. `PGC025` already has all the machinery to recognize
"gateway method with an optional trailing `IDatabaseContext? contextArg = null`" — it just
restricts its search to methods declared *inside* gateway-derived types (`IsGatewayType`).
Extending the same detection to arbitrary call sites (any invocation of one of those methods,
regardless of the containing type) — gated on `AddMultiTenancy` being present in the project, so
single-tenant apps aren't forced into always passing context explicitly — would have caught
every one of the ~20 call sites that needed fixing by hand in `Program.cs`, at compile time
instead of via manual grep.

Open question: whether to make this unconditional (flag *any* omitted context argument,
tenancy or not) since even in a single-tenant app it's evidence the call is relying on a
gateway's constructor-bound default rather than an explicit transaction/context — that's
arguably always worth a lint, just lower severity than the multi-tenant case.

### 3. Make `PGC001`'s message tenancy-aware

Right now `PGC001` says *"...must not be registered as scoped or transient"* and stops there —
correct, but it doesn't point anywhere. If `AddMultiTenancy` is also present in the compilation,
append: *"...for per-request tenant resolution, use ITenantContextRegistry.GetContext(tenantKey)
instead."* A code-fix provider that rewrites the offending `AddScoped<IDatabaseContext>(...)`
factory into a `ITenantContextRegistry`-based resolver would go further, but even just the
improved message answers the question the person was actually trying to solve when they reached
for `AddScoped` in the first place.

None of these three replace integration testing — they catch DI-shape/call-site mistakes at
compile time, but "does Host-header-based tenant routing actually land on the right tenant" is
a runtime behavior that still needs an end-to-end test (see the wiki app's
`MultiTenancyEndpointTests` for the pattern: boot the real app via `WebApplicationFactory`,
send requests with different `Host` headers, assert against `ITenantContextRegistry.GetContext`
directly).

---

## OpenTelemetry metrics adapter

**Built:** the `pengdows.crud.opentelemetry` project exists on both branches. It is not yet identical
(UNIFY-003: identical once 3.0 takes 2.0.6's files in the forward-port). Its design and
instruments are documented in [`opentelemetry-metrics.md`](opentelemetry-metrics.md) and the
package's own README.

## Pool capacity tuning (3.0)

The per-role `DatabaseMetrics.Read`/`.Write` and `PoolStatisticsSnapshot` already separate
"not enough permitted concurrency" (queue and wait up, command latency flat) from "the database
is degrading under concurrency" (command p95/p99 and deadlocks up too). Two gaps remain. Both
are new behavior, so they target 3.0.

| ID | Item | Target | Status |
|----|------|--------|--------|
| POOL-001 | **Pool wait/hold percentiles.** `PoolStatisticsSnapshot.AverageWaitMs`/`AverageHoldMs` are total ticks divided by acquisitions, so 100 waits of 500 ms among 99,900 waits of 0 ms read as a 0.5 ms average. Add p95/p99 for governor acquisition wait and slot hold time, reusing the memoized percentile rings commands and transactions already use (BP-122: recompute every 32nd call). Keep the recording off the governor's lock-free fast path cost-neutral; export through the OTel bridge alongside the existing `pengdows.db.client.pool.*` instruments Wanted by the benchmarks too: an internal-only variant (a percentile ring on the governor read through an internal accessor, no public snapshot change) was considered for 2.0.6 and declined on 2026-10-18, since 2.0.6 is the last 2.0 release and the change sits next to the acquire fast path. | 3.0 | Open |
| POOL-002 | **Server connection-ceiling discovery.** Read the server's connection limit where it is cheap and permitted (PostgreSQL-family `max_connections`, MySQL-family `max_connections`, SQL Server `@@MAX_CONNECTIONS`/`user connections`, Oracle `processes`/`sessions`, Sybase ASE `number of user connections`, ...) through a dialect capability, not a database-type switch. Log a warning when a context's configured reader + writer maximum reaches it, and expose it next to `MaxSlots`. **Do not clamp `MaxSlots` to it:** the ceiling is shared by every client, node and admin session on the server, so no single context can own it. Permission-denied or unsupported lookups report "unknown", never fail construction | 3.0 | Open |
| POOL-003 | **Adaptive pool limit on refusal.** When a connection open fails with `TooManyConnectionsException`, lower the governor's permitted concurrency to pengdows' own in-use count at that moment (the survey below shows a server-side count is mostly invisible to an app account), then probe back up over time. Needs: `PoolGovernor` to drive the gate's existing `SetLimit` (the gate is already resizable and tested; nothing in the library calls it yet), a floor so one refusal can't drop the pool to 0, recovery policy (time- or success-based), and metrics/logging for every resize. Design: "POOL-003 design" below. A per-account refusal (PostgreSQL role limit, MySQL 1226/1203, Oracle ORA-02391) means the observed count really is this account's budget; a server-wide refusal (53300, 1040, ORA-00018/00020, Db2 57030) is shared with every other client, so the lowered limit is only a hint. SQL Server, Sybase ASE and SAP HANA send nothing identifiable at their limit, so they can only use POOL-002's configured value. **Decision pending**: 2.0.x or 3.0 (see "Decisions pending" below) | 3.0 (decided 2026-10-18) | Open |

### POOL-003 design (agreed 2026-10-11, revised the same day; not built; 3.0)

**Why.** A pool sized above what the server accepts turns a storm into connect churn: the server accepts each
connect, refuses it ("too many clients", 53300), and the pool retries. Every attempt takes an ephemeral source
port that stays in TIME_WAIT for 60 s, so the churn exhausts the host's range (measured in
`PostgreSqlConnectionGovernanceBenchmarks`; a results note with the controlled measurement is still to be written
under `benchmarks/CrudBenchmarks/results/`). The gate can already resize:
`PoolGovernorConcurrencyGate.SetLimit(int)` moves the effective limit between 1 and the configured maximum while
leases are out (lowering never revokes a lease, raising admits queued waiters) and is covered by race tests.
What is missing is the wiring and the policy.

**Prerequisite (2.0.6; committed as ec65b1e0).** A refusal reached the caller as
`TooManyConnectionsException` from commands but not from `BeginTransaction`: `TransactionContext` threw the raw
provider exception from the open step and wrapped a refused begin in a generic `TransactionException`.
The fix (a shared `SqlContainer.TranslateProviderFailure` used by both `TransactionContext` paths) and
`ConnectionLimitRefusalSurfacingTests` (9 cases, every entry point) pass on net8.0 and net10.0 (11,294 unit
tests), and are in `HEAD` as their own commit, ahead of any adaptive work.

**The idea: a refused caller never leaves its place.** Work is not dequeued until it holds a successful
connection. When an open is refused, the caller **keeps its permit**, the limit is lowered, and the caller retries
the open itself. Nothing is given back and requeued, so there is no second queue, no lane, no `RefuseAndRequeue`
and no waiter-ownership question, and the gate needs no change beyond the `SetLimit` it already has. Order is
kept by construction: the waiters behind it are not promoted while permits exceed the limit, so a refused caller
effectively has priority without any mechanism to say so, and nothing jumps the line.

**Trigger.** A provider open failure that the dialect's translator classifies as `TooManyConnectionsException`,
and nothing else. The hook that sees the failure first is `TrackedConnection`'s open-failed callback, but it is an
exception filter that receives the *raw* provider exception and cannot await or change state, so the decision is
taken from the translated type, after the filter, in the retry owner below; the filter only records.
`TrackedConnection` has no dialect today, so `DatabaseContext` passes it a translation delegate at construction,
`Func<Exception, DatabaseException?>`, built the way the transaction fix builds it
(`SqlContainer.TranslateProviderFailure(dialect, ex, DbOperationKind.Unknown)`). The delegate is used only for
the decision and for the exception thrown when the time budget runs out; the raw provider exception still reaches
the failure-recording callback untouched, and any failure that is not a refusal propagates raw, as now, to be
translated by `SqlContainer` / `TransactionContext`. A plain `ConnectionException` means an unreachable or dead
server, which is not a capacity problem and never resizes. SQL Server, SAP HANA and Sybase ASE send nothing
identifiable at their limit, so adaptation is off for them and POOL-002's up-front value is all they get.

**Retry owner: `TrackedConnection.Open` / `OpenAsync`.** `DatabaseContext` only acquires the governor slot and
constructs the connection object; the open happens later, in `SqlContainer` (commands) and `TransactionContext`
(transactions), both through `DatabaseContext.OpenConnection[Async]` into `TrackedConnection`. That is the one
place every open passes, sync and async, and it owns the `PoolSlot`. The `TrackedConnection` and the `PoolSlot`
the callers hold stay the same objects throughout: the permit is never released and re-acquired.

**On a refusal, in this order.**
1. Translate; decide it is a refusal (otherwise rethrow the raw exception, nothing changes).
2. Shrink: `SetLimit(max(1, opened))`, never raising the limit in this step. The refused caller's permit is now
   over the limit (available permits go negative, which the gate already allows); nobody else is admitted until
   enough leases close.
3. Unsubscribe the `StateChange` handler from the failed provider connection and dispose it immediately, so its
   resources are not held while waiting and its disposal raises no close or broken transition (it never reached
   `Open`, so the open count and close metrics have nothing to undo). A provider `Dispose` that throws is caught
   and logged at debug; the reference is dropped regardless.
4. Wait a backoff interval (5 ms, doubling to about 200 ms, with jitter) inside the time budget. The wait is the
   async delay or a blocking wait, for the async and sync paths, and honours the caller's `CancellationToken` where
   there is one.
5. Build a fresh provider connection from the creation delegate. If building throws, that is the failure of this
   attempt and propagates (translated by the caller's layer like any open failure; the permit is released by the
   normal disposal path, once).
6. Subscribe the handler to the replacement, reset the per-open state (`_driverReportedStateChange`; `_wasOpened`
   is still 0, only a successful open sets it), and open it. A success runs the normal first-open and
   session-settings hooks, once, on the replacement. A further refusal returns to step 2 (the shrink is then a
   no-op unless more leases opened or closed).

**Why a retry can succeed.** Leases released by other callers return their connections to the provider's pool as
idle connections that stay open on the server. A fresh open from the same pool takes an idle one before it tries
to create a physical connection, and that does not count against the server's limit. So the refused caller
succeeds as soon as something is released, which is the "wait until a successful open" the design relies on. That
is a property of the provider's pool, verified per provider by the integration cases below, not assumed.

**Two pools, one server budget.** A `DatabaseContext` has two governors, reader and writer (`_readerGovernor`,
`_writerGovernor`), each in front of its own provider pool, and in `Standard` mode they usually share one server's
connection limit (`_readerSharesWriterServer`). A refusal on one pool is therefore news about the *sum*, so the
shrink is a context-level decision, not a per-governor one. The adaptive state is one number plus a window, and the
limits are a pure function of it:
- **State:** `budget` (the combined number of connections the context allows itself) and the recovery window
  timestamp. Starts at the configured total (`configuredReader + configuredWriter`).
- **Limits are derived from the configured maxima, never from the current limits:** `limits = Resolve(configuredReader,
  configuredWriter, budget)`. This matters because `SplitSharedProviderPoolBudget(requestedR, requestedW, limit)`
  returns its inputs unchanged whenever their sum already fits, so feeding it the current (shrunken) limits could
  never produce a larger pair: recovery from 5/5 with a budget of 11 would return 5/5. Given the configured maxima as
  the requests, the split is monotonic in the budget: a bigger budget gives a bigger or equal pair, and
  the pair never exceeds the configured maxima.
- **`Resolve` keeps forbidden pools forbidden.** A role configured to 0 (`MaxConcurrentReads/Writes = 0`) stays 0;
  the other role gets `min(configured, budget)`, because the splitter returns a pair with a 0 in it untouched
  and would ignore the budget. When both roles are nonzero it is `SplitSharedProviderPoolBudget` (both keep at least
  1; `SingleWriter` keeps the writer at 1).
- **On a refusal:** `budget = min(budget, opened_reader + opened_writer)` (snapshots; when a replica is a separate
  server, only the refused role's own opened count against its own role's configured maximum), floor at the number
  of nonzero roles, then apply `Resolve` to both governors.
- **Recovery:** `budget = min(configuredTotal, budget + 1)` after a window with no refusal, then `Resolve`. The
  refused caller retries inside its own role's governor, as in the rest of this design.
- **One serialization point.** The two governors' gate locks cannot make the pair atomic, and concurrent callbacks
  would otherwise read different opened-count snapshots and interleave a refusal with a recovery. All adaptive
  state (the opened-count snapshot, the budget, both `SetLimit` calls and the window) is guarded by a single lock on
  the context. Lock order is always context adaptive lock, then a gate's lock (`SetLimit`); gate code never calls
  back into the context, so the order cannot invert. Refusals are rare. Recovery is evaluated on successful opens
  and reads one volatile (`budget < configuredTotal`) before taking the lock, so the steady state never takes it.

**Evidence for a shared budget (2026-10-11).** The static split already costs capacity today. In the slow-call storm
(`docs/connection-governance-investigation-2026-10.md`, 4.4) a read-only workload on a context configured 20/20
against a server with 22 usable connections gets 11 reader slots, because the clamp divides the budget between the two
roles regardless of use; `Pengdows_Governed11` (11 per role, no clamp) fails exactly the same 29,276 of 39,000 calls as
`Pengdows_Clamped`. Declaring the context read-only (`MaxConcurrentWrites = 0`) gives the reader its full 20 and matches
StormGate. An undeclared one-sided workload cannot be told apart from one about to write, so the remedy is a budget the
idle role's share can be lent from, not automatic read-only promotion (the first write would be refused). Whether
`Resolve` should keep a static split or move to a lendable shared budget is the open design decision here: **decided
below, in "Per-server ceiling (direction agreed 2026-10-11)"**.

**Measured evidence behind that decision** (PostgreSQL `max_connections=25`, 22 usable, 1,000-way concurrency, 300 ms
calls, 39,000 per case; per-process counts from `benchmarks/CrudBenchmarks/results/postgres-connection-governance-run-2026-10-11.md`):

| Arm | Reader slots | Wait | Failed | Batch time |
|---|---|---|---|---|
| Governed, 20/20, no clamp | 20 | 5 s | 21,320 | 10.2 s |
| Governed, 20/20, no clamp, patient | 20 | 30 s | 0 | 22.57 s |
| Clamped, 20/20 | 11 | 5 s | 29,276 | 10.2 s |
| Clamped, 20/20, patient | 11 | 30 s | 0 | 41.24 s |
| Clamped, writes forbidden, patient | 20 | 30 s | 0 | 22.58 s |
| 11 per role by hand, no clamp (`Governed11`) | 11 | 5 s | 29,276 | 10.2 s |
| Writes forbidden, no clamp, default wait (`ReadOnly`) | 20 | 5 s | 21,320 | 10.2 s |
| Dapper or EF + StormGate (20 permits) | 20 | 30 s | 0 | 22.6 s |

What it proves: (1) the clamp is exactly its split (`Governed11` fails the same calls as `Clamped`); (2) a context
that declares it never writes keeps the full reader and matches StormGate, so the split is the whole cost; (3) the
slow-call failures are acquire timeouts that follow `2 x 17 x slots` per batch, so slots and wait decide them, not
the clamp or a read-only declaration (`ReadOnly` fails the same 21,320 as `Governed`); (4) no pengdows arm ever caused
a server refusal, while ungoverned Dapper and EF failed 57% to 72% of fast calls and 95.9% of slow calls (**UNVERIFIED**: no committed result file contains these figures), and left
about 34,000 sockets in TIME_WAIT on the host (**NOT REPRODUCED**: the figure comes from a 2026-10-11 observation recorded only in code comments; no committed result records a client TIME_WAIT count; `benchmarks/PortPressure` results are uncommitted). What it does not prove: that a sliding or shared budget is safe. Every
arm is read-only, so the failure the clamp prevents (reader and writer together refused by the server) is not yet
measured; the mixed read/write arm is the missing baseline.

**MEASURED 2026-10-11, mixed read/write storm (`benchmarks/CrudBenchmarks/results/postgres-mixed-storm-run-2026-10-11.md`):
phase 1 as built is NOT safe in a mixed workload.** Against PostgreSQL with 22 usable connections and a 30 s wait, the
clamped arm (per-role sizes plus the shared budget) had 4,059 of 9,000 calls refused by the server at 50% reads and 700 at
90%, all `TooManyConnectionsException`; the old static division (11 per role) had 0 at both, taking 37.0 s at 90%
reads. The budget bounds connections in use, the two provider pools keep idle connections of their own, and the server
sees the sum. This is the idle-connection gap below, now measured, and it means phase 1 must not replace the static
division until the reclaim step exists.

**Per-server ceiling, phase 1 BUILT but WITHDRAWN from 2.0.6 (2026-10-11).** It lives on the local branch
`pool-003-shared-budget` (commit `cdf00222`, with the benchmarks that measured it). 2.0.6 ships the static division of the
clamp, which the mixed storm showed is the only variant with no server refusals; the shared budget returns when the
reclaim step makes it safe and the lock-free release closes the contended cost (both measured below). Built on the branch and covered by 31 new tests
(`ServerBudgetRegistryTests`, `PoolGovernorServerBudgetTests`, `ServerBudgetContextTests`) plus the rewritten clamp
tests: `infrastructure/ServerBudget.cs` (process-wide registry keyed by `ServerEndpoint`, smallest usable limit,
engages only when the registered maxima exceed it, latched), the shared server-permit step in `PoolGovernor` (local
slot first, then permit under the same deadline; five admission sites; released at `ReleaseToken`), adoption of leases
already out when a budget engages (`AdoptInFlight`, `AdoptActive` on the gate), registration from `DatabaseContext`
(`RegisterServerBudget`), and `SplitSharedProviderPoolBudget` no longer used for sizing (its pure tests remain). Each
role now keeps its configured size, held to the server's limit on its own. Not built: reclaiming the other pool's idle
connections (the red integration test `ReadBurstThenWriteBurst_NeverExceedsTheServersConnectionCeiling` still fails for
exactly that reason), floors and hysteresis per role, the per-role opened counters and the adaptive shrink on refusal
(phase 7), the performance measurement against the acceptance criteria below, and the mixed read/write storm. Known
approximation: a lease that straddles the moment the budget engages can be missed by the adoption and undercounts by
one until it returns; it never overcounts. The benchmark arms `Governed11`, `ClampedShare` and the clamped arms were
written against the dividing design and need re-running before their results are quoted for this one.

**Per-server ceiling design (direction agreed 2026-10-11).** Replaces the static split and the context-level
budget above for the same-server case.
- **Each role keeps its configured size**, trimmed individually to what the server can ever give (`ApplyServerCeiling`),
  and is no longer divided between the roles. Governor sizes and provider `Maximum Pool Size` stay as configured.
- **One ceiling per server endpoint, process-wide.** An internal registry keyed by `ServerEndpoint` (host and port plus
  dialect) holds a `ServerBudget`: a `PoolGovernorConcurrencyGate` whose limit is the usable budget (probed limit minus
  `ResourceConnectionHeadroom`), plus a count of the contexts registered against it. Contexts register at
  construction and unregister when their governors are disposed (`DatabaseContext.Initialization.cs`, where the
  governors are disposed); the last one removes the entry. Because `max_connections` belongs to the server and not to
  a database, two contexts on different databases of one server share one budget, which the per-context clamp cannot do
  (per-tenant contexts today each clamp alone and can together exceed the limit). A read replica is another endpoint
  with its own budget. Shared registrants take the smallest usable value (limit minus headroom).
- **It engages only when it can bind.** The budget carries the sum of the registered governor maxima. If the sum is at
  or below the budget a volatile flag stays off and the hot path pays one volatile read, so the common case costs
  nothing: SQL Server's unlimited default (budget 32,767) with two pools of 100 never creates a gate. Once the sum
  exceeds the budget the flag latches on, including for contexts registered earlier. The case it is for is a budget
  smaller than what the pools can ask for: PostgreSQL (`max_connections` 100, 3 reserved) and MySQL (151) with two
  provider pools at their default of 100 each already overcommit (defaults quoted from memory: to be checked against
  the dialects' `DefaultMaxPoolSize` before they are quoted elsewhere), as do many small managed tiers and many
  per-tenant contexts on one server.
- **Capacity slides by demand.** A caller takes its role's local gate slot first, then a server permit under the same
  acquire deadline; at the ceiling it waits in order until one connection closes. A read-heavy phase uses almost the
  whole budget and a write burst takes permits back as readers release. The server permit is taken after the local
  slot, never before: a caller queued locally must not already hold a server permit, or a read storm would hoard
  permits and starve the writer.
- **Where it plugs into `PoolGovernor` (checked against the code).** `ReleaseToken` is the only release path, so the
  holder leaves the count first, then the server permit is returned right after `ReleaseAdmission()`. Drain stays
  incomplete until that release finishes, so "zero means safe to dispose" still holds. There are five admission sites that reach `OnAcquired` (the immediate path, the
  slow path's immediate probe, the two queued waits, and the `TryAcquire` variant), so the permit step is one shared
  helper called after each; it returns the local slot if the server wait times out or is cancelled, and
  `AcquireProgress` gains a field for it, as for the turnstile. The immediate path computes no deadline, so when the
  gate is engaged the wait start must be read before it. Disabled and forbidden governors return at `Gates()` and never
  register a permit. Sentinel slots hold a governor slot for the context's life and so count against the budget, which
  is correct, they are real connections.
- **Wait primitive.** The existing gate, not a new queue and not a bare `Interlocked` counter: it already has strict
  FIFO, a lock-free fast path, deadline and cancellation, interrupt-safe give-back of a grant, and `SetLimit`, which
  the adaptive shrink (above) drives. A bare `Interlocked.Increment` cannot wait; the increment-and-check form
  (`if (Interlocked.Increment(ref n) <= ceiling) admitted else { Decrement; slow path }`) saves a compare-and-swap
  retry loop only under heavy contention and is a measurement question, not a design one.
- **Cost, acceptance criteria, MEASURED 2026-10-11** (`benchmarks/CrudBenchmarks/results/server-budget-acquire-run-2026-10-11.md`).
  The bar was: engaged uncontended adds a few ns and 0 B; disengaged unchanged within noise; contended storm no
  regression. Uncontended: disengaged +0.35 ns blocking and +1.4 ns async (the volatile read), engaged +13.4 ns and
  +13.6 ns (one more gate acquire and release), 48 B in every variant, so 0 B added. **Contended: missed.** Eight threads
  on independent governors drawing on one engaged budget run at 145.7 ns per operation against 6.4 ns with no budget, about
  23x, because the gate's release takes a lock every time (`ReleaseUnderLock`) and the shared gate serializes every
  thread's release. It is the worst case (a tight loop), about 0.15% of a 100 microsecond database call, but it is a
  regression this change introduced. The fix is a lock-free release when no waiter is queued (decrement active, increment
  available, re-check the waiter count after publishing and take the lock only to promote one), which also touches every
  local governor and so needs the gate's race tests and a re-run of `PoolGovernorAcquireBenchmarks`; or the increment-and-check
  form with the gate only for waiters. Decision pending.
- **Unsolved: idle connections across the two provider pools.** A permit count bounds connections in use, not idle
  ones, so after a read burst the reader pool can hold idle connections while the writer opens new ones. It needs the
  "Two pools break one assumption" levers below (the provider's idle pruning, or a dialect hook that clears the other
  role's pool when its governor holds no leases). Until that exists the ceiling is a strong guard on connections in use,
  not an absolute bound on physical connections, and the shrink-on-refusal above stays the backstop.
- **Floors and hysteresis.** Each role needs a minimum it can always get (for example one writer), or a read storm
  holding the whole budget starves the first write; it must not break strict FIFO (no barging). Capacity must not bounce
  between roles under alternating load, since every bounce costs connect churn and the TIME_WAIT sockets measured
  above. Reclaim only when a role actually needs a connection, never on a timer.
- **Risks to test.** A writer transaction that opens a reader lease while holding its own can deadlock when the shared
  budget is exhausted (the same risk exists inside one governor today; the shared budget couples the two roles), bounded
  by the acquire timeout, which needs a test that proves it fires. A proxy or load balancer in front of two servers
  looks like one endpoint, and two names for one machine look like two; neither is tested. Embedded engines
  (`IsClientServerDatabase` false) never register; the flag is read by the mode checks, but that the probe path skips
  them too has not been traced.
- **Placement.** The clamp is off by default and the registry is internal, so this adds no public API and is
  semver-safe on 2.x. It is not part of 2.0.6, which keeps the documented static split plus the
  `MaxConcurrentWrites = 0` escape hatch. DEC-002 put adaptive resizing in 3.0; whether the per-server ceiling ships as
  an opt-in 2.0.x release or with 3.0 is a pending decision. First tests, red-first with fakeDb: two contexts on one
  endpoint share one limit; the flag stays off when the sum fits; a timed-out server wait returns its local slot; the
  smallest-usable-value rule for shared registrants.

**Two pools break one assumption.** "A retry can succeed" below relies on idle connections in the *same* provider
pool. A refused writer will not find idle reader connections: they belong to another pool, stay open on the server,
and count against the limit (the 4.5 gap). The provider pools' `Maximum Pool Size` is fixed in the connection
string at construction and cannot be lowered live, so adaptation cannot stop the other pool holding idle
connections. The levers are (a) the provider's own idle pruning (Npgsql `Connection Idle Lifetime` and
`Connection Pruning Interval`, `Minimum Pool Size`), which needs no code and is the first thing to recommend, and
(b) an optional dialect hook, in the pattern of `ClearOwnedDataSourcePool` (found by reflection, no compile-time
dependency on any provider), to clear the *other* role's pool, only while that role holds no leases (its governor's
in-use count is 0, checked under the adaptive lock). A clear that throws is best effort: it is caught and logged at
debug, like `ClearPoolBestEffort`, and the retry carries on. Clearing is all-or-nothing
for that pool and causes a reconnect burst, so (b) is a follow-up added only if the storm test (the last test step below)
shows a refused caller cannot converge without it.

**Replacing, not re-opening.** A provider's `DbConnection` is not guaranteed usable after a failed `Open` (it may
be left closed, broken, or half-initialised), so the retry builds a new one. Today `TrackedConnection._connection`
is `readonly` (31 uses in `wrappers/TrackedConnection.cs`) with no way to build another, so the work includes: `_connection` becomes replaceable; the
constructor takes the same creation path `DatabaseContext.FactoryCreateConnection` uses (factory, connection
string or data source) as a delegate. Nothing else holds the provider connection at that point: the refusal
happens inside `Open`, before a command, transaction or DDL transaction (`UnderlyingConnection`) exists on it, and
a test asserts that.

**Time budget and exhaustion.** No deadline exists at the retry owner today: `PoolGovernor.Acquire` spends its
timeout before it returns the slot, the slot records no start time (a clock read there would put a clock read back
on the acquire fast path), and the synchronous `Open()` takes no token. So the budget is defined here, the same for
sync and async: **the governor's configured acquire timeout, counted from the first refusal of this open.** It is
computed only when a refusal happens (zero cost otherwise) and is one duration shared by every attempt of that
open, not a count of attempts. The worst case for one operation is its normal slot wait plus this budget; that
bound is stated, not hidden. When it runs out the caller gets the translated `TooManyConnectionsException`, the
real server condition. There is no separate attempt cap: the backoff and the budget bound the work.

**Opened count.** `_opened` is a governor counter maintained through an explicit API, not by the first-open hook:
immediately after the provider's `Open` returns, and before any first-open or session-settings callback runs,
`TrackedConnection` tells its slot (`MarkOpened`), which increments `_opened` (an `Interlocked` counter, no lock on
the open path); the slot's release decrements it if it was marked. A connection whose provider open succeeded but
whose first-open hook then fails counts as opened, because it occupies a server connection until it is closed.
The holder count is not the right number: it counts permits taken before the open, including refused and not-yet-opened
ones. The shrink reads `_opened` as a snapshot, which is all the policy needs because the limit is a hint.

**Recovery.** No timer thread; it is evaluated on successful opens. The window `W` (an internal constant, measured
with the governor's `TimeProvider`) restarts at every refusal and at every raise. When a successful open finds `W`
elapsed since the last of those, it raises the limit by one, under the gate's lock, towards the configured maximum
(`MarkOpened` reads the clock only while the effective limit is below the configured maximum, so the steady state
pays nothing). Being one step per window, only one probe is outstanding. Only successful opens count: retries and
refusals do not extend or shorten the window. A refused probe shrinks again and restarts `W`. A failed probe
costs one connect attempt.

**Known limits, accepted.**
- The governor counts leases, not idle connections held by the provider's own pool (the mixed read/write gap in
  `docs/connection-governance-investigation-2026-10.md`, 4.5), so one shrink may not be enough; it converges over
  a few refusals.
- A server-wide refusal is shared with every other client, so the lowered limit is a hint, not a fact.
- Refused callers retry independently, so their order among themselves is not FIFO. There are few of them (at
  most the permit count) and all are ahead of the normal queue anyway.
- Refused callers keep their permits while retrying, so effective admission is a little lower than the shrunk
  limit says; they are the callers hitting the server limit, so that is accurate rather than a flaw.
- The retry's success depends on the provider pool reusing idle connections, which holds within one pool only
  (see "Two pools break one assumption").
- Every resize is logged and counted.

**Test-first sequence.**
1. Replacement first, before any adaptive policy: with fakeDb, a connection whose failed `Open` leaves it
   unusable (the broken mode) is replaced by a fresh provider connection; the caller's `TrackedConnection` and its
   slot are the same objects before and after; the failed connection is disposed and its `StateChange` handler
   removed; no command, transaction or `UnderlyingConnection` consumer was attached to it; a provider `Dispose`
   that throws does not stop the retry; a failed replacement creation releases the permit exactly once.
2. Gate: with permits over the limit, a release below the limit does not promote a waiter until active drops
   below the limit; order of the waiting callers is unchanged by a shrink (an existing-behavior test that pins
   what this design relies on).
3. Two pools, written before the implementation: (a) a pair shrunk to 5/5 recovers to the right proportional pair
   after one recovery step (a configured 10/10 with budget 11 gives 6/5 or the correct split, never 5/5), and never
   exceeds the configured maxima; (b) a concurrent reader refusal and writer recovery: a recovery cannot overwrite
   a newer shrink, and the pair always equals `Resolve(configured, budget)` for one budget; (c) a role configured
   to 0 stays 0 through shrink and recovery and the other role follows the budget; (d) a reader burst leaves idle
   reader connections, then a writer open is refused: the shrink uses the combined opened count, both nonzero
   limits stay at least 1, and a separate-server replica shrinks only its own role.
4. `TrackedConnection` and governor with fakeDb: a raw refusal is translated before the decision, and the raw
   exception the failure-recording callback sees is unchanged; a refusal keeps the permit, shrinks the limit to
   the *opened* count (several concurrent opens and refusals give one consistent value), retries, and succeeds
   after a release; a spent time budget yields the translated `TooManyConnectionsException`; the same time budget
   for sync and async; async cancellation during the wait releases the permit once and leaves no state behind; a
   plain `ConnectionException` changes nothing; `MarkOpened` counts a connection whose first-open hook then
   fails; the same through `SqlContainer` and `TransactionContext` creation; recovery raises the limit one step
   per window.
5. A real PostgreSQL at a low `max_connections` under a storm, comparing peak TIME_WAIT, refusals and throughput
   with and without adaptation (`ServerConnectionCeilingIntegrationTests` is the starting point), plus recovery
   after the storm, and at least one provider whose failed `DbConnection` cannot safely be re-opened, to show the
   replacement is what makes the retry work there, and one whose pool does not reuse an idle connection on open,
   to find out what the design does there. MySQL, Oracle and Db2 each need their own refusal-and-recovery
   integration case.

Why POOL-002 matters (confirmed live, 2026-09-27, ASE 16 Developer Edition, cap 25): when the
server is out of user connections, ASE writes "There are not enough 'user connections'
available to start a new process" to its **own errorlog only** and drops the socket. The client
gets no error number and no limit value (CT-Lib: "Net-Library operation terminated due to
disconnect"; AdoNetCore.AseClient turns it into "Pool timed out trying to reserve a
connection"). An `sa` login instead gets a temporary administrative connection with a warning.
The ceiling can only be learned by querying the configuration up front, not from the failure.

2.0.6 already throws `TooManyConnectionsException` (a `ConnectionException`) when the database
names its connection limit (`docs/bug-backlog-2.0.6.md` at `695f9f61`); forward-port it to 3.0. SQL Server
and Sybase ASE can't be classified that way from the failure, which is what POOL-002's up-front
lookup is for.

### Connection-limit survey: what each database reports and exposes (live, 2026-09-27)

Each server was run with small limits and exhausted with unpooled opens. "App account" means an
ordinary login with no admin, monitoring or catalog privileges. This is the design input for
POOL-002 (up-front lookup) and POOL-003 (adaptive limit).

| Database (version) | Server-wide limit: refusal | Per-account limit: refusal | App account can read the limit | App account can count sessions |
|---|---|---|---|---|
| PostgreSQL (`postgres:latest`) | 53300 "sorry, too many clients already"; "remaining connection slots are reserved for ..." once only reserved slots are left | `ALTER ROLE .. CONNECTION LIMIT`: 53300 "too many connections for role"; per database: "too many connections for database" | Yes: `SHOW max_connections`, `superuser_reserved_connections`, `reserved_connections`, `pg_roles.rolconnlimit`, `pg_database.datconnlimit` | Yes, all: `pg_stat_activity` rows are visible (details hidden) |
| YugabyteDB (`yugabytedb/yugabyte:latest`) | 53300 "remaining connection slots are reserved for non-replication superuser connections" (`ysql_max_connections`) | Role `CONNECTION LIMIT`: 53300 "too many connections for role" | Role limit yes; `SHOW max_connections` read **-5** as an app role (8 as superuser), so not trustworthy | Yes (`pg_stat_activity`) |
| CockroachDB 25.1 | Per node: `server.max_connections_per_gateway`, 53300 "sorry, too many clients already"; root exempt | None (`CONNECTION LIMIT` is a syntax error) | No: needs VIEWCLUSTERSETTING | Own sessions (`SHOW SESSIONS`) |
| MySQL (`mysql:latest`) | 1040 "Too many connections" | `WITH MAX_USER_CONNECTIONS n`: **1226** "User 'x' has exceeded the 'max_user_connections' resource (current value: n)"; global `max_user_connections`: **1203** | Yes: `@@max_connections`; session `@@max_user_connections` returns the account's own limit | Server total yes (`Threads_connected`, `Max_used_connections`); processlist shows own sessions only |
| MariaDB (`mariadb:latest`) | 1040 | 1226 (per account, same text); 1203 (global, settable only at startup when 0) | Same as MySQL | Same as MySQL |
| TiDB 7.5.1 | 1040 (`SET GLOBAL max_connections`, 0 = unlimited) | `MAX_USER_CONNECTIONS` accepted but **not enforced** | `@@max_connections` yes; account limit reads 0 | Own sessions only; no `Threads_connected` |
| SingleStore 9.1.1 | 1040 (`max_connections`, default 100000) | Global `max_user_connections` accepted but **not enforced**; per-account syntax rejected | Yes | Server total yes (`Threads_connected`) |
| SQL Server (`mssql/server:latest`) | **Nothing sent**: server logs 17809, client sees pre-login handshake failure (Number 0, Class 20) | None natively (logon triggers only) | Yes: `sys.configurations` 'user connections' (0 = dynamic), `@@MAX_CONNECTIONS` | Own sessions only (needs VIEW SERVER STATE) |
| Oracle Free (`gvenzl/oracle-free:slim`) | `processes`: ORA-50201 wrapping ORA-12537 (listener); ORA-00018/00020 documented, not reproduced (Free won't lower `sessions` below its derived minimum) | Profile `SESSIONS_PER_USER`: ORA-02391 | `user_resource_limits` (SESSIONS_PER_USER) yes; `v$parameter` readable on this image (usually needs SELECT_CATALOG_ROLE) | No (`v$session`, `v$resource_limit` denied) |
| Db2 LUW 11.5.8 | SQL1226N SQLSTATE 57030 (`MAX_CONNECTIONS`/`MAX_COORDAGENTS`); instance owner exempt | None natively (WLM thresholds only) | Yes: `SYSIBMADM.DBMCFG` (`max_connections` -1 = same as `max_coordagents`) | No (MON_GET_CONNECTION needs EXECUTE) |
| Informix 15 DE | -25571 "Cannot create a user thread" at ~24 sessions (Developer Edition cap; no config parameter found) | None | No setting to read | Yes, all: `sysmaster:syssessions` |
| Sybase ASE 16 DE | **Nothing sent**: errorlog only; AseClient reports "Pool timed out trying to reserve a connection" | None | Yes: `master..sysconfigures` 'number of user connections'; `@@max_connections` is the theoretical max | Own sessions only |
| Firebird 5.0.4 | No limit (300 unpooled attachments opened; no setting) | None | n/a | `mon$attachments` (own plus system attachments) |
| Spanner (PGAdapter, emulator) | Not probed: no configurable connection limit locally | n/a | n/a | n/a |
| SQLite, DuckDB, FlatFile | n/a (embedded) | n/a | n/a | n/a |
| SAP HANA Express 2.00.088 | Tenant `maximum_external_connections` (set from SYSTEMDB; a tenant can't change it): **socket reset**, NativeError -10709 "Connection failed ... Connection reset by peer", the same code as a refused connect | User parameter `MAX_CONNECTIONS` is accepted but **not enforced** (free-form user parameter) | No (`m_inifile_contents` returns no rows to an app user) | Own sessions only (`m_connections`) |
| InterBase 15 Developer Edition | License concurrent-user cap: 335544744 (isc_max_att_exceeded) "Maximum user count exceeded" at 16 attachments | None | No (license file, not SQL) | No (`tmp$attachments` denied to an ordinary user) |
| Snowflake, Access | Not probed (cloud credentials / Windows only) | | | |

What this means for the design:
- **Scope is visible on the refusal** where there is a per-account limit: PostgreSQL/YugabyteDB by
  message text under one SQLSTATE, MySQL/MariaDB by error number (1040 vs 1226/1203), Oracle by
  number (02391 vs 00018/00020). A per-account refusal means the observed in-use count really is
  this account's budget (shared only with other nodes using the same account).
- **An up-front lookup works for most**: an app account can read the server limit on PostgreSQL,
  MySQL/MariaDB, TiDB, SingleStore, SQL Server, Db2 and ASE, and the account limit on PostgreSQL,
  YugabyteDB, MySQL/MariaDB and Oracle. It can't on CockroachDB (privilege) or Informix (no
  setting), and YugabyteDB's `max_connections` is wrong for non-superusers.
- **Server-wide usage is mostly invisible** to an app account (only PostgreSQL-family,
  Informix, and MySQL/SingleStore's `Threads_connected` show it), so POOL-003 has to work from
  pengdows' own in-use count at the moment of refusal, not from a server-side count.
- **TiDB, SingleStore and SAP HANA accept per-user limits they don't enforce.** Don't treat the
  configured value as a real ceiling there.
- **SAP HANA joins SQL Server and Sybase ASE** in only dropping the socket at its limit, so for
  those three the limit can only come from configuration, and HANA's isn't readable by an app user.

## Open items from architecture/DAL-comparison review (2026-08-12)

A broader review (isolation semantics, session init, pool governance, audit/lifecycle,
detection, metrics, locking, benchmarking) surfaced a longer list of findings. Everything at P0,
and most of P1, was fixed directly in the same session: isolation `Degraded` truthfulness for
TiDB/Snowflake, SingleWriter turnstile fairness (was gated on a pool-identity hash that never
matched in the common case), session-init fail-closed (`SessionInitializationFailureMode`),
`TenantContextRegistry.MaxTenantCount` TOCTOU race, `PoolGovernor` bounded queue depth
(`MaxQueuedReads`/`MaxQueuedWrites`), audit setters ignoring `[NonUpdateable]`/`[NonInsertable]`,
`AuditCreationPolicy`, `DatabaseDetectionResult` evidence, `IDataSourceInformation.ParsedVersion`,
`ParameterMarkerPattern` (was always empty), an opt-in `EnforceUniqueConnectionString` guard
against two contexts sharing a physical pool, and a transaction reader-lock-lifetime bug found
while tracing the turnstile fix (a `TransactionContext`'s serialization lock was released while
a reader it had opened was still active).

One claimed item checked out as already false against current `main` and needed no fix: the
review's "metrics avg-vs-P95/P99 population mismatch" — `MetricsCollector.RecordCommandDuration`
already feeds the average and the percentile ring from the same success-only population, with a
separate `_failedCommandDuration` EWMA for failures, specifically to keep `Avg`/`P95`/`P99`
describing one consistent population. Also fixed while auditing the locking architecture: stale
comments in `RealAsyncLocker.cs`/`TrackedConnection.cs` that still described `RealAsyncLocker` as
used for SingleWriter mode — it isn't; SingleWriter serializes writes via `PoolGovernor` over
ephemeral, NoOp-locked connections, with no persistent connection to lock.

A second item ("TypeMapRegistry staleness / schema-invalidation policy") turned out to be a
non-issue on closer inspection and was removed rather than listed as open: `TypeMapRegistry`
caches `TableInfo` keyed by the .NET `Type` object and builds it purely from that type's
attributes via reflection — it never reads live database schema, so there's nothing for it to
go stale relative to. Compiled attributes are immutable for a `Type`'s lifetime, so a cache hit
is correct forever; changing a POCO's attributes requires recompiling, which produces a new
process with fresh types anyway. The only way to defeat this is deliberately minting a *new*
`Type` for the *same* logical table repeatedly at runtime (hot-reload/dynamic codegen) instead
of reusing one — a self-inflicted anti-pattern, not a library gap — and even then the cache size
is bounded by how many tables the app actually uses.

What's left:

### P1

- **Detection probes are still synchronous — partially fixed.** Split into three phases by risk:
  - Phase 1 (done): `DatabaseDetectionService` now has genuine async twins
    (`DetectProductAsync`/`DetectFromConnectionAsync`; the `...WithDetailAsync` twins named in 3.0
    are not on 2.0.6) using `DbCommand.ExecuteScalarAsync` for the round-trip probes
    (Aurora/TiDB/Yugabyte/Cockroach), with `OperationCanceledException` propagating un-wrapped per
    the project's exception-hierarchy convention. No 2.0.6 test covers the async probes:
    `DatabaseDetectionServiceAsyncTests.cs` (cited for 3.0) does not exist on this branch, a
    verification gap. `GetSchema()` stays sync — no true async ADO.NET equivalent exists.
  - Phase 2 (done, narrowed scope): fixed the two spots where an already-async method still
    called the synchronous `DatabaseDetectionService.DetectProduct` instead of its `...Async`
    twin — `SqlDialectFactory.CreateDialectAsync` (outer product identification) and
    `SqlDialect.DetectDatabaseInfoAsync`'s own fallback when name/version inference can't beat
    the dialect's already-assumed base type. The two async-path tests that covered this were
    removed from `SqlDialectFactoryAsyncDetectionTests.cs` (its header says so); the file's one
    remaining test covers the sync path only.

    First attempt at this fix was wrong and caught by review before merging: `CreateDialectAsync`
    is not only reachable from the genuinely-async `DataSourceInformation.CreateAsync` — both
    synchronous `SqlDialectFactory.CreateDialect(...)` overloads (called by every
    `IConnectionStrategy.HandleDialectDetection` implementation, i.e. every ordinary, fully-sync
    `DatabaseContext` construction) delegated to `CreateDialectAsync(...).GetAwaiter().GetResult()`.
    Naively swapping the sync detection call for the async one inside `CreateDialectAsync` would
    have made every synchronous `DatabaseContext` construction start blocking on real async I/O it
    never previously touched for that step — sync-over-async with no benefit, introduced silently.
    Fixed by giving `CreateDialect(ITrackedConnection, DbProviderFactory, ILoggerFactory)` its own
    independent body that calls the sync `DetectProduct` directly instead of delegating to
    `CreateDialectAsync`. `DetectDatabaseInfoAsync` is still blocked via `.GetAwaiter().GetResult()`
    from that sync path exactly as before — it has no genuine sync implementation at all
    (`SqlDialect.GetDatabaseVersion` is itself just
    `GetDatabaseVersionAsync(...).GetAwaiter().GetResult()`), so that part was already
    sync-over-async prior to this change and splitting it further wasn't possible without a much
    larger rewrite. `SqlDialectFactoryAsyncDetectionTests.cs` locks the corrected contract down
    with a test (`CreateDialect_AuroraMySql_ResolvesViaSyncProbe_WithoutTouchingAsyncOverload`) using the inverse decorator (blocks `ExecuteScalarAsync` only for the
    identification probe): `CreateDialect(...)` must still resolve Aurora MySQL using only the sync
    probe, proving the sync entry point never starts depending on the async overload.

    `SqlDialectFactory.CreateDialectAsync` and `DataSourceInformation.CreateAsync` now both accept
    an optional `CancellationToken`; it is checked before opening/probing, passed to
    `ITrackedConnection.OpenAsync`, and propagated to `DetectProductAsync`. The focused
    `DataSourceInformationAsyncTests.CreateAsync_PreCanceledToken_DoesNotOpenOrProbeConnection`
    regression test proves a pre-cancelled request stops before any connection I/O. This is a
    direct-call capability only: ordinary `DatabaseContext` construction is still synchronous.
  - Phase 3: **done on 3.0** (eca20ec, 8693e5f); on 2.0.6 it is BP-311, part of DEC-003.
    Original note: expose it via a `DatabaseContext.CreateAsync` factory.
    Requires rewriting the ~400-line private constructor into a shared async core the sync
    constructor also routes through, making the full test suite the regression gate for that
    rewrite. `IConnectionStrategy.HandleDialectDetectionAsync` (an async twin of
    `HandleDialectDetection`) belongs here, not in Phase 2 — it would have no caller until this
    factory exists. Deliberately deferred on its own merits, independent of Phase 2 being done.

### P2

- **SQL Server pays a live session-settings SET round trip on every operation under
  `DbMode.Standard`, unlike PostgreSQL.** *Status note, 2026-10-13: superseded for modern
  servers. `SqlServerDialect.GetSqlServerSessionSettings` reads the database's compatibility level and,
  at 90 or above, returns an empty script (the driver's login sequence and `sp_reset_connection` already
  guarantee the baseline), so only a pre-2005 level or an unreadable level still pays the SET; the
  measurement below predates that.* Quantified by
  `benchmarks/CrudBenchmarks/results/sqlserver-equal-footing-run-2026-08-13.md`: under
  `DbMode.Standard` (a fresh ephemeral connection per operation), pengdows is consistently
  ~1.4-2.0x slower than Dapper (and, unusually, slower than EF Core too) against SQL
  Server, while PostgreSQL and SQLite show parity or better. Root cause traced end to end:
  `TrackedConnection`'s session-settings callback is gated by a per-*wrapper-instance* flag
  (`_wasOpened`), not a per-*physical-connection* flag, so in `DbMode.Standard` every
  logical checkout re-triggers it — regardless of whether the ADO.NET pool handed back a
  warm connection. PostgreSQL avoids this entirely via
  `PostgreSqlDialect.PrepareConnectionStringForDataSource`, which bakes the same settings
  into the Npgsql `NpgsqlDataSource`'s startup `Options` as GUC defaults that `RESET ALL`
  restores automatically on pool return — `SqlServerDialect` has no equivalent override,
  so the bake-and-skip path (`_rwSettingsBakedIntoDataSource`) never applies to it.

  **Important scoping, confirmed by a follow-up benchmark**
  (`sqlserver-hydration-hotpath-run-2026-08-13.md`): the 1.4-2.0x figure is close to a
  worst case for amortization — many small, independent, ephemeral-connection operations,
  each re-paying the full tax. With the session-init cost paid once instead of per
  operation (`DbMode.SingleConnection`, mirroring `HydrationHotPathBenchmarks.cs`'s
  SQLite normalization), the gap drops to 1.18x at 100 rows and **1.025x at 5,000 rows** —
  pengdows's actual row-materialization work is close to Dapper's; the large multiplier is
  specifically a property of `DbMode.Standard` under a workload of small, independent
  operations, not a general statement about the SQL Server execution path. Whether an
  equivalent bake-in is even possible for `DbMode.Standard` on SQL Server (TDS/`SqlClient`
  has no direct analog to Postgres's arbitrary `Options=-c key=value` mechanism) is a
  narrower, lower-priority question than "SQL Server is broadly slower" made it look.

  **Decision: not pursuing a default-behavior change here.** Always-reapply exists because
  a connection from the pool — including one pengdows itself used a moment ago for a
  different, unrelated operation — can arrive with drifted session state, and the cost of
  getting this wrong is correctness, not just consistency: `QUOTED_IDENTIFIER ON` is the
  specific setting that makes the framework's own ANSI double-quote identifier quoting
  (`WrapObjectName`) parse at all — e.g. `SELECT "col 1" FROM "name space"."table name"`.
  Without it, that's not subtly different behavior, it's broken SQL (the quotes are read as
  a string literal, not an identifier delimiter). A few hundred microseconds against that
  failure mode is not a trade worth taking as the default. If a lower-cost path is ever
  built (batching was rejected for making SQL Server logs unreadable — see the design
  conversation this entry is drawn from), it should be an explicit, off-by-default opt-in
  requiring the caller to assert exclusive ownership of the connection string's pool, never
  a change to the default correctness-first behavior.
- **Stored-procedure multi-result/OUT parameter handling** is less complete than the best
  specialized competitors.

  `SqlServerUuid7OrderingTests.CanonicalUuid7Values_DoNotSortChronologicallyAsUniqueIdentifiers`
  now establishes the actual ordering behavior against a live SQL Server: two valid UUIDv7 values
  whose timestamps increase sort in the opposite order when stored as `uniqueidentifier`.

  Revisit only as an explicit, SQL-Server-only storage strategy, resolved from the tenant's
  `DatabaseContext`/dialect rather than remembered by application code. It must define migration
  rules and prohibit mixing canonical and transformed values in one column. If the feature is
  justified, add fakeDb ordering emulation and provider-specific integration tests.
- ~~**Reader latency doesn't distinguish database time from consumer time.**~~ — fixed 2026-08-19:
  `ExecuteReaderAsync` continues to complete its command metric when the provider returns the
  reader. `TrackedReader` now separately records reader-acquisition→first-row,
  first-row→dispose, and total reader-lease duration. The aggregate `DatabaseMetrics` and
  role-scoped `DatabaseRoleMetrics` expose the three EWMAs as `AvgReaderTimeToFirstRowMs`,
  `AvgReaderConsumptionMs`, and `AvgReaderLeaseMs`. Unit coverage proves synchronous and async
  row reads feed the lifecycle metrics without conflating consumer time with command execution.
  `PengdowsMetricsObserver` exports matching OpenTelemetry gauges for all three values.
- ~~**Metric cardinality policy for dynamic multi-tenancy.**~~ — closed 2026-08-19 as a
  non-issue after source and listener-level verification. `PengdowsMetricsObserver` does **not**
  tag metrics with a tenant ID, connection string, or configured application name: its `db.name`
  value is `IDatabaseContext.Name`, which is the detected database product (for example `SQLite`
  or `PostgreSql`). The resulting value domain is bounded by `SupportedDatabase`, even when many
  tenant-named contexts are tracked. `Track_TenantNamedContextsOnSameProvider_UsesOneBoundedDatabaseNameTag`
  locks that contract down.
- **Stored-procedure multi-result handling** remains deliberately unsupported: `ITrackedReader`
  rejects `NextResult()` so callers cannot hold an unbounded connection lease across arbitrary,
  caller-driven result traversal. Supporting it would require a new, explicitly bounded API and
  lifecycle contract. ~~SQL Server OUT/INOUT parameters~~ were fixed 2026-08-19: the `EXEC`
  wrapper now emits the required `OUTPUT` marker for `Output` and `InputOutput` parameters.
  `StoredProc_OutputParameter_WorksOnSqlServer` proves the behavior against a real SQL Server;
  `ExecStyle_AppendsOutputForOutputAndInputOutputParameters` locks the generated SQL down.
- ~~**Provider driver-version compatibility matrix.**~~ — built on 3.0 (FEAT-008,
  `testbed.DriverVersionMatrix*` projects); comes to 2.0.6 with UNIFY-004.
- **More mutation/fuzz/state-machine testing**, particularly around parameter rendering,
  connection lifecycle, transactions, cancellation, and mapping/coercion.

- ~~**SingleWriter fairness torture test.**~~ — fixed 2026-08-16:
  `SingleWriterFairnessTortureTests.cs` (`pengdows.crud.Tests`) proves writers don't starve under
  sustained concurrent readers against a real, file-backed SQLite `DatabaseContext` in
  `DbMode.SingleWriter`. 16 continuously-looping readers (each holding an `ITrackedReader` open
  briefly per iteration, a fresh admission attempt every loop) run for a 2-second contention
  window alongside 40 concurrent writers; asserts every write lands (no silent starvation), no
  writer's latency approaches the governor's acquire timeout, and readers keep making real
  progress throughout. This is deliberately an integration-level liveness net, not a re-proof of
  the gating mechanism itself — that's already covered deterministically at the bare
  `PoolGovernor` level (`PoolGovernorFairnessTests.WriterWithTurnstile_BlocksNewReaders` asserts a
  gated reader literally throws `OperationCanceledException` until the writer releases). An
  earlier attempt to make this test discriminate fairness on/off via wall-clock latency comparison
  was abandoned after empirical A/B testing showed the workload was too light (sub-millisecond
  local SQLite ops) to produce a measurable difference either way at realistic scale — a real
  finding, not a shortcut: precise timing-based fairness proof isn't a reliable lever here: the
  unit-level deterministic test already owns that job.
- ~~**Broader transaction concurrency stress testing.**~~ — fixed 2026-08-16:
  `SingleConnectionConcurrencyTortureTests.cs` runs mixed concurrent reads, writes, and
  transactions (8 of each) against a real, file-backed SQLite `DatabaseContext` in
  `DbMode.SingleConnection` for a sustained window, asserting no lost/corrupted writes and no
  deadlock (bounded overall timeout).

  This test found two real, previously-unknown bugs on first runs, both now fixed:
  1. Concurrent `BeginTransaction()` calls could race directly on the provider's own transaction
     state (confirmed live: a raw `Microsoft.Data.Sqlite` "nested transactions" exception) — no
     lock was held around the `BeginTransaction()` call itself, for any provider.
  2. More seriously: an ordinary (non-transactional) **write** executing while another task's
     transaction was still open on the same shared connection could be silently absorbed into
     that transaction's uncommitted scope and rolled back with it — confirmed via a real
     268-vs-252 row-count mismatch under concurrent load. Reads are not at risk the same way (no
     side effect to lose), and — critically — an existing, intentional test
     (`TransactionStreamingTests.LoadStreamAsync_TransactionContext_PassedExplicitly_UsesCorrectConnection`)
     deliberately reads via the plain context while a transaction is open on the same connection,
     so any fix had to leave reads unblocked.

  **Fix:** `DbMode.SingleConnection` is already fully serialized by design (every operation, once
  it reaches the connection, is exclusive) — a transaction is now treated as a longer-held
  instance of that same serialization rather than a special case. A dedicated gate
  (`DatabaseContext.GetSingleConnectionTransactionGate()`, `RealAsyncLocker`-backed, reusing the
  existing `ModeLockTimeout` — default 30s — as its bound) is acquired by `BeginTransaction()`/
  `BeginTransactionAsync()` for the transaction's whole lifetime, and briefly by ordinary
  non-transactional **writes** only (`SqlContainer.ExecuteNonQueryAsync`) before executing. It is
  a separate semaphore from the connection's existing per-command lock (`TrackedConnection
  .GetLock()`), so a transaction holding it for its whole span never deadlocks against its own
  commands, which still acquire that other lock as normal per-command.

  **A genuine deadlock was found and fixed during this work, not just a design risk:**
  `ExecuteNonQueryAsync` and `ExecuteReaderAsyncInternal` originally acquired the new gate and the
  existing connection lock in *opposite orders* — a textbook circular-wait deadlock between a
  concurrent reader and writer, reproduced as a consistent (not intermittent) full-suite timeout.
  Resolved by removing the gate from the read path entirely (see reasoning above) rather than
  just reordering, since reads don't need it at all.

  Also found and fixed: calling the *synchronous* `BeginTransaction()` from inside an async
  `Task.Run` continuation under real contention risked starving the thread pool of the threads
  needed to run the continuations that would release the same gate — fixed by using
  `BeginTransactionAsync()` in the torture test's transaction workload, matching how async
  application code should call it under load in this mode.

  Covered by `SingleConnectionConcurrentTransactionGuardTests.cs` (block-then-succeed once the
  holder completes, timeout-after-`ModeLockTimeout` via `ModeContentionException`, and the
  specific ordinary-write-blocks-behind-active-transaction case) and the torture test itself.
  Full suite green across multiple repeated runs (6335 tests) after each fix, including the
  pre-existing `TransactionStreamingTests` suite that exercises the intentional
  read-while-transaction-is-open pattern this fix had to preserve.

### P3

- **One immutable capability snapshot.** Capability truth is still spread across
  dialect/detection/context structures rather than one typed, inspectable surface.
- **Benchmark process issues** (misleading `Fails=0` reporting under contention, correctness
  sidecar files not surviving BenchmarkDotNet artifact cleanup) — lives in `benchmarks/`,
  separate from the core library, not touched by this review.
- **Documentation lag** — connection-mode semantics (Standard/SingleWriter/SingleConnection/
  PreventDatabaseUnload, formerly KeepAlive), generated/tested capability tables, and the `crud`-naming/positioning problem (the
  name undersells that this is also an execution-policy/runtime layer).
- ~~**TiDB/MySql.Data prepare workaround** lacks a version number or upstream issue
  reference in its source comment~~ — fixed 2026-08-13: `TiDbDialect.cs` now names the
  tested `MySql.Data` version (9.3.0) and the exact mechanism (text-protocol backslash
  escaping corrupting string parameters). No public upstream issue could be found matching
  this exact bug despite a targeted search — it was apparently found empirically via this
  project's own TiDB integration testing, not from a tracked report. The comment now says
  so explicitly and flags that this should be re-verified against newer `MySql.Data`
  releases rather than assumed permanent.

---

## Fixed: multitenancy dialect-cache identity collision (2026-08-14)

**Symptom reported by user:** "when using multitenancy I can't use multiple versions of the same
database" — e.g. two tenants both on MySQL, one at 8.0.18 and one at 8.0.21, interfering with each
other's generated SQL.

**Root cause:** `TableGateway<TEntity,TRowID>`, `PrimaryKeyTableGateway<TEntity>`, and
`BaseTableGateway<TEntity>` are documented singletons deliberately shared across tenant contexts
(`gateway.Method(entity, tenantCtx)` — see this file's multi-tenancy guidance and
`pengdows.crud/CLAUDE.md`). Each tenant's `DatabaseContext` correctly gets its own `ISqlDialect`
instance with its own detected `ProductInfo.ParsedVersion` — that part always worked. The bug was
one layer up: eight SQL-template/binder/query cache fields across the three gateway classes keyed
on `ISqlDialect.DatabaseType` (the `SupportedDatabase` enum) instead of the dialect instance:

- `TableGateway.Core.cs`: `_insertBinders`, `_upsertBinders`, `_updateBinders`,
  `_templatesByDialect`, `_containersByDialect`
- `PrimaryKeyTableGateway.Core.cs`: `_pkTemplatesByDialect`
- `BaseTableGateway.Core.cs`: `_queryCache`, `_whereParameterNames`

`ConcurrentDictionary.GetOrAdd` only builds a cached value once per key — whichever tenant's
dialect hit a given cache first for, say, `SupportedDatabase.MySql`, locked that cached SQL
fragment in for every other MySQL tenant on the same gateway singleton, permanently, regardless of
actual server version. Concretely demonstrated via `MySqlDialect.UpsertIncomingAlias`
(`MySqlDialect.cs`), which gates UPSERT syntax on `ProductInfo.ParsedVersion >= new Version(8,0,20)`:
whichever tenant called `UpsertAsync`/`BuildUpsert` first decided the `ON DUPLICATE KEY UPDATE`
syntax for every other same-enum tenant afterward — the loser got either a SQL syntax error or
silently wrong UPSERT behavior on their real server. Order-dependent (whichever tenant's dialect
populated the cache first "won"), which is what made it "subtle" rather than immediately obvious
in testing.

Telling detail: `BaseTableGateway.Core.cs` already had a *correctly*-instance-keyed cache
(`_wrappedTableNameCache`, `ConcurrentDictionary<ISqlDialect, string>`) sitting right next to the
enum-keyed ones — so the instance-keying pattern already existed in the codebase, just wasn't
applied consistently to the heavier SQL-template/binder/container caches.

**First fix (correctness):** all eight caches keyed on the `ISqlDialect` instance rather than
`DatabaseType`, using `ConditionalWeakTable<ISqlDialect, ...>` instead of
`ConcurrentDictionary<SupportedDatabase, ...>`. `ConditionalWeakTable` (not a plain instance-keyed
`ConcurrentDictionary`) specifically so a tenant's cached artifacts are reclaimed once its
`DatabaseContext`/dialect is no longer referenced — `TenantContextRegistry.ContextRemoved` already
exists for tenant offboarding, and a plain strong-reference dictionary keyed by instance would
silently convert "bounded but wrong" (the old bug, ~15 possible enum values) into "correct but
unbounded" (every dialect this gateway singleton has ever seen, pinned for the process lifetime).

Covered by `pengdows.crud.Tests/TableGatewayMultiTenantDialectCacheTests.cs`: one `TableGateway`
singleton, two tenant contexts (MySQL 8.0.19 vs 8.0.33) via a dialect-override `IDatabaseContext`
decorator, asserting each tenant's `BuildUpsert` produces its own version-correct SQL — in both
call orders (legacy-then-modern and modern-then-legacy), since the bug was order-dependent and a
single-order test wouldn't have proven the cache was actually fixed rather than just "the first
caller happened to be right this time."

**Follow-up (space efficiency) — fingerprint-keying for the pure-SQL-text caches:**
identity-keying is correct but doesn't dedupe tenants on the *identical* engine+version, which is
common in practice (e.g. a managed fleet standardized on one version, with an occasional
un-upgraded or newer outlier). A full audit of every property each of the eight caches' build
functions reads from the dialect (transitively, including helper calls) found the risk splits
cleanly in two:

- `_templatesByDialect`, `_pkTemplatesByDialect`, `_queryCache`/`_whereParameterNames` build pure
  SQL text/metadata — no `DbParameter` construction happens in them. Every property they read is
  either constant per `DatabaseType` or a pure function of `ProductInfo.ParsedVersion` (verified
  exhaustively, including the exact `MySqlDialect`/`TiDbDialect` `>= 8.0.20` upsert-alias
  threshold). These four are therefore safe to fingerprint-key, and the fingerprint itself exists
  on this branch — `IInternalSqlDialect.CacheFingerprint` (default impl on `SqlDialect`:
  `"{DatabaseType}|{ParsedVersion}"`) — but on 2.0.6 they are **still identity-keyed**
  (`ConditionalWeakTable<ISqlDialect, ...>`), so same-version tenants do not yet share entries and
  cache cardinality still follows the number of live dialect instances. Switching them to
  `ConcurrentDictionary<string, ...>` keyed by the fingerprint is not done on this branch. The
  different-version correctness tests in `TableGatewayMultiTenantDialectCacheTests` cover the
  current identity-keyed behavior.
- `_containersByDialect` and the three binder caches (`_insertBinders`/`_upsertBinders`/
  `_updateBinders`) all bake actual `DbParameter` construction permanently into the cached
  artifact — `CompiledBinderFactory` closes over the dialect instance itself via
  `Expression.Constant(dialect)` and keeps calling `dialect.CreateDbParameter(...)` for the
  cached delegate's entire lifetime. `CreateDbParameter`'s behavior depends on two things a
  version-only fingerprint can't see:
  1. **`FirebirdDialect.GuidStorageMode`** — an `init`-only, per-instance-configurable property
     (defaults to `Binary`), independent of server version, that changes GUID wire format via
     `GuidFormat`. Two Firebird tenants on the identical version but different
     `GuidStorageMode` would silently collapse under a version-only fingerprint and corrupt each
     other's GUID parameters — the direct Firebird analogue of the MySQL bug this entry started
     with.
  2. **The live `DbProviderFactory` instance** (`GetPooledParameter` → `Factory.CreateParameter()`)
     — not exposed anywhere on `ISqlDialect`, so no fingerprint built from today's interface
     surface can verify "same driver package" even in principle.

  These four caches are also identity-keyed (`ConditionalWeakTable<ISqlDialect, ...>`,
  unchanged from the first fix) and must stay that way rather than be fingerprint-keyed — no live bug exists today, since
  distinct dialect instances never collide regardless of `GuidStorageMode` while they stay
  identity-keyed. Converting them to fingerprint-keying is not planned/decided.

  **Precondition (a) satisfied 2026-08-17, as groundwork only, ahead of any decision to
  convert:** `FirebirdDialect.CacheFingerprint` now folds in `GuidStorageMode`
  (`$"{base.CacheFingerprint}|{GuidStorageMode}"`), so two Firebird tenants on the identical
  server version but different `GuidStorageMode` no longer collapse onto one fingerprint if/when
  something does start keying on it. Covered by `FirebirdCacheFingerprintTests.cs`
  (`pengdows.crud.Tests/dialects/`): differing `GuidStorageMode` values produce different
  fingerprints; matching values still share one. Full suite green (6337 tests) after the change.

  Precondition (b) — the `DbProviderFactory`-identity gap — remains open and undecided: either
  accept it as a documented assumption ("tenants sharing a fingerprint are assumed to use the same
  driver package for that engine," realistic in practice — nobody mixes two different ADO.NET
  providers for one engine across tenants in the same app) or add a way to source a stable factory
  identity onto `ISqlDialect`. Still needed before actually converting `_containersByDialect`/
  `_insertBinders`/`_upsertBinders`/`_updateBinders` to fingerprint-keying — which itself remains
  undecided/not scheduled.

---

## Fixed: audit fields no longer claim a write that never persisted (2026-08-14)

**What was wrong:** `SetAuditFields` mutates `LastUpdatedOn`/`LastUpdatedBy` (and
`CreatedOn`/`CreatedBy` on create) as a side effect of `Build*` — before any SQL executes. If
`Execute*` then fails, or (for `[Version]`-column entities) succeeds but affects 0 rows, the
entity's audit fields were left claiming a write that never happened. Concretely: an
optimistic-concurrency conflict (a normal, expected, already-documented outcome — see
`ConcurrencyConflictException`) would leave `entity.LastUpdatedOn` showing "just now" even though
the row in the database was untouched.

**Revised severity, reached by working through it with the user rather than accepting the
original filing at face value:** this is narrower than a blanket "always matters" defect. In the
two most common usage patterns it's actually harmless:
- **Retry with the same object until it succeeds** — each retry re-stamps a fresh value; the
  final persisted state matches the final stamped state.
- **Discard-and-reload on `ConcurrencyConflictException`** (the idiomatic response — refetch, let
  the caller retry the business operation) — the wrongly-mutated object gets thrown away before
  anyone observes it.

It has real, non-self-correcting impact in two narrower cases: (1) the Build tier's own
documented contract (`pengdows.crud/CLAUDE.md`: Build methods return an `ISqlContainer` "you
inspect, modify, or execute yourself" — dry-run/inspect-without-executing is an explicitly
supported use case, and there's no retry to paper over a write that was never attempted at all),
and (2) anything that inspects the entity immediately after a caught failure without reloading
(logging being the realistic example — reporting a timestamp that says "just now" for a write
that was rejected).

**Fix:** `BaseTableGateway.Audit.cs` gained `SnapshotAuditFields`/`RestoreAuditFields` — capture
the entity's audit-column values immediately before `SetAuditFields` mutates them, restore them
in a catch block (or before manually raising `ConcurrencyConflictException` on a 0-rows-affected
result) whenever the write doesn't actually succeed. Zero added round trips — pure in-memory
bookkeeping, consistent with this project's stance against paying round-trip costs for
correctness that don't need them (see the SQL Server session-settings entry above for the same
stance applied elsewhere).

**Scope: single-entity convenience methods only.** Wired into all 8 call sites that mutate audit
fields and execute in the same method body:
- `TableGateway<TEntity,TRowID>`: both `CreateAsync` overloads (`TableGateway.Core.cs`),
  `UpdateAsync(entity, loadOriginal, ...)` (`TableGateway.Core.cs`), `UpsertAsync`
  (`TableGateway.Upsert.cs`)
- `PrimaryKeyTableGateway<TEntity>`: `CreateAsync` (`PrimaryKeyTableGateway.Core.cs`), both
  `UpdateAsync` overloads (`PrimaryKeyTableGateway.Update.cs`), `UpsertAsync`
  (`PrimaryKeyTableGateway.Upsert.cs`)

**Follow-up round (same day): a `catch` block can't see a plain `return false`.** External review
of the first push correctly caught that the fix above only restored on a *thrown* exception. Several
of the 8 methods can signal an unsuccessful write without throwing at all — `ExecuteNonQueryAsync`
affecting 0 rows and the method just returning `false`/`0` (no exception, so the `catch` block
never runs):
- `TableGateway.CreateAsync` (both overloads) — the "default path" `return rowsAffected == 1;`,
  the PREFETCH branch's equivalent, and the CORRELATION TOKEN branch's explicit `return false;`
- `PrimaryKeyTableGateway.CreateAsync` — same shape, single branch
- `TableGateway.UpdateAsync` / `PrimaryKeyTableGateway.UpdateAsync` — 0 rows affected on an
  *unversioned* entity doesn't throw `ConcurrencyConflictException` (that only fires when
  `_versionColumn != null`); it just returns `0`, and the audit fields were never restored for
  that case
- `TableGateway.UpsertAsync` / `PrimaryKeyTableGateway.UpsertAsync` — same gap for unversioned
  entities, or versioned entities on a dialect that can't detect the conflict (MySQL/MariaDB
  `ON DUPLICATE KEY`, Firebird, non-`WHERE` `ON CONFLICT`)

Fixed by adding `RestoreAuditFieldsIfFailed` (`BaseTableGateway.Audit.cs`) — the same restore,
called explicitly at every point a method observes an unsuccessful result and is about to
`return` normally, not only from the `catch` blocks. `UpdateAsync`/`UpsertAsync` now restore
unconditionally on `rowsAffected == 0` before the (still-conditional) `ConcurrencyConflictException`
throw, rather than only when a version column made that throw happen.

Covered by 6 additional tests (13 total in `AuditFieldRestoreOnFailureTests.cs`) forcing
`ExecuteNonQueryAsync` to return 0 without throwing (`fakeDbFactory.SetNonQueryResult(0)`) across
all 8 call sites.

**Third round (same day): a post-write failure was restoring PRE-write audit values.** Further
external review caught that the follow-up round's fix was itself too blunt: the generic
`catch { RestoreAuditFields(...); throw; }` restores unconditionally, but several of
`TableGateway.CreateAsync`'s `GeneratedKeyPlan` branches do a post-INSERT step (retrieving a
server-generated ID via a fallback query) *after* the INSERT has already committed. If that
fallback step throws — the row already exists with the new audit values; the INSERT itself
succeeded — restoring at that point makes the entity falsely claim a rollback that never happened,
which is arguably worse than the original bug (now the entity looks like a failed write when it
actually succeeded).

Fixed by tracking a `writeSucceeded` flag, set once each branch's actual persisting write is known
to have been accepted by the database (before any post-write fallback step that could itself
throw). The shared `catch` now only restores when `!writeSucceeded`. (A one-element `bool[]`
carries the flag into `ExecuteReaderInsertedIdAsync`, a private helper called via `await`, since
`ref`/`out` parameters aren't allowed on async methods.) The general principle, stated precisely:
```
before the write is known to have succeeded: failure → restore the prepared audit mutation
after the write is known to have succeeded:  failure → do NOT restore; the DB has the new values
```
Covered by a dedicated test forcing SQLite's `CompoundStatement` create plan to successfully
INSERT, then fail on the fallback `SELECT last_insert_rowid()` query specifically (via
`fakeDbConnection.SetCommandFailure`) — proving the entity keeps its new audit values rather than
being rolled back to defaults.

**Fourth round (same day): the flag itself was set a little too late in three branches.** Further
review of the third round's placements found the flag was being set *after* a step that could
still throw before the database had actually accepted anything else, narrowing but not closing the
gap: the Oracle `RETURNING`/`OutputInserted` branch set it after `GetParameterValue(...)` (reading
an already-populated OUT parameter, but still a call that could throw before the flag was true);
the `CompoundStatement` branch and `ExecuteReaderInsertedIdAsync` both set it *after* their entire
`await using (var reader = ...)` block, including navigating to and reading the trailing
`SELECT`/`LastInsertedId` result — but the INSERT itself (the compound statement's first result
set) has already run server-side the moment `ExecuteReaderAsync` returns without throwing, before
any of that navigation happens. Fixed by moving each assignment to immediately follow the call
that actually submits the write (right after `ExecuteNonQueryAsync`/`ExecuteScalarOrNullAsync` for
Oracle, and as the first line inside the `await using (var reader = ...)` block for the other two)
— the earliest point each branch can truthfully say the database has accepted the write. Also
reworded the surrounding comments from "committed" to "the database accepted the write" per this
round's feedback: this layer executes one command and observes whether it threw, which is a
narrower claim than "committed" implies for a provider participating in an external/ambient
transaction.

No new tests for this round: forcing `GetParameterValue`/`NextResultAsync`/
`GetLastInsertedIdFromCommand` specifically to throw *after* their preceding `Execute*Async` call
already succeeded isn't practically simulable with `fakeDb` today (there's no hook to fail reader
navigation independently of the initiating execute call). Verified by code inspection against the
same principle the third round's test already covers, plus the full regression suite (14 tests in
`AuditFieldRestoreOnFailureTests.cs`, full solution: 6191 tests) — documenting this gap explicitly
rather than claiming coverage that doesn't exist.

**Reframed, not fixed — Build-tier mutation is by design, not a defect.** Working through this
with the user reset the mental model entirely. There is no general invariant available of "after
Build (or even after Execute) the entity equals the database row" — even a fully successful write
can diverge immediately: triggers, computed columns, server-generated defaults, another
transaction's concurrent write. `[Version]` `rowversion`/`timestamp` columns make this structural,
not incidental (SQL Server generates the new value itself; nothing short of `OUTPUT`/`RETURNING`
or a reload can know it without another round trip). Given that, "Build must be side-effect free"
was the wrong contract to aim for. The right one distinguishes three separate concepts that were
being conflated:
```
1. Prepared entity state    "These are the values we're about to write."      — Build can set this
2. Write outcome             "Did the database accept the operation?"         — known from Execute
3. Database-current state    "Does this object exactly match the row now?"    — NOT generally knowable
```
`BuildCreate`/`BuildUpdateInternal` populating audit fields (and writable IDs, and initializing an
app-managed `[Version]` to 1) is concept #1 — legitimate inputs to the SQL being built, not a
false claim about #2 or #3. `var sc = gateway.BuildCreate(entity);` mutating `entity` before `sc`
is ever executed is therefore expected: those are the values the *prepared* INSERT would write,
not an assertion that it happened. Restoring on a **convenience method's** failure still makes
sense, because that API layer explicitly knows #2 — it attempted execution and knows the DB
rejected it. Build alone never reaches #2, so it has nothing to restore *from*. No code change
from this — documenting the contract precisely is the fix.

**Implemented — partial batch failure.** Both gateway types now weakly associate each generated
batch container with its entity slice and restore audit fields only for failed or unexecuted
containers. This covers chunked multi-row SQL and one-entity fallback containers for create,
update, and upsert. Deterministic success-then-failure regressions prove that persisted entities
retain their audit stamps while unpersisted entities are restored.

**Also explicitly out of scope, raised separately during this work — post-execution entity
freshness on *success*:** even a fully successful `UpdateAsync` never writes the new `[Version]`
value back into the caller's entity today. This splits into two cases with very different
fixability:
- **App-managed integer/counter version** (`SET version = version + 1`) — pengdows computed that
  increment itself and knows the exact new value with certainty. Free fix (no round trip): write
  it back to the entity on success. **Done on 2.0.6** (BP-203; `BaseTableGateway.Version.cs`
  `WriteBackIncrementedVersion`).
- **DB-managed `rowversion`/`timestamp`** (`byte[]`, already correctly excluded from the SET
  clause — see `TableGateway.Sql.cs`'s "DB handles increment" comment) — the new value is
  generated server-side. There's no free fix; closing this needs either `OUTPUT`/`RETURNING`
  support to capture it inline, or the caller must explicitly reload. Staleness here is
  structural, not an oversight.

User's proposed design for a future pass: an enum/options parameter (e.g. `None` /
`RefreshComputedFields` / `ReloadFromDatabase`) letting callers choose the cost/freshness
trade-off explicitly per call, rather than the library silently picking one. Worth designing
properly (dialect `OUTPUT`/`RETURNING` capability varies) rather than folding into a future bug
fix — tracked here so the design isn't lost.

Overall coverage across the four rounds above: 14 tests in
`pengdows.crud.Tests/AuditFieldRestoreOnFailureTests.cs`, spanning both gateway types, all three
operations (Create/Update/Upsert), thrown failures, the version-conflict (0-rows-affected,
manually-raised-exception) path, non-throwing 0-rows results, and the post-write-success failure
case. The fourth round's precise flag-placement fix has no dedicated new test (see that round's
entry for why) — verified by code inspection plus the existing suite. Current status:
```
Thrown pre-write failure                        FIXED
Detected optimistic-concurrency failure         FIXED
0-row non-throwing failure                      FIXED
Post-write-success failure (must NOT restore)   FIXED, flag placed at the true write boundary
Build mutates prepared entity state             BY DESIGN — documented above, not a defect
Partial batch failure                           FIXED — see "Implemented — partial batch failure" above
Numeric [Version] write-back after success      FIXED (BP-203, WriteBackIncrementedVersion); opaque byte[]/RowVersion
                                                values are DB-generated and not written back
Entity freshness after a successful write       SEPARATE OPTIONAL CAPABILITY (DB-generated values) — see above
```


---

## Fixed: hardcoded per-database checks removed from the gateway layer (2026-08-14)

**What was wrong:** while working the `writeSucceeded` precision fix above, the user raised a
standing architectural principle this codebase is supposed to follow — database independence.
Any database-specific behavior belongs behind an `ISqlDialect` capability the gateway asks about
generically; the generic gateway classes (`TableGateway`, `PrimaryKeyTableGateway`,
`BaseTableGateway`) should never name a specific `SupportedDatabase` value themselves. An audit
found 5 places (9 call sites, all confined to `TableGateway.Core.cs`, `TableGateway.Upsert.cs`,
`PrimaryKeyTableGateway.Upsert.cs` — zero elsewhere) where the gateway violated this:

1. `TableGateway.Core.cs` — `dialect.DatabaseType == SupportedDatabase.Oracle` (two overloads)
   picked `ExecuteNonQueryAsync`+`GetParameterValue` vs `ExecuteScalarOrNullAsync` for
   generated-key retrieval after a `Returning`/`OutputInserted` INSERT.
2. `TableGateway.Core.cs`'s `BuildCreateWithReturning` — `== SupportedDatabase.SqlServer` picked
   OUTPUT-before-VALUES clause placement, sitting right next to an *already-existing, already-
   correct, completely unused* capability (`ISqlDialect.InsertReturningClauseBeforeValues`,
   `SqlServerDialect.cs:265`) that did the exact same job — the generic mechanism had already
   been built and just never wired in. The same block also had `== SupportedDatabase.Oracle` for
   the OUT-parameter/clause-rewriting sub-case.
3. `TableGateway.Upsert.cs` / `PrimaryKeyTableGateway.Upsert.cs` — `dialect.SupportsMerge &&
   ctx.DataSourceInfo.Product != SupportedDatabase.Firebird` decided whether a 0-rows-affected
   UPSERT could be trusted as a version conflict.
4. Same two files — `ctx.DataSourceInfo.Product == SupportedDatabase.Firebird` routed to
   `BuildFirebirdMergeUpsert`/`BuildPkFirebirdMergeUpsert` instead of standard MERGE, both gated
   by the same `SupportsMerge` flag.
5. `PrimaryKeyTableGateway.Upsert.cs` — `ctx.DataSourceInfo.Product != SupportedDatabase.Firebird`
   guarded whether a pure-`[PrimaryKey]`-only entity (no updateable columns) could upsert at all.

Root cause of #3/#4: `SupportsMerge` is overloaded to mean both "in the merge-syntax family" and
"emits literal `MERGE ... WHEN MATCHED`" — Firebird is `true` for the first sense (it's
version-gated SQL:2003-level support) but needs `false` for the second everywhere it's consumed,
so every consumer had bolted on its own `!= Firebird` patch instead of asking a single capability.

**Fix:** three new `ISqlDialect` capabilities (*on 2.0.6 they live on the internal `IInternalSqlDialect`,
`pengdows.crud.abstractions/dialects/IInternalSqlDialect.cs`, because adding them to `ISqlDialect` was not semver-safe: REV-020*),
following the exact pattern the codebase already
uses successfully for `GeneratedKeyPlan` and `InsertReturningClauseBeforeValues` — declared as
C# 8 default-interface-method properties (so only dialects that differ from the default need to
override), with a matching `public virtual` declaration on the `SqlDialect` base class (required
for subclasses to `override` a default-interface member):

- `bool RequiresOutputParameterForReturning` (default `false`; Oracle `true`) — replaces the
  three Oracle checks (#1 both overloads, #2's Oracle half).
- `bool EmitsAnsiMergeSyntax` (default **`true`**; Firebird `false`) — replaces #3/#4's four
  `!= Firebird`/`== Firebird` checks. Defaulting to `true` (not `false`) was a deliberate,
  verified choice: `SupportsMerge` is currently `true` for SQL Server, Oracle, Snowflake, DuckDB
  1.4+, and PostgreSQL 15+ — defaulting the new property to `false` and only overriding the first
  three would have silently broken conflict detection for DuckDB/PostgreSQL, which the *old*
  `!= Firebird` check happened to get right by accident. Verified each `SupportsMerge` override
  directly (`grep`'d every dialect) before picking the default, specifically to avoid that trap.
- `bool SupportsPureKeyUpsert` (default `false`; Firebird `true`) — replaces #5, opposite polarity
  from the merge property since Firebird is the sole *positive* exception here, not the sole
  negative one.

`#2`'s SqlServer half was fixed by simply wiring in the pre-existing
`InsertReturningClauseBeforeValues` — no new API needed for that part.

**Deliberately not done:** the audit's own suggestion was a full `GetUpsertSyntaxStyle()` enum
(mirroring `GeneratedKeyPlan`) to replace the top-level upsert dispatch entirely. Declined: the
top-level dispatch (`SupportsMerge`/`SupportsInsertOnConflict`/`SupportsOnDuplicateKey`) was
already clean and database-agnostic — the actual problem was narrower (distinguishing Firebird's
merge-*like* syntax from true ANSI MERGE *within* the already-correct `SupportsMerge` bucket).
Replacing working, already-generic dispatch with a parallel enum to fix a problem one boolean
already solves would have been a larger diff for no correctness gain.

Covered by 26 new tests in `pengdows.crud.Tests/dialects/DialectCapabilityTests.cs` (one dialect
per `SupportedDatabase` value per property, both the lone exception and the "everyone else"
case) — a deliberate deviation from strict TDD ordering (properties were written before tests,
given they're simple additive facts, not complex logic) was caught and corrected: verified each
test is actually meaningful by temporarily breaking `FirebirdDialect.SupportsPureKeyUpsert` and
confirming the corresponding test failed, before restoring it. Zero remaining
`SupportedDatabase.X` comparisons in `TableGateway.*.cs`/`PrimaryKeyTableGateway.*.cs`/
`BaseTableGateway.*.cs` (confirmed by grep). Full regression suite (6233 tests) passes unchanged,
confirming the refactor preserved existing Oracle/SqlServer/Firebird behavior rather than just
compiling.

**Integration validation — done.** The capability refactor above, plus the multitenancy
dialect-cache fix and all four audit-field-restoration rounds, have now been validated against
real database instances via `pengdows.crud.IntegrationTests` (Testcontainers) and the full
`testbed/` suite, not just `fakeDb`. Running against real engines surfaced two genuine bugs that
`fakeDb` is structurally incapable of catching, since it never parses or executes real SQL and
never returns a real server version banner:

1. **`SqlDialect.ParseVersion` picked up the C compiler's version instead of the server's.**
   The base implementation (`SqlDialect.cs`) matched the *last* dotted-number sequence in a
   version string. Real PostgreSQL's `SELECT version()` banner ends with the gcc version it was
   compiled with (e.g. `"PostgreSQL 18.1 ..., compiled by gcc (Debian 14.2.0-19) 14.2.0, 64-bit"`),
   so on virtually every gcc-built PostgreSQL server — i.e. every Linux/Docker image — this
   silently returned `14.2.0` instead of `18.1`, disabling every `IsVersionAtLeast()`-gated
   capability (`SupportsMerge`, `SupportsJsonTypes`, `SupportsSqlJsonConstructors`,
   `SupportsJsonTable`, `SupportsMergeReturning`) regardless of the real server version. Fixed
   with a `PostgreSqlDialect.ParseVersion` override matching `PostgreSQL\s+(\d+(?:\.\d+)*)`
   specifically, ignoring anything after. Covered by
   `pengdows.crud.Tests/PostgreSqlVersionParsingTests.cs` using real captured banners from two
   different PostgreSQL builds.
2. **MERGE version-increment fragment produced an ambiguous column reference on real Postgres.**
   The `"version" = "version" + 1` fragment (`TableGateway.Sql.cs`,
   `PrimaryKeyTableGateway.Core.cs`) reused the same alias-prefix variable on both sides, which is
   empty for dialects where `MergeUpdateRequiresTargetAlias == false`. Both the MERGE target and
   source expose a `version` column, so the unqualified RHS is genuinely ambiguous — PostgreSQL's
   real MERGE parser rejects it (`42702: column reference "version" is ambiguous`); `fakeDb` never
   parses the SQL so never caught it. Fixed by hardcoding the RHS to the target alias (`t.`)
   regardless of `MergeUpdateRequiresTargetAlias`. Covered by new regression tests in
   `BuildUpsertSqlGenerationTests.cs` and `PrimaryKeyTableGatewayTests.cs` asserting the qualified
   form, plus real end-to-end coverage against live PostgreSQL 18 and Firebird in
   `pengdows.crud.IntegrationTests/Core/VersionedUpsertConflictTests.cs`.

Both fixes independently verified (not just trusted from the validation pass): read and confirmed
the root cause in the actual source for each, rebuilt the full solution clean, ran the full unit
suite (6240/6240), ran the new/modified integration tests directly against real Docker/
Testcontainers (11/11 passed: Firebird pure-key upsert, real-unique-constraint audit-restoration,
real-PostgreSQL-18/Firebird MERGE conflict-detection), ran
`MultiTenantDialectVersionTests.cs` (two real MySQL 8.0.19/8.0.33 containers sharing one
`TableGateway`, proving version-specific SQL is generated correctly for each) directly, and ran
the full `testbed/` suite directly: 11/11 databases, 207/207 checks, 0 failures, 23 pre-existing
skips.

**Benchmark validation — done.** Two new fakeDb-only BenchmarkDotNet benchmarks were added since
none of the existing suite exercised `CreateAsync` execution or `BuildUpsert`'s MERGE-capability
branches:

- `benchmarks/CrudBenchmarks/Internal/CreateAsyncAuditOverheadBenchmarks.cs` — `CreateAsync` with
  vs. without audit columns, isolating the CPU cost of the `writeSucceeded`/audit snapshot-restore
  bookkeeping.
- `benchmarks/CrudBenchmarks/Internal/UpsertCapabilityBenchmarks.cs` — `BuildUpsert` on SQL Server
  (`EmitsAnsiMergeSyntax == true` branch) vs. Firebird (`== false` branch).

Compared a read-only worktree at the pre-session commit, HEAD with the capability refactor
reverted, and HEAD with the refactor applied (`InvocationCount=8192, IterationCount=20,
WarmupCount=5`, all fakeDb/in-memory, no real I/O). Results:

- **Audit snapshot/restore overhead:** ~8-13% cost difference between audited and non-audited
  entities, but that gap is present even in the pre-session baseline (it's the pre-existing cost
  of `SetAuditFields` reflection, not the new snapshot/restore bookkeeping) and does not increase
  monotonically across pre-fix → refactor-reverted → current; all three land within each other's
  StdDev. No measurable regression.
- **Dialect capability property reads:** SQL Server ANSI-MERGE and Firebird MATCHING-MERGE builds
  differ by ~1% between baseline and current, fully inside noise — consistent with a virtual
  property read costing the same as the enum comparison it replaced.
- **Dialect-keyed template caching (multitenancy fix):** not independently isolated in a per-call benchmark.
  (As written on 2026-08-14 this described fingerprint-keyed `ConcurrentDictionary<string, T>` caches; on 2.0.6
  the gateway caches are still keyed by dialect instance in `ConditionalWeakTable<ISqlDialect, ...>`, see the
  follow-up above, so the cost is one template build per live dialect instance.) Either way it is a one-time cost, so a per-call `CreateAsync`/`BuildUpsert` benchmark wouldn't
  show it regardless. Allocated bytes were flat across all three benchmarked states, consistent
  with no added steady-state cost. If a dedicated cache-hit-rate/warm-up benchmark is wanted later,
  it isn't built yet.

Verdict: no statistically meaningful performance regression from any of this session's changes.

---

## SQLite follow-ups (2026-10-13)

Found while building the file-backed writer benchmarks and checking the SQLite dialect against Microsoft.Data.Sqlite.
Maintainer direction (2026-10-13): Microsoft.Data.Sqlite is the SQLite provider to support going forward.

| ID | Item | Status |
|---|---|---|
| SQLITE-001 | **A pragma the caller sets on a pooled connection outlives the checkout.** pengdows.crud re-asserted only `foreign_keys` on every checkout, so `PRAGMA query_only = ON` run through a container was still set when Microsoft.Data.Sqlite's pool handed the same physical connection to a later write, which failed with `ReadOnlyViolationException` (SQLite error 8). | **Done** on 2.0.6 (2026-10-13): `SqliteDialect.GetBaseSessionSettings()` is now `PRAGMA foreign_keys = ON; PRAGMA query_only = OFF;`, in the same command, for read and write checkouts alike (plus `PRAGMA synchronous = NORMAL;` when the file is in WAL: SQLITE-006, `SqliteDialect.GetBaseSessionSettings`). `query_only` is never turned ON: SQLite refuses `BEGIN IMMEDIATE` on a `query_only` connection and Microsoft.Data.Sqlite begins every transaction that way, so read-only stays `Mode=ReadOnly`. `SqliteQueryOnlySessionTests`. Other pragmas a caller changes (`journal_mode`, `synchronous`, ...) are still not re-asserted. |
| SQLITE-002 | **`SQLitePCLRaw.lib.e_sqlite3` known high-severity advisory** ([GHSA-2m69-gcr7-jv3q](https://github.com/advisories/GHSA-2m69-gcr7-jv3q)), reported by `NU1903` on restore. The benchmarks project resolves 2.1.6 (Microsoft.Data.Sqlite 8.0.11); Microsoft.Data.Sqlite 9.0.5 resolves 2.1.10. Newer stable releases exist (2.1.12 on 2026-07-14, 2.1.13 on 2026-08-13). Traced 2026-10-15. Traced for the benchmarks project only: `benchmarks/CrudBenchmarks/CrudBenchmarks.csproj` pins `SQLitePCLRaw.bundle_e_sqlite3` 2.1.12 (its comment: bundles SQLite 3.53.3, past the 3.50.2 fix). `pengdows.crud.Tests` references Microsoft.Data.Sqlite 10.0.11 and the testbed 9.0.5 with `SQLitePCLRaw.bundle_e_sqlite3` 3.0.3; `dotnet list pengdows.crud.sln package --vulnerable --include-transitive` now reports no `e_sqlite3` advisory in any project, and none of the shipped packages (`pengdows.crud`, `abstractions`, `fakeDb`, `opentelemetry`, `stormgate`) reference SQLite or have any vulnerable package. The remaining finding is PKCS-001. | Closed |
| PKCS-001 | **`System.Security.Cryptography.Pkcs` 8.0.0 to 9.0.11 has a high-severity advisory** ([GHSA-846f-f764-76mx](https://github.com/advisories/GHSA-846f-f764-76mx), plus moderate GHSA-2fmv-rv2c-59x7). It arrives transitively through `Microsoft.Data.SqlClient` 6.0.2 in `pengdows.crud.Tests`, `IntegrationTests`, `testbed`, the `DriverVersionMatrix` projects and the stormgate multi-provider tests only; no shipped package is affected. Probably not reachable even there: Pkcs is SqlClient's certificate (PKCS/CMS) dependency, and no test or testbed uses client-certificate authentication (maintainer's judgment 2026-10-16; the call path was not traced). GitHub lists no patched version for the 8.x or 9.x line (checked 2026-10-15), so a bump was not possible then | **Fixed 2026-10-18.** Patched versions now exist (8.0.2, 9.0.21 and later, 10.0.13; checked against NuGet audit). `pengdows.crud.Tests`, `IntegrationTests`, `testbed` and the stormgate multi-provider tests pin `System.Security.Cryptography.Pkcs` 9.0.21; the two driver-matrix projects that pull it in (`SqlClientDecimalPrecision`, `OracleOdp23`) keep their old drivers and are the only place `NuGetAuditSuppress` is allowed. A clean solution build reports no NU1902/NU1903. Pinned by `PackageAdvisoryTests` |
| SQLITE-003 | **Use the provider's own `GetSchema("DataSourceInformation")`.** The maintainer's change is merged in dotnet/efcore `main`, but no release carries it as of 2026-10-13: Microsoft.Data.Sqlite 8.0.11, 9.0.5, 10.0.11, 10.0.12 and 11.0.0-rc.1 all throw `ArgumentException: The requested collection 'DataSourceInformation' is not defined`. Done 2026-10-16: `SqliteDialect.GetDataSourceInformationSchema` asks the provider first and, when it throws or returns nothing, builds the table from the live `sqlite_version()` (join operators, normalized version, parameter and identifier patterns as in the provider change), so the fixed `Sqlite.schema.xml` (version 3.45.1) is gone. At initialization the dialect also reads `pragma_compile_options` (`MAX_VARIABLE_NUMBER`) and `pragma_function_list` (`jsonb`, `row_number`) for `MaxParameterLimit`, `SupportsJsonTypes` and `SupportsWindowFunctions`, falling back to the version rules if they can't be read. Live-verified on SQLite 3.50.4 (`SqliteLibraryDescriptionTests`, net8.0 and net10.0). Nothing more to do when the provider ships its own answer: the dialect already prefers it. | Closed |
| SQLITE-004 | **Drop System.Data.SQLite support (3.0).** `SqliteDialect` still branches on `_systemDataSqlite` (the max-pool-size keyword, external pooling). Removing shipped support is a 3.0 change under the semver rule. | 3.0 only |
| SQLITE-005 | **Transactions rely on Microsoft.Data.Sqlite's default `BEGIN IMMEDIATE`.** Verified 2026-10-13 on 8.0.11, 9.0.5 and 10.0.11: `BeginTransaction()`, `ReadCommitted`, `RepeatableRead` and `Serializable` take the write lock at BEGIN; `ReadUncommitted` does not, and pengdows.crud never requests it on SQLite (it fails up to `ReadCommitted`). Pinned by `SqliteTransactionLockTests`. Nothing to change unless a provider's default changes. | **Done** (characterisation test) |
| SQLITE-006 | **`synchronous = NORMAL` has no opt-out, and the other tunings have no way in.** 2.0.6 sets `synchronous = NORMAL` (WAL only) and runs `PRAGMA optimize` at startup (maintainer decision, 2026-10-13); `busy_timeout` stays 0 on purpose (the governor serializes in-process writers, and Microsoft.Data.Sqlite does its own bounded retry). There is no context setting yet, so these can only be documented for when one exists: `synchronous = FULL` for a deployment that wants every commit synced; `temp_store = MEMORY` (temporary tables and sort indexes off disk; a very large sort uses RAM); `mmap_size` (about 128 to 256 MB; faster reads, unsafe on a failing disk); `journal_size_limit` (about 64 MB; stops the WAL file staying large after a write burst); `cache_size`, `wal_autocheckpoint` and `page_size` (workload decisions); `trusted_schema = OFF` (for database files you do not trust); a periodic `PRAGMA optimize` and one on shutdown. Sources: Rails 7.1's SQLite configuration, [BigBinary](https://bigbinary.com/blog/rails-7-1-comes-with-an-optimized-default-sqlite3-adapter-connection-configuration); [OneUptime's production guide](https://oneuptime.com/blog/post/2026-02-02-sqlite-production-setup/view); these are guides, not SQLite's documentation. A setting is new public API: design it small and record the reason. | 3.0 (decided 2026-10-18) |
| SQLITE-007 | **More guards, and a baseline snapshot.** Still not re-asserted on SQLite: `ignore_check_constraints` (1 silently disables CHECK constraints), `locking_mode` (EXCLUSIVE locks every other connection out), `read_uncommitted`, `recursive_triggers`, `trusted_schema`. The general design is to read the per-connection pragmas from the initialization connection once, merge pengdows.crud's overrides, and set the whole set in one command on every checkout, so the list follows the native SQLite build and nothing is hand-picked. Measured 2026-10-13 (rough, beside a benchmark run): one command costs about 8 to 10 µs fixed plus about 1 µs per pragma; reading the pragmas first to decide what to fix costs more (+31 to +50 µs) than setting them, and not every pragma has a table-valued function, so the baseline read uses plain `PRAGMA name`. Leave out the file-level and application-owned pragmas (`journal_mode`, `page_size`, `encoding`, `auto_vacuum`, `application_id`, `user_version`, `schema_version`, the counters, and the ones with side effects). | 3.0 (superseded by SESSION-001; decided 2026-10-18) |
| SQLITE-008 | **Does the writer turnstile earn its place on a WAL file?** In the 2026-10-13 writers-plus-readers run (20 writers, 16 continuous readers, WAL file), pengdows.crud completed 337 reads against 5,390 for a pinned writer with reads on their own connections, and its read P99 was 2.1 ms against 0.29 ms, so readers are held while writers wait (the same as a single connection). In WAL a reader never blocks a writer, and the starvation the turnstile prevents (`SingleWriterFairnessTortureTests`) is not what limits writers there: the pinned and queue arms had writer P99 of about 3 ms with no turnstile. Question for the maintainer: keep fairness on by default for WAL (safe for non-WAL files, costs reader throughput under a writer-heavy mix), or turn it off by default when the database is in WAL (`EnableSingleWriterFairness = false` already lets readers run alongside; the testbed's `FairnessOff` check shows it). Needs a run of the torture test and this benchmark with fairness off before deciding. | **Decided 2026-10-18: keep the default on.** Measured with a new `Mixed_Pengdows_FairnessOff` arm (same context, turnstile off): fairness off completed 11,063 to 13,769 reads against about 325 (read P99 0.34 to 0.38 ms against about 2.0 ms) but write P50 rose from 0.45 to 1.3 ms, write P99 from about 2.1 to 5.2 to 5.3 ms, the slowest write from about 38 ms to 945 to 3,919 ms, and the run took 80 to 84 ms against about 60 ms. So the claim above that the turnstile is not what limits WAL writers did not hold: without it writers stall for seconds. Guidance is in `docs/connection-pooling.md`; whether WAL should default to off is a 3.0 question (with fairness per file mode). |
| POISON-001 | **The same audit for every other database.** "A connection a caller changed carries the change to the next checkout" is worst on SQLite because Microsoft.Data.Sqlite's pool resets nothing. Other providers already reset on pool return (SqlClient's `sp_reset_connection`, Npgsql's reset on return, MySqlConnector's `COM_RESET_CONNECTION`), but each can be switched off (`No Reset On Close`, `ConnectionReset=false`) and none restores everything (Oracle's pool in particular). Per dialect: which settings a caller can change that matter (SQL Server `SET` options and isolation level; PostgreSQL `search_path`, `statement_timeout`, `role`, `default_transaction_read_only`; MySQL `sql_mode`, `autocommit`, `time_zone`; Oracle `NLS_*` and `current_schema`), what the provider's reset covers, and what the session settings already re-assert. Write the real-database test that poisons a pooled connection and checks the next checkout, for each. | 3.0 (decided 2026-10-18) |
| SESSION-001 | **Probe the first connection, merge, re-assert on every new connection (maintainer direction, 2026-10-13; the next round).** On the initialization connection, read what the server reports for the session-scoped, behavior-relevant settings (the raw baseline), merge in what pengdows.crud needs (dialect must-haves such as ANSI quoting, then any user override once a setting exists), and send that merged set on every checkout. Because the baseline comes from the server, it keeps what the DBA configured for that login, role or database (`ALTER ROLE ... SET`, login defaults) where a hard-coded value would overwrite it, and it follows the native build or server version. Design points found so far: (1) **probe per dialect, from an allow-list**, not a full dump: SQLite `PRAGMA name`; SQL Server `sys.dm_exec_sessions` for the session; PostgreSQL `pg_settings` where `context` is `user`; MySQL/MariaDB `SHOW SESSION VARIABLES`; Oracle `NLS_SESSION_PARAMETERS` and `SYS_CONTEXT('USERENV', ...)`; DuckDB `duckdb_settings()`. A full dump is hundreds of rows, many read-only or privileged. Keep the raw values for a diagnostics view. (2) **Merge order:** server baseline, then dialect must-haves, then user overrides. (3) **Formatting:** the value a probe returns is not always the form `SET` accepts (units, quoting, `sql_mode` lists, SQL Server option flags), so each dialect needs a formatter (`BuildSessionSettingsScript` already takes one). (4) **Test each setting at probe time:** `SET` it back to its own value on the probe connection and drop any that fail, so one privileged or read-only setting cannot abort the whole batch on every checkout. (5) **Per pool:** the read and write pools can differ (a read-only login, `Mode=ReadOnly`), so each gets its own baseline. (6) **Never re-assert transaction-scoped state** (isolation level is set per transaction). (7) **Where the provider supports startup parameters** (PostgreSQL `options`, already baked in), prefer them: zero cost per checkout. (8) **Cost:** a SET script costs about 8 to 10 µs fixed plus about 1 µs per setting (SQLite measurement); reading to decide costs more, so always SET (the existing policy). Verified 2026-10-13 on SQLite: 21 per-connection settings (including `locking_mode`, `busy_timeout`, `cache_size`, `mmap_size`) poisoned at once on one pooled connection were all put back by ONE command (21 of 21 read back correct, a write then worked), at 32.7 µs per checkout (open + command) against 5.8 µs for today's three pragmas, about 1.3 to 1.5 µs per pragma. So the restore set should be the correctness-relevant handful (`foreign_keys`, `query_only`, `ignore_check_constraints`, `locking_mode`, `read_uncommitted`, `synchronous`; `defer_foreign_keys` resets itself at every commit), not all of them; the tuning knobs belong to the opt-in setting (SQLITE-006). Measure on PostgreSQL and SQL Server before settling their lists. (9) **Tests:** fakeDb for the merge, formatting and failure handling, which are the same for every database; a real-database poison test per dialect (POISON-001) for what a real pool and server do. Supersedes the hand-picked guard list in SQLITE-007. | 3.0 (decided 2026-10-18; 2.0.6 is the last 2.0 release) |
| SESSION-002 | **"Paranoid" pool mode (3.0; maintainer direction, 2026-10-13).** Two ways to apply the merged session settings of SESSION-001 to a new connection. **Paranoid:** the full set on every connection, which is what 2.0.6 does for every database today. **Delta (the other mode):** only the settings whose wanted value differs from what a fresh connection reports raw (the baseline probed once at context creation), so a database whose defaults already match sends little or nothing. Delta is only safe where the provider's pool returns a connection reset to the baseline: if a poisoned connection comes back as it was left, a setting with baseline equal to wanted (SQLite `query_only` 0 and 0) is not in the delta and stays poisoned. So the default is per dialect and provider, from the POISON-001 audit: paranoid where the pool does not reset (Microsoft.Data.Sqlite always; Oracle's pool probably), delta only where a reset is verified (SqlClient `sp_reset_connection`, Npgsql, MySqlConnector), and a user setting forces paranoid anywhere (covers `No Reset On Close`, `ConnectionReset=false`, or distrust). Delta must never weaken the 2.0.6 guarantee (2.0.6 is paranoid for everything), so it is a cost reduction for resetting providers. Maintainer argument (2026-10-13): pengdows.crud's connection strings are unique to the context, so another component cannot reach its pool and poison it; poisoning then takes deliberate action through the context, not an accident, so paranoid should not be needed. Evidence from the code (fakeDb, 2026-10-13): SQL Server gets `application name=<app>-rw`/`-ro` added, so its pool is private by construction; MySQL gets pool and `Allow Multiple Statements` settings, so a distinct but not named string; PostgreSQL's real path uses its own `NpgsqlDataSource`; SQLite's writer string is only lowercased (`data source=/data/app.db`), and Microsoft.Data.Sqlite keys its pool on the raw, case-sensitive string, so the pool is private by accident of the lowercasing, not by design, and SQLite has no keyword that could make it unique. What remains once other components are excluded is code running through the context itself, and that is not only deliberate: SQLite's own recipe for ALTER TABLE workarounds starts with `PRAGMA foreign_keys = OFF;`, so a migration run through a container that fails halfway leaves it off, and a bulk load that sets `synchronous = OFF` and fails before restoring it does the same. So: delta is a reasonable default where the pool is private and the provider resets; SQLite keeps re-asserting its small curated set (about +4 µs) because its pool resets nothing. Known limits: the baseline is a snapshot, so a delta computed at startup is stale if a DBA changes a role or database default while the app runs, which paranoid does not suffer; reading each new connection to decide costs more than sending (+31 to +50 µs measured on SQLite), so the delta is computed once, not per connection. | **Done** (2.0.6, opt-in, maintainer direction): `SessionSettingsMode.Paranoid` on `DatabaseContextConfiguration` / `IDatabaseContextConfiguration` (`enums/SessionSettingsMode.cs`). Paranoid sends every applicable managed setting on every checkout (`BuildManagedSessionSettings` ignores the captured values, and the PostgreSQL startup-options shortcut is bypassed); SQLite sends `synchronous` only in WAL, in both modes. Normal stays the default. Tests: `SessionSettingsParanoidModeTests` (SQLite, MariaDB, PostgreSQL via fakeDb). The 'Delta' mode in this row is not built: normal already is the diff mode. |

## RetryContext Subsystem (Governor-Aware Resilient Execution)

**3.0 only.** `RetryContext` does not exist on 2.0.x (no such type in `pengdows.crud` or `pengdows.crud.abstractions` on
2.0.6) and is out of scope for 2.0.x (maintainer decision, "Enforcement" above). The design below is the 3.0 design.

### Architectural Problem
Existing third-party retry libraries (such as Polly or manual retry loops) are unaware of low-level connection pool topology, connection hold times, or admission control. Wrapping raw ADO.NET or TableGateway calls in an external retry policy leads to two critical operational failure modes:
1. **Connection Holding during Backoff / Sleep**: If a transaction or connection is held while the thread sleeps between retries, connection pools saturate, starving other concurrent requests.
2. **Thundering Herds & Connection Storms**: When multiple concurrent requests experience transient database errors (e.g. deadlocks, lock timeouts), external retries wake up simultaneously and storm the connection pool and database engine, causing cascaded collapse.

### Design Principles of `RetryContext`

`RetryContext` is a first-class execution coordinator designed specifically to integrate with `DatabaseContext`, `PoolGovernor`, and `IAuditValueResolver`.

#### 1. Dual Retry Modes
- **Mode 1: Transactional (`ExecuteTransactionalAsync`)**:
  - Treats the entire operation delegate as an atomic, all-or-nothing unit of work.
  - On a transient error (`DatabaseException.IsTransient == true`), the current transaction is rolled back and its connection lease is immediately disposed.
  - In-memory entity modifications (such as audit stamps) are reverted using `RestoreAuditSnapshot` to ensure entity state matches the pre-execution baseline.
  - The thread releases its `PoolGovernor` slot before waiting with decorrelated exponential jitter.
  - On wake-up, it acquires a fresh slot from `PoolGovernor.AcquireAsync(ct)` and begins a new transaction lease from Step 1.
- **Mode 2: Sequential (`ExecuteSequentialAsync`)**:
  - Processes a stream or queue of independent items in strict sequence.
  - If a transient failure occurs on item $K$, only item $K$ is retried with backoff.
  - Items $1 \dots K-1$ remain committed and are not re-executed; once item $K$ succeeds, execution advances to item $K+1$.

#### 2. PoolGovernor Slot Coordination
- During backoff sleep, **zero connection slots are held**.
- Re-admission after backoff passes through the fairness turnstile of `PoolGovernor`, eliminating connection storms and preventing starvation of non-retrying traffic.

#### 3. Transient Exception Classification
- Automatically filters exceptions via `DatabaseException.IsTransient`:
  - `DeadlockException` (`TransientWriteConflictException`) $\to$ Retryable
  - `SerializationConflictException` $\to$ Retryable
  - `CommandTimeoutException` $\to$ Retryable
  - `UniqueConstraintViolationException` $\to$ Non-transient, fails fast without retry
  - `ForeignKeyViolationException` $\to$ Non-transient, fails fast without retry

## fakeDb gaps from the 2.0.6 external audit (F1-F4, decided 2026-10-17)

| Gap | Decision |
|---|---|
| F1 factory-level canned results | Done: `EnqueueNonQueryResult`, `EnqueueScalarResult`, `SetNonQueryResultForCommand`, `SetScalarResultForCommand`, `SetDefaultNonQueryResult` on `fakeDbFactory` (`FakeDbFactoryResultsTests`). |
| F2 keyed constraints | Done: `FakeDataStore.DefineUniqueKey`, provider-shaped violations for every `SupportedDatabase`, atomic `ON CONFLICT`/`ON DUPLICATE KEY`; `MERGE` deliberately unmodelled and documented as such (`FakeDbUniqueConstraintTests`). Positional `?` markers now resolve in the store. |
| F3 virtual time | Not done, on purpose. The governor's `TimeProvider` seam drives deadlines and metrics, but the waits themselves (the hand-built waiter queue in `PoolGovernorConcurrencyGate`, `SemaphoreSlim` timeouts) run on OS timers, so a virtual clock would mean reworking the waiter queue and its interrupt/cancellation handling in a release branch, for a test convenience. Timeout behaviour is pinned with real, short timeouts (`PoolGovernorDeadlineTests`). Revisit with 3.0. |
| F4 stress via gates | Done: `FakeDbPoolBoundaryStressTests` (200 workers, pool of 40). It found a real fakeDb bug, the factory's `CreateConnection` was not thread-safe (staged connections lost, duplicated, or a `NullReferenceException`); fixed, pinned by `FakeDbFactoryConcurrencyTests`. |

### Test doubles (decided 2026-10-18)

ADO.NET provider behaviour is never mocked; fakeDb produces it (and its failures), and a gap is added to fakeDb. Everything
else may use Moq. An earlier pass removed Moq everywhere and replaced it with generated stubs (`tools/test-stub-generator`,
`Scripted*` doubles); that was effectively a homegrown mocking library, so it was deleted and the non-provider tests went
back to Moq. The guard is `NoMockedProviderTypesTests`. `TestDoubles.cs` (real objects over fakeDb) stays.

### Coercion registry, stage 2 (declined for 2.0.6)

Examined 2026-10-17: the Guid helpers (`GuidFromBytes`, `GuidFromBinary`, `TryDecodeGuidBytes`) are thin entry points over
`new Guid(span, bigEndian)` with different failure semantics (decline, throw `InvalidValueException`, public delegate), and
`GuidFromBytes` is public. Merging them buys little at the risk of a semver-locked surface; the larger duplicates (date and
JSON helpers, `ConvertWithCache`/`CompileConverter`) are a 3.0 item.

## Left out of 2.0.6, for 3.0

Decided 2026-10-18, each considered during the 2.0.6 external audit and kept out of 2.0.x on purpose (2.x takes only what is
semver-safe, correct and measured). Revisit for 3.0; none is a known defect.

| Item | What it is | Why it is not in 2.0.6 | 3.0 direction |
|---|---|---|---|
| Virtual time (fakeDb F3) | A controllable clock so pool acquire and lock timeouts run instantly in tests | The governor's `TimeProvider` seam drives deadlines and metrics, but the waits (`PoolGovernorConcurrencyGate`, `SemaphoreSlim`) run on OS timers; a virtual clock means reworking the waiter queue and its interrupt and cancellation handling | Drive the waits from the `TimeProvider`, with the existing boundary tests as the safety net |
| Coercion registry, stage 2 | One `(source, target)` registry behind `TypeCoercionHelper` and the converters; merge the Guid, date and JSON helper families | The Guid helpers are thin with different failure semantics and `GuidFromBytes` is public (semver-locked); the larger duplicates need a failing test before any deletion | Single registry, public helpers removed or delegating, `HydrationMatrixTests` (65 types x 23 databases) as the net |
| GC backstop | A finalizer that frees the slot of an undisposed connection, reader or transaction | It hides the caller's bug, frees slots only when the GC runs (late under load), and a finalizer taxes every connection object; `G03_TheLibraryDeclaresNoFinalizer` and `AbandonedConnection_KeepsItsPermit_UntilDisposed` pin today's behavior | Prefer leak detection through metrics and logging; if a backstop is ever added it must change those tests on purpose |
| PoolAcquireTimeout default | Whether the 5 s default should change | Configurable per context and documented where it is declared and in the pooling guide; a new default changes 2.x behavior | Reconsider with the retry context |
| Unspecified DateTime kind option | A per-column option for `timestamp without time zone` columns that hold local time | Adds public API and cuts against the UTC-everywhere stance (`docs/utc-and-time.md`); the convention is documented | Only if a consumer needs it |
| MERGE model in fakeDb | Modelling `MERGE` (non-atomic) beside `ON CONFLICT` (atomic) with a hook between the check and the insert | Heavy parsing of generated `MERGE` text for a test convenience; `ConcurrentUpsertTests` already proves the race on real databases | Only if fakeDb needs to reproduce it offline |
| CI-recorded provenance | A CI job that records each run's commit and clean-tree flag | CI does not run the Docker database suites; `tools/record-integration-run.py` writes `docs/integration-status.md` and `docs/facts.json` locally | A scheduled integration run that commits both files |
| Stricter upsert guarantees | A configurable retry count, or a lock, around upserts on Oracle, Db2, Firebird and Informix (one bounded retry today; a competing delete between the failure and the retry can still lose) | An application-level decision: not every database has an advisory lock like `DBMS_LOCK` (the portable form is a lock row with a unique constraint), and a lock costs every upsert a round trip | The 3.0 retry context |


## Provider-safety review follow-ups (2026-12-09, branch 2.0.7)

| ID | Item | Status and reason |
|---|---|---|
| SAFE-001 | Make the conformance suite mandatory for new providers in 3.0, and publish it as a consumable harness for Dapper and EF Core users | **Out of scope for 2.0.7 (3.0 item).** Policy and packaging decision; 3.0 is paused until 2.0.6 ships. The suite already runs in CI against fakeDb (`pengdows.crud.fakeDb.Conformance.Tests`); the upstream suite lives in `pengdows.AdoNetApiTest.conformance`. |
| SAFE-002 | Refuse `SingleConnection` on client-server databases (throw unless the caller opts in), instead of warning | **Rejected, will not be done** (maintainer decision, 2026-12-09). It would turn a logged warning into an exception on 2.x, which is semver-visible. The `ModeMismatch` warning in `DatabaseContext.Initialization.cs` stays. |
| SAFE-003 | Per-database mode table | **Done (docs only).** `docs/connection-management-guide.md`, "Which mode fits which database". |
| SAFE-004 | Warn when a provider is loaded from `AssemblyPath` without an `AssemblySha256` pin | **Already implemented** (`DbProviderLoader.cs`, the "without an AssemblySha256 pin" warning). Pinned by `DbProviderLoaderUnpinnedWarningTests`. Verification runs once, at `LoadAndRegisterProviders` (startup), not per connection. |

## Naming: the execution-context family (3.0 proposal, 2026-12-09)

**3.0 only.** Not in scope for 2.0.x.

`DatabaseContext`, `TransactionContext` and (3.0 only) `RetryContext` are all the places a `SqlContainer` executes against. The proposed umbrella name:

| Today (2.0.x) | Proposed (3.0) | Note |
|---|---|---|
| `ContextBase` (public abstract base class, shipped in `PublicAPI.Shipped.txt`) | `ExecutionContext` | Base for `DatabaseContext`, `TransactionContext`, `RetryContext` |
| `IDatabaseContext` (`[Obsolete]`, warning-only, "Renamed to IExecutionContext in 3.0") | `IExecutionContext` | Already announced in the obsolete message |

**Known cost:** `System.Threading.ExecutionContext` is a public .NET type. A consumer file with both `using System.Threading;` and `using pengdows.crud;` gets CS0104 (ambiguous reference) on a bare `ExecutionContext`. Inside `namespace pengdows.crud` the library compiles, because namespace members resolve before using directives. Consumers must qualify the name or add an alias. The alternative considered is `DatabaseExecutionContext`, which avoids the clash.

**Decided (2026-12-09, maintainer):** use `ExecutionContext` and accept the CS0104 cost for consumers who import `System.Threading`. `DatabaseExecutionContext` is rejected.

**Role of the name (2026-12-09).** `DatabaseContext` is the singleton execution coordinator, and a tenant resolves to one. The rename should make it clear that it is not an EF `DbContext`: EF's is usually scoped to one request or unit of work and tracks entity changes, while `ExecutionContext` has no change tracking and governs SQL execution. The lifetime and tracking differences go in `docs/positioning/dal-taxonomy-and-comparison.md`, not in the name. Open: draft that comparison section.

**Threat note: provider loading from `AssemblyPath` (2026-12-09 review, Ring 2).** A provider named in configuration
is loaded as a DLL from a path that configuration supplies, so whoever can write that configuration can run code in
the process. Without an `AssemblySha256` pin, `DbProviderLoader` only logs a warning and loads the file. Mitigations:
pin the hash (SAFE-004 warns when it is missing), keep the path under the deployment's control, and treat the
configuration source as trusted. The unpinned-warning behaviour is pinned by `DbProviderLoaderUnpinnedWarningTests`.
