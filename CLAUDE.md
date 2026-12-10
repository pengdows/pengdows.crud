# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Mandatory Workflow And Reviews

- TDD is mandatory for every behavior change, bug fix, regression fix, and public-contract change.
- Start by writing or updating an automated test that fails for the intended reason before changing implementation.
- Do not start implementation until the test is red; after implementation, rerun the relevant automated tests and do not consider the work complete until they pass with no skipped tests introduced.
- If automated coverage is genuinely not possible, say so explicitly and document the verification gap.
- All reviews are done against [REVIEW_POLICY.md](./REVIEW_POLICY.md).
- Review output, merge guidance, blocker/major/minor classification, required evidence, and minimal patch guidance must follow [REVIEW_POLICY.md](./REVIEW_POLICY.md).
- If instructions overlap, follow the more stringent requirement. If this file conflicts with [REVIEW_POLICY.md](./REVIEW_POLICY.md) on review behavior, follow [REVIEW_POLICY.md](./REVIEW_POLICY.md).

## Core Philosophy

`pengdows.crud` is an opinionated, high-performance, SQL-first data access framework built on a **database-first** philosophy. It provides **"Prego features"** — expert-level, built-in solutions to difficult real-world data access problems that developers often assume are handled by their tools but usually are not. It is designed to be more robust and feature-rich than a micro-ORM like Dapper, while retaining high performance and developer control, without the pitfalls of heavier ORMs like EF Core.

No LINQ, no tracking, no surprises — explicit SQL control with database-agnostic features.

## Architectural Classification: Why pengdows.crud is NOT in Standard DAL Categories

Traditional classifications place data access tools on a 1D spectrum from **Heavy ORMs** (EF Core, Hibernate) to **Micro-ORMs** (Dapper, sqlx). `pengdows.crud` breaks this spectrum by occupying the **Explicit SQL + High Execution Governance** quadrant:

1. **NOT an ORM / Unit of Work**: No change tracking, no entity state machines, no LINQ-to-SQL translation, no dirty checking.
2. **NOT a Micro-ORM / Mapper like Dapper**: While its row mapping measures at parity with Dapper (not zero overhead; PostgreSQL equal-footing run 2026-11-27, Pengdows ÷ Dapper 0.96–1.03), it provides full **execution lifecycle governance** (`PoolGovernor`, adaptive `DbMode` coercion, turnstiles, ANSI session normalization, dialect capability synthesis, and audit rollback) that Dapper completely ignores.
3. **NOT a Query Builder like jOOQ / SqlKata**: `ISqlContainer` allows SQL building, but its primary duty is binding SQL, parameters, and intent to a governed connection lifecycle and transaction lease.
4. **Core Thesis**: `DatabaseContext` is a **singleton execution coordinator** that acts as the single execution authority for pools, admission, dialects, transactions, and metrics.
5. **Canonical Comparison Reference**: See [`docs/positioning/dal-taxonomy-and-comparison.md`](./docs/positioning/dal-taxonomy-and-comparison.md) for full comparisons across .NET, Java, Go, Rust, and Python.

## Project Overview


pengdows.crud 2.0 is a SQL-first, strongly-typed, testable data access layer for .NET 8 and .NET 10 (the shipped libraries, the test projects and `testbed` target `net8.0;net10.0`; the analyzers (`tools/pengdows.crud.analyzers`, `tools/pengdows.crud.analyzers.codefixes`) target `netstandard2.0`; `testbed.DriverVersionMatrix*` and `tools/interface-api-check` target `net8.0` only and `benchmarks/DuckDbEfCoreBenchmarks` `net10.0` only). The project consists of multiple components:

- `pengdows.crud` - Core library with TableGateway, DatabaseContext, and SQL dialects
- `pengdows.crud.abstractions` - Primary consumer-facing interfaces and enums; the core package also exposes deliberate public entry points and implementations.
- `pengdows.crud.fakeDb` - A complete .NET DbProvider for mocking low-level calls
- `pengdows.crud.Tests` - Comprehensive unit test suite
- `pengdows.crud.IntegrationTests` - Database-specific integration tests
- `testbed` - Integration testing with real databases via Testcontainers
- `benchmarks/CrudBenchmarks/` - BenchmarkDotNet suite for performance validation
- `tools/` - Utilities (interface-api-check, verify-novendor, pengdows.crud.analyzers, run-tests-in-container.sh)

## Breaking Changes from 1.0

- `EntityHelper<TEntity, TRowID>` renamed to `TableGateway<TEntity, TRowID>`
- Interface-first design mandate: all public APIs exposed through `pengdows.crud.abstractions`
- Several key interfaces refactored (see abstractions project)
- API baseline enforcement via `tools/interface-api-check`
- Separated integration tests into dedicated project
- All hot-path execution methods return `ValueTask` (not `Task`)

## Core Architecture

The library follows an interface-first, layered architecture:

### Main Entry Points
- **DatabaseContext** (`IDatabaseContext`): Primary connection management class wrapping ADO.NET DbProviderFactory
- **TableGateway<TEntity, TRowID>** (`ITableGateway<TEntity, TRowID>`): Generic CRUD operations for entities with strongly-typed row IDs
- **SqlContainer** (`ISqlContainer`): SQL query builder with parameterization support

### Three-Tier API (TableGateway)

**Tier 1 — Build methods** (SQL generation only, no execution):
Return `ISqlContainer`; nothing sent to the database. You inspect, modify, or execute the container yourself.

```csharp
ISqlContainer BuildCreate(entity);
ISqlContainer BuildBaseRetrieve("alias");   // SELECT with no WHERE — starting point for custom queries
ISqlContainer BuildRetrieve(ids, "alias");  // SELECT ... WHERE id IN (...)
ISqlContainer BuildRetrieve(entities, "a"); // SELECT ... WHERE pk columns match
ISqlContainer BuildDelete(id);
ISqlContainer BuildUpsert(entity);
ISqlContainer sc = await BuildUpdateAsync(entity);  // Build methods that need DB I/O are async
```

**Tier 2 — Load methods** (execute a pre-built container, map results):
```csharp
TEntity? result                  = await LoadSingleAsync(container);
List<TEntity> list               = await LoadListAsync(container);
IAsyncEnumerable<TEntity> stream = LoadStreamAsync(container);  // Memory-efficient streaming
```

**Tier 3 — Convenience methods** (Build + Execute in one call):
```csharp
bool created = await CreateAsync(entity);
int affected = await UpdateAsync(entity);
int affected = await DeleteAsync(id);
int affected = await UpsertAsync(entity);
TEntity? e   = await RetrieveOneAsync(id);           // By [Id]
TEntity? e   = await RetrieveOneAsync(entityLookup); // By [PrimaryKey]
List<TEntity> list = await RetrieveAsync(ids);
IAsyncEnumerable<TEntity> stream = RetrieveStreamAsync(ids);
```

### Three-Tier API (PrimaryKeyTableGateway)

`PrimaryKeyTableGateway<TEntity>` (`IPrimaryKeyTableGateway<TEntity>`) is for entities identified **solely by `[PrimaryKey]` columns** with **no surrogate `[Id]` column**. Use it for junction tables, legacy schemas, and DBA-owned tables with natural keys.

**Throws `InvalidOperationException` at construction** if the entity has no `[PrimaryKey]` columns.

**Tier 1 — Build methods:**
```csharp
ISqlContainer BuildCreate(entity);
ISqlContainer BuildBaseRetrieve("alias");           // SELECT with no WHERE
ISqlContainer BuildRetrieve(entityList, "alias");   // SELECT ... WHERE pk columns match
ISqlContainer BuildUpsert(entity);
ISqlContainer sc = await BuildUpdateAsync(entity);  // Build methods that need DB I/O are async
IReadOnlyList<ISqlContainer> BuildBatchCreate(entities);
IReadOnlyList<ISqlContainer> BuildBatchUpdate(entities);
IReadOnlyList<ISqlContainer> BuildBatchUpsert(entities);
IReadOnlyList<ISqlContainer> BuildBatchDelete(entities);
```

