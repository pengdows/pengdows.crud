# API Reference

Quick reference for pengdows.crud main interfaces and methods.

## ITableGateway<TEntity, TRowID>

### Tier 1: Build Methods (return ISqlContainer, no execution)

The standard build methods are synchronous except `BuildUpdateAsync`, which may load the original row:

```csharp
// INSERT statement
ISqlContainer BuildCreate(TEntity entity, IExecutionContext? context = null);

// SELECT with no WHERE (starting point for custom queries)
ISqlContainer BuildBaseRetrieve(string alias, IExecutionContext? context = null);
ISqlContainer BuildBaseRetrieve(string alias, IReadOnlyCollection<string> extraSelectExpressions, IExecutionContext? context = null);

// SELECT with WHERE clause by IDs
ISqlContainer BuildRetrieve(IReadOnlyCollection<TRowID>? ids, string alias, IExecutionContext? context = null);
ISqlContainer BuildRetrieve(IReadOnlyCollection<TRowID>? ids, IExecutionContext? context = null);

// SELECT with WHERE clause by entity primary keys
ISqlContainer BuildRetrieve(IReadOnlyCollection<TEntity>? entities, string alias, IExecutionContext? context = null);
ISqlContainer BuildRetrieve(IReadOnlyCollection<TEntity>? entities, IExecutionContext? context = null);

// UPDATE statement
ValueTask<ISqlContainer> BuildUpdateAsync(TEntity entity, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<ISqlContainer> BuildUpdateAsync(TEntity entity, bool loadOriginal, IExecutionContext? context = null, CancellationToken ct = default);

// DELETE statement
ISqlContainer BuildDelete(TRowID id, IExecutionContext? context = null);

// Dialect-specific UPSERT
ISqlContainer BuildUpsert(TEntity entity, IExecutionContext? context = null);

// Batch Build methods
IReadOnlyList<ISqlContainer> BuildBatchCreate(IReadOnlyList<TEntity> entities, IExecutionContext? context = null);
IReadOnlyList<ISqlContainer> BuildBatchUpdate(IReadOnlyList<TEntity> entities, IExecutionContext? context = null);
IReadOnlyList<ISqlContainer> BuildBatchUpsert(IReadOnlyList<TEntity> entities, IExecutionContext? context = null);
IReadOnlyList<ISqlContainer> BuildBatchDelete(IEnumerable<TRowID> ids, IExecutionContext? context = null);
IReadOnlyList<ISqlContainer> BuildBatchDelete(IReadOnlyCollection<TEntity> entities, IExecutionContext? context = null);
```

### WHERE Clause Helpers (modify existing container)

```csharp
ISqlContainer BuildWhere(string wrappedColumnName, IEnumerable<TRowID> ids, ISqlContainer sc);
void BuildWhereByPrimaryKey(IReadOnlyCollection<TEntity>? entities, ISqlContainer sc, string alias = "");
```

### Tier 2: Load Methods (execute pre-built ISqlContainer)

```csharp
ValueTask<TEntity?> LoadSingleAsync(ISqlContainer sc);
ValueTask<TEntity?> LoadSingleAsync(ISqlContainer sc, CancellationToken ct);

ValueTask<List<TEntity>> LoadListAsync(ISqlContainer sc);
ValueTask<List<TEntity>> LoadListAsync(ISqlContainer sc, CancellationToken ct);

IAsyncEnumerable<TEntity> LoadStreamAsync(ISqlContainer sc);
IAsyncEnumerable<TEntity> LoadStreamAsync(ISqlContainer sc, CancellationToken ct);
```

### Tier 3: Convenience Methods (Build + Execute)

