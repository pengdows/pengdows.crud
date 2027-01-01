// =============================================================================
// FILE: FirebirdDialect.cs
// PURPOSE: Firebird Database specific dialect implementation.
//
// AI SUMMARY:
// - Supports Firebird 2.5+ and 3.0+ with version-specific features.
// - Key features:
//   * MERGE statement support (Firebird 2.0+)
//   * Parameter marker: @ (at sign)
//   * Identifier quoting: "name" (double quotes)
//   * Max parameters: 65535 (theoretical limit)
//   * EXECUTE PROCEDURE for stored proc calls
// - Window functions support in Firebird 3.0+.
// - RETURNING clause for getting generated IDs.
// - Generator (sequence) based ID generation.
// - Embedded and server modes supported.
// =============================================================================

using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using pengdows.crud.enums;
using pengdows.crud.exceptions.translators;
using pengdows.crud.infrastructure;
using pengdows.crud.@internal;
using pengdows.crud.wrappers;

namespace pengdows.crud.dialects;

/// <summary>
/// Controls how <see cref="Guid"/> values are stored in Firebird parameters.
/// </summary>
/// <remarks>
/// Firebird has no native UUID column type prior to Firebird 5.0.
/// Existing schemas typically store GUIDs as CHAR(16) OCTETS (binary) or CHAR(36)/VARCHAR(36) (string).
/// Choose the mode that matches your schema's column type to avoid silent data-format mismatches.
/// </remarks>
internal enum FirebirdGuidStorageMode
{
    /// <summary>
    /// Store GUID as <see cref="DbType.Binary"/> (16-byte CHAR OCTETS).
    /// <para>Default and backward-compatible with existing Firebird schemas.</para>
    /// </summary>
    Binary,

    /// <summary>
    /// Store GUID as <see cref="DbType.String"/> (36-character hyphenated UUID string).
    /// <para>Opt-in for new schemas that use VARCHAR(36) or CHAR(36) UUID columns.</para>
    /// <para><strong>WARNING:</strong> Switching an existing database from Binary to String
    /// is a data-migration event. Round-trip correctness depends on the column type matching
    /// this setting.</para>
    /// </summary>
    String
}

/// <summary>
/// Firebird Database dialect with SQL standard compliance.
/// </summary>
/// <remarks>
/// <para>
/// Supports Firebird 2.5 and later with automatic version detection.
/// Firebird 3.0+ adds window function support.
/// </para>
/// <para>
/// <strong>UPSERT:</strong> Uses MERGE statement (Firebird 2.0+).
/// </para>
/// <para>
/// <strong>ID Generation:</strong> Uses generators (sequences) with
/// RETURNING clause to fetch generated values.
/// </para>
/// </remarks>
internal class FirebirdDialect : SqlDialect
{
    internal FirebirdDialect(DbProviderFactory factory, ILogger logger)
        : base(factory, logger)
    {
        // FirebirdClient's NONE charset is the ANSI code page when .NET code pages are registered first
        // (another driver in the process does it), else UTF-8: with a code page, non-Latin text in a NONE
        // column was read as "h\uFFFDllo" (confirmed live). Pin it to UTF-8, as for InterBase.
        var driver = factory.GetType().Assembly;
        if (driver.GetName().Name?.StartsWith("FirebirdSql", StringComparison.Ordinal) == true)
        {
            DriverCharsetPin.PinNoneToUtf8(driver, "FirebirdSql.Data.Common.Charset", logger);
        }
    }

    public override SupportedDatabase DatabaseType => SupportedDatabase.Firebird;

    /// <inheritdoc />
    /// <remarks>
    /// Firebird's default <c>RDB$LINGER=0</c> discards the database cache when the last attachment
    /// closes, so every cold checkout after an idle gap pays a reconnect/reload cost (measured
    /// live by the testbed's <c>DbMode.SentinelPreventsUnload</c> probe: a sentinel saved ~7-10ms
    /// per cold checkout). <see cref="DbMode.Best"/> therefore selects PreventDatabaseUnload, which
    /// keeps one sentinel per pool (reader and writer). Every explicit request is honored — in
    /// particular <see cref="DbMode.Standard"/>, for a deployment busy enough never to drain its
    /// pool. Embedded Firebird behaves like a client-server database here (it is not pinned to a
    /// single connection).
    /// </remarks>
    public override (DbMode Mode, string Reason) CoerceConnectionMode(DbMode requested, string? connectionString,
        bool isLocalDb) =>
        requested == DbMode.Best
            ? (DbMode.PreventDatabaseUnload, "Firebird: Best selects PreventDatabaseUnload (idle-unload reconnect cost)")
            : (requested, string.Empty);

