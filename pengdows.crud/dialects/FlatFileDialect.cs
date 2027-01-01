// =============================================================================
// FILE: FlatFileDialect.cs
// PURPOSE: Dialect for pengdows.flatfile — a file-backed ADO.NET provider over
//          CSV/TSV/pipe/delimited/fixed-width/NDJSON files.
//
// STATUS: Verified against the pengdows.flatfile provider source (0.2.1-preview.1, main) and
// live via testbed/FlatFile and a direct SQL probe. Each override below cites the provider code
// it relies on. Decisions that keep a base default on purpose:
// - Isolation levels/profiles live in IsolationResolver on this branch (FlatFile case):
//   ReadUncommitted/ReadCommitted/RepeatableRead only; Serializable/Snapshot and
//   StrictConsistency throw (FlatFileTransaction.ValidateIsolationLevel rejects them).
// - Generated keys: no IDENTITY, no RETURNING, no session last-id function, but ISO sequences: a
//   key column DEFAULTs NEXT VALUE FOR a sequence, so the id is prefetched (VALUES (NEXT VALUE FOR
//   "<table>_seq")) and sent in the INSERT, the PrefetchSequence plan (GEN-001).
// - Session settings: none. The provider has no session state to normalize; identifiers
//   are ANSI double-quoted natively.
// - Guids: GuidFormat stays PassThrough; ClrTypeMap/ClrTypeParser handle System.Guid and
//   SQL UUID natively.
// - Exceptions: constraint kinds come from FlatFileException.SqlState (class 23). The
//   provider has no deadlock/serialization/timeout DbException to classify; write-lock
//   contention (TimeoutException) and read-only violations (InvalidOperationException) are not
//   DbExceptions, so they never reach the translator.
// - Text NULL vs '': a CSV field cannot tell them apart unless the table declares
//   CREATE TABLE ... WITH (NULLTOKEN = '...'); that is table DDL, not a dialect setting.
// =============================================================================

using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using pengdows.crud.enums;
using pengdows.crud.exceptions.translators;
using pengdows.crud.infrastructure;
using pengdows.crud.wrappers;

namespace pengdows.crud.dialects;

/// <summary>
/// Dialect for <c>pengdows.flatfile</c>. See the file-level STATUS remark above.
/// </summary>
internal class FlatFileDialect : SqlDialect
{
    // The decimal read overflows a NUMERIC wider than decimal: the digits are selected as text.
    internal override string WideIntegerTextCast(string columnReference) => $"CAST({columnReference} AS VARCHAR(100))";

    // This provider has no 128-bit or arbitrary-size integer parameter, and its column is an exact decimal type: the
    // decimal text is bound and stored without loss.
    internal override bool BindsWideIntegersAsText => true;

    internal override bool EnforcesReadOnlyTransactions => true;

    internal FlatFileDialect(DbProviderFactory factory, ILogger logger)
        : base(factory, logger)
    {
    }

    public override SupportedDatabase DatabaseType => SupportedDatabase.FlatFile;

    // CURRENT_TIMESTAMP is the process's local time. The provider takes a zone displacement as an interval, not a zone name.
    public override string CurrentUtcTimestampExpression =>
        "CAST(CURRENT_TIMESTAMP AT TIME ZONE INTERVAL '0:00' HOUR TO MINUTE AS TIMESTAMP)";

    /// <summary>
    /// Confirmed via <c>pengdows.flatfile/FlatFileConnectionStringBuilder.cs</c>'s own
    /// <c>KeyApplicationName</c> constant and <c>ApplicationName</c> property — a real, recognized
    /// keyword, not a guess. Without this set, reader/writer connection strings would be
    /// identical and collapse into one shared pool (the same bug class Access's
    /// <c>ReadOnlyPoolDiscriminatorSettingName</c> fix addressed, but avoided here entirely since
    /// FlatFile's own driver already supports the standard mechanism).
    /// </summary>
    public override string? ApplicationNameSettingName => "applicationName";

    /// <summary>
    /// pengdows.flatfile is a custom, in-process, file-based provider with no network handshake
    /// and no real connection pool to configure — architecturally identical to why
    /// <see cref="DuckDbDialect"/>'s equivalent is <see langword="false"/>.
    /// </summary>
    public override bool SupportsExternalPooling => false;

