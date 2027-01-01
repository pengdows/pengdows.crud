// =============================================================================
// FILE: Db2Dialect.cs
// PURPOSE: IBM Db2 for Linux/Unix/Windows (LUW) dialect. Only LUW is supported: Db2 for z/OS and
//          Db2 for i are separate IBM products whose features differ (transactions among them) and
//          are not supported; a Db2 server not recognized as LUW logs a warning.
//
// AI SUMMARY:
// - Supports Db2 LUW 11.1+ (native BOOLEAN, GENERATE_UUID(), FINAL TABLE clause).
// - Key features:
//   * MERGE statement for upserts (ANSI syntax, base RenderMergeSource default applies)
//   * Parameter marker: @ (named parameters; driver also supports positional ?)
//   * Identifier quoting: "name" (ANSI double quotes, no session setting required)
//   * Generated keys via SELECT ... FROM FINAL TABLE (INSERT ...) — single round trip
//   * Paging via OFFSET n ROWS FETCH NEXT m ROWS ONLY (base SupportsOffsetFetch default)
// - GUIDs stored as CHAR(36) strings (client-generated, no need for GENERATE_UUID()).
// - Validated against a live ibmcom/db2 Docker container (Phase 2 testbed validation),
//   not just fakeDb: FINAL TABLE/MERGE acceptance, DB2Exception SQLCODE/SQLSTATE property
//   shape, and isolation level enum mapping are all confirmed against the real driver.
// =============================================================================

using System.Data;
using System.Data.Common;
using Microsoft.Extensions.Logging;
using pengdows.crud.enums;
using pengdows.crud.exceptions.translators;
using pengdows.crud.@internal;
using pengdows.crud.infrastructure;

namespace pengdows.crud.dialects;

/// <summary>
/// IBM Db2 for Linux/Unix/Windows (Db2 LUW) dialect.
/// </summary>
/// <remarks>
/// <para>
/// <strong>UPSERT:</strong> Uses ANSI MERGE statement (base <see cref="SqlDialect.RenderMergeSource"/>
/// default — <c>USING (VALUES (...)) AS s (...)</c> — is valid Db2 LUW syntax).
/// </para>
/// <para>
/// <strong>Generated keys:</strong> Uses <c>SELECT ... FROM FINAL TABLE (INSERT ...)</c>,
/// IBM's recommended single-round-trip approach for retrieving identity values.
/// </para>
/// <para>
/// <strong>Parameters:</strong> Uses <c>@name</c> named parameters.
/// </para>
/// </remarks>
internal sealed class Db2Dialect : SqlDialect
{
    internal Db2Dialect(DbProviderFactory factory, ILogger logger)
        : base(factory, logger)
    {
    }

    public override SupportedDatabase DatabaseType => SupportedDatabase.Db2;

    // Db2 returns a generated key with SELECT "Id" FROM FINAL TABLE (INSERT INTO t (...) VALUES (...)).
    internal override bool InsertReturningWrapsEntireStatement => true;

    // CONFIRMED live 2026-10-01 (Db2 LUW 11.5, Net.IBM.Data.Db2-lnx): the driver rejects
    // DbType.SByte/UInt16/UInt32/UInt64 ("No mapping exists from DbType UInt16 to a known
    // DB2Type"), so they bind as the smallest signed type that holds the range (TYPE-003).
    internal override bool BindsSByteAndUnsignedNatively => false;

    // CONFIRMED live 2026-10-01: DbType.Byte is binary to the driver ("Unable to cast System.Byte
    // to System.Byte[]"), so a byte binds as Int16 too.
    internal override bool BindsByteAsBinary => true;

    // CONFIRMED live 2026-10-01: a TimeSpan of 1.01:00:00 into TIME was stored as 01:00:00, so
    // SqlDialect rejects one outside a day before binding rather than let Db2 store another value.
    internal override bool TimeColumnHoldsOnlyATimeOfDay => true;
    public override string ParameterMarker => "@";
    // Db2 rejects a SELECT with no FROM; SYSDUMMY1 is its one-row table.
    public override string SelectWithoutTableSuffix => " FROM SYSIBM.SYSDUMMY1";
    // CURRENT TIMESTAMP is the server's local time; CURRENT TIMEZONE is that zone's offset from UTC.
    public override string CurrentUtcTimestampExpression => "(CURRENT TIMESTAMP - CURRENT TIMEZONE)";
    public override bool SupportsNamedParameters => true;

