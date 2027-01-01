// =============================================================================
// FILE: DuckDbDialect.cs
// PURPOSE: DuckDB specific dialect implementation for analytical workloads.
//
// AI SUMMARY:
// - Supports DuckDB 0.8+ with modern analytical SQL features.
// - Key features:
//   * MERGE statement support (DuckDB 1.4+)
//   * Parameter marker: $ (dollar sign)
//   * Identifier quoting: "name" (double quotes)
//   * Max parameters: 65535 (theoretical limit)
//   * Excellent SQL standard compliance
// - MERGE RETURNING support in DuckDB 1.4+.
// - DuckDB MERGE does not allow table alias on UPDATE SET left side.
// - Embedded analytics database with columnar storage.
// - Handles in-memory and file-based connections.
// - Connection mode similar to SQLite handling.
// =============================================================================

using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using pengdows.crud.enums;
using pengdows.crud.types.coercion;
using pengdows.crud.exceptions.translators;
using pengdows.crud.infrastructure;
using pengdows.crud.@internal;
using pengdows.crud.wrappers;

namespace pengdows.crud.dialects;

/// <summary>
/// DuckDB dialect with modern analytical SQL features.
/// </summary>
/// <remarks>
/// <para>
/// Supports DuckDB 0.8 and later with excellent SQL standard compliance.
/// Optimized for analytical/OLAP workloads with columnar storage.
/// </para>
/// <para>
/// <strong>UPSERT:</strong> Uses MERGE statement (DuckDB 1.4+).
/// Note: MERGE UPDATE SET cannot use table alias on left side.
/// </para>
/// <para>
/// <strong>Connection Modes:</strong> Similar to SQLite, uses SingleConnection
/// or SingleWriter mode based on connection string.
/// </para>
/// </remarks>
internal class DuckDbDialect : SqlDialect
{
    internal override bool RequiresSerializedConnectionOpen => true;

    // An INET column (the inet extension) rejects a VARCHAR parameter ("Conversion Error: Type VARCHAR with value '192.168.1.10' can't
    // be cast to the destination type INET", live, DuckDB 2.0.1), so an address written to a column declared NativeType = "INET" goes
    // through CAST(parameter AS INET). It is read as the struct DuckDB.NET returns (DuckDbInetReader), not through a text cast: the
    // cast only reads as an address while the extension is loaded on the connection.
    private static bool IsInet(string? nativeType) => string.Equals(nativeType, "INET", StringComparison.OrdinalIgnoreCase);

    internal override string? NativeTypeArgument(string parameterMarker, string nativeType) =>
        IsInet(nativeType) ? $"CAST({parameterMarker} AS INET)" : base.NativeTypeArgument(parameterMarker, nativeType);

    // DuckDB.NET names a UNION column's type ("Union") and a spatial GEOMETRY column's ("Geometry") and then throws a raw
    // ArgumentException ("Unrecognised type Union (28) for column v") from GetFieldType and GetValue (live, DuckDB.NET 2.0.1). A result
    // set holding one is refused when its reader opens, by name, with what to select instead (UnreadableColumnTypes).
    // A GEOMETRY column (a geometry value object, SpatialValue) is written as WKT through a cast to GEOMETRY and read as its
    // WKT through ST_AsText: DuckDB.NET cannot read the type itself (see UnreadableColumnTypes), and the text round-trips.
    private static bool IsSpatial(IColumnInfo column)
    {
        var type = Nullable.GetUnderlyingType(column.PropertyInfo.PropertyType) ?? column.PropertyInfo.PropertyType;
        return typeof(pengdows.crud.types.valueobjects.SpatialValue).IsAssignableFrom(type);
    }

    public override bool RendersColumnArgument(IColumnInfo column) =>
        IsSpatial(column) || base.RendersColumnArgument(column);

    public override string RenderColumnArgument(string parameterMarker, IColumnInfo column) =>
        IsSpatial(column) ? $"CAST({parameterMarker} AS GEOMETRY)" : base.RenderColumnArgument(parameterMarker, column);

