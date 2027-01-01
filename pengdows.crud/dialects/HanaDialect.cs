// =============================================================================
// FILE: HanaDialect.cs
// PURPOSE: SAP HANA (column-store, in-memory RDBMS) dialect implementation.
//
// AI SUMMARY:
// - Backported from pengdows.crud 3.0 (same live-verification trail applies) to this
//   non-breaking 2.0.6 patch line. Isolation-level data is dialect-owned as on 3.0
//   (GetSupportedIsolationLevels/GetIsolationProfileMapping, below; DEC-010), and advisory
//   exception-category classification lives in SqlDialect.cs's own private
//   TryClassifyProviderException switch, since 2.0.6 predates 3.0's dialect-owned refactors for
//   both.
// - LIVE-VERIFIED end-to-end against a real saplabs/hanaexpress 2.00.088.00.1760424921
//   container (HXE) run by hand via Docker, using both the bundled hdbsql client and the real
//   Sap.Data.Hana.Net.v8.0 2.29.27 ADO.NET driver: identifier case folding, LIMIT/OFFSET paging,
//   MERGE INTO, IDENTITY + CURRENT_IDENTITY_VALUE(), stored procedure CALL syntax, savepoints,
//   isolation level acceptance, and live constraint-violation exception shapes all confirmed.
// - Driver: Sap.Data.Hana.Net.v8.0 (SAP-published, public NuGet.org, SAP Developer License
//   Agreement 3.2). Factory: Sap.Data.Hana.HanaFactory.Instance. GetSchema("DataSourceInformation")
//   reports DataSourceProductName = "HANA", ParameterMarkerFormat = "?".
// - Docker/CI: NOT wired into the always-on testbed matrix. saplabs/hanaexpress documents
//   16-32GB RAM for a working container — opt-in for resource reasons (INCLUDE_SAPHANA=true).
// - Parameters: positional "?" only, no named-parameter support — matches Informix's shape.
// - Identifier quoting: ANSI double quotes. CONFIRMED live: an unquoted identifier folds to
//   uppercase; a quoted one preserves exact case. Same behavior as Oracle.
// - Pagination: LIMIT n OFFSET m, CONFIRMED live. The SQL:2008 "OFFSET n ROWS FETCH NEXT m ROWS
//   ONLY" form is CONFIRMED REJECTED — do not assume Db2/SQL-Server-style paging.
// - MERGE: MERGE INTO ... WHEN MATCHED/WHEN NOT MATCHED is supported, CONFIRMED live for both
//   branches, but the base RenderMergeSource's "USING (VALUES (...)) AS s (...)" row-constructor
//   shape is CONFIRMED REJECTED. Overridden here with an Oracle/DUAL-shaped
//   "USING (SELECT ... FROM DUMMY) s" source, which IS accepted.
// - Batch insert: CONFIRMED live that the ANSI multi-row VALUES clause is rejected — same
//   limitation as Firebird/InterBase/Informix/Access/Sybase ASE. Falls back to one INSERT per entity.
// - Generated keys: IDENTITY column plus "SELECT CURRENT_IDENTITY_VALUE() FROM DUMMY"
//   immediately after INSERT on the same connection, CONFIRMED live. CompoundStatement was
//   CONFIRMED REJECTED live (HANA does not support multiple semicolon-separated statements in a
//   single command), so this is GeneratedKeyPlan.SessionScopedFunction: the gateway pins one
//   connection for the INSERT and the id query (GEN-001).
// - Procedures: CALL proc(args) via SQLSCRIPT, CONFIRMED live including an OUT parameter.
// - Savepoints: SAVEPOINT / ROLLBACK TO SAVEPOINT / RELEASE SAVEPOINT all CONFIRMED live inside
//   a real transaction (unlike Oracle, which has no RELEASE SAVEPOINT at all).
// - DROP TABLE IF EXISTS: CONFIRMED REJECTED, same limitation as Oracle.
// - Isolation levels: HanaConnection.BeginTransaction accepted ReadUncommitted, ReadCommitted,
//   RepeatableRead, and Serializable without error (Snapshot was correctly rejected by the
//   driver itself) — CONFIRMED live. Whether ReadUncommitted delivers genuine dirty reads on the
//   server, versus a silent upgrade to ReadCommitted, was NOT verified.
// - Exception classification: CONFIRMED live via a real HanaException that
//   HanaException.ErrorCode is *always* the generic COM HRESULT -2147467259 regardless of
//   violation kind, and HanaException.SqlState is an *empty string* for every violation kind
//   except unique (which the driver leaves at "23000") — neither is usable for classification
//   via the .NET driver. The only reliable discriminator is HanaException.NativeError, which the
//   framework's shared error-code extraction already finds via reflection (probes
//   "Number" -> "SqliteErrorCode" -> "NativeError" in that order). Real codes captured live: 301
//   (unique), 461 (FK on insert/update, parent missing), 462 (FK on delete/update, dependent
//   child still exists), 287 (NOT NULL), 677 (CHECK). Deadlock (133) and lock-wait-timeout (131)
//   are sourced from SAP's own HANA Lock Analysis FAQ (KBA 1999998), not live-reproduced
//   (requires two contending sessions).
// - GUIDs: HanaDbType has no native UUID-style member — confirmed by enumerating the real enum.
//   Stored as a client-generated hyphenated string.
// - Pool discriminator: no ApplicationName-equivalent keyword exists on the real
//   Sap.Data.Hana.HanaConnectionStringBuilder (72 properties inspected via reflection).
//   "ConnectionTimeout=15" was chosen and CONFIRMED LIVE — 15 is this property's own compiled-in
//   default, so setting it explicitly is guaranteed behaviorally inert by construction.
// - Read-only transactions: "SET TRANSACTION READ ONLY" genuinely works — CONFIRMED LIVE that a
//   write attempted afterward fails with NativeError 129, while a read inside the same
//   read-only transaction succeeds normally.
//   CRITICAL companion finding: the read-only flag is STICKY at the session level — it persists
//   past COMMIT and affects the NEXT transaction on the same physical connection. CONFIRMED live
//   by direct reproduction. Fixed via GetBaseSessionSettings() returning
//   "SET TRANSACTION READ WRITE" as a per-checkout reset — CONFIRMED LIVE both that this
//   statement is safe to run as a bare preamble with no active transaction and that running it
//   after a stuck read-only commit correctly restores write access for the next transaction.
// =============================================================================