```csharp
// Create
ValueTask<bool> CreateAsync(TEntity entity, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> CreateAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default); // Delegates to BatchCreateAsync

// Retrieve single
ValueTask<TEntity?> RetrieveOneAsync(TRowID id, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<TEntity?> RetrieveOneAsync(TEntity entity, IExecutionContext? context = null, CancellationToken ct = default);  // By [PrimaryKey]

// Retrieve multiple
ValueTask<List<TEntity>> RetrieveAsync(IEnumerable<TRowID> ids, IExecutionContext? context = null, CancellationToken ct = default);

// Retrieve streamed (memory-efficient for large sets)
IAsyncEnumerable<TEntity> RetrieveStreamAsync(IEnumerable<TRowID> ids, IExecutionContext? context = null, CancellationToken ct = default);

// Update
ValueTask<int> UpdateAsync(TEntity entity, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> UpdateAsync(TEntity entity, bool loadOriginal, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> UpdateAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default); // Delegates to BatchUpdateAsync

// Delete
ValueTask<int> DeleteAsync(TRowID id, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> DeleteAsync(IEnumerable<TRowID> ids, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> DeleteAsync(IReadOnlyCollection<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default); // By primary key

// Upsert
ValueTask<int> UpsertAsync(TEntity entity, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> UpsertAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default); // Delegates to BatchUpsertAsync

// Explicit Batch Operations
ValueTask<int> BatchCreateAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> BatchUpdateAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> BatchUpsertAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> BatchDeleteAsync(IEnumerable<TRowID> ids, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> BatchDeleteAsync(IReadOnlyCollection<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default);

// Count
ValueTask<long> CountAllAsync(IExecutionContext? context = null);
ValueTask<long> CountWhereAsync(string column, string value, bool isLike = false, IExecutionContext? context = null);
ValueTask<long> CountWhereNullAsync(string column, IExecutionContext? context = null);
ValueTask<long> CountWhereEqualsAsync(string column, string value, string? andWhereNull = null, string? andWhereNotNull = null, IExecutionContext? context = null); // at most one of andWhereNull/andWhereNotNull
```

### Other Members

```csharp
string WrappedTableName { get; }                    // Fully qualified, quoted table name
EnumParseFailureMode EnumParseBehavior { get; }      // Enum parse failure handling (set via constructor)
string ColumnName(string propertyName);              // Mapped column name for custom SQL: ColumnName(nameof(Order.CustomerId))
// Any entity, from a context: ctx.ColumnName<Customer>(nameof(Customer.Name))  (DatabaseContextColumnNameExtensions)

// Public on the concrete gateway classes, NOT on the interfaces:
Action<object, object?> GetOrCreateSetter(PropertyInfo prop); // Compiled setter
TEntity MapReaderToObject(ITrackedReader reader);             // Row-to-entity mapping
```

## IPrimaryKeyTableGateway<TEntity>

For entities with **no surrogate `[Id]` column** — all operations use `[PrimaryKey]` columns. Throws `InvalidOperationException` at construction if no `[PrimaryKey]` defined.

### Tier 1: Build Methods

```csharp
ISqlContainer BuildCreate(TEntity entity, IExecutionContext? context = null);
ISqlContainer BuildBaseRetrieve(string alias, IExecutionContext? context = null);
ISqlContainer BuildBaseRetrieve(string alias, IReadOnlyCollection<string> extraSelectExpressions, IExecutionContext? context = null);
ISqlContainer BuildRetrieve(IReadOnlyCollection<TEntity>? objects, string alias, IExecutionContext? context = null);
ISqlContainer BuildRetrieve(IReadOnlyCollection<TEntity>? objects, IExecutionContext? context = null);
ValueTask<ISqlContainer> BuildUpdateAsync(TEntity entity, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<ISqlContainer> BuildUpdateAsync(TEntity entity, bool loadOriginal, IExecutionContext? context = null, CancellationToken ct = default);
ISqlContainer BuildUpsert(TEntity entity, IExecutionContext? context = null);
IReadOnlyList<ISqlContainer> BuildBatchCreate(IReadOnlyList<TEntity> entities, IExecutionContext? context = null);
IReadOnlyList<ISqlContainer> BuildBatchUpdate(IReadOnlyList<TEntity> entities, IExecutionContext? context = null);
IReadOnlyList<ISqlContainer> BuildBatchUpsert(IReadOnlyList<TEntity> entities, IExecutionContext? context = null);
IReadOnlyList<ISqlContainer> BuildBatchDelete(IReadOnlyCollection<TEntity> entities, IExecutionContext? context = null);
```