    internal override string RenderColumnSelect(string columnReference, string wrappedName, IColumnInfo column) =>
        IsSpatial(column) ? $"ST_AsText({columnReference}) AS {wrappedName}" : base.RenderColumnSelect(columnReference, wrappedName, column);

    internal override IReadOnlyDictionary<string, string>? UnreadableColumnTypes { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Union"] =
                "a DuckDB UNION column, which DuckDB.NET cannot read (it throws \"Unrecognised type Union\"). Select union_tag(column) " +
                "and union_extract(column, 'member') instead",
            ["Geometry"] =
                "a DuckDB GEOMETRY column, which DuckDB.NET cannot read (it throws \"Unrecognised type Geometry\"). Select " +
                "ST_AsText(column), or ST_AsWKB(column) for bytes, instead"
        };

    internal override bool ReadOnlyConnectionsCanBlockConcurrentWriters => true;

    internal override bool RejectsExplicitIsolationLevelOnBeginTransaction => true;

    internal DuckDbDialect(DbProviderFactory factory, ILogger logger)
        : base(factory, logger)
    {
    }

    public override SupportedDatabase DatabaseType => SupportedDatabase.DuckDB;

    /// <inheritdoc />
    /// <remarks>Embedded, single-writer engine — not client-server.</remarks>
    public override bool IsClientServerDatabase => false;

    /// <inheritdoc />
    public override bool IsEmbeddedSingleWriterEngine => true;