using System.Data;
using System.Data.Common;
using Microsoft.Extensions.Logging;
using pengdows.crud.@internal;
using pengdows.crud.enums;
using pengdows.crud.types.valueobjects;
using pengdows.crud.types;
using pengdows.crud.exceptions.translators;
using pengdows.crud.infrastructure;

namespace pengdows.crud.dialects;

/// <summary>
/// SAP HANA dialect.
/// </summary>
/// <remarks>
/// <para>
/// <strong>UPSERT:</strong> Uses MERGE INTO with a "USING (SELECT ... FROM DUMMY) s" source
/// (HANA rejects the VALUES-row-constructor source shape outright).
/// </para>
/// <para>
/// <strong>Parameters:</strong> Positional "?" only, no named-parameter support.
/// </para>
/// </remarks>
internal sealed class HanaDialect : SqlDialect
{
    internal override bool EnforcesReadOnlyTransactions => true;

    internal HanaDialect(DbProviderFactory factory, ILogger logger)
        : base(factory, logger)
    {
    }

    public override SupportedDatabase DatabaseType => SupportedDatabase.SapHana;

    // GEN-001: the INSERT and CURRENT_IDENTITY_VALUE() run on one connection the gateway pins.
    public override GeneratedKeyPlan GetGeneratedKeyPlan() => GeneratedKeyPlan.SessionScopedFunction;

    public override string GetLastInsertedIdQuery() => "SELECT CURRENT_IDENTITY_VALUE() FROM DUMMY";

    // Positional-only parameter markers; confirmed live via DataSourceInformation
    // (ParameterMarkerFormat == "?") and a real positional INSERT.
    public override string ParameterMarker => "?";
    // SAP HANA rejects a SELECT with no FROM; DUMMY is its one-row table (HARN-011).
    public override string SelectWithoutTableSuffix => " FROM DUMMY";
    // CURRENT_TIMESTAMP is the server's local time.
    public override string CurrentUtcTimestampExpression => "CURRENT_UTCTIMESTAMP";
    public override bool SupportsNamedParameters => false;

    // Confirmed via DataSourceInformation.ParameterNameMaxLength.
    public override int ParameterNameMaxLength => 128;