    // Confirmed via reflection against the real IBM.Data.Db2.DB2ConnectionStringBuilder
    // (Net.IBM.Data.Db2 8.0.0.400): ClientApplicationName is the property that surfaces in Db2's
    // own connection-monitoring views (e.g. SYSIBMADM.APPLICATIONS) — a lower-level ProgramName
    // property also exists, but this is the one operators actually query against. Without this
    // set, reader/writer connection strings would be identical and collapse into one shared pool.
    public override string? ApplicationNameSettingName => "ClientApplicationName";

    // CONFIRMED LIVE (real ibmcom/db2:11.5.8.0 container): Db2Dialect never set
    // MaxPoolSizeSettingName at all (inherited the base null) — PoolingConfigReader.
    // GetEffectivePoolConfig/GetExplicitMaxPoolSize both bail out immediately via
    // string.IsNullOrWhiteSpace(dialect.MaxPoolSizeSettingName), so pengdows.crud silently
    // ignored any explicit MaxPoolSize a caller wrote into their own Db2 connection string and
    // always fell back to the dialect default, regardless of intent. "Max Pool Size" (with
    // spaces) confirmed as the real, canonical keyword both by reflection over
    // IBM.Data.Db2.DB2ConnectionStringBuilder AND by observing what that builder itself
    // re-serializes a MaxPoolSize assignment as.
    public override string? MaxPoolSizeSettingName => "Max Pool Size";
    public override string? MinPoolSizeSettingName => "Min Pool Size";

    // Db2's four isolation levels (UR/CS/RS/RR) are mapped to ADO.NET's IsolationLevel in this
    // dialect's GetSupportedIsolationLevels/GetIsolationProfileMapping, at the end of this file
    // (DEC-010, as on 3.0).

    // Db2 stores GUIDs as CHAR(36) strings — IDs are generated client-side, so there's
    // no need for Db2's GENERATE_UUID()/GENERATE_UUID_BINARY() server-side functions.
    protected override GuidStorageFormat GuidFormat => GuidStorageFormat.String;

    // IBM.Data.Db2's DB2Parameter.DbType setter throws ArgumentException ("No mapping exists
    // from DbType Guid to a known DB2Type") the instant DbType.Guid is assigned — before
    // GuidFormat's ApplyGuidFormat conversion ever runs. Remap here (same pattern as Oracle)
    // so the parameter is created with DbType.String from the start.
    // The driver rejects DbType.DateTime2 ("No mapping exists from DbType DateTime2 to a known DB2Type", confirmed live);
    // TIMESTAMP holds the same value as a DateTime.
    public override object? PrepareParameterValue(object? value, DbType dbType)
    {
        // A byte held by an Int16 parameter (the binary-byte rule's type) goes to the driver as a short, at creation and on every
        // later SetParameterValue or template clone.
        if (dbType == DbType.Int16 && value is byte smallValue)
        {
            return (short)smallValue;
        }

        return base.PrepareParameterValue(value, dbType);
    }

    protected override DbType RemapDbType(DbType type) => type switch
    {
        DbType.Guid => DbType.String,
        DbType.DateTime2 => DbType.DateTime,
        _ => type
    };

    public override DbParameter CreateDbParameter<T>(string? name, DbType type, T value)
    {
        // Db2's TIMESTAMP column (this config has no offset-aware type — see
        // TypeHydrationTableCreator/TestTableCreator's Db2 DDL) rejects a DateTimeOffset value
        // outright ("CLI0114E Datetime field overflow"). Coerce to a plain UTC DateTime, matching
        // Firebird/MySQL/Snowflake's handling of the same limitation. This applies regardless of
        // whether the value is null — Db2's driver rejects DbType.DateTimeOffset unconditionally,
        // so a null nullable DateTimeOffset must be remapped too, not just a populated one.
        if (type == DbType.DateTimeOffset)
        {
            return base.CreateDbParameter<object?>(name, DbType.DateTime, UtcWallTime(value));
        }

        return base.CreateDbParameter(name, type, value);
    }

    // Db2 LUW supports ANSI MERGE regardless of detected version (supported since Db2 v8) — matches Oracle's
    // pattern of not gating this behind MaxSupportedStandard/IsInitialized. Same reasoning applies
    // to window functions and CTEs below: real, unconditional Db2 LUW 8+ capabilities that
    // shouldn't depend on MaxSupportedStandard's runtime-detected StandardCompliance value.
    // A DB2SECURITYLABEL column names its LBAC policy in its native type, DB2SECURITYLABEL(POL). Its value is a label's
    // text: written through SECLABEL(policy, text), read through SECLABEL_TO_CHAR(policy, column).
    public override bool RendersColumnArgument(IColumnInfo column) =>
        SecurityLabelPolicy(column) != null || base.RendersColumnArgument(column);