### Tier 2: Load Methods

```csharp
ValueTask<TEntity?> LoadSingleAsync(ISqlContainer sc);
ValueTask<TEntity?> LoadSingleAsync(ISqlContainer sc, CancellationToken ct);
ValueTask<List<TEntity>> LoadListAsync(ISqlContainer sc);
ValueTask<List<TEntity>> LoadListAsync(ISqlContainer sc, CancellationToken ct);
IAsyncEnumerable<TEntity> LoadStreamAsync(ISqlContainer sc);
IAsyncEnumerable<TEntity> LoadStreamAsync(ISqlContainer sc, CancellationToken ct);
```

### Tier 3: Convenience Methods

```csharp
// Create
ValueTask<bool> CreateAsync(TEntity entity, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> CreateAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default); // → BatchCreateAsync

// Retrieve (by [PrimaryKey] only — no TRowID overload)
ValueTask<TEntity?> RetrieveOneAsync(TEntity entity, IExecutionContext? context = null, CancellationToken ct = default);

// Update
ValueTask<int> UpdateAsync(TEntity entity, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> UpdateAsync(TEntity entity, bool loadOriginal, IExecutionContext? context = null, CancellationToken ct = default); // loadOriginal ignored
ValueTask<int> UpdateAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default); // → BatchUpdateAsync

// Delete (entity collection only — no DeleteAsync(id) overload)
ValueTask<int> DeleteAsync(IReadOnlyCollection<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default); // → BatchDeleteAsync

// Upsert
ValueTask<int> UpsertAsync(TEntity entity, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> UpsertAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default); // → BatchUpsertAsync

// Explicit Batch Operations
ValueTask<int> BatchCreateAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> BatchUpdateAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> BatchUpsertAsync(IReadOnlyList<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default);
ValueTask<int> BatchDeleteAsync(IReadOnlyCollection<TEntity> entities, IExecutionContext? context = null, CancellationToken ct = default);
```

### WHERE Clause Helpers

```csharp
void BuildWhereByPrimaryKey(IReadOnlyCollection<TEntity>? entities, ISqlContainer sc, string alias = "");
```

### Other Members

```csharp
string WrappedTableName { get; }
EnumParseFailureMode EnumParseBehavior { get; }
string ColumnName(string propertyName);
// Public on the concrete PrimaryKeyTableGateway, not on the interface:
Action<object, object?> GetOrCreateSetter(PropertyInfo prop);
TEntity MapReaderToObject(ITrackedReader reader);
```

### Key Differences from `ITableGateway<TEntity, TRowID>`

| Feature | `ITableGateway<T,TId>` | `IPrimaryKeyTableGateway<T>` |
|---------|------------------------|------------------------------|
| WHERE basis | `[Id]` column (TRowID) | `[PrimaryKey]` columns |
| `DeleteAsync(id)` | Yes | No — only entity collection |
| `RetrieveAsync(ids)` | Yes | No — only by entity list |
| `RetrieveOneAsync(id)` | Yes | No — only by entity |
| `loadOriginal` flag | Reloads by TRowID | Accepted but ignored |
| Type param | `<TEntity, TRowID>` | `<TEntity>` only |

## ISqlContainer

### Query Building

```csharp
ISqlQueryBuilder Query { get; }           // SQL text builder (pooled, zero-alloc appends)
bool HasWhereAppended { get; }            // Whether WHERE exists
int ParameterCount { get; }               // Current parameter count
string QuotePrefix { get; }               // Dialect quote prefix
string QuoteSuffix { get; }               // Dialect quote suffix
string CompositeIdentifierSeparator { get; } // Identifier separator
```