    public override string ParameterMarker => "@";
    public override bool SupportsNamedParameters => true;

    // CONFIRMED LIVE (real firebirdsql/firebird:5.0.2 container): ApplicationName is a real,
    // working property on FirebirdSql.Data.FirebirdClient.FbConnectionStringBuilder — round-trips
    // to "application name=..." in the connection string, and a live connection with it set
    // succeeds normally. Without this set, reader/writer connection strings would be identical
    // and collapse into one shared pool — the same bug class Db2/Sybase's ApplicationNameSettingName
    // and Access/InterBase/Informix/HANA's ReadOnlyPoolDiscriminatorSettingName fixes addressed.
    public override string? ApplicationNameSettingName => "Application Name";

    public override bool SupportsSavepoints => true;

    // IMMUTABLE: Firebird theoretical parameter limit - do not change without extensive testing
    public override int MaxParameterLimit => 65535;

    // IMMUTABLE: Firebird PSQL practical output parameter limit - do not change without extensive testing
    public override int MaxOutputParameters => 1499;

    // IMMUTABLE: Firebird identifier length limit - do not change without extensive testing
    public override int ParameterNameMaxLength => 63;

    // Firebird provider can be overly strict during explicit prepare; defer to execution-time preparation
    public override bool PrepareStatements => false;
    public override bool SupportsReadOnlyTransactions => true;
    public override ProcWrappingStyle ProcWrappingStyle => ProcWrappingStyle.ExecuteProcedure;

    /// <summary>
    /// Controls how <see cref="Guid"/> values are stored in Firebird parameters.
    /// Defaults to <see cref="FirebirdGuidStorageMode.Binary"/> for backward compatibility.
    /// </summary>
    /// <remarks>
    /// Set to <see cref="FirebirdGuidStorageMode.String"/> only for new schemas that store UUIDs
    /// as CHAR(36)/VARCHAR(36). Changing this setting on an existing database requires a data migration.
    /// </remarks>
    public FirebirdGuidStorageMode GuidStorageMode { get; init; } = FirebirdGuidStorageMode.Binary;

    /// <summary>
    /// Folds <see cref="GuidStorageMode"/> into the base <see cref="SqlDialect.CacheFingerprint"/>.
    /// The base fingerprint is only <c>DatabaseType|ParsedVersion</c>, which is not enough to
    /// distinguish two Firebird tenants on the identical server version but different
    /// <see cref="GuidStorageMode"/> — a real per-instance setting that changes GUID wire format.
    /// Any future cache keyed by fingerprint instead of dialect instance must not collide those.
    /// </summary>
    public override string CacheFingerprint => $"{base.CacheFingerprint}|{GuidStorageMode}";

    /// <summary>
    /// Routes Guid serialization through the centralized <see cref="SqlDialect.GuidFormat"/> path,
    /// computed from <see cref="GuidStorageMode"/> so a single property controls both the
    /// dialect-level wire format and the legacy public API.
    /// </summary>
    protected override GuidStorageFormat GuidFormat =>
        GuidStorageMode == FirebirdGuidStorageMode.Binary
            ? GuidStorageFormat.Binary
            : GuidStorageFormat.String;

    /// <summary>
    /// Serializes a <see cref="Guid"/> to 16 bytes in RFC 4122 big-endian byte order.
    /// The Firebird .NET driver reads <c>CHAR(16) CHARACTER SET OCTETS</c> back as a
    /// <see cref="Guid"/> by treating the stored bytes as a big-endian UUID, so we must
    /// write in that same layout for a correct round-trip.
    /// .NET's <see cref="Guid.ToByteArray()"/> uses mixed-endian (Data1/2/3 little-endian),
    /// so we swap the first three components after calling it.
    /// </summary>
    protected override byte[] SerializeGuidAsBinary(Guid guid)
    {
        var bytes = guid.ToByteArray();
        (bytes[0], bytes[3]) = (bytes[3], bytes[0]);
        (bytes[1], bytes[2]) = (bytes[2], bytes[1]);
        (bytes[4], bytes[5]) = (bytes[5], bytes[4]);
        (bytes[6], bytes[7]) = (bytes[7], bytes[6]);
        return bytes;
    }