    public override string RenderColumnArgument(string parameterMarker, IColumnInfo column) =>
        SecurityLabelPolicy(column) is { } policy
            ? string.Concat("SECLABEL('", policy, "', ", parameterMarker, ")")
            : base.RenderColumnArgument(parameterMarker, column);

    internal override string RenderColumnSelect(string columnReference, string wrappedName, IColumnInfo column) =>
        SecurityLabelPolicy(column) is { } policy
            ? string.Concat("SECLABEL_TO_CHAR('", policy, "', ", columnReference, ") AS ", wrappedName)
            : base.RenderColumnSelect(columnReference, wrappedName, column);

    private static string? SecurityLabelPolicy(IColumnInfo column)
    {
        const string prefix = "DB2SECURITYLABEL(";
        var declared = column.NativeType;
        if (declared is null || !declared.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !declared.EndsWith(')'))
        {
            return null;
        }

        var policy = declared.Substring(prefix.Length, declared.Length - prefix.Length - 1);
        // The policy name is written into the SQL text, so it is an identifier only (no quote or space can reach the statement).
        return policy.Length > 0 && policy.All(c => char.IsLetterOrDigit(c) || c == '_') ? policy : null;
    }

    public override bool SupportsMerge => true;
    public override bool SupportsWindowFunctions => true;
    public override bool SupportsCommonTableExpressions => true;

    public override bool SupportsSavepoints => true;

    // Db2 LUW stored procedures are invoked via SQL-standard CALL syntax — same wrapping style
    // as MySQL/MariaDB (CallProcWrappingStrategy's own doc comment already names Db2 as an
    // intended consumer). Result sets are returned via a cursor declared WITH RETURN TO CALLER
    // inside the procedure body, which the CALL statement's caller consumes like an ordinary
    // query result set — no special SQL is needed on the calling side for that part.
    public override ProcWrappingStyle ProcWrappingStyle => ProcWrappingStyle.Call;

    // Db2 LUW rejects a bare "SAVEPOINT name" (SQL0104N, expects "on rollback retain cursors")
    // — confirmed against a live ibmcom/db2 container during Phase 2 testbed validation.
    // ROLLBACK TO SAVEPOINT does not need the extra clause and matches the base default.
    public override string GetSavepointSql(string name)
    {
        return $"SAVEPOINT {WrapObjectName(name)} ON ROLLBACK RETAIN CURSORS";
    }

    // These three special registers are session-level state that survives transaction rollback
    // (their SET statements are not transaction-controlled) and can silently change the meaning
    // of subsequent SQL for whichever caller borrows a pooled connection next:
    //   - CURRENT ISOLATION: overrides the package/dynamic-SQL isolation level a prior borrower
    //     may have set via SET CURRENT ISOLATION (independent of IsolationResolver's own
    //     transaction-level mapping — this resets the connection-level override, not the mapping).
    //   - CURRENT TEMPORAL SYSTEM_TIME / BUSINESS_TIME: a non-null value implicitly rewrites
    //     SELECT (and, for BUSINESS_TIME, UPDATE/DELETE) against temporal tables to an as-of-time
    //     view. Default is NULL; a prior borrower could have left either set.
    // Verified live against Db2 LUW 11.5.8.0 that all three execute successfully via
    // ExecuteNonQuery, both individually and batched as one semicolon-separated statement.
    public override string GetBaseSessionSettings()
    {
        return "SET CURRENT ISOLATION RESET; " +
               "SET CURRENT TEMPORAL SYSTEM_TIME = NULL; " +
               "SET CURRENT TEMPORAL BUSINESS_TIME = NULL;";
    }

    public override bool SupportsIdentityColumns => true;
    public override bool SupportsInsertReturning => true;

    // Db2's generated-key retrieval wraps the ENTIRE insert statement:
    //   SELECT "Id" FROM FINAL TABLE (INSERT INTO t (...) VALUES (...))
    // rather than appending a trailing RETURNING/OUTPUT clause like other dialects. 2.0's
    // TableGateway.Core.cs (BuildCreateWithReturning) special-cases SupportedDatabase.Db2
    // directly to perform this wrap, matching its existing SqlServer/Oracle special cases,
    // rather than a dialect-owned WrapsInsertStatementForReturning/RenderInsertReturningPrefix
    // hook (which doesn't exist in this branch's dialect system).