    // Schema-qualified object names are real and documented (SYSTEM.TABLE, etc.); unquoted
    // schema/table names fold to uppercase, quoted ones are case-sensitive (confirmed live —
    // see file-level AI SUMMARY).
    public override bool SupportsNamespaces => true;

    // CONFIRMED live: HANA rejects the SQL:2008 "OFFSET n ROWS FETCH NEXT m ROWS ONLY" form
    // outright, but accepts MySQL/PostgreSQL-style "LIMIT m OFFSET n".
    public override bool SupportsOffsetFetch => false;
    public override bool SupportsLimitOffset => true;

    // CONFIRMED live: MERGE INTO ... WHEN MATCHED/WHEN NOT MATCHED works for both branches, but
    // only with a SELECT-based (not VALUES-based) USING source — see RenderMergeSource below.
    public override bool SupportsMerge => true;

    // CONFIRMED live: the ANSI multi-row VALUES clause is rejected. Falls back to one
    // BuildCreate per entity, the same safe path Firebird/InterBase/Informix/Access/Sybase ASE use.
    public override bool SupportsBatchInsert => false;

    // CONFIRMED live: CALL proc(?, ?) with an OUT parameter executes correctly.
    public override ProcWrappingStyle ProcWrappingStyle => ProcWrappingStyle.Call;

    // CONFIRMED live: GENERATED BY DEFAULT AS IDENTITY on a column-store table.
    public override bool SupportsIdentityColumns => true;

    // CONFIRMED live: "DROP TABLE IF EXISTS" is rejected outright, same limitation as Oracle.
    public override bool SupportsDropTableIfExists => false;

    // CONFIRMED live: SAVEPOINT / ROLLBACK TO SAVEPOINT / RELEASE SAVEPOINT all succeed inside a
    // real transaction — full capability set, unlike Oracle (no RELEASE SAVEPOINT at all).
    public override bool SupportsSavepoints => true;

    // GUIDs stored as CHAR(36)/VARCHAR(36) strings (client-generated) — HanaDbType has no
    // native UUID-shaped member.
    protected override GuidStorageFormat GuidFormat => GuidStorageFormat.String;

    // NUMBER and DECIMAL columns take a wide integer as its decimal text; a BigInteger parameter is not a type HANA's
    // provider binds, and the statement templates fail without this ("The parameter data type of BigInteger is invalid").
    internal override bool BindsWideIntegersAsText => true;

    // HanaParameter rejects DbType.Object ("No mapping exists from DbType Object to a known
    // HanaDbType", confirmed live, TYPE-002); the driver infers the type from the value.
    internal override bool AssignsObjectDbType => false;

    // HanaParameter rejects DbType.SByte and the unsigned DbTypes ("No mapping exists from DbType
    // SByte to a known HanaDbType", confirmed live); they bind widened to a signed type.
    internal override bool BindsSByteAndUnsignedNatively => false;

    // TIME holds only a time of day: a TimeSpan of 1.00:00:00 was stored as 00:00:00, silently
    // (confirmed live), so one outside a day is rejected before binding.
    internal override bool TimeColumnHoldsOnlyATimeOfDay => true;

    // TYPE-022, confirmed live (HANA Express, Sap.Data.Hana.Net 2.29): TIMESTAMP holds 7 fractional
    // digits (a .NET tick) but the driver truncates a DateTime to microseconds on write and on read.
    // Seven-digit text converts into TIMESTAMP exactly and into SECONDDATE/DATE as the typed value did,
    // in writes and WHERE alike; gateway reads select TO_VARCHAR(..., 'FF7') (RenderColumnSelect).
    public override DbParameter CreateDbParameter<T>(string? name, DbType type, T value)
    {
        // TYPE-020: an array is bound as its JSON text (the driver refuses array parameters); build
        // the ARRAY with ARRAY(SELECT V FROM JSON_TABLE(?, ...) ORDER BY O), as the gateways do.
        if (value is Array array and not byte[] && ArrayElementSqlType(array.GetType()) != null)
        {
            return base.CreateDbParameter<object?>(name, DbType.String, pengdows.crud.types.coercion.JsonCoercion.GetJsonText(array));
        }

        // Live (HANA Express, Sap.Data.Hana.Net 2.29.27): a zero-length byte[] bound as a binary parameter makes the driver's
        // next binary bind on the same connection crash the process (a native write through a null pointer). An empty
        // binary goes as an empty text parameter instead; the column's CAST(? AS BLOB) still stores an empty BLOB.
        if (type == DbType.Binary && value is byte[] { Length: 0 })
        {
            return base.CreateDbParameter<object?>(name, DbType.String, string.Empty);
        }

        if (type is DbType.DateTime or DbType.DateTime2)
        {
            var text = TimestampText(value, "yyyy-MM-dd HH:mm:ss.fffffff");
            if (text != null)
            {
                return base.CreateDbParameter<object?>(name, DbType.String, text);
            }
        }

        return base.CreateDbParameter(name, type, value);
    }

