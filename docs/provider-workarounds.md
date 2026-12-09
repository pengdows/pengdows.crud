# Provider workarounds in pengdows.crud

Source: keyword search of source comments, `docs/`, and `docs/FUTURE_WORK.md` (branch `3.0`).
Paths are relative to `pengdows.crud/` unless shown otherwise.
This is thorough but not guaranteed exhaustive. The MySQL, Oracle, PostgreSQL and base-dialect sections were added from a read of those dialect files (line numbers approximate); the per-provider bullets above them were not re-checked against source in this pass.

---

## Cross-provider (core library)

- **Minimum driver versions** (`internal/ProviderVersionRequirements.cs`): refuses MySqlConnector below 2.6.1 (prepared `INSERT ... RETURNING` breaks on MariaDB) and pengdows.flatfile below 0.2.1-preview.29. MySql.Data is allowed; its data-corrupting defect is handled in the dialect.
- **Narrow exception suppression** (`wrappers/TrackedReader.cs`): treats a provider failure after EOF or during cleanup as successful cleanup. Suppresses MySql.Data's `NullReferenceException` on dispose only when the stack trace matches known internal call sites (`ShouldSuppressMySqlDataDisposeNullReference`).
- **Typed reads that bypass a provider's `GetValue`** (`internal/ColumnQuirkReads.cs`, `internal/ProviderValueFieldReader.cs`, `internal/FloatingPointReads.cs`): Npgsql inet/interval/NUMERIC beyond decimal; Snowflake LTZ/TZ timestamps and scale-0 NUMBER; FirebirdClient BINARY reported as string; FlatFile INTERVAL text; DuckDB INET struct; Snowflake `inf` FormatException; Npgsql-on-Spanner `uuid` and value-type arrays. Refusals are learned once per column.
- **Pooled-parameter reset** (`dialects/SqlDialect.cs`): Informix rejects `DbType.Object` as a reset value; the flag is remembered once seen.
- **Avoiding `ExecuteScalar`** (`SqlContainer.cs`): never called, to avoid TimesTen/ODBC quirks.
- **Pool-size and app-name keywords** (`internal/ConnectionPoolingConfiguration.cs`): Max Pool Size removed when unsupported; app-name skipped when unsupported.
- **Provider property setter** (`internal/ProviderPropertySetter.cs`): applies provider settings by reflection; fails loudly when a setting can't be applied.
- **Db2 activation retry** (`DatabaseContext.Initialization.cs`): retries SQLSTATE 57019 (SQL1035N) three times.

## MySQL family (MySqlConnector, MySql.Data, MariaDB, TiDB, SingleStore)

- **MySql.Data** (`dialects/MySqlDialect.cs`): no prepared statements; no session-settings baking (BP-115); no `ApplicationName`; compound `LAST_INSERT_ID` select; warning names MySqlConnector as preferred. Backslash-escaped text parameters handled in the dialect.
- **MySqlConnector**: `ReaderInsertedId` replaces `AllowMultipleStatements` (unsupported by the driver). Prepare falls back on error 1295. Compound `CREATE PROCEDURE` bodies run unprepared. A NULL `DbType.Object` becomes `MySqlDbType.Vector` (2.5+), so the reset path is handled. BIT(n) bound as 0/1 text. BigInteger/Int128 bound as exact text. DECIMAL wider than `decimal` selected as text. Binary-protocol parameters avoid escape corruption. Driver-level connection reset disabled for performance.
- **TiDB**: MySql.Data prepare bug steers TiDB to MySqlConnector. No stored procedures. No `INSERT ... AS` row alias. FKs and CHECK not enforced. SERIALIZABLE treated as REPEATABLE READ. `TIME_TRUNCATE_FRACTIONAL` cannot be set. BIT reversal deliberately kept.
- **MariaDB**: no `AS` alias for `ON DUPLICATE KEY UPDATE`. JSON maps to LONGTEXT. `TIME_TRUNCATE_FRACTIONAL` fix also applies to MySQL.
- **MySQL 8.0.20+**: `INSERT ... AS incoming` handled version-specifically.
- **SingleStore**: no 128-bit integer parameter; TIME literal from MySqlConnector rejected; no FKs, no CHECK; unique keys must include the shard key; VECTOR bound as JSON text.