    /// <inheritdoc />
    /// <remarks><c>data source=:memory:</c> is Isolated unless paired with <c>cache=shared</c>.</remarks>
    public override InMemoryKind DetectInMemoryKind(string? connectionString)
    {
        // DuckDB.NET's builder rewrites every data-source alias to "DataSource" (its own
        // InMemoryConnectionString is "DataSource=:memory:"), so match with spaces removed.
        var s = (connectionString ?? string.Empty).ToLowerInvariant().Replace(" ", string.Empty);
        if (!s.Contains("datasource=:memory:"))
        {
            return InMemoryKind.None;
        }

        return s.Contains("cache=shared") ? InMemoryKind.Shared : InMemoryKind.Isolated;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Unlike SqliteDialect, an explicit <see cref="DbMode.Standard"/> request is honored rather
    /// than coerced (<c>allowStandard: true</c>) — DuckDB is documented by its own vendor as
    /// supporting concurrent connections/transactions, so a caller who has read that documentation
    /// can opt in deliberately. <see cref="DbMode.Best"/> still resolves to SingleWriter. See
    /// <see cref="DescribeStandardModeRisk"/> for the risk warning surfaced when this happens.
    /// (Ported from 3.0 b356af1.)
    /// </remarks>
    public override (DbMode Mode, string Reason) CoerceConnectionMode(DbMode requested, string? connectionString,
        bool isLocalDb) =>
        CoerceEmbeddedSingleWriterMode(requested, DetectInMemoryKind(connectionString), allowStandard: true);

    /// <inheritdoc />
    /// <remarks>
    /// DuckDB's optimistic concurrency control lets disjoint-row concurrent writers through, but
    /// aborts a same-row write-write conflict ("Conflict on update!"), which this dialect
    /// classifies as a serialization failure. Confirmed live on 3.0 (b356af1).
    /// </remarks>
    internal override string DescribeStandardModeRisk() =>
        "DuckDB documents support for concurrent connections/transactions, and disjoint-row " +
        "writers genuinely do proceed cleanly — but this was CONFIRMED LIVE to fail for " +
        "same-row/same-resource contention: concurrent writers to the same row can throw " +
        "SerializationConflictException (\"TransactionContext Error: Conflict on update!\"). " +
        "pengdows.crud's SingleWriter mode prevents this (verified live: 20 concurrent same-row " +
        "updates through one shared DatabaseContext, zero conflicts, all 20 applied). Standard " +
        "mode is honored here because it was explicitly requested, but expect intermittent " +
        "serialization-conflict errors under real write contention unless you serialize " +
        "conflicting writes yourself.";

    public override string ParameterMarker => "$";

    // CURRENT_TIMESTAMP alone becomes the session's local time in a TIMESTAMP column.
    public override string CurrentUtcTimestampExpression => "CURRENT_TIMESTAMP AT TIME ZONE 'UTC'";

    public override bool SupportsNamedParameters => true;

    // IMMUTABLE: DuckDB practical parameter limit - do not change without extensive testing
    public override int MaxParameterLimit => 65535;

    // IMMUTABLE: DuckDB identifier length limit - do not change without extensive testing
    public override int ParameterNameMaxLength => 255;

    // DuckDB.NET keeps a prepared statement only on its command, as Microsoft.Data.Sqlite does: an
    // explicit Prepare bought nothing (measured equal, 2026-10-04, PERF-027).
    public override bool PrepareStatements => false;

    // DuckDB only supports SERIALIZABLE isolation.
    public override IsolationLevel ReadCommittedCompatibleIsolationLevel => IsolationLevel.Serializable;

    // DuckDB does not enforce unique or check constraints in the same way OLTP databases do.
    public override bool SupportsUniqueConstraints => false;
    public override bool SupportsCheckConstraints => false;

    // DuckDB stores GUIDs as VARCHAR UUID strings (no native UUID column type in older versions).
    protected override GuidStorageFormat GuidFormat => GuidStorageFormat.String;

    // DuckDB has excellent SQL standard compliance and modern features
    // DuckDB.NET's DuckDBDataReader.Close (through 1.5.5) closes the connection before releasing the
    // reader's native objects when the reader was opened with CommandBehavior.CloseConnection. When that
    // connection is the file's last one, DuckDB.NET closes the database while those objects are alive.
    // CONFIRMED live (DuckDB.NET 1.3.2 and 1.5.5): concurrent reads and writes on one file then failed
    // intermittently with WAL-replay failures, checksum corruption, FATAL "database has been
    // invalidated" and native crashes; raw DuckDB.NET failed 29/30 runs with CloseConnection and 0/30
    // with CommandBehavior.Default. Fixed upstream (f94d52b) and released in DuckDB.NET 1.5.6: CONFIRMED
    // by decompiling the 1.5.6 package (Close() disposes the result enumerator before
    // command.CloseConnection(); assembly version 1.5.6.0) and by our upstream regression test passing at
    // the 1.5.6 release commit (e28f086) while failing with the old order. TrackedReader closes the
    // connection itself, in the safe order, so nothing is lost by not asking on 1.5.5 and older.
    internal override bool SupportsCloseConnectionReaderBehavior =>
        !ProviderHasCloseConnectionBug(Factory.GetType().Assembly.GetName());

    private static readonly Version LastDuckDbNetWithCloseConnectionBug = new(1, 5, 5);

    /// <summary>
    /// True for DuckDB.NET 1.5.5 and older, which close the connection too early on
    /// CommandBehavior.CloseConnection. DuckDB.NET stamps its package version as the assembly version
    /// (1.5.5 is 1.5.5.0). A provider that isn't DuckDB.NET's own assembly (a test double or a wrapper)
    /// is assumed affected, since not asking for CloseConnection costs nothing.
    /// </summary>
    internal static bool ProviderHasCloseConnectionBug(System.Reflection.AssemblyName provider)
    {
        if (!string.Equals(provider.Name, "DuckDB.NET.Data", StringComparison.OrdinalIgnoreCase) ||
            provider.Version is not { } version)
        {
            return true;
        }

        // Compare major.minor.build only: new Version(1, 5, 5) sorts below 1.5.5.0.
        var release = new Version(version.Major, version.Minor, Math.Max(version.Build, 0));
        return release <= LastDuckDbNetWithCloseConnectionBug;
    }

    // TYPE-005: DuckDB.NET's HugeInt binding takes only ±(2^127 - 1) (confirmed live); exact text casts.
    internal override bool BindsWideIntegersAsText => true;

    public override bool SupportsMerge => IsVersionAtLeast(1, 4); // MERGE support added in v1.4.0
    public override bool SupportsMergeReturning => IsVersionAtLeast(1, 4); // MERGE RETURNING support added in v1.4.0

    // DuckDB MERGE does NOT allow table alias on left side of UPDATE SET
    // Correct: UPDATE SET col = value
    // Error:   UPDATE SET t.col = value  -- "SET columns cannot be qualified"
    public override bool MergeUpdateRequiresTargetAlias => false;

    public override bool SupportsInsertOnConflict => true; // ON CONFLICT support
    public override bool SupportsOnConflictWhere => true; // DO UPDATE ... WHERE
    public override bool SupportsJsonTypes => true; // Excellent JSON support
    public override bool SupportsArrayTypes => true; // Strong array support
    public override bool SupportsWindowFunctions => true; // Comprehensive window functions
    public override bool SupportsEnhancedWindowFunctions => true; // Advanced window functions including FILL
    public override bool SupportsCommonTableExpressions => true; // Full CTE support
    public override bool SupportsNamespaces => true; // Schema support
    public override bool SupportsXmlTypes => false; // No XML support
    public override bool SupportsTemporalData => false; // No temporal tables yet
    public override bool SupportsRowPatternMatching => false; // Not yet supported
    public override bool SupportsMultidimensionalArrays => true; // Nested structures
    public override bool SupportsInsertReturning => true; // DuckDB supports RETURNING clause
    // The engine has no savepoints: verified live on DuckDB 1.3.2 and 1.5.5, where SAVEPOINT,
    // ROLLBACK TO SAVEPOINT and RELEASE SAVEPOINT are all parser errors.
    public override bool SupportsSavepoints => false;

    // Database encryption support (DuckDB 1.4.0+)
    public virtual bool SupportsEncryption => IsVersionAtLeast(1, 4); // AES-256-GCM encryption with ATTACH

    // FILL window function support (DuckDB 1.4.0+)
    public virtual bool SupportsFillWindowFunction =>
        IsVersionAtLeast(1, 4); // FILL() window function for interpolation

    public override string GetLastInsertedIdQuery()
    {
        return "SELECT lastval()"; // DuckDB supports lastval() like PostgreSQL
    }

    public override string UpsertIncomingColumn(string columnName)
    {
        return $"EXCLUDED.{WrapObjectName(columnName)}";
    }

    public override string GetVersionQuery()
    {
        return "SELECT version()";
    }

    internal override void ApplyConnectionSettingsCore(
        IDbConnection connection,
        IDatabaseContext context,
        bool readOnly,
        string? connectionStringOverride)
    {
        var cs = string.IsNullOrWhiteSpace(connectionStringOverride)
            ? InternalConnectionStringAccess.GetRawConnectionString(context)
            : connectionStringOverride;

        if (readOnly && !IsMemoryDatabase(cs) &&
            cs.IndexOf("access_mode=READ_ONLY", StringComparison.OrdinalIgnoreCase) < 0)
        {
            cs = $"{cs};access_mode=READ_ONLY";
        }

        // DuckDB 1.4.0+ supports database encryption via ATTACH with ENCRYPTION_KEY
        // This is handled at the SQL level via ATTACH commands, not connection string parameters
        // The connection string itself does not need modification for encryption

        connection.ConnectionString = cs;
    }

    internal override string GetReadOnlyConnectionString(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return connectionString;
        }

        return IsMemoryDatabase(connectionString)
            ? connectionString
            : $"{connectionString};access_mode=READ_ONLY";
    }