**Tier 2 — Load methods** (same as TableGateway):
```csharp
TEntity? result                  = await LoadSingleAsync(container);
List<TEntity> list               = await LoadListAsync(container);
IAsyncEnumerable<TEntity> stream = LoadStreamAsync(container);
```

**Tier 3 — Convenience methods:**
```csharp
bool created  = await CreateAsync(entity);
TEntity? e    = await RetrieveOneAsync(entityLookup); // By [PrimaryKey] only
int affected  = await UpdateAsync(entity);
int affected  = await DeleteAsync(entityCollection);  // No DeleteAsync(id) — batch only
int affected  = await UpsertAsync(entity);
// Batch shortcuts (also accept IReadOnlyList<TEntity>):
int affected  = await BatchCreateAsync(entities);
int affected  = await BatchUpdateAsync(entities);
int affected  = await BatchUpsertAsync(entities);
int affected  = await BatchDeleteAsync(entityCollection);
```

**Key differences from `TableGateway<TEntity, TRowID>`:**
- No `TRowID` type parameter — all WHERE clauses use `[PrimaryKey]` columns
- No `DeleteAsync(id)` / `BuildDelete(id)` — only entity-collection delete
- No `RetrieveAsync(ids)` / `RetrieveStreamAsync(ids)` — retrieve by entity list
- `loadOriginal` overload exists for API symmetry but is always ignored

**Example — junction table with composite natural key:**
```csharp
[Table("order_items")]
public class OrderItem
{
    [PrimaryKey(1)]
    [Column("order_id")] public int OrderId { get; set; }

    [PrimaryKey(2)]
    [Column("product_id")] public int ProductId { get; set; }

    [Column("quantity")] public int Quantity { get; set; }
    [Column("unit_price")] public decimal UnitPrice { get; set; }
}

var gateway = new PrimaryKeyTableGateway<OrderItem>(context);
await gateway.CreateAsync(new OrderItem { OrderId = 1, ProductId = 42, Quantity = 3, UnitPrice = 9.99m });
var item = await gateway.RetrieveOneAsync(new OrderItem { OrderId = 1, ProductId = 42 });
await gateway.BatchDeleteAsync(new[] { item });
```

### Key Patterns
- Program to interfaces; concrete types satisfy contracts in `pengdows.crud.abstractions`
- Entities use attributes for table/column mapping (`[Table]`, `[Column]`, `[Id]`, `[PrimaryKey]`)
- Audit fields via `[CreatedBy]`/`[CreatedOn]`, `[LastUpdatedBy]`/`[LastUpdatedOn]` attributes
- SQL dialect abstraction covers every `SupportedDatabase` value (SQL Server, PostgreSQL, MySQL, MariaDB, Oracle, SQLite, DuckDB, Firebird, CockroachDB, YugabyteDB, TiDB, Snowflake, Aurora MySQL, Aurora PostgreSQL, SingleStore, Db2, FlatFile, SybaseASE, Spanner, Informix, SapHana, InterBase, Access); PostgreSQL-compatible forks such as TimescaleDB use `PostgreSql` — see `docs/supported-databases.md`
- Connection strategies: Standard, PreventDatabaseUnload, SingleWriter, SingleConnection
- Multi-tenancy via context-per-tenant (not query filtering)

## Development Commands

**Test vocabulary (exact meanings):** "all tests" = all unit tests AND all integration tests. "Unit tests" = every unit test and NO integration tests (`pengdows.crud.Tests` only; no Docker, no real database, no environment variables). "Integration tests" = every integration test and NO unit tests (`run-integration-tests.sh`, one database per process). A request to run unit tests never builds or runs `pengdows.crud.IntegrationTests`, and an integration failure is never reported as a caveat on a unit run. The solution-level `dotnet test` includes the integration project, so do not use it for a unit run.

**IMPORTANT**: All unit tests must pass and all integration tests (testbed) must pass. No tests may be skipped. CI enforces minimum **83% coverage**; target **95%** for new work.

### Build and Test
```bash
# Build entire solution
dotnet build pengdows.crud.sln -c Release

# Run all unit tests (no integration tests)
dotnet test pengdows.crud.Tests/pengdows.crud.Tests.csproj -c Release --results-directory TestResults --logger trx

# Run a specific unit test by name
dotnet test pengdows.crud.Tests/pengdows.crud.Tests.csproj --filter "FullyQualifiedName~TestMethodName"

# Run tests for a specific unit-test class
dotnet test pengdows.crud.Tests/pengdows.crud.Tests.csproj --filter "FullyQualifiedName~TableGatewayCoreBehaviorTests"

# Test with coverage (CI-like)
dotnet test pengdows.crud.Tests/pengdows.crud.Tests.csproj -c Release \
  --collect:"XPlat Code Coverage" --results-directory TestResults --settings coverage.runsettings

# fakeDb against the ADO.NET conformance suite (no Docker; CI runs it with the solution)
dotnet test pengdows.crud.fakeDb.Conformance.Tests -c Release

# Run integration suite (requires Docker)
dotnet run -c Release -f net10.0 --project testbed

# Full integration matrix: pengdows.crud.IntegrationTests, one database per process, both frameworks
# (requires Docker). Opt-ins: INCLUDE_ORACLE, INCLUDE_DB2, INCLUDE_SYBASE, INCLUDE_SPANNER, INCLUDE_FUJITSU (=true),
# INCLUDE_SNOWFLAKE=true (credentials), INCLUDE_SAPHANA=true, INCLUDE_INTERBASE=true,
# INCLUDE_AURORA=true (AWS; see "Aurora variants"). INTEGRATION_ONLY=Sqlite,PostgreSql limits the run,
# INTEGRATION_FRAMEWORKS=net10.0 limits the frameworks, PREFLIGHT_ONLY=1 prints the preflight and exits.
bash run-integration-tests.sh
# Fold the run's results into docs/integration-status.md
python3 tools/record-integration-run.py

# Regenerate API baseline (run after intentional interface changes; the abstractions build
# and CI run the same tool with --verify instead of --generate)
dotnet run --project tools/interface-api-check/InterfaceApiCheck.csproj -c Release -- \
  --generate \
  --baseline pengdows.crud.abstractions/ApiBaseline/interfaces.txt \
  --assembly pengdows.crud.abstractions/bin/Release/net8.0/pengdows.crud.abstractions.dll

# Verify no vendor directories committed
dotnet run -f net10.0 --project tools/verify-novendor
```

### Package Management
```bash
dotnet restore
dotnet pack pengdows.crud/pengdows.crud.csproj -c Release
dotnet pack pengdows.crud.abstractions/pengdows.crud.abstractions.csproj -c Release
dotnet pack pengdows.crud.fakeDb/pengdows.crud.fakeDb.csproj -c Release
```

## Coding Style & Naming Conventions

- Targets `net8.0;net10.0` with the SDK-default language version per target (no `LangVersion` override); `Nullable` and `ImplicitUsings` enabled.
- File-scoped namespaces; keep lowercase namespaces (`pengdows.crud.*`).
- Indentation: 4 spaces; follow existing brace style; prefer expression-bodied members when clearer.
- Minimize public APIs; make types/members `internal` when possible. `WarningsAsErrors=true`.
- Organize by domain folders: `attributes/`, `dialects/`, `connection/`, `threading/`, `exceptions/`.
- Refer to the test mock package as `fakeDb` (lowercase f, uppercase D) in paths/docs.