    // ── ARRAY columns (TYPE-020), confirmed live (HANA Express 2.00.088, Sap.Data.Hana.Net 2.29): the
    // driver refuses array parameters and HANA converts no text or binary into an ARRAY, but an ARRAY
    // subquery over JSON_TABLE builds one from a single JSON text parameter, in INSERT, UPDATE and both
    // MERGE arms, null elements and empty arrays included. JSON_TABLE types only INT, BIGINT, DOUBLE,
    // DECIMAL, (N)VARCHAR and date/time columns, and HANA converts INT into a SMALLINT element and
    // DOUBLE into REAL. Reads decode the driver's bytes (HanaArrayCoercion).
    private const string ArrayMarker = "\u0001pengdows:hana:array";
    private const string ArrayOpen = "ARRAY(SELECT ";
    private const string ArrayJsonSource = "JSON_TABLE(";
    private const string ArraySuffix = ") ORDER BY O)";

    private static string? ArrayElementSqlType(Type arrayType)
    {
        if (!arrayType.IsArray || arrayType == typeof(byte[]))
        {
            return null;
        }

        var element = arrayType.GetElementType()!;
        element = Nullable.GetUnderlyingType(element) ?? element;
        return element == typeof(int) || element == typeof(short) ? "INT"
            : element == typeof(long) ? "BIGINT"
            : element == typeof(double) || element == typeof(float) ? "DOUBLE"
            : element == typeof(string) ? "NVARCHAR(5000)"
            : null;
    }

    private static string? ArrayElementSqlType(IColumnInfo column) =>
        column.IsJsonType ? null : ArrayElementSqlType(column.PropertyInfo.PropertyType);

    private static bool IsSpatial(IColumnInfo column) =>
        typeof(types.valueobjects.SpatialValue).IsAssignableFrom(
            Nullable.GetUnderlyingType(column.PropertyInfo.PropertyType) ?? column.PropertyInfo.PropertyType);

    // DRY-023, confirmed live: plain WKB carries no SRID, so an ST_GEOMETRY(4326) column refused
    // every write ("The geometry's SRID (0) does not match the column's SRID (4326)") and reads came
    // back with SRID 0. The converter sends EWKB, always SRID-flagged (ST_GeomFromEWKB refuses it
    // otherwise, even for SRID 0, and passes NULL through), and reads select ST_AsEWKB().
    public override bool RendersColumnArgument(IColumnInfo column) =>
        IsSpatial(column) || ArrayElementSqlType(column) != null || base.RendersColumnArgument(column);

    public override string RenderColumnArgument(string parameterMarker, IColumnInfo column) =>
        IsSpatial(column)
            ? string.Concat("ST_GeomFromEWKB(", parameterMarker, ")")
            : ArrayElementSqlType(column) is { } elementType
                ? string.Concat("ARRAY(SELECT ", ArrayElementValue(column), " FROM JSON_TABLE(", parameterMarker, ", '$[*]' COLUMNS (O FOR ORDINALITY, V ", elementType, " PATH '$')", ArraySuffix)
                : base.RenderColumnArgument(parameterMarker, column);

    // The subquery's column names the array's element type. JSON_TABLE types no SMALLINT or REAL column, so a short or float
    // element is cast from the INT or DOUBLE JSON_TABLE gives it.
    private static string ArrayElementValue(IColumnInfo column) =>
        ArrayElementCast(column) is { } cast ? string.Concat("CAST(V AS ", cast, ")") : "V";

    private static string? ArrayElementCast(IColumnInfo column)
    {
        var element = column.PropertyInfo.PropertyType.GetElementType();
        element = element is null ? null : Nullable.GetUnderlyingType(element) ?? element;
        return element == typeof(short) ? "SMALLINT" : element == typeof(float) ? "REAL" : null;
    }