    /// <summary>
    /// Confirmed via <c>pengdows.flatfile/FlatFileConnectionStringBuilder.cs</c>'s own
    /// <c>KeyReadOnly</c> constant and <c>ReadOnly</c> property
    /// (<c>SetOrRemove(KeyReadOnly, value ? "true" : null)</c>) — a real, hard-enforced keyword:
    /// any mutating statement (DML/DDL) against a connection carrying this is rejected
    /// immediately by the provider itself, not just by pengdows.crud's own pre-flight checks.
    /// </summary>
    public override string? GetReadOnlyConnectionParameter() => "readonly=true";

    /// <summary>
    /// pengdows.flatfile binds the ISO SQL <c>:name</c> host-parameter form: <c>pengdows.sql/SqlLexer.cs</c>
    /// emits a <c>NamedParameter</c> token for <c>:</c> followed by a letter or underscore, and
    /// <c>BoundPredicateEvaluator.ResolveParameter</c> matches the bare name against
    /// <c>DbParameter.ParameterName</c> case-insensitively (so a name may be repeated). Positional
    /// <c>?</c> also works, but one statement cannot mix the two (<c>SqlBinder.BindParameter</c>),
    /// and <c>@name</c>/<c>$1</c> are rejected as vendor syntax. The old README line "positional
    /// ? only" was stale. Being a named-parameter dialect also turns off the ODBC-style common
    /// conversions (bool to Int16, Guid to string, DateTimeOffset to UTC DateTime): the provider's
    /// <c>ClrTypeMap</c> handles bool/Guid/DateTimeOffset natively, and a BOOLEAN column rejects
    /// an Int16 <c>1</c>.
    /// </summary>
    public override bool SupportsNamedParameters => true;

    // TIME WITH TIME ZONE: the engine stores it as DateTimeOffset and keeps the offset (pengdows.flatfile 0.2.1-preview.24),
    // so a DateTimeOffset declared as a time binds as that value rather than being refused as a TimeOnly.
    public override DbParameter CreateDbParameter<T>(string? name, DbType type, T value)
    {
        if (type == DbType.Time && value is DateTimeOffset zonedTime)
        {
            return base.CreateDbParameter<object?>(name, DbType.DateTimeOffset, zonedTime);
        }

        return base.CreateDbParameter(name, type, value);
    }

    // DATE and TIME bind as DateTime and TimeSpan, as on every other dialect: pengdows.flatfile 0.2.1-preview.2 and
    // preview.5 store those however the parameter is typed, and preview.5 refuses DateOnly/TimeOnly parameters
    // (confirmed live 2026-10-23; pengdows/pengdows.flatfile#1 accepts them again).

    // GEN-001: no IDENTITY/RETURNING/last-id function, but ISO sequences. Confirmed against
    // pengdows.flatfile 0.2.1-preview.2: VALUES (NEXT VALUE FOR "seq") returns the next value and an
    // explicit id in the INSERT overrides the column's DEFAULT NEXT VALUE FOR.
    // A TimeSpan outside a day is the driver's to refuse: 0.2.1-preview.6 refuses it and writes nothing (preview.2 to .5
    // wrote it and then failed every read of the table; pengdows/pengdows.flatfile#1).

    public override GeneratedKeyPlan GetGeneratedKeyPlan() => GeneratedKeyPlan.PrefetchSequence;

    public override string GetSequenceNextValQuery(string sequenceName) =>
        $"VALUES (NEXT VALUE FOR {WrapObjectName(sequenceName)})";

    /// <summary>
    /// See <see cref="SupportsNamedParameters"/>: <c>:name</c>, the same marker as Oracle.
    /// </summary>
    public override string ParameterMarker => ":";

    /// <summary>
    /// <c>pengdows.sql/SqlParser.cs</c> parses the SQL-92 <c>SAVEPOINT name</c>,
    /// <c>RELEASE SAVEPOINT name</c> and <c>ROLLBACK TO SAVEPOINT name</c> forms (regular or
    /// delimited identifier), and <c>DefaultFlatFileQueryExecutor</c> routes them to
    /// <c>FlatFileTransaction.Save/Release/Rollback(name)</c>, which undo staged DML and DDL
    /// backups since the savepoint. The base ANSI SQL text and full
    /// <see cref="SqlDialect.SavepointCapabilities"/> (Create|Rollback|Release) apply unchanged.
    /// </summary>
    public override bool SupportsSavepoints => true;