## PostgreSQL family (Npgsql; CockroachDB, YugabyteDB, Spanner, Aurora PostgreSQL)

- **Npgsql 9 `GetValue()`** (`TrackedReader.cs`): `timestamp without time zone` read via `GetFieldValue<DateTime>()`.
- **Npgsql interval** (`dialects/DatabaseTraits.cs`, `ColumnQuirkReads.cs`): `TimeSpan` drops or refuses months, so `NpgsqlInterval` is read. Intervals sent as ISO text because Npgsql refuses string on interval parameters.
- **Npgsql inet/CIDR**: `GetValue` drops the netmask, so the typed read is used. CIDR bound as text because Npgsql refuses `NpgsqlDbType.Cidr`.
- **Npgsql type catalog caching**: after `CREATE EXTENSION hstore`, a data source loaded earlier cannot read hstore; handled.
- **Npgsql no handler** (PostGIS without NetTopologySuite): falls through to a clear error.
- **Npgsql DateTimeOffset** must be UTC for `timestamptz`; values converted.
- **Npgsql `ResetDbType` ordering** handled.
- **Npgsql parameter reflection** (`dialects/PostgreSqlDialect.cs`): Npgsql-specific properties set via cached compiled setters; failures ignored for non-Npgsql parameters.
- **Startup `Options=`** would drop the caller's own options, so session settings are merged. `RESET ALL` runs on pool return.
- **PostgreSQL enum**: a C# enum name sent as text is refused, so the enum parameter is typed.
- **CockroachDB** (`dialects/CockroachDbDialect.cs`): prepared multi-statement command fails. CIDR typed `inet`; Npgsql drops the prefix. ENUM takes text only through the cast path; untyped values in VALUES lists refused. `lock_timeout` applied as a session setting.
- **YugabyteDB** (`dialects/YugabyteDbDialect.cs`): `MaxAutoPrepare=0` (prepared statements don't survive pool checkout). No MERGE (0A000), so ON CONFLICT is forced. Session settings not baked into startup options.
- **Spanner via PGAdapter** (`dialects/SpannerDialect.cs`): VALUES-derived join fails ("bigint = text") and is rewritten. `uuid` not registered for Npgsql, so Guids read and written as bytes. Untyped doubles refused. Writes in read-only transactions give SQLSTATE P0001. Quoted identifiers containing spaces rejected. Native `Google.Cloud.Spanner.Data` explicitly unsupported (`docs/supported-databases.md`).
- **Aurora PostgreSQL**: detected at runtime and delegated to the PostgreSQL dialect, with the interval read above.

### PostgreSQL (additional)

- **Array parameter retype** (`dialects/PostgreSqlDialect.cs`, ~line 137-140, 216-217): a cached parameter keeps the scalar `NpgsqlDbType` and `DataTypeName` (e.g. 'bigint') after it receives an array, and Npgsql 9 then refuses the value. The parameter is retyped as Array of the element type, and other element types clear the stale scalar type so Npgsql infers the array type (REV-065).
- **DateTime2 and DateTime kinds** (`dialects/PostgreSqlDialect.cs`, ~line 141-145): Npgsql maps DbType.DateTime2 to timestamp without time zone and refuses Kind=Utc, so the UTC instant is sent with Kind=Unspecified. DbType.DateTime maps to timestamptz, which refuses anything but Kind=Utc, so UTC and Local values are both converted to UTC first.
- **DateTimeOffset declared as Time** (`dialects/PostgreSqlDialect.cs`, ~line 159-160): a DateTimeOffset declared DbType.Time is sent as a time with offset (timetz), because timestamptz has no matching `=` operator against a timetz column.
- **pg_lsn named type** (`dialects/PostgreSqlDialect.cs`, ~line 185-186): Npgsql cannot infer pg_lsn from an NpgsqlLogSequenceNumber, so the parameter type is named explicitly.
- **Declared-type text path** (`dialects/PostgreSqlDialect.cs`, ~line 1223-1229): for xml, tsvector, pg_lsn, point and xid8 columns, a value goes through text because PostgreSQL refuses an implicit conversion to those types. Text-typed columns (varchar, char, text) take the value unchanged, since a CAST would silently truncate long values.
- **Range type names** (`dialects/PostgreSqlDialect.cs`, ~line 1244-1245): NpgsqlDbType has no Int4Range or TsRange members, and an unknown name silently left the parameter as text, which PostgreSQL rejects for a range column.
- **Geometry read through GetBytes** (`dialects/PostgreSqlDialect.cs`, ~line 526-548): without NetTopologySuite or a pgvector plugin, Npgsql has no handler for geometry, geography or vector, and GetFieldType and GetValue throw, so the binary wire value (EWKB, or pgvector's int16 header with float4 values) is read through GetBytes.
- **hstore mapping** (`dialects/PostgreSqlDialect.cs`, ~line 1454-1457): the HStore struct reaches Npgsql unmapped and is refused, so it is converted to a `Dictionary<string,string?>` sent as NpgsqlDbType.Hstore.
- **MERGE SET without table alias** (`dialects/PostgreSqlDialect.cs`, ~line 499-501): PostgreSQL MERGE rejects a table-qualified target column on the left of SET, so it is written as a bare column name.
- **RETURNING for derived families** (`dialects/PostgreSqlDialect.cs`, ~line 505-507): the RETURNING switch keyed on DatabaseType had no AuroraPostgreSql or Spanner arm and dropped RETURNING for them, so the check now covers the whole family.
- **Parameter marker '@'** (`dialects/PostgreSqlDialect.cs`, ~line 129): the ADO.NET `@` marker is used instead of `:` because Npgsql looks ahead for `::` cast syntax.
- **Reserved-connection pool limit** (`dialects/PostgreSqlDialect.cs`, ~line 1072-1077): the usable connection limit is max_connections minus reserved_connections (PostgreSQL 16+) minus superuser_reserved_connections. An unreadable reserve falls back to its documented default (3 for superusers, 0 for reserved, which is absent before 16), never to 0, so a failed probe cannot over-admit.

## SQL Server (`dialects/SqlServerDialect.cs`)

- SqlClient rejects `SByte` and unsigned `DbType`s; remapped.
- `float[]` refused; VECTOR binds `"[...]"` text.
- Geometry without `Microsoft.SqlServer.Types`: `GetValue` throws, so bytes read through `GetBytes`.
- NULL `DbType.Object` is sent as `sql_variant`, which `SUBSTRING` rejects; NULL type set explicitly.
- `QUOTED_IDENTIFIER` forced ON.
- Session settings skipped at compatibility level >= 90 (live-verified 2026-09-22).
- Decimal wider than `decimal` selected as digits (`NVARCHAR`).
- `ORDER BY` detection tolerates any whitespace (paging code).

### MySQL (additional)

- **TIME_TRUNCATE_FRACTIONAL** (`dialects/MySqlDialect.cs`, ~line 187-194, 645-648): MySQL 8.0.8+ rounds fractional seconds a TIME or DATETIME column cannot hold, so 23:59:59.9999999 became 24:00:00 or the next day; the flag is added to `sql_mode` so values truncate. Only MySQL and Aurora MySQL get it; MariaDB and SingleStore truncate natively.
- **TIME text range** (`dialects/MySqlDialect.cs`, ~line 253-262): `FormatTimeText` writes `[-]HH:MM:SS[.ffffff]` with hours beyond 23 allowed, matching MySQL's -838:59:59 to 838:59:59 TIME range, so a TimeSpan outside a day is not reduced to a time of day.
- **Error 1461 prepare veto** (`dialects/MySqlDialect.cs`, ~line 196, 356-357): once `max_prepared_stmt_count` is exhausted (1461), `IsPrepareExhausted` vetoes every later prepare, including `ForceManualPrepare`, because retrying only makes exhaustion worse. The base class declares the same hook (`dialects/SqlDialect.cs`, ~line 1349).
- **Read-only session variable name** (`dialects/MySqlDialect.cs`, ~line 164-182, 704-705): read-only is enforced with `SET SESSION transaction_read_only`, which needs MySQL 5.7.20+. MariaDB never adopted that name and rejects it as an unknown system variable, so `ReadOnlyVariableName` returns `tx_read_only` there.
- **Required sql_mode flags** (`dialects/MySqlDialect.cs`, ~line 152-160, 492-530): the baseline is STRICT_ALL_TABLES, ONLY_FULL_GROUP_BY, ERROR_FOR_DIVISION_BY_ZERO, NO_ENGINE_SUBSTITUTION, ANSI_QUOTES, and NO_BACKSLASH_ESCAPES. NO_ZERO_DATE and NO_ZERO_IN_DATE are added only before MySQL 8, on MariaDB, and when the version is unknown. Flags are compared as a set because the server returns them in its own order.
- **Zero-date read failure (TYPE-005)** (`dialects/MySqlDialect.cs`, ~line 631-633): reading '0000-00-00' into a DateTime throws `MySqlConversionException` in both MySql.Data and MySqlConnector. `IsUnreadableStoredValue` classifies it by exception type name so the stored value can be treated as unreadable.
- **VECTOR text conversion** (`dialects/MySqlDialect.cs`, ~line 72-76, 81-88, 104): MySQL 9 refuses a plain text literal for a VECTOR column, so writes go through `STRING_TO_VECTOR` and reads through `VECTOR_TO_STRING`. MariaDB 11.7 overrides both function names, and float arrays travel as bracketed JSON text.
- **SingleStore savepoint no-op** (`dialects/MySqlDialect.cs`, ~line 368-373): SingleStore accepts SAVEPOINT and ROLLBACK TO SAVEPOINT but the rollback silently keeps rows inserted after the savepoint. `SupportsSavepoints` is false there, so a caller gets NotSupportedException instead of silent data retention.
- **SingleStore ignores read-only transactions** (`dialects/MySqlDialect.cs`, ~line 152-153): SingleStore accepts writes inside a read-only transaction, so `EnforcesReadOnlyTransactions` is false for it. Read-only support is reported as false for that engine rather than trusted.
- **Server version parsing (REV-052)** (`dialects/MySqlDialect.cs`, ~line 108-149): the leading number of the server banner is the server version, not the trailing package or OS version. MariaDB's replication prefix `5.5.5-` is skipped, and Aurora's `8.0.mysql_aurora.x` release maps to the MySQL version it is built on (3.x to 8.0.23, 2.x to 5.7.12, 1.x to 5.6.10).
- **SingleStore prepare disabled** (`dialects/MySqlDialect.cs`, ~line 322-332): server-side prepare is off even under MySqlConnector, because SingleStore's own guidance recommends it and because it reports a compound CREATE PROCEDURE with a generic 1064 instead of 1295, so the prepare-fallback path cannot recognise that failure.
- **SingleStore isolation cap** (`dialects/MySqlDialect.cs`, ~line 899-902): SingleStore runs every transaction as READ COMMITTED, so only that level is supported and a stronger request fails rather than running weaker than asked.

## Oracle (`dialects/OracleDialect.cs`)

- ODP.NET rejects `DbType.Time`, `SByte`, and unsigned types. Oracle has no TIME type.
- `DateTime.Kind=Utc` ignored unless set explicitly; it is set.
- No Application Name in the connection string; `DBMS_APPLICATION_INFO` sets MODULE (truncated to 48 characters first).
- No multiple statements per `ExecuteNonQuery`. No trailing `;` before 23ai.
- No `DROP TABLE IF EXISTS`. MERGE rejects table aliases with `AS`.
- Stored procedures need a wrapping strategy (`strategies/proc/OracleProcWrappingStrategy.cs`).
- `InitialLONGFetchSize` set via the property setter.
- Repeated bind names rejected; `BFILENAME` markers emitted once.
- Pre-12.2 identifier length limit.
- BINARY_DOUBLE forced for float; NUMBER binding truncates to 15 digits (live-verified).

### Oracle (additional)

- **BFILE read as locator** (`dialects/OracleDialect.cs`, ~line 51-61): a BFILE column is read as its directory and file locator text, because ODP.NET's GetValue would open the file and return its contents.
- **BFILENAME bound once** (`dialects/OracleDialect.cs`, ~line 66-67): the `DIRECTORY/file` value is bound through a single-row subquery and split at the slash, so the bind marker appears only once in the statement.
- **NUMBER wider than decimal as text** (`dialects/OracleDialect.cs`, ~line 73-80): ODP.NET cannot return a NUMBER wider than `decimal` as a number, so those digits are selected as text. Binding also uses the decimal text, which stores without loss.
- **GUID as RAW(16) mixed-endian** (`dialects/OracleDialect.cs`, ~line 85-86): ODP.NET writes a Guid to RAW(16) in .NET's `ToByteArray` mixed-endian order (TYPE-002).
- **IN-list cap** (`dialects/OracleDialect.cs`, ~line 100-101): ORA-01795 limits an IN list to 1000 expressions before Oracle 23ai, so long lists must be split.
- **Array binding via ArrayBindCount** (`dialects/OracleDialect.cs`, ~line 154-165): one single-row INSERT binds each column to an array of per-row values through ODP.NET's `ArrayBindCount`, reached by reflection so no Oracle package reference is needed. This is the bulk-write path for large row counts, and it is preferred over the INSERT ALL literal shape.
- **No RELEASE SAVEPOINT** (`dialects/OracleDialect.cs`, ~line 311-312): Oracle has no RELEASE SAVEPOINT statement; a savepoint ends at commit or rollback or when a later savepoint reuses its name, so the release step is a no-op on this dialect.
- **Fractional-second truncation (DRY-028)** (`dialects/OracleDialect.cs`, ~line 585-587): Oracle rounds fractional digits that TIMESTAMP(n) or INTERVAL DAY TO SECOND(n) cannot hold, so one tick before midnight rolled into the next day; values are truncated to the column scale that ODP.NET reports.
- **National string binding** (`dialects/OracleDialect.cs`, ~line 593-604): ODP.NET binds DbType.String as VARCHAR2, which loses characters outside a non-Unicode database character set. Columns learned as NVARCHAR2 bind with the national type; other columns keep VARCHAR2, because a national bind against a VARCHAR2 column can make Oracle convert the column and lose its index.
- **VARRAY collections via JSON** (`dialects/OracleDialect.cs`, ~line 639-647, 668-678): ODP.NET refuses to bind a CLR array to a declared VARRAY (ORA-50071), so the library builds the collection in SQL from the elements' JSON text with JSON_TABLE. Reads use JSON_ARRAYAGG with RETURNING CLOB, because the default VARCHAR2 raises ORA-40478 past 4000 bytes.
- **Spatial values as EWKT** (`dialects/OracleDialect.cs`, ~line 527-534): SDO_GEOMETRY is an object type ODP.NET reads only through a custom UDT, so geometries are bound as EWKT CLOB text and built by `SDO_GEOMETRY(wkt, srid)`, and read back with `SDO_UTIL.TO_WKTGEOMETRY`; `SDO_UTIL.TO_JSON` is avoided because it does not exist on 12.2.
- **Pool cleanup on dispose (HARN-016)** (`dialects/OracleDialect.cs`, ~line 570-574): each OracleDataSource owns a private pool that stays open after disposal, leaving up to two server sessions per disposed context, so dispose calls `OracleDataSource.ClearPool()` on that data source only.
- **TIME_ZONE forced to UTC** (`dialects/OracleDialect.cs`, ~line 395-401): the session setup sets `TIME_ZONE = 'UTC'` so TIMESTAMP WITH TIME ZONE values round-trip correctly on hosts with a non-UTC zone, because ODP.NET otherwise ignores DateTime.Kind=Utc.
- **DateTimeOffset as UTC instant** (`dialects/OracleDialect.cs`, ~line 953-955): a DateTimeOffset binds as TIMESTAMP WITH TIME ZONE (OracleDbType.TimeStampTZ) and is sent as its UTC instant, because a plain TIMESTAMP or DATE column would store the local wall time.
- **Boolean and Guid remapped** (`dialects/OracleDialect.cs`, ~line 746-747, 910, 924): ODP.NET 23.x throws ArgumentException for DbType.Boolean and DbType.Guid, so Boolean binds as NUMBER(1) via Int16 and Guid is serialized to VARCHAR2(36) by the GUID format setting.

## SQLite (`dialects/SqliteDialect.cs`)

- Microsoft.Data.Sqlite has no BigInteger/Int128 parameter; exact text bound. UInt64 bound as text because SQLite integers stop at `long.MaxValue`.
- Decimal bound as double lost digits; bound as text.
- Pool does not reset connection state; pragmas that matter are re-asserted on each checkout (`query_only`, `foreign_keys`, and the curated set).
- `BEGIN IMMEDIATE` refused on `query_only` connections; both pragmas travel together.
- Prepared statements kept per command only; commands not prepared by default.
- `GetSchema` collection differences handled; DataSourceInformation release probed first.
- System.Data.SQLite is rejected at construction in 3.0 (`NotSupportedException` naming Microsoft.Data.Sqlite). Its pooling keyword handling was removed with it.

## DuckDB (`dialects/DuckDbDialect.cs`)

- DuckDB.NET rejects an explicit `IsolationLevel` on begin; default used (`TransactionContext.cs`).
- INET: VARCHAR parameter fails; `CAST(parameter AS INET)`. Read through the struct DuckDB.NET returns.
- UNION and GEOMETRY columns: DuckDB.NET throws a raw `ArgumentException`; such result sets refused up front with a message suggesting a select list (`UnreadableColumnTypes`).
- Geometry without SRID: WKT read through `ST_AsText`.
- DuckDB.NET 1.5.5 and older close the connection too early on `CommandBehavior.CloseConnection` (fixed in 1.5.6); detected by assembly version and worked around.
- HugeInt binds only ±(2^127−1); larger values use exact text cast.
- BitArray binds as its ToString(). TIME bound through INTERVAL because the driver makes a TimeSpan an interval regardless of DbType.
- Negative INTERVAL read: `TimeSpan` read throws; `GetProviderSpecificValue` used and converted exactly. Negative months dropped by the driver; fail as `DataMappingException`.
- Builder rewrites every data-source alias to `DataSource`.
- Opens serialized: concurrent opens corrupt the provider.
- Concurrent read/write on one file crashed or failed (1.3.2, 1.5.5); handled by file-based `SingleWriter`.

## Snowflake (`dialects/SnowflakeDialect.cs`)

- `DbType.Object` throws "No corresponding Snowflake type"; not used.
- VARIANT, OBJECT, ARRAY cannot be bound; JSON bound as text and parsed server-side. A VARIANT holding a string is read as its text.
- VECTOR bound as text with an explicit cast.
- TIMESTAMP_TZ bound as ISO text; Snowflake refuses a TZ bind into LTZ/NTZ columns.
- LTZ/TZ reported as DateTime, but `GetValue` returns DateTimeOffset; typed read used.
- Scale-0 NUMBER reported as Int64 and overflows; read as BigInteger where needed. Wide integers bound as decimal text.
- `DbType.Time` binds only from a DateTime; time of day sent.
- `CLIENT_TIMESTAMP_TYPE_MAPPING=TIMESTAMP_NTZ` set.
- `inf` throws FormatException from typed reads; text path handles it.
- Colon-prefixed parameter marker.

## Firebird (`dialects/FirebirdDialect.cs`)

- NONE charset resolves to the ANSI code page or UTF-8 depending on which drivers registered first.
- Default `RDB$LINGER=0` discards the database cache when the last attachment closes; embedded Firebird behaves like client/server here.
- `ApplicationName` is a real property, but a shared pool-key bug is handled.
- GUID storage mode configurable; no native UUID before Firebird 5.0.
- Implicit WAIT transaction replaced for the lock-wait case.
- BINARY/VARBINARY reported as string but returned as byte[] (see cross-provider quirk reads).
- Error 335544332 (bad transaction handle) maps to a non-connection exception.
- Negative-offset TIME WITH TIME ZONE handled.
- Upsert cannot detect a stale `[Version]` (MERGE carries no guard).

## Sybase ASE (`dialects/SybaseAseDialect.cs`, AdoNetCore.AseClient)

- Rejects `DateTimeOffset` parameters (stored as UTC DateTime); rejects `DbType.DateTimeOffset` and Null.
- DateTime truncated to milliseconds on BIGDATETIME; bound as microsecond text. BIGTIME refuses text without `CONVERT`; time columns written with `CONVERT`.
- Gateway reads use `CONVERT(VARCHAR(26), col, 140)` / `CONVERT(VARCHAR(15), col, 137)`.
- NULL typed `DbType.Boolean` sent incorrectly; remapped.
- No 128-bit parameter. NUMERIC wider than `decimal` selected as text. Implicit text-to-NUMERIC refused; `CAST` in the statement.
- Guid bound as BINARY(16) in .NET mixed-endian order.
- `VALUES` table-value constructor rejected by the parser; MERGE shape differs.
- `AseException` is not a `DbException`; `SybaseExceptionTranslator` classifies it itself.
- Connection-string parser read via reflection (public builder is thin).
- "Pool timed out" treated as a refused login.
- Docker image SIGSEGV restart; `CREATE DATABASE` retries while the model DB rebuilds (testbed only).

## InterBase (`dialects/InterBaseDialect.cs`, `internal/DriverCharsetPin.cs`)

- Charset `NONE` resolves to the system code page when .NET code pages are registered first; charset pinned to UTF-8 (`DriverCharsetPin`).
- Rejects `DateTimeOffset` and `DateTime2` ("Invalid data type: 26"); timestamps bound as plain DateTime.
- No RETURNING; generated keys use a different path.
- Non-ASCII text in a `NONE` column and CHAR(n) overflow are driver-side limits (`docs/advanced-types.md`).
- Conflict classification not supported by the driver.

## Informix (`dialects/InformixDialect.cs`)

- `DbType.Object` rejected as a pooled-parameter reset (see cross-provider).
- NULL typed Boolean rejected; remapped.
- SByte and unsigned rejected. `int.MinValue` refused; bound as a larger type.
- TimeSpan outside a day wrapped rather than rejected; validated first.
- BIGSERIAL: `GetInt64` throws; read through `GetValue` (`ReadsInt64ThroughGetValue`).
- Multi-row `VALUES` and `USING (VALUES ...)` MERGE rejected; rows inserted one at a time; MERGE avoided.
- Compound statements rejected.
- DATETIME fraction: `TimeSpan` bound to `HOUR TO FRACTION` truncates to whole seconds; exact values written with `CAST(? AS DATETIME HOUR TO FRACTION(n))`.
- Binary cannot be bound as an ordinary parameter; locator API fails; BLOBs handled differently.
- Collection literal text: fraction digits truncated, not rounded.
- Delimited identifiers still cannot select a reserved word.

## SAP HANA (`dialects/HanaDialect.cs`)

- `DbType.Object`, SByte, and unsigned rejected.
- DateTime truncated to microseconds; `DbType.DateTime`/`DateTime2` bound as 7-digit text; reads use `TO_VARCHAR(col, 'YYYY-MM-DD HH24:MI:SS.FF7')`.
- Decimal with trailing zeros mis-sent; scale matched in `SqlDialect`.
- Array parameters refused; arrays bound as JSON text.
- `OFFSET n ROWS FETCH NEXT` rejected; different paging form used. `DROP TABLE IF EXISTS` rejected. Multiple statements rejected. VALUES-row-constructor MERGE rejected.

## Db2 (`dialects/Db2Dialect.cs`)

- Driver rejects `DbType.DateTime2` and `DateTimeOffset` (no DB2Type); timestamps bound as DateTime.
- Values outside a day rejected before binding.
- `SAVEPOINT name` requires an "on rollback retain cursors" clause; `ROLLBACK TO SAVEPOINT` used instead.
- Driver ignores an explicit `MaxPoolSize` in the caller's connection string; pool size managed by the library.
- `PreventDatabaseUnload` sentinel rejected by IBM's driver; handled.
- `SqlState` often not populated on `DB2Exception`; classification falls back to other fields.
- Activation (SQL1035N) retry: see cross-provider.

## Microsoft Access (`dialects/AccessDialect.cs`)

- ANSI double quotes rejected; identifiers use `[name]`.
- ADO.NET `Pooling=True` not recognized by Jet/ACE OLE DB; pooling defaults not applied.
- Date/Time Extended returned a month early and can crash the process; such columns refused before reading.
- `DbType.DateTime` has no OleDbType Access accepts; mapping changed.
- NULL in a `DbType.Boolean` or other parameter remapped to a bindable type.
- Positional parameters bound by position.

## FlatFile / pengdows.flatfile (`dialects/FlatFileDialect.cs`)

- TimeSpan outside a day refused by 0.2.1-preview.6 (earlier builds wrote it silently).
- `LIMIT 1` rejected; generic base query replaced.
- INTERVAL returned as text (`P1DT2H3M4S`); `GetTimeSpan` throws; read as the provider returns it.
- ISO 8601 intervals refused; engine's own form used.
- Versions before preview.29 store a day-time INTERVAL that cannot be read back (minimum version enforced).
- Savepoints supported (`Create|Rollback|Release`).
- `StrictConsistency` throws (limited isolation levels).
- Some pool keys collapse into one shared pool.

## Base dialect (`dialects/SqlDialect.cs`): provider-specific

- **SqlClient decimal precision** (`dialects/SqlDialect.cs`, ~line 2767-2770): Microsoft.Data.SqlClient 6.x checks a decimal against the parameter's Precision, and at Precision 0 it acts as DECIMAL(1,0), so precision is set to at least 18 with Scale matching the value's own fractional digits.
- **SAP HANA decimal scale** (`dialects/SqlDialect.cs`, ~line 2783-2784): the HANA driver mis-sends a decimal whose scale does not match its own trailing zeros, storing 12345678901234567.00 at Precision 18 / Scale 0 as 2345678901234567, so trailing zeros are trimmed before binding.
- **Informix positional parameter names** (`dialects/SqlDialect.cs`, ~line 2724-2735): the parameter name is kept out of the bound provider parameter, since Informix positional binding failed with "Parameter 'p0' not found" when the name was blanked and looked up.
- **Microsoft.Data.Sqlite size truncation** (`dialects/SqlDialect.cs`, ~line 2756-2760): a pooled parameter keeps the Size of its last use, and Microsoft.Data.Sqlite truncates text to that size, so a string bound as DbType.Object was stored as an empty string; the size is reset when a value becomes text.
- **Wall time from DateTimeOffset** (`dialects/SqlDialect.cs`, ~line 2506-2510): drivers handed a DateTimeOffset store its local wall time (SQL Server, Firebird, Db2, DuckDB), so 13:45+02:00 read back two hours off; the offset is handled before binding.
- **NULL DateTimeOffset sent as typed NULL** (`dialects/SqlDialect.cs`, ~line 1462-1467): for databases with no offset-aware type, a DateTimeOffset is converted so no provider applies its own time-zone adjustment; NULL stays NULL and is never sent as an untyped value, because Db2, Informix and Access sent it wrongly.
- **Oracle five-part version strings** (`dialects/SqlDialect.cs`, ~line 3822-3830): System.Version accepts at most four components, and Oracle reports five (e.g. 23.26.2.0.0), so the candidate is truncated to its first four parts before parsing.
- **Rollback of implicit transactions** (`dialects/SqlDialect.cs`, ~line 1641-1649): most ADO.NET providers roll back an uncommitted provider-managed implicit transaction on the connection when it is returned, but Firebird and InterBase do not, so the dialect overrides a flag for them to end it explicitly.
- **Savepoint release shape** (`dialects/SqlDialect.cs`, ~line 1586-1589): T-SQL dialects (SQL Server, Sybase) have SAVE TRANSACTION with no release statement, so they report Create|Rollback only; Oracle does the same.
- **Sybase row decode during execute** (`dialects/SqlDialect.cs`, ~line 727-729): AdoNetCore.AseClient decodes every result row while the command executes, so an OverflowException can be thrown from command execution itself rather than from a read.
- **Oracle NULL DbType.Object** (`dialects/SqlDialect.cs`, ~line 850-851): a NULL bound as DbType.Object carries no usable type, and Oracle refused it with ORA-50028 (SQL Server sent sql_variant; Snowflake threw), so NULLs are given an explicit type.
- **Oracle array binding flag** (`dialects/SqlDialect.cs`, ~line 1652-1657): array binding for per-row values is true only for Oracle, via `OracleCommand.ArrayBindCount` (BP-309), and it is the only provider with that contract.
- **Last-insert-id scope** (`dialects/SqlDialect.cs`, ~line 4125-4133): LAST_INSERT_ID(), last_insert_rowid() and @@IDENTITY are treated as per-connection safe, but PostgreSQL's lastval() is refused because it can point at the wrong sequence, and DuckDB prefers RETURNING.

## Other

- **Google Spanner native .NET driver**: not supported; no workarounds added (`docs/supported-databases.md`).
- **Generic SQL-92 fallback** (`dialects/Sql92Dialect.cs`): used when the database cannot be detected; missing features are documented, not patched.