    internal override bool MarksColumnParameter(IColumnInfo column) =>
        ArrayElementSqlType(column) != null || base.MarksColumnParameter(column);

    public override void MarkColumnParameter(DbParameter parameter, IColumnInfo column)
    {
        base.MarkColumnParameter(parameter, column);
        if (ArrayElementSqlType(column) == null)
        {
            return;
        }

        if (parameter.Value is Array array and not byte[])
        {
            parameter.DbType = DbType.String;
            parameter.Value = pengdows.crud.types.coercion.JsonCoercion.GetJsonText(array);
        }

        parameter.SourceColumn = ArrayMarker;
    }

    internal override bool PreparesCommands => true;

    // No expression keeps a NULL array NULL (JSON_TABLE over NULL is an empty array, and HANA has no
    // typed NULL ARRAY literal, confirmed live), so a null value's ARRAY(...) becomes NULL here and its
    // parameter is dropped. The gateways render the expression, so its text is known.
    // The start of the ARRAY(SELECT <element> FROM JSON_TABLE(?...) the marker is the JSON of. The element is any expression
    // (V, or CAST(V AS SMALLINT) for a SMALLINT array), so the match is on the structure, not on one element's text.
    private static bool TryFindArrayOpen(string text, int marker, out int open)
    {
        open = -1;
        var jsonStart = marker - ArrayJsonSource.Length;
        if (jsonStart < 0 || string.CompareOrdinal(text, jsonStart, ArrayJsonSource, 0, ArrayJsonSource.Length) != 0)
        {
            return false;
        }

        open = text.LastIndexOf(ArrayOpen, jsonStart, StringComparison.Ordinal);
        if (open < 0)
        {
            return false;
        }

        // Between the open and the JSON source there is the element, then " FROM ".
        var between = text.AsSpan(open, jsonStart - open);
        return between.EndsWith(" FROM ", StringComparison.Ordinal);
    }

    internal override ValueTask PrepareCommandAsync(DbCommand command, CancellationToken cancellationToken)
    {
        for (var i = command.Parameters.Count - 1; i >= 0; i--)
        {
            var parameter = command.Parameters[i];
            if (parameter.SourceColumn != ArrayMarker || parameter.Value is not (null or DBNull))
            {
                continue;
            }

            var text = command.CommandText;
            var marker = SqlStatementScanner.FindPositionalMarker(text, i);
            if (!TryFindArrayOpen(text, marker, out var open))
            {
                continue;
            }

            var end = text.IndexOf(ArraySuffix, marker, StringComparison.Ordinal);
            if (end < 0)
            {
                continue;
            }

            ReplaceArgumentWithNull(command, i, open, end + ArraySuffix.Length);
        }

        return default;
    }
    internal override string RenderColumnSelect(string columnReference, string wrappedName, IColumnInfo column) =>
        IsSpatial(column)
            ? $"{columnReference}.ST_AsEWKB() AS {wrappedName}"
            : column.DbType is DbType.DateTime or DbType.DateTime2
                ? $"TO_VARCHAR({columnReference}, 'YYYY-MM-DD HH24:MI:SS.FF7') AS {wrappedName}"
                : columnReference;

    /// <summary>
    /// HANA rejects the base "USING (VALUES (...)) AS s (col1, col2, ...)" row-constructor MERGE
    /// source outright (CONFIRMED live), but accepts an Oracle/DUAL-shaped
    /// "USING (SELECT ... FROM DUMMY) s" derived table.
    /// </summary>
    public override string RenderMergeSource(IReadOnlyList<IColumnInfo> columns,
        IReadOnlyList<string> parameterNames)
    {
        return RenderSelectMergeSource(columns, parameterNames, " FROM DUMMY", " s");
    }

    private protected override string MergeSourceValue(string placeholder, IColumnInfo column)
    {
        // Spatial columns too: bound bytes go into ST_GEOMETRY/ST_POINT from a plain INSERT but not
        // from this source ("The geometry data is corrupt", HANA-001); the constructor works.
        if (RendersColumnArgument(column))
        {
            return RenderColumnArgument(placeholder, column);
        }

        if (column.DbType == DbType.Binary)
        {
            // CONFIRMED live (HANA-001): an untyped "? AS col" here is typed as text, so a byte[]
            // fails into VARBINARY/BINARY; CAST(? AS BLOB) round-trips into VARBINARY, BINARY and
            // BLOB, with no VARBINARY length cap.
            return string.Concat("CAST(", placeholder, " AS BLOB)");
        }

        return placeholder;
    }