    /// <summary>
    /// <c>pengdows.sql/SqlParser.cs</c> parses the SQL:2008 <c>OFFSET n ROWS FETCH {FIRST|NEXT} n ROWS
    /// ONLY</c> tail (<c>ParseOffset</c>/<c>ParseFetchFirst</c>) and has no <c>LIMIT</c> clause: the
    /// real provider rejects <c>SELECT * FROM t LIMIT 1</c> ("Expected token 'EndOfInput' ... found
    /// 'NumericLiteral'"). <see cref="SqlDialect.AppendPaging"/> already emits OFFSET/FETCH because
    /// <see cref="SqlDialect.SupportsOffsetFetch"/> is true.
    /// </summary>
    public override bool SupportsLimitOffset => false;

    /// <summary>
    /// The base query ends in the generic <c>LIMIT 1</c>, which pengdows.flatfile rejects (see
    /// <see cref="SupportsLimitOffset"/>); use the standard <c>FETCH FIRST 1 ROWS ONLY</c>.
    /// </summary>
    public override string GetNaturalKeyLookupQuery(string tableName, string idColumnName,
        IReadOnlyList<string> columnNames, IReadOnlyList<string> parameterNames)
    {
        var query = base.GetNaturalKeyLookupQuery(tableName, idColumnName, columnNames, parameterNames);
        return query.Replace(" LIMIT 1", " FETCH FIRST 1 ROWS ONLY", StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>pengdows.sql/SqlParser.cs</c> <c>ParseMerge</c> implements SQL:2003 MERGE with a
    /// <c>USING (VALUES ...) AS s (cols)</c> source, <c>WHEN MATCHED [AND cond]</c> and
    /// <c>WHEN NOT MATCHED THEN INSERT</c>; the single-row, multi-row and version-guarded forms
    /// that <c>BuildUpsert</c>/<c>BuildBatchUpsert</c> emit all run against the real provider. The
    /// base derived this from <c>MaxSupportedStandard</c> (Sql92 for FlatFile), so upserts threw.
    /// There is no <c>ON CONFLICT</c>, <c>ON DUPLICATE KEY</c> or <c>RETURNING</c>.
    /// </summary>
    public override bool SupportsMerge => true;

    /// <summary>
    /// <c>ParseMerge</c>'s <c>UPDATE SET</c> takes a bare column name (<c>ExpectIdentifier</c> then
    /// <c>Equals</c>); <c>SET t.name = ...</c> fails with "Expected token 'Equals' ... found
    /// 'Dot'". Same as PostgreSQL/DuckDB.
    /// </summary>
    public override bool MergeUpdateRequiresTargetAlias => false;

    /// <summary>
    /// <c>CREATE SCHEMA</c> and schema-qualified <c>"s"."t"</c> names work in DDL, DML and MERGE
    /// against the real provider (directory mode keeps a directory per schema). With the base
    /// <see langword="false"/>, <c>[Table(name, schema)]</c> silently lost its schema and hit a
    /// same-named table in the default schema.
    /// </summary>
    public override bool SupportsNamespaces => true;

    // Reporting-only capability flags. The base derives them from MaxSupportedStandard, which is
    // Sql92 for FlatFile (ServerVersion "1.0", no version map), so every post-92 feature read
    // false. Each true value was run against the real provider: WITH / WITH RECURSIVE,
    // ROW_NUMBER() OVER, NTH_VALUE with a ROWS frame, TRUNCATE TABLE, JSON_VALUE, JSON_TABLE,
    // JSON_OBJECT/JSON_ARRAY, CREATE TYPE. The Sql99+ features it lacks stay false through the
    // same Sql92 derivation: SIMILAR TO is rejected, and there is no ARRAY or XML type, no
    // triggers, no MATCH_RECOGNIZE and no FOR SYSTEM_TIME.
    public override bool SupportsCommonTableExpressions => true;
    public override bool SupportsWindowFunctions => true;
    public override bool SupportsEnhancedWindowFunctions => true;
    public override bool SupportsTruncateTable => true;
    public override bool SupportsJsonTypes => true;
    public override bool SupportsJsonTable => true;
    public override bool SupportsSqlJsonConstructors => true;
    public override bool SupportsUserDefinedTypes => true;

    private const string SetTransactionReadOnlySql = "SET TRANSACTION READ ONLY";

    /// <summary>
    /// <c>TransactionCharacteristicsExecutor</c> applies <c>SET TRANSACTION READ ONLY</c> to the
    /// current <c>FlatFileTransaction</c>, after which <c>DefaultFlatFileQueryExecutor</c> rejects
    /// every mutating statement. The setting belongs to that one transaction (each BEGIN creates a
    /// new <c>FlatFileTransaction</c>), so no reset SQL is needed. SingleWriter reads already use
    /// <c>readonly=true</c> connections; this also covers a read-only transaction on a writer
    /// connection (SingleConnection mode).
    /// </summary>
    public override bool SupportsReadOnlyTransactions => true;

    /// <inheritdoc cref="SupportsReadOnlyTransactions"/>
    protected override string? ReadOnlyTransactionSql => SetTransactionReadOnlySql;

    /// <summary>
    /// pengdows.flatfile has no stored-procedure/trigger/control-flow support at all (confirmed:
    /// its README lists this under "Not supported"). <see cref="ProcWrappingStyle.None"/> is the
    /// base default already, but this override documents that the value was verified, not left
    /// unexamined.
    /// </summary>
    public override ProcWrappingStyle ProcWrappingStyle => ProcWrappingStyle.None;

    /// <summary>
    /// pengdows.flatfile is an embedded, per-directory file engine with no server process — the
    /// same classification as SQLite/DuckDB, not a client-server RDBMS.
    /// </summary>
    public override bool IsClientServerDatabase => false;

    /// <summary>
    /// <c>FlatFileConnection.Open</c> acquires <c>ConnectionWriteLock</c> for every non-readonly
    /// connection: one writer per directory (or per file in single-file mode). A second in-process
    /// writer waits <c>connectionTimeout</c> (default 5 s) and then throws
    /// <see cref="TimeoutException"/>; a writer in another process is refused outright. Readonly
    /// connections never take the lock. That is the SQLite/DuckDB single-writer constraint.
    /// </summary>
    public override bool IsEmbeddedSingleWriterEngine => true;

    /// <summary>
    /// Same policy as SQLite/DuckDB (<see cref="SqlDialect.CoerceEmbeddedSingleWriterMode"/>): Best,
    /// Standard and PreventDatabaseUnload become SingleWriter, so writes are serialized by the
    /// governor and reads use <c>readonly=true</c> connections that skip the write lock. Standard is
    /// not honored because concurrent writers queue inside <c>Open()</c> and time out, and every
    /// Standard read would also take the write lock. A PreventDatabaseUnload sentinel would hold the
    /// write lock for the context's lifetime. pengdows.flatfile has no in-memory mode (every
    /// connection names a <c>path</c> or <c>file</c>), so <see cref="SqlDialect.DetectInMemoryKind"/>
    /// keeps its <see cref="InMemoryKind.None"/> default.
    /// </summary>
    public override (DbMode Mode, string Reason) CoerceConnectionMode(DbMode requested, string? connectionString,
        bool isLocalDb) =>
        CoerceEmbeddedSingleWriterMode(requested, DetectInMemoryKind(connectionString));

    /// <summary>
    /// Verified: pengdows.flatfile's SQL parser (<c>pengdows.sql/SqlParser.cs</c>) genuinely
    /// parses an <c>IF EXISTS</c> clause on <c>DROP TABLE</c>/<c>DROP VIEW</c>/<c>DROP INDEX</c>
    /// (see its <c>SqlAst.cs</c> <c>IfExists</c> properties), so the base <c>true</c> default is
    /// confirmed correct here rather than inherited blind.
    /// </summary>
    public override bool SupportsDropTableIfExists => true;

    /// <summary>
    /// <c>SELECT version()</c> — the base <see cref="SqlDialect.GetDatabaseVersionAsync"/> fallback
    /// when a dialect doesn't override <see cref="GetVersionQuery"/> — is not a SQL-standard
    /// function; it happens to work for Postgres-family and DuckDB engines because they each
    /// implement it as a real builtin (see <see cref="DuckDbDialect.GetVersionQuery"/>), not because
    /// any standard guarantees it. pengdows.flatfile's SQL grammar has no <c>version()</c> function
    /// at all, so that guess would simply fail against a real flatfile connection. Its ADO.NET
    /// provider instead exposes version the idiomatic ADO.NET way — <c>FlatFileConnection.ServerVersion</c>
    /// (currently hardcoded to <c>"1.0"</c>) — so read that directly instead of executing SQL.
    /// </summary>
    internal override Task<string> GetDatabaseVersionCoreAsync(ITrackedConnection connection, bool useAsync)
    {
        return Task.FromResult(connection.ServerVersion);
    }

    /// <summary>
    /// pengdows.flatfile's <c>FlatFileException.SqlState</c> deliberately uses the real ANSI SQL
    /// class-23 codes a server-based database would report (see pengdows.flatfile's own CLAUDE.md
    /// "Constraint Violations" section and <c>FlatFileException.cs</c>'s file-level remarks) —
    /// exactly so a consumer like this dialect can classify it via SqlState alone, the same pattern
    /// PostgreSqlDialect already uses for its own identical code set. The base
    /// SqlDialect.IsXxxViolation overrides only match message text ("foreign key", "not null",
    /// etc.), which FlatFileException's actual messages don't contain, so without these overrides
    /// every FlatFile constraint violation fell through to a generic, unclassified exception.
    /// </summary>
    public override bool IsUniqueViolation(DbException ex) =>
        HasSqlState(ex, "23505");

    /// <inheritdoc cref="IsUniqueViolation"/>
    public override bool IsForeignKeyViolation(DbException ex) =>
        HasSqlState(ex, "23503");

    /// <inheritdoc cref="IsUniqueViolation"/>
    public override bool IsNotNullViolation(DbException ex) =>
        HasSqlState(ex, "23502");

    /// <inheritdoc cref="IsUniqueViolation"/>
    public override bool IsCheckConstraintViolation(DbException ex) =>
        HasSqlState(ex, "23514");

    /// <summary>
    /// pengdows.flatfile (0.2.1-preview.1+) raises <c>FlatFileException</c> with standard SQLSTATEs:
    /// 25006 (read-only SQL transaction: a write on a readonly connection or in a READ ONLY
    /// transaction) and HYT00 (timeout expired: waiting for the single-writer lock, or for a
    /// consistent read snapshot). Connection-class 08xxx is handled by FlatFileExceptionTranslator.
    /// </summary>
    protected override bool TryClassifyProviderException(DbException ex, out DbErrorCategory category)
    {
        switch (TryGetProviderSqlState(ex))
        {
            case "25006":
                category = DbErrorCategory.ReadOnlyViolation;
                return true;
            case "HYT00":
                category = DbErrorCategory.Timeout;
                return true;
            default:
                return base.TryClassifyProviderException(ex, out category);
        }
    }

    // Isolation mapping (DEC-010; was IsolationResolver's per-database switch, same names as 3.0).
    internal override HashSet<IsolationLevel> GetSupportedIsolationLevels(bool allowSnapshotIsolation) =>
        new HashSet<IsolationLevel>
        {
            IsolationLevel.ReadUncommitted,
            IsolationLevel.ReadCommitted,
            IsolationLevel.RepeatableRead
        };

    internal override Dictionary<IsolationProfile, IsolationLevel> GetIsolationProfileMapping(bool allowSnapshotIsolation) =>
        new Dictionary<IsolationProfile, IsolationLevel>
        {
            [IsolationProfile.SafeNonBlockingReads] = IsolationLevel.RepeatableRead,
            [IsolationProfile.StrictConsistency] = IsolationLevel.RepeatableRead,
            [IsolationProfile.FastWithRisks] = IsolationLevel.ReadUncommitted
        };

    // REV-039: the translator for this database's provider exceptions; no type mappings or
    // value formats of its own.
    internal static DatabaseTraits CreateFlatFileTraits() =>
        new(SupportedDatabase.FlatFile, new FlatFileExceptionTranslator())
        {
            // pengdows.flatfile parses an INTERVAL value as a TimeSpan and refuses ISO 8601 text (confirmed live, 2026-11-07), so a
            // day-time interval is bound as its TimeSpan; reads take it back as one.
            IntervalFormat = IntervalWireFormat.DayTimeSpan,
            IntervalReadsAsTextWhenTimeSpan = true,
        };
}