## API Visibility Principles

- Program to interfaces whenever possible; concrete types exist only to satisfy the interface contracts.
- Consumers should depend on abstractions in `pengdows.crud.abstractions`.
- `ITableGateway`, `IDatabaseContext`, `ISqlContainer`, `ISqlDialect` etc. are the official surface area.
- `IDatabaseContext` is `[Obsolete]` (a warning, not an error) from 2.0.7 and is renamed to `IExecutionContext` in 3.0. Keep using `IDatabaseContext` in 2.0.x code.
- Hide implementation details as `internal` by default.
- **Expose only what needs exposing.** Public is permanent: adding API later costs a minor version, removing it costs a major one. A new public or protected member needs a consumer that cannot do without it and a recorded reason (REVIEW_POLICY.md §4D).
- **Raw ADO.NET objects (`DbConnection`, `DbCommand`, `DbDataReader`, `DbTransaction`, `DbDataSource`) never appear in public outputs, and no public type inherits one.** Pool governance depends on callers never holding one. The sanctioned form is a governed wrapper that holds the lease and releases it on disposal (today only `ITrackedReader`, an `IDataReader` lease); `PublicSurfaceGuardTests` lists the exceptions.
- fakeDb may grow freely to mock more, but provider-shaped test doubles (parameter classes, provider enums) stay `internal`.
- **Every public or protected member is declared** in the project's `PublicAPI.Shipped.txt` (the 2.0.5 surface) or `PublicAPI.Unshipped.txt` (additions since, each with a reason). An undeclared one fails the build (RS0016); adding a line there is a deliberate, reviewed act.
- Prefer factory/DI creation where possible. Public constructors are allowed for core entry points (`DatabaseContext`, `TableGateway<,>`, tenant helpers) and should remain deliberate/documented.

## CRITICAL: Pseudo Key (Row ID) vs Primary Key (Business Key)

**DO NOT CONFUSE THESE CONCEPTS.**

| Concept | Attribute | Columns | Purpose |
|---------|-----------|---------|---------|
| **Pseudo Key / Row ID** | `[Id]` | Always single | Surrogate identifier for TableGateway operations, FKs, easy lookup |
| **Primary Key / Business Key** | `[PrimaryKey(n)]` | Can be composite | Natural key — why the row exists in business terms |

**Key Rules:**
1. `[Id]` and `[PrimaryKey]` are MUTUALLY EXCLUSIVE on a column — never both on the same property
2. `TableGateway<T,TId>` requires `[Id]` for row-id operations (`UpdateAsync`, `DeleteAsync(TRowID)`, `RetrieveOneAsync(TRowID)`). `CreateAsync` supports `[PrimaryKey]`-only entities.
3. `[Id(false)]` = DB-generated (autoincrement); `[Id]` or `[Id(true)]` = client-provided
4. `[PrimaryKey]` defines business uniqueness, enforced via UNIQUE constraint in DDL
5. Both can coexist on different columns: pseudo key for operations, business key for domain integrity
6. `RetrieveOneAsync(TEntity)` uses `[PrimaryKey]` columns; `DeleteAsync(TRowID)` uses `[Id]`
7. **Choosing the gateway:** entity has `[Id]` → use `TableGateway<TEntity, TRowID>`; entity has only `[PrimaryKey]` (no `[Id]`) → use `PrimaryKeyTableGateway<TEntity>`

```csharp
[Table("order_items")]
public class OrderItem
{
    [Id(false)]           // Pseudo key — DB auto-generates
    [Column("id")] public long Id { get; set; }

    [PrimaryKey(1)]       // Business key part 1
    [Column("order_id")] public int OrderId { get; set; }

    [PrimaryKey(2)]       // Business key part 2
    [Column("product_id")] public int ProductId { get; set; }
}
```

## Id Attribute: Writable vs Non-Writable

| Attribute | Meaning | INSERT behavior |
|-----------|---------|-----------------|
| `[Id]` or `[Id(true)]` | Client provides value | Id column included in INSERT |
| `[Id(false)]` | DB generates value (autoincrement/identity) | Id column omitted from INSERT |

**SQL Server note:** Attempting to insert into an IDENTITY column throws unless `SET IDENTITY_INSERT ON`.

## Version Column (Optimistic Concurrency)

```csharp
[Version]
[Column("version")]
public int Version { get; set; }
```

| Operation | Behavior |
|-----------|----------|
| **Create** | If version is null/0, automatically set to 1 |
| **Update** | Increments version by 1 in SET clause; adds `WHERE version = @currentVersion`; on success writes the new value (`current + 1`) back into the entity |

**Conflict detection:** `UpdateAsync` and `BatchUpdateAsync` (on both `TableGateway` and `PrimaryKeyTableGateway`) automatically throw `ConcurrencyConflictException` when a `[Version]` column is present and the UPDATE affects 0 rows (version mismatch or row deleted by another process). `BatchUpsertAsync` throws when a version-guarded statement (MERGE, `ON CONFLICT ... WHERE`) skips a row; MySQL-family `ON DUPLICATE KEY UPDATE`, Firebird `UPDATE OR INSERT` and Sybase ASE `MERGE` (whose rows affected still counts a guard-skipped row) cannot detect a stale version.