    public override GeneratedKeyPlan GetGeneratedKeyPlan()
    {
        return GeneratedKeyPlan.Returning;
    }

    // Base RenderMergeSource's default hardcodes the incoming-row alias as "s" —
    // match that here so upsert SET/UPDATE fragments referencing the incoming row agree.
    public override string UpsertIncomingColumn(string columnName)
    {
        return $"{WrapObjectName("s")}.{WrapObjectName(columnName)}";
    }

    /// <inheritdoc />
    /// <remarks>
    /// CONFIRMED live (Db2 LUW 11.5.8): under LUW's default implicit activation a database
    /// deactivates when its last connection closes, and the next cold connection costs ~1.1-1.3 s
    /// (a PreventDatabaseUnload sentinel, or a DBA's ACTIVATE DATABASE, brings it to ~4 ms). So on
    /// Db2 LUW, Best selects PreventDatabaseUnload. Db2 for z/OS and Db2 for i have no implicit
    /// deactivation, so Best stays Standard there; that side is not live-verified (no z/OS or
    /// IBM i server available) and rests on SYSPROC.ENV_GET_INST_INFO() existing only on LUW. Every
    /// explicit request - including Standard, for a database kept busy or explicitly activated -
    /// is honored.
    /// </remarks>
    /// <inheritdoc />
    /// <remarks>
    /// Only Db2 for Linux/Unix/Windows is supported (maintainer decision 2026-09-26). Db2 for z/OS
    /// and Db2 for i are separate IBM products whose real features differ from LUW's - transactions
    /// among them (e.g. IBM i commitment control depends on journaling).
    /// </remarks>
    internal override string? DescribeUnsupportedTopology(DatabaseTopology topology) =>
        topology.IsDb2Luw
            ? null
            : "This Db2 server was not recognized as Db2 for Linux/Unix/Windows. In pengdows.crud only " +
              "Db2 for Linux/Unix/Windows (LUW) is supported; Db2 for z/OS and Db2 for i are not supported and " +
              "may behave differently (notably transactions). If this is a LUW server, the recognition query " +
              "SYSPROC.ENV_GET_INST_INFO() could not run for this user.";

    internal override (DbMode Mode, string Reason) CoerceConnectionMode(DbMode requested, string? connectionString,
        DatabaseTopology topology) =>
        requested == DbMode.Best && topology.IsDb2Luw
            ? (DbMode.PreventDatabaseUnload, "Db2 LUW: Best selects PreventDatabaseUnload (implicit-activation unload cost)")
            : base.CoerceConnectionMode(requested, connectionString, topology);

    public override string GetVersionQuery()
    {
        return "SELECT service_level FROM TABLE (SYSPROC.ENV_GET_INST_INFO()) AS INSTANCEINFO";
    }

    // Db2 SQLCODE -803 / SQLSTATE 23505. Falls back to the numeric SQLCODE magnitude when no
    // SqlState is available at all — IBM.Data.Db2's DB2Exception often doesn't populate SqlState
    // (see TryGetProviderSqlState's message-embedded-SQLSTATE fallback, which itself can miss if
    // the driver's message shape has neither "ERROR [nnnnn]" nor "SQLSTATE=nnnnn"). Matches
    // Db2ExceptionTranslator's own numeric fallback so this dialect classification and that
    // translator can't silently disagree (architecture-cleanup: previously SqlState-only here).
    // Its upsert is a MERGE (UPDATE OR INSERT on Firebird) with no serialization hint, so two callers on one new key
    // can both insert and one gets a unique violation: re-run it once and it matches (audit G-01, proven live).
    public override bool UpsertRetriesOnUniqueViolation => true;

    public override bool IsUniqueViolation(DbException ex) =>
        HasSqlState(ex, "23505") ||
        TryGetProviderErrorMagnitude(ex) is 803;

    // Db2 SQLCODE -530/-531/-532 / SQLSTATE 23503 (insert/update) or 23504 (delete RESTRICT)
    public override bool IsForeignKeyViolation(DbException ex) =>
        HasSqlState(ex, "23503") ||
        HasSqlState(ex, "23504") ||
        TryGetProviderErrorMagnitude(ex) is 530 or 531 or 532;