### Identifier Handling

```csharp
string WrapObjectName(string name);       // Quote identifiers per dialect
string MakeParameterName(string name);    // Format parameter name per dialect
string MakeParameterName(DbParameter p);  // Format from parameter object
```

### Parameter Management

```csharp
// Create without adding
DbParameter CreateDbParameter<T>(string? name, DbType type, T value);
DbParameter CreateDbParameter<T>(DbType type, T value);

// Create and add
DbParameter AddParameterWithValue<T>(DbType type, T value);
DbParameter AddParameterWithValue<T>(string? name, DbType type, T value);
DbParameter AddParameterWithValue<T>(DbType type, T value, ParameterDirection direction);
DbParameter AddParameterWithValue<T>(string? name, DbType type, T value, ParameterDirection direction);

// Add pre-constructed
void AddParameter(DbParameter parameter);
void AddParameters(IEnumerable<DbParameter> list);
void AddParameters(IList<DbParameter> list);

// Get/Set values
void SetParameterValue(string name, object? value);
object? GetParameterValue(string name);
T GetParameterValue<T>(string name);
```

### Query Execution (all return ValueTask)

```csharp
ValueTask<int> ExecuteNonQueryAsync(CommandType type = CommandType.Text);
ValueTask<int> ExecuteNonQueryAsync(CommandType type, CancellationToken ct);
ValueTask<int> ExecuteNonQueryAsync(ExecutionType execType, CommandType type = CommandType.Text);

// Scalar — unambiguous distinguishing between None/Null/Value:
ValueTask<T>               ExecuteScalarRequiredAsync<T>(CommandType type = CommandType.Text); // throws if no rows; null throws for non-nullable T, returns default for nullable T
ValueTask<T?>              ExecuteScalarOrNullAsync<T>(CommandType type = CommandType.Text);   // null if no rows or DBNull
ValueTask<ScalarResult<T>> TryExecuteScalarAsync<T>(CommandType type = CommandType.Text);      // status: None, Null, or Value

ValueTask<ITrackedReader> ExecuteReaderAsync(CommandType type = CommandType.Text);
ValueTask<ITrackedReader> ExecuteReaderAsync(CommandType type, CancellationToken ct);
```

All execution methods also have `ExecutionType` overloads for explicit read/write pool routing.

### Clone and Lifecycle

```csharp
ISqlContainer Clone();                        // Clone with same context
ISqlContainer Clone(IExecutionContext? context); // Clone with different context
void Clear();                                  // Clear query and parameters
void Dispose();                                // Release resources
```

### Stored Procedure Support

```csharp
string WrapForStoredProc(ExecutionType type, bool includeParameters = true, bool captureReturn = false);
```

## IExecutionContext

### Transaction Management

```csharp
ITransactionContext BeginTransaction(IsolationLevel? level = null, ExecutionType type = ExecutionType.Write);
ITransactionContext BeginTransaction(IsolationProfile profile, ExecutionType type = ExecutionType.Write);

ValueTask<ITransactionContext> BeginTransactionAsync(IsolationLevel? level = null, ExecutionType type = ExecutionType.Write, CancellationToken ct = default);
ValueTask<ITransactionContext> BeginTransactionAsync(IsolationProfile profile, ExecutionType type = ExecutionType.Write, CancellationToken ct = default);
```

### SQL Container Creation

```csharp
ISqlContainer CreateSqlContainer(string? query = null);
```

### Properties