    public override string GetVersionQuery()
    {
        return "SELECT VERSION FROM SYS.M_DATABASE";
    }

    // CONFIRMED live (real container): no ApplicationName-equivalent keyword exists on the real
    // Sap.Data.Hana.HanaConnectionStringBuilder (72 properties inspected via reflection).
    // "ConnectionTimeout" was chosen and CONFIRMED LIVE via the actual production mechanism
    // (ConnectionPoolingConfiguration.ApplyPoolDiscriminator's generic DbConnectionStringBuilder,
    // NOT the HANA-specific typed builder — the typed builder canonicalizes away any property
    // explicitly set to its own default value, which would silently produce an identical
    // connection string and defeat a discriminator built that way): the resulting string
    // genuinely contains "ConnectionTimeout=15" as literal text, and HanaConnection connects
    // successfully with it. 15 is this property's own compiled-in default, so setting it
    // explicitly is guaranteed behaviorally inert by construction.
    internal override string? ReadOnlyPoolDiscriminatorSettingName => "ConnectionTimeout";
    internal override string? ReadOnlyPoolDiscriminatorSettingValue => "15";

    // CONFIRMED LIVE (real container) — a genuine pooled-connection-hygiene hazard: HANA's
    // "SET TRANSACTION READ ONLY" is STICKY at the session level. It persists past COMMIT and
    // affects the NEXT transaction on the same physical connection — reproduced directly: mark a
    // transaction read-only, commit it with no write at all, then start a brand-new transaction
    // with NO explicit SET statement at all; a write inside that second transaction still fails
    // with the exact same NativeError 129 ("...please use \"SET TRANSACTION READ WRITE\"
    // statement first"). Without this reset, a pooled physical connection that
    // TryEnterReadOnlyTransaction below marked read-only could reject an unrelated caller's later
    // WRITE operation, unpredictably, depending on which pooled connection happens to be handed
    // out. Also CONFIRMED LIVE that "SET TRANSACTION READ WRITE" is safe to run as a bare
    // preamble with no active transaction (a no-op on an already-read-write session), and that
    // running it after a stuck read-only commit correctly restores write access for the next
    // transaction.
    public override string GetBaseSessionSettings()
    {
        return "SET TRANSACTION READ WRITE";
    }

    // CONFIRMED LIVE (real container): "SET TRANSACTION READ ONLY" inside an active transaction
    // is accepted (parses fine) and genuinely enforces read-only — a subsequent write fails with
    // NativeError 129 (see SqlDialect.cs's TryClassifyProviderException switch), while a read
    // inside the same read-only transaction succeeds normally. Uses the same ExecuteReadOnlySql
    // shared helper Oracle/Informix use for their own identical mechanism. Do NOT assume the
    // ANSI SET TRANSACTION READ ONLY pattern works uniformly across dialects without checking —
    // it was a flat syntax error on both Db2 and Sybase ASE this same session.
    private const string SetTransactionReadOnlySql = "SET TRANSACTION READ ONLY";

    protected override string? ReadOnlyTransactionSql => SetTransactionReadOnlySql;

    // Isolation-level data: GetSupportedIsolationLevels/GetIsolationProfileMapping at the end of this file.

    // All four codes below were captured live from a real Sap.Data.Hana.HanaException thrown
    // against a real saplabs/hanaexpress container (see file-level AI SUMMARY). TryGetProviderErrorCode
    // already finds HanaException.NativeError via reflection — SqlState/ErrorCode are both
    // unusable for classification via this driver.
    public override bool IsUniqueViolation(DbException ex) =>
        TryGetProviderErrorCode(ex) == 301;

    // 461: insert/update references a parent row that does not exist.
    // 462: delete/update blocked because a dependent child row still exists.
    public override bool IsForeignKeyViolation(DbException ex) =>
        TryGetProviderErrorCode(ex) is 461 or 462;

    public override bool IsNotNullViolation(DbException ex) =>
        TryGetProviderErrorCode(ex) == 287;

    public override bool IsCheckConstraintViolation(DbException ex) =>
        TryGetProviderErrorCode(ex) == 677;