    private const string ReadOnlyConnectionParam = "access_mode=READ_ONLY";

    // Read-only enforcement for DuckDB uses the connection string parameter access_mode=READ_ONLY,
    // applied at database-open time via ApplyConnectionSettingsCore and GetReadOnlyConnectionString.
    // This is the only reliable enforcement path: access_mode is a file-open attribute set when
    // DuckDB opens the database file and cannot be changed on an already-open connection.
    // No session SQL or transaction SQL is used for read-only enforcement.
    public override string? GetReadOnlyConnectionParameter()
    {
        return ReadOnlyConnectionParam;
    }

    /// <summary>
    /// DuckDB read-only mode is enforced via <c>access_mode=READ_ONLY</c> in the connection string
    /// (see <see cref="ApplyConnectionSettingsCore"/> and <see cref="GetReadOnlyConnectionString"/>),
    /// not via session SQL. Returns empty string to avoid an extra RTT on every connection open.
    /// </summary>
    public override string GetFinalSessionSettings(bool readOnly)
    {
        return string.Empty;
    }

    public override string GetConnectionSessionSettings(IDatabaseContext context, bool readOnly)
    {
        return string.Empty;
    }

    internal override async Task<string?> GetProductNameCoreAsync(ITrackedConnection connection, bool useAsync)
    {
        // Try SELECT version() first
        try
        {
            await using var cmd = (DbCommand)connection.CreateCommand();
            cmd.CommandText = "SELECT version()";
            var result = await ScalarAsync(cmd, useAsync).ConfigureAwait(false);
            if (result is string s && !string.IsNullOrEmpty(s))
            {
                if (s.ToLowerInvariant().Contains("duckdb"))
                {
                    return "DuckDB";
                }
                // If version query succeeded but doesn't mention DuckDB, try pragma next
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Failed to get DuckDB product name from version query");
        }

        // Fallback: try to detect DuckDB through pragma regardless of the first attempt's outcome
        try
        {
            await using var cmd = (DbCommand)connection.CreateCommand();
            cmd.CommandText = "PRAGMA version";
            var result = await ScalarAsync(cmd, useAsync).ConfigureAwait(false);
            if (result is string s && !string.IsNullOrEmpty(s))
            {
                return "DuckDB";
            }
        }
        catch
        {
            // Product detection is a probe: any failure of the PRAGMA means this is not DuckDB (an unreachable server fails later, on open), so return null.
        }

        return null;
    }

    public override string ExtractProductNameFromVersion(string versionString)
    {
        return "DuckDB";
    }

    public override SqlStandardLevel DetermineStandardCompliance(Version? version)
    {
        if (version == null)
        {
            // DuckDB has excellent SQL standard compliance even in early versions
            return SqlStandardLevel.Sql2016;
        }

        // DuckDB version mapping (major.minor.patch)
        return version.Major switch
        {
            >= 1 => SqlStandardLevel.Sql2016, // v1.0+ has excellent SQL:2016 compliance
            0 when version.Minor >= 9 => SqlStandardLevel.Sql2016, // v0.9+ modern features
            0 when version.Minor >= 7 => SqlStandardLevel.Sql2011, // v0.7+ good compliance
            0 when version.Minor >= 5 => SqlStandardLevel.Sql2008, // v0.5+ basic modern features
            _ => SqlStandardLevel.Sql2003 // Early versions
        };
    }

    public override Version? ParseVersion(string versionString)
    {
        if (string.IsNullOrWhiteSpace(versionString))
        {
            return null;
        }

        // Try standard version parsing first
        var standardVersion = base.ParseVersion(versionString);
        if (standardVersion != null)
        {
            return standardVersion;
        }

        // DuckDB specific parsing for format like "v1.0.0" or "DuckDB v0.9.2"
        var duckDbMatch = Regex.Match(
            versionString,
            @"(?:DuckDB\s+)?v?(\d+)\.(\d+)\.(\d+)(?:-\w+)?",
            RegexOptions.IgnoreCase);

        if (duckDbMatch.Success)
        {
            if (int.TryParse(duckDbMatch.Groups[1].Value, out var major) &&
                int.TryParse(duckDbMatch.Groups[2].Value, out var minor) &&
                int.TryParse(duckDbMatch.Groups[3].Value, out var patch))
            {
                return new Version(major, minor, patch);
            }
        }

        return null;
    }

    internal override async Task<string> GetDatabaseVersionCoreAsync(ITrackedConnection connection, bool useAsync)
    {
        var selectFailed = false;
        var pragmaFailed = false;

        try
        {
            await using var cmd = (DbCommand)connection.CreateCommand();
            cmd.CommandText = "SELECT version()";
            var result = await ScalarAsync(cmd, useAsync).ConfigureAwait(false);
            if (result is string s && !string.IsNullOrEmpty(s))
            {
                return s;
            }

            // If SELECT returned null/empty, tests expect an empty string, not a pragma fallback
            return string.Empty;
        }
        catch (Exception ex)
        {
            selectFailed = true;
            Logger.LogDebug(ex, "Failed to get DuckDB version using SELECT version()");
        }

        // Fallback to pragma only when SELECT failed with an exception
        try
        {
            await using var cmd = (DbCommand)connection.CreateCommand();
            cmd.CommandText = "PRAGMA version";
            var result = await ScalarAsync(cmd, useAsync).ConfigureAwait(false);
            if (result is string s && !string.IsNullOrEmpty(s))
            {
                return s;
            }
        }
        catch (Exception ex)
        {
            pragmaFailed = true;
            Logger.LogDebug(ex, "Failed to get DuckDB version using PRAGMA version");
        }

        // If both attempts threw errors or produced no meaningful string, return empty string to signal unknown
        if (selectFailed && pragmaFailed)
        {
            return string.Empty;
        }

        return string.Empty;
    }

    public override DbParameter CreateDbParameter<T>(string? name, DbType type, T value)
    {
        // A DateTimeOffset declared as a time is TIME WITH TIME ZONE (TIMETZ): its time and offset go as text, which TIMETZ casts
        // to. The base validator refuses the CLR type, so this is converted before it runs.
        if (type == DbType.Time && (object?)value is DateTimeOffset zoned)
        {
            return CreateDbParameter<string>(name, DbType.String, zoned.ToString("HH:mm:ss.ffffffzzz", System.Globalization.CultureInfo.InvariantCulture));
        }

        var parameter = base.CreateDbParameter(name, type, value);

        // DuckDB BIT takes its bit string; DuckDB.NET binds a BitArray as its ToString() (TYPE-002).
        if (value is System.Collections.BitArray bits)
        {
            var text = BitStringFormat.Format(bits);
            parameter.DbType = DbType.String;
            parameter.Value = text;
            parameter.Size = Math.Max(text.Length, 1);
            return parameter;
        }

        // WRT-008: an INTERVAL value is sent as DuckDB's own interval text (see IntervalText).
        if (value is TimeSpan interval && type == DbType.Object)
        {
            var text = IntervalText(interval);
            parameter.DbType = DbType.String;
            parameter.Value = text;
            parameter.Size = Math.Max(text.Length, 1);
            return parameter;
        }

        // A TIME column: DuckDB.NET 1.5.6.1 binds a TimeSpan as an INTERVAL whatever its DbType says, and DuckDB can't cast
        // INTERVAL to TIME where it can't infer the type (a MERGE source). A TimeOnly binds as a TIME on every release.
        if (type == DbType.Time && parameter.Value is TimeSpan clock && IsTimeOfDay(clock))
        {
            parameter.Value = TimeOnly.FromTimeSpan(clock);
            return parameter;
        }

        // DuckDB specific parameter handling
        if (type == DbType.Boolean && value is bool boolValue)
        {
            // DuckDB has native boolean support
            parameter.DbType = DbType.Boolean;
            parameter.Value = boolValue;
        }

        return parameter;
    }

    private static bool IsTimeOfDay(TimeSpan value) => value >= TimeSpan.Zero && value < TimeSpan.FromDays(1);

    // A TimeSpan reassigned through SetParameterValue gets the text (an interval) or the TimeOnly (a time of day) that
    // CreateDbParameter binds.
    public override object? PrepareParameterValue(object? value, DbType dbType)
    {
        if (value is TimeSpan interval && dbType is DbType.Object or DbType.String)
        {
            return IntervalText(interval);
        }

        if (value is TimeSpan clock && dbType == DbType.Time && IsTimeOfDay(clock))
        {
            return TimeOnly.FromTimeSpan(clock);
        }

        return base.PrepareParameterValue(value, dbType);
    }

    internal override DbType? DbTypeForReassignedValue(object? newValue, object? preparedValue) =>
        newValue is TimeSpan && preparedValue is string ? DbType.String : null;

    // TYPE-022, confirmed live (DuckDB.NET 1.5.6): an INTERVAL reports TimeSpan, but the driver's
    // conversion throws for every negative value (its microseconds are signed, exposed as ulong) and
    // for months >= 1, and drops negative months. GetProviderSpecificValue returns the stored
    // DuckDBInterval (Months, Days, Micros), which is converted here exactly.
    internal override bool ReadsUnresolvedColumns => true;

    internal override bool ReadsResolvedColumnsByDataTypeName => true;

    internal override Type? GetUnresolvedColumnType(string dataTypeName) =>
        dataTypeName.Equals("Interval", StringComparison.OrdinalIgnoreCase) ? typeof(TimeSpan) : null;

    internal override object ReadUnresolvedColumn(IDataRecord record, int ordinal, Type type)
    {
        if (type != typeof(TimeSpan) || record is not DbDataReader reader)
        {
            return base.ReadUnresolvedColumn(record, ordinal, type);
        }

        return IntervalParts.ToTimeSpan(reader.GetProviderSpecificValue(ordinal));
    }

    /// <summary>
    /// DuckDB interval text: days, then a signed clock to the microsecond (DuckDB's resolution; the
    /// last 100 ns digit is truncated). DuckDB.NET binds a TimeSpan natively only when DuckDB infers
    /// the parameter's type from a target column; in a MERGE source's SELECT it sent
    /// TimeSpan.ToString() text ("3.04:05:06.7890070"), which DuckDB can't cast, and it can't bind a
    /// negative TimeSpan at all. This text works in INSERT, MERGE and WHERE (WRT-008, confirmed live
    /// on DuckDB.NET 1.5.6).
    /// </summary>
    internal static string IntervalText(TimeSpan interval)
    {
        var clock = interval - TimeSpan.FromDays(interval.Days);
        var sign = clock < TimeSpan.Zero ? "-" : string.Empty;
        var abs = clock.Duration();
        var micros = abs.Ticks % TimeSpan.TicksPerSecond / 10;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{interval.Days} days {sign}{abs.Hours:00}:{abs.Minutes:00}:{abs.Seconds:00}.{micros:000000}");
    }

    public override bool SupportsRegularExpressions => true;
    public override bool SupportsSubqueries => true;
    public override bool SupportsOuterJoins => true;
    public override bool SupportsUnion => true;

    // Connection pooling properties for DuckDB (in-process, no pooling)
    public override bool SupportsExternalPooling => false; // in-process
    public override string? PoolingSettingName => null;
    public override string? MinPoolSizeSettingName => null;
    public override string? MaxPoolSizeSettingName => null;
    internal override int DefaultMaxPoolSize => int.MaxValue;

    // DuckDB uses standard SQLSTATE codes; fall back to message when the driver doesn't
    // populate SqlState.
    public override bool IsUniqueViolation(DbException ex) =>
        HasSqlState(ex, "23505") ||
        ex.Message.Contains("Duplicate key", StringComparison.OrdinalIgnoreCase) ||
        ex.Message.Contains("unique constraint", StringComparison.OrdinalIgnoreCase) ||
        ex.Message.Contains("primary key constraint", StringComparison.OrdinalIgnoreCase);

    public override bool IsForeignKeyViolation(DbException ex) =>
        HasSqlState(ex, "23503") ||
        ex.Message.Contains("foreign key", StringComparison.OrdinalIgnoreCase);

    public override bool IsNotNullViolation(DbException ex) =>
        HasSqlState(ex, "23502") ||
        ex.Message.Contains("NOT NULL constraint", StringComparison.OrdinalIgnoreCase);

    public override bool IsCheckConstraintViolation(DbException ex) =>
        HasSqlState(ex, "23514") ||
        ex.Message.Contains("CHECK constraint", StringComparison.OrdinalIgnoreCase);

    // DuckDB.NET 2.0 refuses a TimeSpan outside a time of day while binding the parameter, with a plain
    // InvalidCastException. Matched on the binding shape (the parameter name and "out of range"), so an unrelated
    // cast failure is not taken for a value refusal.
    internal override bool IsProviderValueRefusal(Exception exception) =>
        exception is InvalidCastException &&
        exception.Message.Contains("for parameter", StringComparison.OrdinalIgnoreCase) &&
        exception.Message.Contains("out of range", StringComparison.OrdinalIgnoreCase);

    protected override bool TryClassifyProviderException(DbException ex, out DbErrorCategory category)
    {
        var sqlState = TryGetProviderSqlState(ex);

        // 25006 = READ_ONLY_SQL_TRANSACTION: write attempted on a read-only connection.
        if (sqlState == "25006")
        {
            category = DbErrorCategory.ReadOnlyViolation;
            return true;
        }

        // DuckDB enforces read-only at the connection/binder level and rejects writes before
        // execution, with no SqlState populated for this shape — confirmed live: "Binder Error:
        // Cannot execute statement of type "INSERT" on database "..." which is attached in
        // read-only mode!"
        // Only DuckDB's read-only refusals: any "read only" text also matched a syntax error that
        // echoes "SET TRANSACTION READ ONLY" (REV-065, live).
        if (ex.Message.Contains("read-only mode", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("read-only transaction", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("read-only database", StringComparison.OrdinalIgnoreCase))
        {
            category = DbErrorCategory.ReadOnlyViolation;
            return true;
        }

        // Confirmed against a real concurrent-write conflict: DuckDBException.ErrorType reports
        // "Transaction" (not "Serialization") with this message shape across all three mutation
        // kinds ("Conflict on insert!"/"Conflict on update!"/"Conflict on tuple deletion!") — match
        // the shared "Conflict on" prefix rather than "Conflict on update" alone so all three are
        // covered, matching DuckDbExceptionTranslator's own check.
        if (ex.Message.Contains("Conflict on", StringComparison.OrdinalIgnoreCase))
        {
            category = DbErrorCategory.SerializationFailure;
            return true;
        }

        // DuckDB uses ANSI SQLSTATE class 23 for constraint violations, with a message fallback
        // for drivers that don't populate SqlState. Checked as a generic category-level fallback,
        // distinct from IsUniqueViolation/IsForeignKeyViolation/IsNotNullViolation/
        // IsCheckConstraintViolation (already checked earlier in SqlDialect.ClassifyException,
        // before this method is ever called) — those four each need to positively identify ONE
        // specific kind, so a constraint signal too generic for any of them individually still
        // needs to register as a constraint violation at the category level.
        if (IsIntegrityConstraintSqlState(sqlState))
        {
            category = DbErrorCategory.ConstraintViolation;
            return true;
        }

        if (ex.Message.Contains("Constraint Error", StringComparison.OrdinalIgnoreCase))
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
            IsolationLevel.Serializable
        };

    internal override Dictionary<IsolationProfile, IsolationLevel> GetIsolationProfileMapping(bool allowSnapshotIsolation) =>
        new Dictionary<IsolationProfile, IsolationLevel>
        {
            [IsolationProfile.SafeNonBlockingReads] = IsolationLevel.Serializable,
            [IsolationProfile.StrictConsistency] = IsolationLevel.Serializable,
            [IsolationProfile.FastWithRisks] = IsolationLevel.Serializable
        };

    // REV-039: the translator for this database's provider exceptions; no type mappings or
    // value formats of its own.
    internal static DatabaseTraits CreateDuckDbTraits() =>
        new(SupportedDatabase.DuckDB, new DuckDbExceptionTranslator())
        {
            // DuckDB's INTERVAL takes the day-time value as a TimeSpan, days kept (it refuses ISO text).
            IntervalFormat = IntervalWireFormat.DayTimeSpan,
            // The spatial extension's GEOMETRY has no SRID: the value travels as plain WKT (ST_GeomFromText writes it).
            SpatialFormat = SpatialWireFormat.WellKnownTextWithoutSrid,
            // A map is stored as its JSON text (DuckDB.NET does not map a dictionary to its MAP type).
            RegisterTypeMappings = registry => TextCollections.RegisterMappings(registry, SupportedDatabase.DuckDB),
            RegisterCoercions = registry => TextCollections.RegisterCoercions(registry, SupportedDatabase.DuckDB)
        };
}