    // Db2 SQLCODE -407 / SQLSTATE 23502
    public override bool IsNotNullViolation(DbException ex) =>
        HasSqlState(ex, "23502") ||
        TryGetProviderErrorMagnitude(ex) is 407;

    // Db2 SQLCODE -545 / SQLSTATE 23513 (note: 23513, not 23514 like Postgres/DuckDB)
    public override bool IsCheckConstraintViolation(DbException ex) =>
        HasSqlState(ex, "23513") ||
        TryGetProviderErrorMagnitude(ex) is 545;

    protected override bool TryClassifyProviderException(DbException ex, out DbErrorCategory category)
    {
        // SQL0817N (-817): the statement would result in a prohibited update, e.g. on a read-only
        // standby (documented) (REV-050).
        if (TryGetProviderErrorCode(ex) == -817)
        {
            category = DbErrorCategory.ReadOnlyViolation;
            return true;
        }

        var sqlState = TryGetProviderSqlState(ex);
        var errorCode = TryGetProviderErrorCode(ex);
        var code = pengdows.crud.exceptions.translators.DbExceptionTranslationSupport.Magnitude(errorCode);

        // Db2 SQLSTATE 40001 covers both deadlock (SQLCODE -911 reason 2) and lock timeout
        // (SQLCODE -911 reason 68 / -913) — SQLSTATE alone can't disambiguate; treated as
        // SerializationFailure here, matching other ANSI-SQLSTATE dialects. The SQLCODE-magnitude
        // fallback (911/913) matches Db2ExceptionTranslator's own check, for whenever SqlState
        // isn't populated but the numeric code is (see DB2Exception's message-embedded-SQLSTATE
        // situation documented on that translator).
        if (string.Equals(sqlState, "40001", StringComparison.OrdinalIgnoreCase) || code is 911 or 913)
        {
            category = DbErrorCategory.SerializationFailure;
            return true;
        }

        // Db2 uses ANSI SQLSTATE class 23 for integrity constraint violations. Checked here as a
        // generic category-level fallback distinct from IsUniqueViolation/IsForeignKeyViolation/
        // IsNotNullViolation/IsCheckConstraintViolation (already checked earlier, in
        // SqlDialect.ClassifyException, before this method is ever called): those four each need
        // to positively identify ONE specific kind, so a bare class-23 SqlState with no more
        // specific signal (e.g. a raw SQLCODE the message-based kind checks don't recognize)
        // matches none of them individually but is still, generically, a constraint violation —
        // this branch is what lets ClassifyException's category answer stay accurate for that case
        // even though Translate's kind-specific dispatch cannot name which kind it is.
        if (IsIntegrityConstraintSqlState(sqlState))
        {
            category = DbErrorCategory.ConstraintViolation;
            return true;
        }

        category = DbErrorCategory.Unknown;
        return false;
    }

    // Isolation mapping (DEC-010; was IsolationResolver's per-database switch, same names as 3.0).
    internal override HashSet<IsolationLevel> GetSupportedIsolationLevels(bool allowSnapshotIsolation) =>
        new HashSet<IsolationLevel>
        {
            // Db2's four isolation levels map directly to ADO.NET's IsolationLevel: UR
            // (Uncommitted Read) -> ReadUncommitted, CS (Cursor Stability, the default) ->
            // ReadCommitted, RS (Read Stability) -> RepeatableRead, RR (Repeatable Read) ->
            // Serializable.
            IsolationLevel.ReadUncommitted,
            IsolationLevel.ReadCommitted,
            IsolationLevel.RepeatableRead,
            IsolationLevel.Serializable
        };

    internal override Dictionary<IsolationProfile, IsolationLevel> GetIsolationProfileMapping(bool allowSnapshotIsolation) =>
        new Dictionary<IsolationProfile, IsolationLevel>
        {
            [IsolationProfile.SafeNonBlockingReads] = IsolationLevel.ReadCommitted, // CS, Db2's default
            [IsolationProfile.StrictConsistency] = IsolationLevel.Serializable, // RR
            [IsolationProfile.FastWithRisks] = IsolationLevel.ReadUncommitted // UR
        };

    // REV-039: the translator for this database's provider exceptions; no type mappings or
    // value formats of its own.
    internal static DatabaseTraits CreateDb2Traits() =>
        new(SupportedDatabase.Db2, new Db2ExceptionTranslator());
}