    // Advisory-level category classification (ISqlDialect.AnalyzeException/ClassifyException,
    // codes 133/131/129) lives in SqlDialect.cs's private TryClassifyProviderException switch on
    // this branch - 2.0.6 predates 3.0's dialect-owned classification refactor, so there is no
    // virtual member here to override. The exception TYPE actually thrown is determined by
    // HanaExceptionTranslator, not this advisory path.

    // ConstraintViolation is deliberately not re-checked here — SqlDialect.ClassifyException
    // already checks IsUniqueViolation/IsForeignKeyViolation/IsNotNullViolation/
    // IsCheckConstraintViolation before ever calling this method (see Oracle's identical
    // rationale comment).
    protected override bool TryClassifyProviderException(DbException ex, out DbErrorCategory category)
    {
        var code = TryGetProviderErrorCode(ex);

        // 133: "transaction rolled back by detected deadlock" (SAP KBA 1999998 / 2658020).
        // NOT live-reproduced this session — requires two contending sessions.
        if (code == 133)
        {
            category = DbErrorCategory.Deadlock;
            return true;
        }

        // 131: "transaction rolled back by lock wait timeout" (SAP KBA 1999998 / 2658020).
        // NOT live-reproduced this session.
        if (code == 131)
        {
            category = DbErrorCategory.Timeout;
            return true;
        }

        // 129: "cannot change this transaction's access mode from read-only to update directly"
        // — CONFIRMED LIVE (2026-09-19, real container) as the exact NativeError a write attempt
        // gets when the current transaction (or a stuck-sticky prior one — see
        // GetBaseSessionSettings' remarks) is marked SET TRANSACTION READ ONLY. Feeds
        // HanaExceptionTranslator's shared TryCreateFromCategory path into a real
        // ReadOnlyViolationException, mirroring Access/Sqlite/DuckDb's identical classification.
        // 129 itself is HANA's generic "transaction rolled back by an internal error" (a corrupt
        // ST_GEOMETRY update gets it too, confirmed live, HANA-001), so the read-only text decides.
        if (code == 129 && ex.Message.Contains("read-only", StringComparison.OrdinalIgnoreCase))
        {
            category = DbErrorCategory.ReadOnlyViolation;
            return true;
        }

        category = DbErrorCategory.Unknown;
        return false;
    }

    // Isolation mapping (DEC-010; was IsolationResolver's per-database switch, same names as 3.0).
    internal override HashSet<IsolationLevel> GetSupportedIsolationLevels(bool allowSnapshotIsolation) =>
        new HashSet<IsolationLevel>
        {
            IsolationLevel.ReadUncommitted,
            IsolationLevel.ReadCommitted,
            IsolationLevel.RepeatableRead,
            IsolationLevel.Serializable
        };

    internal override Dictionary<IsolationProfile, IsolationLevel> GetIsolationProfileMapping(bool allowSnapshotIsolation) =>
        new Dictionary<IsolationProfile, IsolationLevel>
        {
            [IsolationProfile.SafeNonBlockingReads] = IsolationLevel.ReadCommitted,
            [IsolationProfile.StrictConsistency] = IsolationLevel.Serializable,
            [IsolationProfile.FastWithRisks] = IsolationLevel.ReadUncommitted
        };

    // ---- Instance-free traits (REV-039): exception translator, value formats, type mappings ----

    internal static DatabaseTraits CreateSapHanaTraits() =>
        new(SupportedDatabase.SapHana, new HanaExceptionTranslator())
        {
            // ST_GEOMETRY takes WKB as VARBINARY and refuses WKT text (TYPE-002); EWKB keeps the SRID
            // (DRY-023), built by ST_GeomFromEWKB(?) (RenderColumnArgument).
            SpatialFormat = SpatialWireFormat.SridFlaggedExtendedWkb,
            RegisterTypeMappings = registry =>
            {
                var binarySpatial = new ProviderTypeMapping
                {
                    DbType = DbType.Binary,
                    ConfigureParameter = (param, value) => param.DbType = DbType.Binary
                };
                registry.RegisterMapping<Geometry>(SupportedDatabase.SapHana, binarySpatial);
                registry.RegisterMapping<Geography>(SupportedDatabase.SapHana, binarySpatial);
            },
            RegisterCoercions = registry =>
                types.coercion.HanaArrayCoercion.RegisterAll(registry, SupportedDatabase.SapHana)
        };
}