```csharp
ISqlDialect Dialect { get; }                   // SQL dialect in use for this context
SupportedDatabase Product { get; }             // Detected database product
DbMode ConnectionMode { get; }                 // Connection strategy
DbDataSource? DataSource { get; }              // [Obsolete], removed in 3.0: bypasses connection governance; use the context execution APIs
TimeSpan? ModeLockTimeout { get; }             // Lock timeout; null = wait indefinitely
long NumberOfOpenConnections { get; }
long PeakOpenConnections { get; }
int? ReaderPlanCacheSize { get; }              // Plan cache size for reader connections
int MaxParameterLimit { get; }                 // Provider-specific parameter limit
DatabaseMetrics Metrics { get; }               // Real-time metrics snapshot
EventHandler<DatabaseMetrics> MetricsUpdated;  // Raised when metrics change
CommandPrepareMode PrepareMode { get; }        // Auto/Always/Never statement preparation
bool SupportsInsertReturning { get; }          // True if INSERT ... RETURNING is supported
bool SupportsNamedParameters { get; }          // False for providers that use positional ? markers
string Name { get; }                           // Logical name for this context (for logging/multi-tenancy)
Guid RootId { get; }                           // Unique identity of this context instance
ReadWriteMode ReadWriteMode { get; }           // Read-only or read-write
bool IsReadOnlyConnection { get; }             // True if context was opened read-only
string DatabaseProductName { get; }            // Database product name string
```

### Additional Methods

```csharp
string GetBaseSessionSettings();               // Session SQL applied to every new connection
string GetReadOnlySessionSettings();           // Session SQL applied to read-only connections
string GenerateParameterName();                // Generate a unique parameter name
```

## ITransactionContext

Extends `IExecutionContext`:

### Transaction Control

```csharp
void Commit();
ValueTask CommitAsync(CancellationToken ct = default);
void Rollback();
ValueTask RollbackAsync(CancellationToken ct = default);
ValueTask SavepointAsync(string name, CancellationToken ct);
ValueTask RollbackToSavepointAsync(string name, CancellationToken ct);
ValueTask ReleaseSavepointAsync(string name, CancellationToken ct);
// Each savepoint call throws NotSupportedException when the dialect's SavepointCapabilities lacks Create/Rollback/Release.
```

### Transaction State

```csharp
Guid TransactionId { get; }
bool WasCommitted { get; }
bool WasRolledBack { get; }
bool IsCompleted { get; }
IsolationLevel IsolationLevel { get; }
```

---

## IDataReaderMapper / DataReaderMapper