    // Confirmed against a live container: a failed write's implicit transaction otherwise leaves
    // a server-side lock that persists on the pooled connection (not released by Dispose/Close
    // alone), blocking later DDL/DML on the same table from other connections with "lock
    // conflict" / "object ... is in use" until that specific pooled connection happens to be
    // reset or the process exits.
    // TYPE-005: FirebirdClient binds a DECFLOAT parameter only from its FbDecFloat, and rejects
    // FbDecFloat for NUMERIC, so a DECFLOAT column is declared DbType.VarNumeric (which FirebirdClient
    // itself rejects as "Invalid data type") and its value is sent as an exact FbDecFloat.
    private Type? _decFloatType;
    private bool _decFloatTypeResolved;

    // The driver has no DateTime2 parameter (DbType 26 is refused); a TIMESTAMP takes a DateTime.
    protected override DbType RemapDbType(DbType type) =>
        type switch
        {
            DbType.VarNumeric => DbType.Object,
            DbType.DateTime2 => DbType.DateTime,
            _ => base.RemapDbType(type),
        };

    // The driver's decimal conversion refuses a BigInteger (and so a 128-bit integer) bound to a NUMERIC column: the exact
    // decimal text is bound, which the column stores without loss.
    internal override bool BindsWideIntegersAsText => true;

    // The driver's decimal read overflows a NUMERIC wider than decimal: the digits are selected as text.
    internal override string WideIntegerTextCast(string columnReference) => $"CAST({columnReference} AS VARCHAR(100))";

    // A 128-bit integer goes to the INT128 column as its typed value (the driver refuses its text there, confirmed live).
    internal override bool BindsInt128AsText => false;

    // A BigInteger written to a NUMERIC column is sent as its text, and the statement casts that text to NUMERIC(38,0): the
    // driver would convert the parameter to decimal first, which overflows past 28 digits. Only BigInteger: an Int128
    // column takes its typed value, which a text cast would break.
    public override bool RendersColumnArgument(IColumnInfo column) =>
        IsBigIntegerColumn(column) || base.RendersColumnArgument(column);

    public override string RenderColumnArgument(string parameterMarker, IColumnInfo column) =>
        IsBigIntegerColumn(column)
            ? $"CAST(CAST({parameterMarker} AS VARCHAR(100)) AS NUMERIC(38,0))"
            : base.RenderColumnArgument(parameterMarker, column);

    // A declared native type (DECFLOAT, a NUMERIC of another width): the value is sent as its text and cast there, because the
    // driver converts a parameter to the decimal type of its column and a DECFLOAT parameter needs its own FbDecFloat.
    internal override string? NativeTypeArgument(string parameterMarker, string nativeType) =>
        PostgreSqlDialect.IsTextNativeType(nativeType) ? parameterMarker
        : $"CAST(CAST({parameterMarker} AS VARCHAR(100)) AS {nativeType})";

    private static bool IsBigIntegerColumn(IColumnInfo column) =>
        column.PropertyInfo?.PropertyType is { } type && (Nullable.GetUnderlyingType(type) ?? type) == typeof(System.Numerics.BigInteger);

    public override object? PrepareParameterValue(object? value, DbType dbType)
    {
        if (dbType == DbType.VarNumeric && value is not null and not DBNull && !FirebirdDecFloat.Is(value) &&
            ResolveDecFloatType() is { } decFloatType)
        {
            return FirebirdDecFloat.From(decFloatType, value);
        }

        return base.PrepareParameterValue(value, dbType);
    }

    private Type? ResolveDecFloatType()
    {
        if (!Volatile.Read(ref _decFloatTypeResolved))
        {
            _decFloatType = FirebirdDecFloat.Resolve(Factory.GetType().Assembly);
            Volatile.Write(ref _decFloatTypeResolved, true);
        }

        return _decFloatType;
    }

    internal override bool RequiresExplicitRollbackAfterFailedWrite => true;

    internal override bool RequiresConnectionPoolResetForDdl => true;