**Write-back:** after a successful `UpdateAsync`/`BatchUpdateAsync` the entity's numeric `[Version]` is set to the incremented value, so the same instance can be updated again (it happens when the UPDATE succeeds, not at commit: after an enclosing rollback, re-read the row before retrying). Opaque `byte[]`/`RowVersion` versions are DB-generated and are not written back; `UpsertAsync` doesn't write back either (rows affected can't tell an insert from an update). **Cost:** a versioned `UpdateAsync`/`BatchUpdateAsync` on `TableGateway` first reads the row by its `[Id]` to compute the changed columns, so it costs one extra SELECT per update, and a row deleted between that read and the UPDATE raises `ConcurrencyConflictException`. An unversioned update sends every updatable column without that read. `PrimaryKeyTableGateway` never pre-reads.

## Upsert Behavior

**`TableGateway<T,TId>`** — determines conflict key as:
1. **Primary choice:** `[PrimaryKey]` columns (if any defined)
2. **Fallback:** `[Id]` column ONLY if writable (`[Id(true)]` or `[Id]`)
3. **Error:** Throws if no `[PrimaryKey]` AND `[Id]` is not writable (`[Id(false)]`)

**`PrimaryKeyTableGateway<T>`** — always uses `[PrimaryKey]` columns as the conflict key. Throws `NotSupportedException` if the entity has no updateable non-key columns (pure junction table with only PK columns), unless the dialect supports pure-key upsert (Firebird).

**SQL generated depends on database:**
- `MERGE` when the dialect's `SupportsMerge` is true and it does not prefer ON CONFLICT (SQL Server, Oracle, DuckDB 1.4+, …). PostgreSQL 15+ has MERGE, but its dialect sets `UpsertPrefersOnConflict`, so it uses `ON CONFLICT` at every version
- otherwise `INSERT ... ON CONFLICT` (PostgreSQL (all versions), YugabyteDB, CockroachDB, Spanner, SQLite, …)
- otherwise `INSERT ... ON DUPLICATE KEY UPDATE` (MySQL/MariaDB/TiDB/SingleStore)
- InterBase and Access have none of the three: `UpsertAsync`/`BuildUpsert` throw `NotSupportedException` (as does the unrecognized-database SQL-92 fallback)

## CRITICAL: Audit Field Behavior

**BOTH CreatedBy/On AND LastUpdatedBy/On are set on CREATE.**

This is intentional design — it allows "last modified" queries without checking if the entity was ever updated.

| Operation | CreatedBy | CreatedOn | LastUpdatedBy | LastUpdatedOn |
|-----------|-----------|-----------|---------------|---------------|
| **Create** | SET | SET | SET | SET |
| **Update** | unchanged | unchanged | SET | SET |

**Requirements:**
- If entity has `[CreatedBy]` or `[LastUpdatedBy]`, you MUST provide `IAuditValueResolver`
- Without resolver + user audit fields = `InvalidOperationException` at runtime
- Time-only audit fields (`[CreatedOn]`, `[LastUpdatedOn]`) work without resolver (uses `DateTime.UtcNow`)
- The audit resolver ALWAYS returns UTC timestamps; DateTime, DateTimeOffset, and TimestampOffset are all supported.
- `AuditCreationPolicy` (set-once property on every gateway, new in 2.0.6; declared with a `set` accessor, not `init`, only so existing implementers and proxies of the 2.0.5 interfaces stay source- and binary-compatible (3.0 makes it `init`); treat it as set-once, at construction; `docs/audit-fields.md`): `PreserveExplicitValues` (default) keeps a non-default `CreatedBy`/`CreatedOn` already on the entity; `Authoritative` always overwrites them with resolver values (stops request-model binding from spoofing audit fields)
- UTC everywhere is a correctness choice: a timestamp's truth is its instant, and UTC keeps it on databases with no time zones (`docs/utc-and-time.md`)

## Multi-Tenancy

pengdows.crud uses **context-per-tenant** (not query filtering):

- Each tenant gets a separate `DatabaseContext` (different connection string/database)
- **No "WHERE tenant_id = X" injection** — tenants are physically separated
- Each tenant can use a different database type (SQL Server, PostgreSQL, MySQL, etc.)
- Use `ITenantContextRegistry` as a singleton to manage per-tenant `DatabaseContext` instances
- `TenantContextRegistry` exposes `ContextCreated` and `ContextRemoved` events (`Action<IDatabaseContext>`) — fired when a context is created or disposed/invalidated

```csharp
// Pass tenant context to CRUD methods to route to tenant's database
var tenantCtx = registry.GetContext(tenantId);
var order = await gateway.RetrieveOneAsync(orderId, tenantCtx);
await gateway.CreateAsync(newOrder, tenantCtx);
```

## ExecutionType (Read vs Write)

`ExecutionType` declares intent so the context can provide the appropriate connection:

| Type | Intent | Connection behavior |
|------|--------|---------------------|
| `ExecutionType.Read` | Read-only operation | May get ephemeral or shared connection |
| `ExecutionType.Write` | Modifying operation | Gets write-capable connection |

In `SingleWriter` mode, this determines whether you acquire a governor-gated ephemeral write connection or an ungated ephemeral read connection.

## TypeMapRegistry

**Explicit registration is NOT required.** `GetTableInfo<T>()` uses `GetOrAdd` — auto-builds on first access.

```csharp
// These are all equivalent:
typeMap.Register<MyEntity>();           // Explicit pre-registration
typeMap.GetTableInfo<MyEntity>();       // Auto-registers on first call
new TableGateway<MyEntity, long>(ctx);  // Also triggers auto-registration
```

## Enum Storage

Enum storage format is determined by `DbType` in the `[Column]` attribute:

| DbType | Storage |
|--------|---------|
| `DbType.String` | Stored as enum name (string) |
| Numeric (`Int32`, etc.) | Stored as underlying numeric value |

**Throws** if DbType is neither string nor numeric.

## RetrieveOneAsync(TEntity) Requirements

`RetrieveOneAsync(TEntity)` uses `[PrimaryKey]` columns to find the row.

**If no `[PrimaryKey]` defined:** Throws `InvalidOperationException` `"No primary keys found for type {TypeName}"`

Use `RetrieveOneAsync(TRowID id)` for lookup by pseudo key instead.

## API Reference and Patterns

**IMPORTANT:** All interfaces in `pengdows.crud.abstractions` include comprehensive XML documentation. Refer to the XML comments for complete API documentation and implementation guidance.

### ISqlContainer Key Methods

**Query Execution (all return ValueTask):**
- `ExecuteNonQueryAsync(CommandType commandType = CommandType.Text)` - Execute INSERT/UPDATE/DELETE, returns row count
- `ExecuteScalarRequiredAsync<T>(CommandType commandType = CommandType.Text)` - Execute and return required single value
- `ExecuteScalarOrNullAsync<T>(CommandType commandType = CommandType.Text)` - Execute and return nullable single value
- `TryExecuteScalarAsync<T>(CommandType commandType = CommandType.Text)` - Execute and return scalar result metadata
- `ExecuteReaderAsync(CommandType commandType = CommandType.Text)` - Execute and return ITrackedReader

**Parameter Management:**
- `AddParameterWithValue<T>(DbType type, T value)` - Add parameter, returns DbParameter
- `AddParameterWithValue<T>(string? name, DbType type, T value)` - Add named parameter
- `CreateDbParameter<T>(string? name, DbType type, T value)` - Create parameter without adding
- `AddParameter(DbParameter parameter)` - Add pre-constructed parameter

**Query Building:**
- `Query` property - `ISqlQueryBuilder` (fluent `Append`/`AppendLine`/`AppendFormat`/`Replace`/`Clear`) for building SQL
- `HasWhereAppended` - Indicates if WHERE clause already exists
- `WrapObjectName(string name)` - Quote identifiers safely (handles schema and alias prefixes)
- `MakeParameterName(DbParameter dbParameter)` - Format parameter name per dialect
- `Clone()` / `Clone(IDatabaseContext)` - Reuse SQL structure with different params or context

**Parameter Naming Convention:**

| Prefix | Used in | Build method(s) |
|--------|---------|-----------------|
| `i{n}` | INSERT values | `BuildCreate`, `BuildUpsert`, batch |
| `s{n}` | UPDATE SET clause | `BuildUpdateAsync`, batch |
| `w{n}` | WHERE (retrieve IN/ANY) | `BuildRetrieve` |
| `k{n}` | WHERE id/key | `BuildDelete`, `BuildUpdateAsync` WHERE id, entity lookup |
| `v{n}` | Optimistic lock version | `BuildUpdateAsync` (only if `[Version]` column exists) |
| `j{n}` | JOIN conditions | Custom SQL |
| `b{n}` | Batch row values | `BuildBatchCreate/Update/Upsert` |

Critical distinctions for `SetParameterValue()` reuse:
- `BuildRetrieve` id slot → `"w0"` with **scalar** value (not array); PostgreSQL ANY takes array
- `BuildDelete` id slot → `"k0"`
- `BuildUpdateAsync`: SET params are `s0`…`sN`; WHERE id is `k0` (key counter, independent of set counter)
- Always pass base name without database prefix: `"w0"` not `"@w0"`
- One value used more than once in custom SQL: write `{P}name` at each use and add the parameter once. `MakeParameterName()` yields a bare `?` on positional providers (Informix/Access/HANA) and Oracle rejects a repeated `:name`, so a second `MakeParameterName()` call isn't portable

See `docs/parameter-naming-convention.md` for full per-operation detail.

### DatabaseContext Key Methods

**Transaction Management:**
- `BeginTransaction(IsolationLevel? isolationLevel = null, ExecutionType executionType = ExecutionType.Write)` - Start transaction with native isolation level; an unsupported level is raised to the weakest supported stronger level, never lowered (throws `InvalidOperationException` if none exists)
- `BeginTransaction(IsolationProfile isolationProfile, ExecutionType executionType = ExecutionType.Write)` - Start transaction with portable isolation profile; throws `TransactionModeNotSupportedException` if the database can't meet the profile's guarantee
- `BeginTransactionAsync(...)` - Same overloads plus `CancellationToken`, returning `ValueTask<ITransactionContext>`

**SQL Container Creation:**
- `CreateSqlContainer(string? query = null)` - Create new SQL builder

**Key Properties on IDatabaseContext:**
- `Dialect` - The `ISqlDialect` in use for this context
- `ModeLockTimeout` - Timeout for mode/transaction completion locks; `null` = wait indefinitely
- `ReaderPlanCacheSize` - Plan cache size for reader connections
- `ConnectionMode` - Which DbMode this connection uses
- `Product` - Detected database product (PostgreSQL, Oracle, etc.)
- `NumberOfOpenConnections` / `PeakOpenConnections` - Connection pool observability

### Transaction Context (ITransactionContext)

- `WasCommitted` / `WasRolledBack` / `IsCompleted` - Transaction state
- `IsolationLevel` - Current isolation level
- `Commit()` / `Rollback()` - Transaction control; throw `TransactionException` on failure
- `SavepointAsync(string name)` / `RollbackToSavepointAsync(string name)` / `ReleaseSavepointAsync(string name)` - Savepoints; all three throw `NotSupportedException` when the dialect's `SavepointCapabilities` lacks the corresponding flag (`Create`/`Rollback`/`Release`) rather than silently no-op-ing
- **After a commit or rollback failure**: `IsCompleted` is `true` (the connection has been released). `Dispose` will not attempt a second rollback.

## Connection Management and DbMode

**Philosophy:** Open connections late, close them early. Respect database-specific quirks.

| Mode | Value | Use Case |
|------|-------|----------|
| `Standard` | 0 | **Production default** on client-server databases (what `Best` resolves to there, except Firebird and Db2 LUW) — pool per operation |
| `PreventDatabaseUnload` | 1 | Databases that unload when idle (SQL Server LocalDB, Firebird, Db2 LUW): one sentinel connection keeps the database loaded |
| `SingleWriter` | 2 | File-based SQLite/DuckDB/Access/pengdows.flatfile — serializes writes via turnstile governor |
| `SingleConnection` | 4 | In-memory `:memory:` databases |
| `Best` | 15 | Auto-select optimal mode based on provider and connection string |

- **SingleWriter**: The turnstile governor serializes write *tasks* (not connections) preventing database locking errors. Note: readers already queued before a writer grabs the turnstile are not displaced.
- **Best**: Automatically selects the safest and most performant `DbMode` based on the provider and connection string.
- **`PreventDatabaseUnload`** is the current name for the mode that keeps one unused sentinel connection open to prevent an embedded/local database from unloading between operations. The old name `KeepAlive` is retained only as an `[Obsolete]` compatibility alias (identical underlying value `1`) — new code should use `PreventDatabaseUnload`.

## Transactions

Transactions are **operation-scoped** — create inside methods, never store as fields.

```csharp
using var txn = Context.BeginTransaction();
try
{
    var order = await RetrieveOneAsync(orderId, txn);
    order.Status = OrderStatus.Cancelled;
    await UpdateAsync(order, txn);
    txn.Commit();
}
catch
{
    if (!txn.IsCompleted) // a failed Commit() has already completed the transaction
    {
        txn.Rollback();
    }
    throw;
}

// Portable isolation profile (throws TransactionModeNotSupportedException where the
// database can't honor it — e.g. StrictConsistency on TiDB/Snowflake/SingleStore)
using var txn = Context.BeginTransaction(IsolationProfile.SafeNonBlockingReads);

// Savepoints
await txn.SavepointAsync("checkpoint1");
await txn.RollbackToSavepointAsync("checkpoint1");
```

**CRITICAL: Do NOT use `TransactionScope`**

`TransactionScope` is incompatible with pengdows.crud's connection management. The "open late, close early" philosophy means each operation opens/closes its own connection, which causes:
1. **Distributed transaction promotion** — Second connection within `TransactionScope` promotes to MSDTC
2. **Performance overhead** — MSDTC has significant overhead; may not work in cloud environments
3. **Broken semantics** — Connections closing between operations lose transactional guarantees

Always use `Context.BeginTransaction()` which pins the connection for the transaction's lifetime.

**Isolation fails up, never down.** An explicit `IsolationLevel` is used as-is if supported, otherwise the weakest supported level at least as strong (ReadUncommitted < ReadCommitted < RepeatableRead < Serializable; Snapshot is above ReadCommitted and satisfied only by Snapshot/Serializable; RepeatableRead only by Serializable) — e.g. `ReadCommitted` on CockroachDB/DuckDB runs as `Serializable`; if nothing at or above exists (e.g. `Serializable` on TiDB/Snowflake/SingleStore) it throws `InvalidOperationException`. An `IsolationProfile` throws `TransactionModeNotSupportedException` rather than run below its guarantee (`StrictConsistency` on Oracle/TiDB/Snowflake/SingleStore/Access/FlatFile; `SafeNonBlockingReads` on SQL Server with neither snapshot isolation nor READ_COMMITTED_SNAPSHOT). A `BeginTransaction` with neither a level nor a profile asked for nothing, so it never throws and never logs. A concrete level is always resolved (no unset level is sent to the provider): a read uses the `SafeNonBlockingReads` mapping when the engine honors it, otherwise a read or a write takes ReadCommitted, else Serializable, else the first level the product supports. See `docs/transactions.md`.

## Exception Hierarchy

All database and framework errors surface as typed `DatabaseException` subclasses:

```
DatabaseException (abstract)                — namespace pengdows.crud.exceptions
    Properties: Database, SqlState, ErrorCode, ConstraintName, IsTransient
    InnerException: raw provider exception, always preserved
├── DatabaseOperationException              — runtime database failures
│   ├── ConstraintViolationException (abstract)
│   │   ├── UniqueConstraintViolationException
│   │   ├── ForeignKeyViolationException
│   │   ├── NotNullViolationException
│   │   └── CheckConstraintViolationException
│   ├── TransientWriteConflictException     (IsTransient = true)
│   │   ├── DeadlockException
│   │   └── SerializationConflictException
│   ├── AmbiguousResultException            — commit outcome unknown (e.g. CockroachDB 40003; IsTransient = false)
│   ├── ConcurrencyConflictException        — auto-thrown by UpdateAsync on [Version] mismatch
│   ├── CommandTimeoutException             — command timed out (IsTransient = true)
│   ├── ConnectionException                 — connection-level failure
│   │   ├── ConnectionFailedException       — DatabaseContext construction could not connect (Phase/Role)
│   │   ├── FileLockContentionException     — embedded-file lock contention (IsTransient = false)
│   │   └── TooManyConnectionsException     — server reached but at its connection limit (IsTransient = true)
│   ├── ReadOnlyViolationException          — write refused: read-only connection, transaction or database (docs/read-only-enforcement.md)
│   └── TransactionException               — begin/commit/rollback failure
├── SqlGenerationException                  — entity metadata programmer error
└── DataMappingException                    — strict-mode coercion failure
```

**Throw sites:**
- `SqlGenerationException` — thrown by `TypeMapRegistry` for entity metadata errors: missing `[Table]`, empty column name, enum `DbType` not string/numeric, duplicate column names, no `[Id]`/`[PrimaryKey]`, `[PrimaryKey]` order errors, invalid `[Version]` or audit field types. Uses `SupportedDatabase.Unknown`. Fires at registration/gateway construction, never during query execution.
- `DataMappingException` — thrown by `DataReaderMapper` in strict mode when column→property coercion fails, and by gateway hydration (`LoadSingleAsync`, `LoadListAsync`, `LoadStreamAsync`) whenever a stored value can't be converted to its property (e.g. a NUMERIC above `decimal.MaxValue`), naming the column where the provider allows — never a truncated or default value (TYPE-008). Uses `SupportedDatabase.Unknown`.
- `ConnectionException` — thrown by provider translators for connection-level failures (SQL Server error codes 10053/10054/10060/233/10061 and pre-login handshake failures, Postgres SQLSTATE 08xx, MySQL codes 1042/1043/1044, SQLite codes 14/26, Oracle ORA-50201, SAP HANA -10709, InterBase 335544721, Sybase ASE's driver-level "Pool timed out trying to reserve a connection").
- `TooManyConnectionsException` (a `ConnectionException`, `IsTransient = true`) — the server was reached but reported it is at its connection limit: PostgreSQL-family SQLSTATE 53300, MySQL-family 1040/1203/1226 (`max_user_connections`), Oracle ORA-02391/00018/00020 (and ORA-50201 wrapping the listener's ORA-12516/12519/12520), Db2 SQLSTATE 57030, Informix -25571, InterBase 335544744. SQL Server, SAP HANA and Sybase ASE only drop the socket at their limit, which can't be told apart from other dropped logins, so they stay a plain `ConnectionException`.
- `TransactionException` — thrown by `TransactionContext` when begin/commit/rollback fails. After failure, `IsCompleted = true` (connection already released); `Dispose` will not attempt a second rollback.

`OperationCanceledException` is **never** wrapped — cancellation propagates as-is.

`TransactionModeNotSupportedException` (namespace `pengdows.crud.exceptions`) derives from `NotSupportedException`, not `DatabaseException` — thrown by `BeginTransaction(IsolationProfile, ...)` when the profile's guarantee can't be met.

**Audit field validation** still throws `InvalidOperationException` (not `SqlGenerationException`) — this is a configuration/runtime guard, not an entity metadata error.

### ISqlDialect.AnalyzeException — provider-agnostic exception analysis

`ISqlDialect.AnalyzeException(Exception)` returns a `DbExceptionInfo` record with provider-neutral fields for control flow:

```csharp
var info = context.Dialect.AnalyzeException(ex);
if (info.IsRetryable) { /* retry */ }
if (info.ConstraintKind == DbConstraintKind.ForeignKey) { /* 409 response */ }
```

`DbExceptionInfo` fields:

| Field | Type | Description |
|-------|------|-------------|
| `Category` | `DbErrorCategory` | High-level category (ConstraintViolation, Deadlock, Timeout, AmbiguousResult, …) |
| `ConstraintKind` | `DbConstraintKind` | Specific constraint: None, Unique, ForeignKey, NotNull, Check, Unknown |
| `IsTransient` | `bool` | True for deadlock, serialization failure, timeout (not for AmbiguousResult) |
| `IsRetryable` | `bool` | True when the caller should generally retry |
| `ProviderErrorCode` | `int?` | Provider-specific numeric error code when available |
| `SqlState` | `string?` | SQLSTATE code when available |

`ISqlDialect` also exposes targeted boolean helpers: `IsUniqueViolation`, `IsForeignKeyViolation`, `IsNotNullViolation`, `IsCheckConstraintViolation` — all accept `DbException`. `IsUniqueViolation` has no default in the interface and every dialect must implement it; the other three default to `false` in the interface (overridden per dialect).

## DI Lifetime Rules

| Component | Lifetime | Why |
|-----------|----------|-----|
| `DatabaseContext` | **Singleton** | Manages connection pool, metrics, DbMode state |
| `TableGateway<T,TId>` | **Singleton** | Stateless, caches compiled accessors |
| `IAuditValueResolver` | **Singleton** | Must be thread-safe/AsyncLocal-based (e.g. `IHttpContextAccessor`) |
| `ITenantContextRegistry` | **Singleton** | Manages per-tenant contexts |

## Extending TableGateway — The Correct Pattern

**Inherit from TableGateway to add custom query methods.** Do not wrap it in a separate service class.

```csharp
public interface IOrderGateway : ITableGateway<Order, long>
{
    Task<List<Order>> GetCustomerOrdersAsync(long customerId, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);
}

public class OrderGateway : TableGateway<Order, long>, IOrderGateway
{
    public OrderGateway(IDatabaseContext context, IAuditValueResolver resolver) : base(context, resolver) { }

    // Accept an optional context and resolve ctx = context ?? Context so the method works inside
    // transactions and per-tenant contexts (enforced by analyzer rule PGC025, severity Error).
    public async Task<List<Order>> GetCustomerOrdersAsync(long customerId, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default)
    {
        var ctx = context ?? Context;
        await using var sc = BuildBaseRetrieve("o", ctx);
        sc.Query.Append(" WHERE ");
        sc.Query.Append(sc.WrapObjectName("o." + ColumnName(nameof(Order.CustomerId))));
        sc.Query.Append(" = ");
        var p = sc.AddParameterWithValue("cid", DbType.Int64, customerId);
        sc.Query.Append(sc.MakeParameterName(p));
        return await LoadListAsync(sc, cancellationToken);
    }
}
```

## Extending PrimaryKeyTableGateway — The Correct Pattern

Same inheritance pattern as `TableGateway` — inherit to add custom query methods.

```csharp
public interface IOrderItemGateway : IPrimaryKeyTableGateway<OrderItem>
{
    Task<List<OrderItem>> GetByOrderAsync(int orderId, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default);
}

public class OrderItemGateway : PrimaryKeyTableGateway<OrderItem>, IOrderItemGateway
{
    public OrderItemGateway(IDatabaseContext context) : base(context) { }

    public async Task<List<OrderItem>> GetByOrderAsync(int orderId, IDatabaseContext? context = null,
        CancellationToken cancellationToken = default)
    {
        var ctx = context ?? Context; // PGC025
        await using var sc = BuildBaseRetrieve("oi", ctx);
        sc.Query.Append(" WHERE ");
        sc.Query.Append(sc.WrapObjectName("oi." + ColumnName(nameof(OrderItem.OrderId))));
        sc.Query.Append(" = ");
        var p = sc.AddParameterWithValue("oid", DbType.Int32, orderId);
        sc.Query.Append(sc.MakeParameterName(p));
        return await LoadListAsync(sc, cancellationToken);
    }
}
```

## Common Test Patterns

**Creating Test Context with FakeDb:**
```csharp
var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
var context = new DatabaseContext("Data Source=test;EmulatedProduct=Sqlite", factory);
var helper = new TableGateway<TestEntity, long>(context);
```

**Testing SQL Execution:**
```csharp
using var container = context.CreateSqlContainer("SELECT 1");
var result = await container.ExecuteScalarRequiredAsync<int>();
```

**Testing CRUD Operations:**
```csharp
var helper = new TableGateway<TestEntity, int>(context);
var entity = new TestEntity { Name = "Test" };
var createContainer = helper.BuildCreate(entity);
await createContainer.ExecuteNonQueryAsync();

var updateContainer = await helper.BuildUpdateAsync(entity);
var rowsAffected = await updateContainer.ExecuteNonQueryAsync();

var rowsDeleted = await helper.DeleteAsync(entity.Id);
var entities = await helper.RetrieveAsync(new[] { 1, 2, 3 });

// Custom SQL
var sc = helper.BuildBaseRetrieve("a");
sc.Query.Append(" WHERE a.Name = ");
sc.Query.Append(sc.MakeParameterName("name"));
sc.AddParameterWithValue("name", DbType.String, "Test");
var results = await helper.LoadListAsync(sc);
```

## CRITICAL: Test-Driven Development (TDD) — MANDATORY

**ALL CODE MUST BE WRITTEN USING TDD. THIS IS NON-NEGOTIABLE.**

### TDD Workflow (Follow This Exactly)
1. **WRITE THE TEST FIRST** — Before ANY implementation code
2. **RUN THE TEST** — Verify it fails (red)
3. **WRITE MINIMAL IMPLEMENTATION** — Just enough to make the test pass (green)
4. **REFACTOR** — Improve code while keeping tests green
5. **REPEAT** — For every feature, bug fix, or change

### TDD Rules
- **NEVER** write implementation code before tests
- **NEVER** skip writing tests for "simple" changes
- **NEVER** commit code without corresponding tests

### Testing Infrastructure
- Framework: xUnit; mocks: Moq for anything that is not ADO.NET provider behaviour. **Never mock ADO.NET provider behaviour**: connections, commands, readers, transactions, parameters, factories, data sources and their failures are `pengdows.crud.fakeDb`'s job (it should produce anything a real provider can, and every failure), and anything it cannot do is added to fakeDb, with its own tests. `NoMockedProviderTypesTests` fails the build when a mocking framework or `DispatchProxy` creates one of those types. Name files `*Tests.cs` and mirror source namespaces.
- Prefer `pengdows.crud.fakeDb` for unit tests; avoid real DBs. Use `testbed/` for integration via Testcontainers.
- Coverage artifacts live in `TestResults/`; CI publishes Cobertura from `TestResults/**/coverage*.cobertura.xml`.
- The entire unit-test suite currently finishes in under 30 seconds; if a run approaches three minutes, terminate it and investigate for locking/hanging issues.
- CI enforces minimum **83% coverage**; target **95%** for new work.
- Expand `fakeDb` when tests need behaviors it lacks — don't bypass its limitations.

## Adding a New Database

**Every new database added to `SupportedDatabase` requires a complete integration test suite.** No exceptions.

### Checklist

1. **Enum value** — add to `pengdows.crud.abstractions/enums/SupportedDatabase.cs`
2. **Dialect** — create `pengdows.crud/dialects/<Name>Dialect.cs`, register it with one row in `SqlDialectFactory.cs`'s `Registrations` table (its dialect constructor and its static `Create<Name>Traits()`)
3. **Test container** — create `testbed/<Name>/<Name>TestContainer.cs` (start, get context, dispose)
4. **Test provider** — create `testbed/<Name>/<Name>TestProvider.cs` and override `CreateTable()`. The testbed's base `RunTest()` only does what needs the live container: table creation, the scalar-UDF check, and the `DbMode`/`PreventDatabaseUnload` idle-unload probe, plus a `RunAdditionalTestsAsync()` hook for a check that needs the container itself rather than a connection string. Everything else — CRUD round trips, parameter binding, transactions/isolation, stored procedures, upsert/error-mapping/quoting probes, pool isolation, kill-connection rollback — belongs in `pengdows.crud.IntegrationTests` (`Core/`, `ErrorHandling/`, `DatabaseSpecific/`) as `[SkippableFact]`s on `DatabaseTestBase`, which run against every enabled database. A new database usually needs a case in `IntegrationTests/Infrastructure/TestTableCreator.cs`/`TypeHydrationTableCreator.cs` and in `StoredProcedureTests.StoredProc_WrapForStoredProc_InvokesARealProcedureOnEveryProcCapableDatabase` (which fails for a proc-capable database with no case)
5. **Always-on registration** — register it in `ParallelTestOrchestrator.GetTestConfigurations()` with `AddDocker` (plus its image list in `TestbedImageMatrix`, newest first: the container's default image is `TestbedImageMatrix.Latest(...)`, the first entry, and the all-types integration matrix runs only on it; the older entries feed the testbed's per-version checks) or `AddLocal` for a single pinned/local image — not in an opt-in block
6. **Unit tests** — add dialect-level unit tests in `pengdows.crud.Tests/dialects/`

### Easy-to-miss spots (found the hard way with Db2 — check these every time)

These are places outside the dialect file itself that switch or pattern-match on `SupportedDatabase` explicitly. A new database silently falls through to a `default`/catch-all branch here instead of erroring, so nothing fails loudly — only manual review catches it.

7. **Isolation mapping lives on the dialect** — override `GetSupportedIsolationLevels` and `GetIsolationProfileMapping` (and `IsDegradedForProfile` if a mapped level falls short of a profile, as SQL Server's ReadCommitted does for SafeNonBlockingReads) in the new dialect. Without them the database silently gets `SqlDialect`'s generic fallback, which is wrong for any database with non-standard isolation semantics. `IsolationResolverCharacterizationTests` pins every database's mapping; extend its pinned file (`PIN_ISOLATION=1`) when adding one.
8. **`IsClientServerDatabase`** (internal dialect plumbing on `IInternalSqlDialect`, not part of the public `ISqlDialect`; `SqlDialect` default `true`) — override to `false` in the new dialect if it's embedded/in-process (as SQLite, DuckDB, Access, FlatFile do). `DatabaseContext.Initialization.cs` reads it to decide whether to warn about `SingleConnection`/`SingleWriter` misconfiguration.
9. **`CoerceConnectionMode(...)`** (also internal, on `IInternalSqlDialect`) — `DatabaseContext.Initialization.cs`'s `CoerceMode()` delegates all mode policy to the dialect. A client/server database needs nothing (the base implementation is correct); an embedded engine or one with real mode restrictions must override it (see `SqliteDialect`/`DuckDbDialect` via `CoerceEmbeddedSingleWriterMode`, and `SqlServerDialect` for LocalDB).
10. **`pengdows.crud/dialects/SqlDialect.cs` → `GetNaturalKeyLookupQuery()` and any other pagination/"first row only" fallback** — check whether the new database's syntax actually matches the generic `LIMIT 1` fallback. It doesn't for Oracle (`ROWNUM = 1`), and it doesn't for Db2 (`FETCH FIRST 1 ROWS ONLY`). Grep `SqlDialect.cs` for `DatabaseType ==`/`DatabaseType !=` checks and verify each one explicitly for the new database rather than assuming the catch-all branch is correct.
11. **Exception classification lives on the dialect** — override `IsUniqueViolation`/`IsForeignKeyViolation`/`IsNotNullViolation`/`IsCheckConstraintViolation` for constraint kinds and the protected `TryClassifyProviderException` for Deadlock/SerializationFailure/Timeout/ReadOnlyViolation/AmbiguousResult. `IDbExceptionTranslator.Translate(ISqlDialect, ...)` delegates to both (via `DbExceptionTranslationSupport.TryCreateFromCategory`), so the thrown type and `AnalyzeException` agree by construction; a translator adds only non-category cases such as connection failures. Exception: Sybase's `AseException` isn't a `DbException`, so `SybaseExceptionTranslator` classifies on its own. Declare the translator in the dialect's `Create<Name>Traits()` (`DatabaseTraits`); `DbExceptionTranslatorRegistry` reads it from there. The same traits carry the database's `AdvancedTypeRegistry` mappings, read coercions and value-converter wire formats — nothing outside `dialects/` names a `SupportedDatabase` value (REV-039, guarded by `NoDatabaseTypeBranchingTests`).

SAP HANA, InterBase, Access, Db2, Informix, Sybase ASE, Spanner, FlatFile and SingleStore went through this checklist in 2.0.6; their dialect files carry the per-database evidence (isolation sets, pagination, upsert forms).

### Opt-in exceptions (require env var)

Only databases that **cannot run in a standard Docker container / CI runner** may remain opt-in (see `ParallelTestOrchestrator.GetTestConfigurations()`):
- `INCLUDE_SNOWFLAKE=true` — cloud-only, requires credentials
- `INCLUDE_SAPHANA=true` — Docker image needs 16-32GB RAM
- `INCLUDE_INTERBASE=true` — personal, node-locked Developer Edition license
- Access — no Docker image; runs automatically whenever the OS is Windows (no env var)

Containers that have a Docker image but that CI cannot depend on are also opt-in, each under its own variable, read by both the integration fixture and the testbed (`testbed/OptInContainers.cs` records why; `IntegrationTestConfiguration.OptInContainers` and `run-integration-tests.sh` list the same set):
- `INCLUDE_ORACLE=true` — Oracle Free/XE start-up regularly times out on shared CI runners (it failed the 2.0.6 release build)
- `INCLUDE_DB2=true` — `ibmcom/db2` is deprecated on Docker Hub; needs `--privileged` and legacy libxml2/ICU 72 libraries
- `INCLUDE_SYBASE=true` — `nguoianphu/docker-sybase` is a third-party repackage of SAP ASE Developer Edition
- `INCLUDE_SPANNER=true` — Spanner Omni is a beta image
- `INCLUDE_FUJITSU=true` — Fujitsu Enterprise Postgres (an image of the testbed's PostgreSQL matrix) is under a commercial EULA

All other databases must run automatically with no env var gating.

### Aurora variants

`AuroraMySql` and `AuroraPostgreSql` are managed AWS services with no Docker image.
They are detected at runtime via `DatabaseDetectionService` and delegate to the MySQL/PostgreSQL
dialect respectively. They are opt-in in the integration suite: `INCLUDE_AURORA=true` (with a signed-in AWS CLI,
`aws login`) makes `run-integration-tests.sh` create an Aurora PostgreSQL and an Aurora MySQL cluster
(`tools/aurora-it.sh up`), run the suite against them and delete them when the script exits, however it exits.
Set `AURORA_POSTGRES_*` / `AURORA_MYSQL_*` (`HOST`, `USER`, `PASSWORD`, `DATABASE`) to use existing clusters instead;
those are neither created nor deleted. The clusters are billed while they exist (about 30 minutes a run).

## Core Invariants

1. **DatabaseContext is SINGLETON** — one per connection string
2. **TableGateway is SINGLETON** — stateless, caches compiled accessors
3. **Extend TableGateway** — put custom query methods in inherited class, not wrapper service
4. **IAuditValueResolver is SINGLETON** — must be thread-safe/AsyncLocal-based to avoid captive dependencies in singleton gateways
5. **TenantContextRegistry is SINGLETON** — manages per-tenant contexts
6. **Transactions are operation-scoped** — create inside methods, never store as fields
7. **ITrackedReader is a lease** — pins connection until disposed, dispose promptly
8. **DbMode.Best auto-selects** — isolated SQLite `:memory:` = SingleConnection, file SQLite/DuckDB/Access/pengdows.flatfile = SingleWriter, LocalDB/Firebird/Db2 LUW = PreventDatabaseUnload; explicit `Standard` is honored where the dialect permits it, but SQLite and pengdows.flatfile coerce it to SingleWriter
9. **Always use WrapObjectName()** — for column names and aliases in custom SQL. Get a mapped column's name with `ColumnName(nameof(Order.CustomerId))` on a gateway, or `ctx.ColumnName<Customer>(nameof(Customer.Name))` for any entity, instead of hard-coding it
10. **NEVER use TransactionScope** — incompatible with connection management, use `Context.BeginTransaction()`
11. **Execution methods return ValueTask** — not Task, for reduced allocations
12. **All async methods have CancellationToken overloads** — pass tokens through for proper cancellation

## Security & Configuration Tips

- Never commit secrets or real connection strings; use environment variables and user-secrets. Strong-name via `SNK_PATH` (do not commit keys).
- Do not hardcode identifier quoting. Use `WrapObjectName(...)` and `CompositeIdentifierSeparator`:
  ```csharp
  var full = ctx.WrapObjectName("schema") + ctx.CompositeIdentifierSeparator + ctx.WrapObjectName("table");
  ```
- Always parameterize values (`AddParameterWithValue`, `CreateDbParameter`); avoid string interpolation for SQL.
- `pengdows.crud.analyzers` now enforces raw predicate/join value injection as `PGC008`; `IS NULL` / `IS NOT NULL` are the normal exceptions.
- `WrapObjectName` behavior by database: ANSI double quotes (`"name"`) for every dialect except Access (`[name]`) — including SQL Server (session forces `QUOTED_IDENTIFIER ON`) and MySQL/MariaDB (session `sql_mode` includes `ANSI_QUOTES`), not brackets/backticks.

## Commit & Pull Request Guidelines

- Commits: short, imperative; optional prefixes `feat:`, `fix:`, `refactor:`, `chore:`.
- PRs: clear description, rationale, scope; link issues; list behavioral/provider impacts; include tests.
- Before review: ensure `dotnet build pengdows.crud.sln -c Release`, the project-scoped unit test command, and the integration test command pass locally.

## Key Implementation Details

### Type Safety
- `TRowID` must be primitive integer, `Guid`, or `string` (nullable allowed)
- Automatic type coercion between .NET types and database types
- Enum support with configurable parsing behavior (string or numeric via DbType)
- JSON serialization support for complex types via `[Json]` attribute

### SQL Generation
- Database-agnostic SQL with dialect-specific optimizations
- Automatic parameterization prevents SQL injection
- Provider-specific UPSERT: MERGE where supported and the dialect does not prefer ON CONFLICT (SQL Server/Oracle/DuckDB 1.4+), else ON CONFLICT (PostgreSQL at every version, SQLite), else ON DUPLICATE KEY (MySQL/MariaDB)
- Schema-aware operations with proper object name quoting
- Dialect is accessible via `context.Dialect` (`ISqlDialect`) from any `IDatabaseContext`

### Advanced Features
- **Intelligent Dialect System**: Portable upsert, optimized prepared statements per database, proc wrapping per vendor
- **IsolationProfile**: Portable transaction isolation (maps to a per-database level; throws rather than run below the profile's guarantee)
- **Uuid7Optimized**: Built-in RFC 9562-compliant UUIDv7 generator for time-ordered, index-friendly surrogate keys
- **Comprehensive Metrics**: Connection counts, timings, pool contention, attribution stats

## Working with the Codebase

**Key Principles:**
- All async hot-path operations return `ValueTask` or `ValueTask<T>`; `await` immediately, never store
- `IDatabaseContext` parameter is often optional (defaults to instance context)
- Use `ISqlContainer` for composable SQL building
- Always dispose contexts and containers (preferably with `using`/`await using`)
- Entity classes need proper attributes: `[Table]`, `[Id]`, `[Column]`, etc.
- Program to interfaces (`IDatabaseContext`, `ITableGateway`, `ISqlContainer`)

**Common Mistakes to Avoid:**
- Don't add new public constructors unless there is a clear SDK-use reason; prefer interface-first APIs and DI/factories
- Use `RetrieveAsync` for multiple entities, `RetrieveOneAsync` for single by ID/key, `LoadSingleAsync` for custom SQL
- Use correct `ExecutionType` (Read vs Write) for connections
- Don't confuse `[Id]` (pseudo key/row ID) with `[PrimaryKey]` (business key)
- Don't store `TransactionContext` as a field — create it inside the method that uses it

## Related Projects

- **`pengdows.poco.mint`**: Code generation tool that inspects a database schema and generates C# POCOs with the correct `[Table]`, `[Column]`, `[Id]`, and `[PrimaryKey]` attributes for use with `pengdows.crud`.
- **`pengdows.crud.fakeDb`**: Standalone NuGet package providing a fake ADO.NET provider. Essential for fast, isolated unit tests for any data access logic based on ADO.NET interfaces.

## AI Agent Files

This repository contains guidance files for multiple AI coding assistants:
- `CLAUDE.md` — Claude Code (this file)
- `AGENTS.md` — OpenAI Codex / Agents
- `GEMINI.md` — Google Gemini
- `skills/claude/` — Claude Code skills (slash commands)
- `skills/codex/` — Codex agent references

All three guidance files share the same core technical information. The `skills/` directory provides structured reference material used by AI assistants during development sessions.