General-purpose, attribute-free mapper: hydrates any POCO (`class, new()`) from any
`ITrackedReader` result by public-property name matching — no `[Table]`/`[Column]` needed.
Separate from and unrelated to `TableGateway`'s attribute-driven hydration; use it for results
with no corresponding entity (e.g. a stored procedure's output). Public since 2.0.6 (BP-305).
See `docs/data-reader-mapper.md`.

```csharp
// Static entry points:
ValueTask<List<T>> DataReaderMapper.LoadObjectsFromDataReaderAsync<T>(ITrackedReader reader, CancellationToken ct = default);
ValueTask<List<T>> DataReaderMapper.LoadAsync<T>(ITrackedReader reader, IMapperOptions options, CancellationToken ct = default);
IAsyncEnumerable<T> DataReaderMapper.StreamAsync<T>(ITrackedReader reader, CancellationToken ct = default);
IAsyncEnumerable<T> DataReaderMapper.StreamAsync<T>(ITrackedReader reader, IMapperOptions options, CancellationToken ct = default);

// Or via the singleton instance:
IDataReaderMapper mapper = DataReaderMapper.Instance;

// MapperOptions: Strict (throw DataMappingException when a matched column can't be converted;
// default logs a warning and keeps the property default), ColumnsOnly (map only [Column]
// properties, by [Column] name), NamePolicy (string -> string transform, e.g. strip underscores
// for snake_case columns), EnumMode (EnumParseFailureMode).
var options = new MapperOptions(NamePolicy: name => name.Replace("_", ""));
```

---

## Parameter Naming Convention

| Prefix | Used in | Build method(s) |
|--------|---------|-----------------|
| `i{n}` | INSERT values | `BuildCreate`, `BuildUpsert`, batch |
| `s{n}` | UPDATE SET clause | `BuildUpdateAsync`, batch |
| `w{n}` | WHERE (retrieve IN/ANY) | `BuildRetrieve` |
| `k{n}` | WHERE id/key | `BuildDelete`, `BuildUpdateAsync` WHERE, entity lookup |
| `v{n}` | Optimistic lock version | `BuildUpdateAsync` (only with `[Version]` column) |
| `j{n}` | JOIN conditions | Custom SQL |
| `b{n}` | Batch row values | `BuildBatchCreate/Update/Upsert` |

## Supported Databases

```csharp
[Flags]
public enum SupportedDatabase
{
    Unknown = 0,
    PostgreSql = 1,
    SqlServer = 2,
    Oracle = 4,
    Firebird = 8,
    CockroachDb = 16,
    MariaDb = 32,
    MySql = 64,
    Sqlite = 128,
    DuckDB = 256,
    YugabyteDb = 512,
    TiDb = 1024,
    Snowflake = 2048,
    AuroraMySql = 4096,
    AuroraPostgreSql = 8192,
    Db2 = 16384,            // 2.0.6: LUW only
    FlatFile = 32768,       // 2.0.6: pengdows.flatfile
    SingleStore = 65536,    // 2.0.6: detected via SHOW VARIABLES LIKE 'memsql_version'; MySQL dialect
    SybaseASE = 131072,     // 2.0.6
    Spanner = 262144,       // 2.0.6: PostgreSQL interface
    Informix = 524288,      // 2.0.6
    SapHana = 1048576,      // 2.0.6 (opt-in integration suite)
    InterBase = 2097152,    // 2.0.6 (opt-in integration suite)
    Access = 4194304        // 2.0.6 (Windows only)
}
```

Percona Server for MySQL, Citus, TimescaleDB and Fujitsu Enterprise Postgres have no value: they are detected as MySQL/PostgreSQL and run through that dialect.

## IAuditValueResolver / IAuditValues

```csharp
public interface IAuditValueResolver { IAuditValues Resolve(); }

public interface IAuditValues
{
    object UserId { get; init; }
    DateTime UtcNow { get; }                 // Always UTC
    DateTimeOffset? TimestampOffset { get; } // Optional UTC offset
    T As<T>();                               // Cast UserId
}
```

## ScalarResult\<T\>

Returned by `TryExecuteScalarAsync<T>` to unambiguously distinguish between three outcomes:

```csharp
public enum ScalarStatus { None, Null, Value }

public readonly record struct ScalarResult<T>(ScalarStatus Status, T? Value)
{
    // Status: None = no rows, Null = row returned DBNull, Value = has value
    // Value: meaningful only when Status == Value
    public bool HasValue { get; }         // True only when Status == Value
    public T Required { get; }            // Returns Value or throws InvalidOperationException if not Value
}
```

**Usage:**

```csharp
var result = await sc.TryExecuteScalarAsync<int>();
switch (result.Status)
{
    case ScalarStatus.None:  // query returned no rows
    case ScalarStatus.Null:  // row returned but value was DBNull
    case ScalarStatus.Value: // result.Value is valid
        Console.WriteLine(result.Required); // throws if not Value
}
```

## EnumParseFailureMode

Controls how `TableGateway` handles enum values that cannot be parsed when reading from the database. Set once via the gateway constructor's `enumParseBehavior` parameter (default `Throw`); the gateway's `EnumParseBehavior` property is init-only.

```csharp
public enum EnumParseFailureMode
{
    Throw,           // Throw an exception (default)
    SetNullAndLog,   // Set property to null and log a warning
    SetDefaultValue  // Set property to default(TEnum) silently
}
```

## Exception Hierarchy

All database and framework errors are typed `DatabaseException` subclasses (namespace `pengdows.crud.exceptions`):

```
DatabaseException (abstract)           Properties: Database, SqlState, ErrorCode, ConstraintName, IsTransient
├── DatabaseOperationException
│   ├── ConstraintViolationException (abstract)
│   │   ├── UniqueConstraintViolationException
│   │   ├── ForeignKeyViolationException
│   │   ├── NotNullViolationException
│   │   └── CheckConstraintViolationException
│   ├── TransientWriteConflictException (IsTransient = true)
│   │   ├── DeadlockException
│   │   └── SerializationConflictException
│   ├── AmbiguousResultException            — commit outcome unknown (e.g. CockroachDB 40003; IsTransient = false)
│   ├── ConcurrencyConflictException        — auto-thrown by UpdateAsync on [Version] mismatch
│   ├── CommandTimeoutException             — command timed out (IsTransient = true)
│   ├── ConnectionException                 — connection-level failure (provider translators)
│   │   ├── ConnectionFailedException       — DatabaseContext construction could not connect (Phase/Role)
│   │   ├── FileLockContentionException     — embedded-file lock contention (IsTransient = false)
│   │   └── TooManyConnectionsException     — server reached but at its connection limit (IsTransient = true)
│   ├── ReadOnlyViolationException          — write refused: read-only connection, transaction or database (many dialects; docs/read-only-enforcement.md)
│   └── TransactionException               — begin/commit/rollback failure
├── SqlGenerationException                  — entity metadata programmer error (TypeMapRegistry)
└── DataMappingException                    — strict-mode coercion failure (DataReaderMapper)
```

**Key throw sites:**
- `SqlGenerationException` — thrown by `TypeMapRegistry` at entity registration/gateway construction for missing `[Table]`, empty column name, invalid enum `DbType`, duplicate columns, no `[Id]`/`[PrimaryKey]`, PK order errors, invalid `[Version]`/audit field types. Uses `SupportedDatabase.Unknown`.
- `DataMappingException` — thrown in strict mode (`MapperOptions.Strict = true`) when column→property coercion fails. Uses `SupportedDatabase.Unknown`.
- `ConnectionException` — thrown by provider translators for connection-level failures. `TransactionModeNotSupportedException` derives from `NotSupportedException`, not `DatabaseException`.
- `TooManyConnectionsException` — a `ConnectionException` (`IsTransient = true`) for a server that was reached but reported it is at its connection limit (PostgreSQL 53300, MySQL 1040/1203/1226, Oracle ORA-02391/00018/00020 (and ORA-50201 wrapping the listener's ORA-12516/12519/12520), Db2 57030, Informix -25571, InterBase 335544744). SQL Server, SAP HANA and Sybase ASE only drop the socket at their limit, so they stay a plain `ConnectionException`.
- `TransactionException` — thrown by `TransactionContext` for begin/commit/rollback failures. After failure, `IsCompleted = true` and the connection is released; `Dispose` will not attempt a second rollback.
- `OperationCanceledException` — **never** wrapped; propagates as-is.

## ITenantContextRegistry

For multi-tenancy:

```csharp
public interface ITenantContextRegistry
{
    IExecutionContext GetContext(string tenant);
    Task<IExecutionContext> GetContextAsync(string tenant, CancellationToken cancellationToken = default);
    ITenantContextLease AcquireLease(string tenant);   // protects the context from a concurrent Invalidate
    Task<ITenantContextLease> AcquireLeaseAsync(string tenant, CancellationToken cancellationToken = default);
    void Invalidate(string tenant);
    void InvalidateAll();
    event Action<IExecutionContext>? ContextCreated;
    event Action<IExecutionContext>? ContextRemoved;
}
```

All four resolution methods share one single-flight cache per tenant: the factory runs once however
many callers race a new tenant. The async methods build a new tenant through
`IDatabaseContextFactory.CreateAsync` (`DatabaseContext.CreateAsync`), so the calling thread isn't
blocked; their token cancels only that caller's wait, never the shared construction.