    // Confirmed against a live container: Firebird's DDL commit additionally requires that no
    // OTHER connection — even one holding only cleanly-committed transactions — still be sitting
    // idle in ANY ADO.NET pool referencing the table's current metadata generation, regardless of
    // which DatabaseContext instance (or connection string) that connection came from.
    // FbConnection.ClearPool(connectionString) — this method's original implementation — only
    // clears the ONE pool keyed by that exact string (SqlContainer.cs passes the context's raw
    // connection string), which cannot reach a genuinely DIFFERENT DatabaseContext instance's pools, e.g. a second, independent
    // context created to simulate a concurrent client. Confirmed live: a concurrent-update
    // conflict test doing exactly that still hit "object TABLE ... is in use" under load even
    // after both of the issuing context's own pools were being reset correctly.
    // FbConnection.ClearAllPools() (no parameters, confirmed present via reflection) clears every
    // pool for this provider process-wide, closing that gap — the connectionString parameter
    // becomes irrelevant to which pools get cleared, not merely unused. Called via reflection (no
    // hard package reference from pengdows.crud to FirebirdSql.Data.FirebirdClient) — same pattern
    // as OracleDialect's StatementCacheSize hook.
    // WRT-001, confirmed live (Firebird 5.0.2, FirebirdClient 10.3.3): after writes the engine's
    // garbage-collector attachment holds the table, and DDL in FirebirdClient's implicit transaction
    // (NO WAIT, as is every IsolationLevel transaction) failed with "lock conflict on no wait
    // transaction ... object TABLE is in use" for over 90 s; in a WAIT transaction the engine makes
    // the collector release it. WAIT is reachable only through FbTransactionOptions, so the
    // transaction is started through FbConnection.BeginTransaction(FbTransactionOptions) by reflection.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, Func<DbConnection, TimeSpan?, DbTransaction>?> DdlTransactionStarters = new();

    internal override DbTransaction? BeginDdlTransaction(DbConnection connection, TimeSpan? lockWait) =>
        DdlTransactionStarters.GetOrAdd(connection.GetType(), CreateDdlTransactionStarter) is { } start
            ? start(connection, lockWait)
            : null;

    private static Func<DbConnection, TimeSpan?, DbTransaction>? CreateDdlTransactionStarter(Type connectionType)
    {
        var begin = connectionType.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "BeginTransaction" && typeof(DbTransaction).IsAssignableFrom(m.ReturnType) &&
                                 m.GetParameters() is { Length: 1 } p && p[0].ParameterType.Name == "FbTransactionOptions");
        if (begin == null)
        {
            return null;
        }

        var optionsType = begin.GetParameters()[0].ParameterType;
        var behaviorProperty = optionsType.GetProperty("TransactionBehavior");
        var waitTimeoutProperty = optionsType.GetProperty("WaitTimeout");
        if (behaviorProperty == null || waitTimeoutProperty == null || !behaviorProperty.PropertyType.IsEnum)
        {
            return null;
        }

        var behavior = Enum.Parse(behaviorProperty.PropertyType, "Wait, ReadCommitted, RecVersion");
        return (connection, lockWait) =>
        {
            var options = Activator.CreateInstance(optionsType)!;
            behaviorProperty.SetValue(options, behavior);
            waitTimeoutProperty.SetValue(options, lockWait);
            return (DbTransaction)begin.Invoke(connection, new[] { options })!;
        };
    }

    internal override void ResetConnectionPoolForDdl(string connectionString)
    {
        try
        {
            using var sampleConnection = Factory.CreateConnection();
            if (sampleConnection == null)
            {
                return;
            }

            var connectionType = sampleConnection.GetType();
            var clearAllPoolsMethod = connectionType.GetMethod(
                "ClearAllPools",
                BindingFlags.Public | BindingFlags.Static,
                null,
                Type.EmptyTypes,
                null);
            clearAllPoolsMethod?.Invoke(null, null);
        }
        catch (Exception ex)
        {
            // Best-effort — a missed pool reset just means the caller sees the original
            // "object ... is in use" failure, no worse than before this hook existed. Logged so
            // that failure can be traced back here.
            Logger.LogDebug(ex, "Firebird pool reset before DDL failed; the DDL may report the object is in use.");
        }
    }

    public override bool SupportsMerge => IsInitialized && ProductInfo.ParsedVersion?.Major >= 2;
    // AT TIME ZONE needs Firebird 4.0 or later.
    // Session-local time minus the session's own offset. CONFIRMED live (2026-12-31, Firebird 5.0.2): casting
    // CURRENT_TIMESTAMP AT TIME ZONE 'UTC' to TIMESTAMP converts back to the session time zone, so it gives local time.
    public override string CurrentUtcTimestampExpression =>
        "DATEADD(-(EXTRACT(TIMEZONE_HOUR FROM CURRENT_TIMESTAMP) * 60 + EXTRACT(TIMEZONE_MINUTE FROM CURRENT_TIMESTAMP)) " +
        "MINUTE TO LOCALTIMESTAMP(3))";
    public override string SelectWithoutTableSuffix => " FROM RDB$DATABASE";

    // The gateways upsert with UPDATE OR INSERT here, which carries no [Version] guard, so rows
    // affected never reveals a stale version.
    public override bool MergeUpsertReportsSkippedVersionRow => false;

    // Firebird's "MERGE" path is UPDATE OR INSERT ... MATCHING, not ANSI MERGE, and it needs no
    // SET clause, so it can upsert an entity whose only columns are its key columns.
    public override bool EmitsAnsiMergeSyntax => false;

    public override bool SupportsPureKeyUpsert => true;
    public override bool SupportsWindowFunctions => IsInitialized && ProductInfo.ParsedVersion?.Major >= 3;
    public override bool SupportsCommonTableExpressions => IsInitialized && ProductInfo.ParsedVersion?.Major >= 2;
    public override bool SupportsJsonTypes => false;
    public override bool SupportsArrayTypes => true;
    public override bool SupportsInsertReturning => true;

    /// <inheritdoc />
    /// <remarks>
    /// Firebird EXECUTE BLOCK requires all external parameters to be declared in the block header
    /// with explicit types. ADO.NET named parameters (@b0, @b1, ...) used in the generated
    /// EXECUTE BLOCK body are not automatically promoted to block-level input parameters,
    /// causing "Dynamic SQL Error -901" at prepare time. Individual INSERTs are used instead.
    /// The <see cref="BuildBatchInsertSql"/> override remains available for callers that generate
    /// the SQL for inspection or non-parameterised use.
    /// </remarks>
    public override bool SupportsBatchInsert => false;

    /// <inheritdoc />
    public override void BuildBatchInsertSql(string tableName, IReadOnlyList<string> columnNames, int rowCount,
        ISqlQueryBuilder query)
    {
        BuildBatchInsertSql(tableName, columnNames, rowCount, query, null);
    }

    /// <inheritdoc />
    public override void BuildBatchInsertSql(string tableName, IReadOnlyList<string> columnNames, int rowCount,
        ISqlQueryBuilder query, Func<int, int, object?>? getValue)
    {
        // EXECUTE BLOCK AS BEGIN INSERT INTO ...; INSERT INTO ...; END
        AppendStatementPerRowBatchInsert(tableName, columnNames, rowCount, query, getValue,
            "EXECUTE BLOCK AS BEGIN ", "INSERT INTO ", "); ", "END");
    }

    public override GeneratedKeyPlan GetGeneratedKeyPlan() => GeneratedKeyPlan.Returning;

    public override string? UpsertIncomingAlias => "src";

    public override string UpsertIncomingColumn(string columnName)
    {
        var alias = UpsertIncomingAlias ?? "src";
        var wrappedAlias = WrapObjectName(alias);
        var prefix = string.IsNullOrWhiteSpace(wrappedAlias) ? string.Empty : $"{wrappedAlias}.";
        return $"{prefix}{WrapObjectName(columnName)}";
    }

    public override string GetLastInsertedIdQuery()
    {
        throw new NotSupportedException(
            "Firebird requires generator-specific syntax. Use RETURNING clause or GEN_ID(generator_name, 0) instead.");
    }

    private const string EngineVersionQuery =
        "SELECT rdb$get_context('SYSTEM', 'ENGINE_VERSION') FROM rdb$database";

    private const string DatabaseInfoQuery = "SELECT * FROM rdb$database";
    private const string MonitorVersionQuery = "SELECT mon$server_version FROM mon$database";

    private const string DefaultNamesAndDialectSettings = "SET NAMES UTF8;\nSET SQL DIALECT 3;";

    public override string GetVersionQuery()
    {
        return EngineVersionQuery;
    }

    public override string GetNaturalKeyLookupQuery(string tableName, string idColumnName,
        IReadOnlyList<string> columnNames, IReadOnlyList<string> parameterNames)
    {
        var query = base.GetNaturalKeyLookupQuery(tableName, idColumnName, columnNames, parameterNames);
        return query.Replace(" LIMIT 1", " ROWS 1", StringComparison.Ordinal);
    }

    private string? _sessionSettings;

    internal override async Task<IDatabaseProductInfo> DetectDatabaseInfoCoreAsync(ITrackedConnection connection, bool useAsync)
    {
        var productInfo = await base.DetectDatabaseInfoCoreAsync(connection, useAsync);

        if (_sessionSettings == null)
        {
            var result = GetFirebirdSessionSettings(connection);
            _sessionSettings = result.Settings;

            if (!string.IsNullOrWhiteSpace(_sessionSettings))
            {
                Logger.LogInformation("Applying Firebird session settings on first connect:\n{Settings}",
                    _sessionSettings);
            }
        }

        return productInfo;
    }

    private SessionSettingsResult GetFirebirdSessionSettings(IDbConnection connection)
    {
        return EvaluateSessionSettings(
            connection,
            conn =>
            {
                // Always set names to UTF8 and dialect to 3 to ensure deterministic state.
                return new SessionSettingsResult(DefaultNamesAndDialectSettings, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), false);
            },
            () => new SessionSettingsResult(
                DefaultNamesAndDialectSettings,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                true),
            "Failed to configure Firebird session settings");
    }

    public override string GetBaseSessionSettings()
    {
        return _sessionSettings ?? DefaultNamesAndDialectSettings;
    }

    public override string GetReadOnlySessionSettings()
    {
        return "SET TRANSACTION READ ONLY;";
    }

    internal override string? GetReadOnlyTransactionResetSql()
    {
        return "SET TRANSACTION READ WRITE;";
    }

    internal override async Task<string?> GetProductNameCoreAsync(ITrackedConnection connection, bool useAsync)
    {
        // Prefer scalar results to match fakeDb test helpers
        try
        {
            await using var cmd = (DbCommand)connection.CreateCommand();
            cmd.CommandText = EngineVersionQuery;
            var result = await ScalarAsync(cmd, useAsync).ConfigureAwait(false);
            if (result != null)
            {
                return "Firebird";
            }
        }
        catch
        {
            try
            {
                await using var cmd = (DbCommand)connection.CreateCommand();
                cmd.CommandText = DatabaseInfoQuery;
                var result = await ScalarAsync(cmd, useAsync).ConfigureAwait(false);
                if (result != null)
                {
                    return "Firebird";
                }
            }
            catch
            {
                // The database-info probe is a detection heuristic: any failure means this is not Firebird, so detection moves on.
            }
        }

        return null;
    }

    public override string ExtractProductNameFromVersion(string versionString)
    {
        return "Firebird";
    }

    // Before 2, and with no version, the default SQL-92 (DRY-019: was a switch beside the base's mapping).
    public override Dictionary<int, SqlStandardLevel> GetMajorVersionToStandardMapping() => new()
    {
        [2] = SqlStandardLevel.Sql2003,
        [3] = SqlStandardLevel.Sql2008,
        [4] = SqlStandardLevel.Sql2011,
        [5] = SqlStandardLevel.Sql2016
    };

    public override Version? ParseVersion(string versionString)
    {
        if (string.IsNullOrWhiteSpace(versionString))
        {
            return null;
        }

        var standardVersion = base.ParseVersion(versionString);
        if (standardVersion != null)
        {
            return standardVersion;
        }

        var legacyMatch = Regex.Match(versionString, @"LI-V(\d+)\.(\d+)\.(\d+)");
        if (legacyMatch.Success)
        {
            if (int.TryParse(legacyMatch.Groups[1].Value, out var major) &&
                int.TryParse(legacyMatch.Groups[2].Value, out var minor) &&
                int.TryParse(legacyMatch.Groups[3].Value, out var build))
            {
                return new Version(major, minor, build);
            }
        }

        var firebirdMatch = Regex.Match(versionString, @"Firebird\s+(\d+)\.(\d+)");
        if (firebirdMatch.Success)
        {
            if (int.TryParse(firebirdMatch.Groups[1].Value, out var major) &&
                int.TryParse(firebirdMatch.Groups[2].Value, out var minor))
            {
                return new Version(major, minor);
            }
        }

        return null;
    }

    internal override async Task<string> GetDatabaseVersionCoreAsync(ITrackedConnection connection, bool useAsync)
    {
        // Try engine context first; if returns null or empty, surface empty (do not attempt monitor)
        try
        {
            await using var cmd = (DbCommand)connection.CreateCommand();
            cmd.CommandText = EngineVersionQuery;
            var result = await ScalarAsync(cmd, useAsync).ConfigureAwait(false);
            var s = result?.ToString() ?? string.Empty;
            if (!string.IsNullOrEmpty(s))
            {
                return s;
            }

            // If engine query returned null/empty, tests expect an empty string, not a monitor fallback
            return string.Empty;
        }
        catch
        {
            // ignore and try monitor table next
        }

        // Try monitor table; same null/empty handling
        try
        {
            await using var cmd = (DbCommand)connection.CreateCommand();
            cmd.CommandText = MonitorVersionQuery;
            var result = await ScalarAsync(cmd, useAsync).ConfigureAwait(false);
            var s = result?.ToString() ?? string.Empty;
            if (!string.IsNullOrEmpty(s))
            {
                return s;
            }
        }
        catch
        {
            // The monitor table can be unavailable (permissions, old engine); no version string is returned and the caller uses the provider-reported one.
        }

        // Both attempts failed (engine threw and monitor had no data)
        return string.Empty;
    }

    public override DbParameter CreateDbParameter<T>(string? name, DbType type, T value)
    {
        // An already-zoned value (a DateTimeOffset converted below, now being re-created by
        // SqlContainer.CloneParameter) keeps its Object type: CONFIRMED live, FirebirdClient reports
        // such a parameter's DbType as Binary, which would otherwise be re-requested here.
        if (FirebirdZonedDateTimeInterop.IsZoned(value))
        {
            return base.CreateDbParameter<object?>(name, DbType.Object, value);
        }

        // Intercept unsupported types before they reach the provider parameter's set_DbType
        // The value is boxed, and the base re-entered as an object, only for a value this override converts; every other value
        // (a Guid, an int, a string) goes on as its own type, unboxed, so the base's type checks stay decided per type.
        var targetType = type;
        object? targetValue = null;
        var converted = false;

        if (type == DbType.Boolean)
        {
            targetType = DbType.Int16;
            converted = true;
            targetValue = value;
            if (value is bool boolValue)
            {
                targetValue = boolValue ? (short)1 : (short)0;
            }
        }
        else if (type == DbType.Time && value is DateTimeOffset timeWithOffset && IsInitialized &&
                 ProductInfo.ParsedVersion?.Major >= 4 &&
                 FirebirdZonedDateTimeInterop.CreateUtcTime(timeWithOffset, Factory.GetType().Assembly) is { } zonedTime)
        {
            // TYPE-002: a DateTimeOffset declared DbType.Time is a TIME WITH TIME ZONE value, sent as an
            // FbZonedTime holding the UTC time (FirebirdClient rejects a TimeSpan there: "Incorrect time
            // zone value", and accepts named zones only, confirmed live).
            targetType = DbType.Object;
            targetValue = zonedTime;
            converted = true;
        }
        else if (type == DbType.DateTimeOffset)
        {
            // FirebirdClient rejects DbType.DateTimeOffset outright ("Invalid data type: 27").
            // Firebird 4+ (TIMESTAMP WITH TIME ZONE exists): send the UTC instant as an
            // FbZonedDateTime in zone "UTC". CONFIRMED live (5.0.4 / FirebirdClient 10.3.3): the driver
            // encodes it against the server-described column type, so a TIMESTAMP WITH TIME ZONE
            // column stores the instant and a plain TIMESTAMP column stores the UTC wall time -
            // exactly what the UTC-DateTime coercion below stores, under any session time zone.
            // Firebird 3 (no zoned types), before detection, or without the driver type: coerce to a
            // UTC DateTime (Unspecified kind prevents provider-side time-zone adjustment).
            object? zoned = null;
            if (IsInitialized && ProductInfo.ParsedVersion?.Major >= 4 && TryGetInstant(value, out var instant))
            {
                zoned = FirebirdZonedDateTimeInterop.CreateUtc(instant, Factory.GetType().Assembly);
            }

            converted = true;
            if (zoned != null)
            {
                targetType = DbType.Object;
                targetValue = zoned;
            }
            else
            {
                targetType = DbType.DateTime;
                targetValue = UtcWallTime(value);
            }
        }

        // 2.0.5 always re-entered the base as an object, so a T that is an interface or an open class was validated by its
        // value's runtime type; keep that for such a T (a string, an int or a Guid has no runtime type but its own).
        if (converted)
        {
            return base.CreateDbParameter<object?>(name, targetType, targetValue);
        }

        return value is not string && AnyRuntimeType<T>.Possible
            ? base.CreateDbParameter<object?>(name, type, value)
            : base.CreateDbParameter(name, type, value);
    }

    // Whether T can hold a value whose runtime type isn't T itself (an object, an interface, an abstract or open class),
    // decided once per T.
    private static class AnyRuntimeType<T>
    {
        internal static readonly bool Possible = !typeof(T).IsValueType && !typeof(T).IsSealed;
    }

    // Connection pooling properties for Firebird
    // SupportsExternalPooling, PoolingSettingName, DefaultMaxPoolSize inherited from base (true, "Pooling", 100)
    public override string? MinPoolSizeSettingName => "MinPoolSize";
    public override string? MaxPoolSizeSettingName => "MaxPoolSize";

    // Firebird: "violation of PRIMARY OR UNIQUE KEY constraint <name> on table <table>"
    // Its upsert is a MERGE (UPDATE OR INSERT on Firebird) with no serialization hint, so two callers on one new key
    // can both insert and one gets a unique violation: re-run it once and it matches (audit G-01, proven live).
    public override bool UpsertRetriesOnUniqueViolation => true;

    public override bool IsUniqueViolation(DbException ex) =>
        ex.Message.Contains("violation of PRIMARY", StringComparison.OrdinalIgnoreCase) ||
        ex.Message.Contains("violation of UNIQUE", StringComparison.OrdinalIgnoreCase);

    // Firebird: "validation error for column X, value \"*** null ***\""
    public override bool IsNotNullViolation(DbException ex) =>
        ex.Message.Contains("*** null ***", StringComparison.OrdinalIgnoreCase) ||
        ex.Message.Contains("NOT NULL", StringComparison.OrdinalIgnoreCase) ||
        ex.Message.Contains("not-null", StringComparison.OrdinalIgnoreCase);

    protected override bool TryClassifyProviderException(DbException ex, out DbErrorCategory category)
    {
        // isc_read_only_trans 335544361 (live); isc_read_only_database 335544765 (documented) (REV-050).
        if (TryGetProviderErrorCode(ex) is 335544361 or 335544765)
        {
            category = DbErrorCategory.ReadOnlyViolation;
            return true;
        }

        var sqlState = TryGetProviderSqlState(ex);

        // Firebird cannot distinguish a true lock-cycle deadlock from an optimistic update
        // conflict — confirmed against a live container, both scenarios produce the identical
        // SQLSTATE 40001 / "update conflicts with concurrent update" signature. Classified as
        // SerializationFailure here, matching the same ambiguous-40001 precedent used for Db2.
        if (string.Equals(sqlState, "40001", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("update conflicts with concurrent update", StringComparison.OrdinalIgnoreCase))
        {
            category = DbErrorCategory.SerializationFailure;
            return true;
        }

        // Firebird 3+ uses SQLSTATE class 23 for all integrity constraint violations, with a
        // message fallback for drivers that don't populate SqlState. Checked as a generic
        // category-level fallback, distinct from IsUniqueViolation/IsForeignKeyViolation/
        // IsNotNullViolation/IsCheckConstraintViolation (already checked earlier in
        // SqlDialect.ClassifyException, before this method is ever called) — those four are all
        // message-substring based and each need specific wording to identify ONE kind, so a bare
        // SqlState with no matching message text (or an empty message) still needs to register as
        // a constraint violation at the category level even though Translate's kind-specific
        // dispatch cannot name which kind it is.
        if (IsIntegrityConstraintSqlState(sqlState))
        {
            category = DbErrorCategory.ConstraintViolation;
            return true;
        }

        if (ex.Message.Contains("violation of", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("*** null ***", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("CHECK constraint", StringComparison.OrdinalIgnoreCase))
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
            IsolationLevel.ReadCommitted,
            IsolationLevel.Snapshot,
            IsolationLevel.Serializable
        };

    internal override Dictionary<IsolationProfile, IsolationLevel> GetIsolationProfileMapping(bool allowSnapshotIsolation) =>
        new Dictionary<IsolationProfile, IsolationLevel>
        {
            [IsolationProfile.SafeNonBlockingReads] = IsolationLevel.Snapshot,
            [IsolationProfile.StrictConsistency] = IsolationLevel.Serializable,
            [IsolationProfile.FastWithRisks] = IsolationLevel.ReadCommitted
        };

    // REV-039: the translator for this database's provider exceptions; no type mappings or
    // value formats of its own.
    internal static DatabaseTraits CreateFirebirdTraits() =>
        new(SupportedDatabase.Firebird, new FirebirdExceptionTranslator());
}
