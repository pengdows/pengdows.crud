// =============================================================================
// FILE: SqliteDialect.cs
// PURPOSE: SQLite specific dialect implementation.
//
// AI SUMMARY:
// - Supports SQLite 3.24+ with good SQL standard compliance.
// - Key features:
//   * INSERT ... ON CONFLICT for upserts (no MERGE support)
//   * Parameter marker: @ (at sign)
//   * Identifier quoting: "name" (double quotes)
//   * Max parameters: 999, or 32766 on 3.32+ (SQLITE_MAX_VARIABLE_NUMBER defaults)
//   * Commands not prepared by default (the driver keeps a prepared statement per command; PERF-027)
// - Connection mode detection:
//   * Isolated :memory: -> SingleConnection mode
//   * File mode -> SingleWriter mode
//   * Shared-cache in-memory -> SingleWriter mode with a read sentinel
// - Only Microsoft.Data.Sqlite is supported; System.Data.SQLite is rejected at construction (3.0).
// - RETURNING clause for getting generated IDs (SQLite 3.35+).
// - Savepoint support for nested transaction semantics.
// =============================================================================

using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Logging;
using pengdows.crud.enums;
using pengdows.crud.exceptions.translators;
using pengdows.crud.types;
using pengdows.crud.types.coercion;
using pengdows.crud.infrastructure;
using pengdows.crud.@internal;
using pengdows.crud.wrappers;

namespace pengdows.crud.dialects;

/// <summary>
/// SQLite dialect with good SQL standard compliance.
/// </summary>
/// <remarks>
/// <para>
/// Supports SQLite 3.24+ for UPSERT and 3.35+ for RETURNING clause.
/// </para>
/// <para>
/// <strong>Connection Modes:</strong> DatabaseContext automatically selects
/// appropriate DbMode based on connection string:
/// </para>
/// <list type="bullet">
/// <item><description>isolated <c>:memory:</c> - Uses SingleConnection mode</description></item>
/// <item><description>shared-cache in-memory - Uses SingleWriter mode with a read sentinel</description></item>
/// <item><description>File path - Uses SingleWriter mode</description></item>
/// </list>
/// <para>
/// <strong>UPSERT:</strong> Uses INSERT ... ON CONFLICT DO UPDATE.
/// </para>
/// </remarks>
internal class SqliteDialect : SqlDialect
{
    internal override bool EnforcesReadOnlyTransactions => true;

    internal SqliteDialect(DbProviderFactory factory, ILogger logger)
        : base(factory, logger)
    {
        var ns = factory.GetType().Namespace ?? string.Empty;
        if (ns.Contains("System.Data.SQLite", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException(
                "System.Data.SQLite is not supported in pengdows.crud 3.0. Use Microsoft.Data.Sqlite, which is the supported SQLite provider.");
        }
    }

    public override SupportedDatabase DatabaseType => SupportedDatabase.Sqlite;

    /// <inheritdoc />
    /// <remarks>Embedded, single-writer engine — not client-server.</remarks>
    public override bool IsClientServerDatabase => false;

    /// <inheritdoc />
    public override bool IsEmbeddedSingleWriterEngine => true;

    /// <inheritdoc />
    /// <remarks>
    /// <c>:memory:</c> (or a bare <c>mode=memory</c>/<c>filename=:memory:</c>/<c>datasource=:memory:</c>
    /// data source) is Isolated unless paired with <c>cache=shared</c>, in which case it's Shared.
    /// </remarks>
    public override InMemoryKind DetectInMemoryKind(string? connectionString)
    {
        var cs = (connectionString ?? string.Empty).Trim();
        var normalized = cs.ToLowerInvariant().Replace(" ", string.Empty);

        var dataSource = ExtractDataSourcePath(connectionString ?? string.Empty) ?? string.Empty;
        var dataSourceLower = dataSource.ToLowerInvariant();
        var dataSourceIsMemory = dataSourceLower.Contains(":memory:");
        var modeMem = normalized.Contains("mode=memory") ||
                      normalized.Contains("filename=:memory:") ||
                      normalized.Contains("datasource=:memory:") ||
                      dataSourceIsMemory;
        if (!modeMem)
        {
            return InMemoryKind.None;
        }

        var cacheShared = normalized.Contains("cache=shared");
        var dsIsLiteralMem = dataSourceIsMemory ||
                              normalized.Contains("datasource=:memory:") ||
                              normalized.Contains("filename=:memory:");
        if (cacheShared && !dsIsLiteralMem)
        {
            return InMemoryKind.Shared; // e.g., file:name?mode=memory&cache=shared
        }

        return InMemoryKind.Isolated;
    }

    /// <inheritdoc />
    public override (DbMode Mode, string Reason) CoerceConnectionMode(DbMode requested, string? connectionString,
        bool isLocalDb) =>
        CoerceEmbeddedSingleWriterMode(requested, DetectInMemoryKind(connectionString));

    private string? ExtractDataSourcePath(string connectionString)
    {
        try
        {
            var csb = new DbConnectionStringBuilder { ConnectionString = connectionString };
            return csb.ContainsKey(ConnectionStringHelper.DataSourceKey)
                ? csb[ConnectionStringHelper.DataSourceKey]?.ToString()
                : connectionString;
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Could not parse the SQLite connection string; treating it as the data source.");
            return connectionString;
        }
    }

    public override string ParameterMarker => "@";

    public override bool SupportsNamedParameters => true;

    // IMMUTABLE: SQLite SQLITE_MAX_VARIABLE_NUMBER default - do not change without extensive testing
    // What the loaded library reports (ProbeLibrary) wins; the version rule is the fallback when it could not be read.
    public override int MaxParameterLimit =>
        Volatile.Read(ref _probedMaxVariableNumber) is > 0 and var probed ? probed : IsVersionAtLeast(3, 32) ? 32766 : 999;

    // SQLite has no server-side row-per-batch limit; only the parameter limit constrains chunk size
    public override int MaxRowsPerBatch => int.MaxValue;

    // IMMUTABLE: SQLite identifier length limit - do not change without extensive testing
    public override int ParameterNameMaxLength => 255;

    // Microsoft.Data.Sqlite keeps a prepared statement only on its command, and every execution makes a
    // new command, so an explicit Prepare bought nothing and cost pengdows' prepare bookkeeping (about
    // 1 µs per operation, measured 2026-10-04, PERF-027). PrepareMode.Always still prepares.
    public override bool PrepareStatements => false;

    // SQLite supports LIMIT/OFFSET only — no OFFSET/FETCH NEXT syntax.
    public override bool SupportsOffsetFetch => false;

    // SQLite has no native UUID type — store GUIDs as 36-char hyphenated strings.
    protected override GuidStorageFormat GuidFormat => GuidStorageFormat.String;

    public override bool SupportsInsertOnConflict => true;
    public override bool SupportsOnConflictWhere => true; // DO UPDATE ... WHERE (SQLite 3.24+)
    public override bool SupportsMerge => false;
    public override string CurrentUtcTimestampExpression => "STRFTIME('%Y-%m-%dT%H:%M:%fZ', 'now')";
    public override bool SupportsSavepoints => true;

    // SQLite does not enforce FK constraints by default (PRAGMA foreign_keys = ON is required).
    // Unique and check constraint support is limited in older versions and not tested here.
    public override bool EnforcesForeignKeyConstraints => false;
    public override bool SupportsUniqueConstraints => false;
    public override bool SupportsCheckConstraints => false;

    // SQLite has no native BOOLEAN type; store as INTEGER.
    public override DbType BooleanDbType => DbType.Int32;

    // Microsoft.Data.Sqlite has no parameter type for a BigInteger or Int128 (TYPE-005); the exact text is bound.
    internal override bool BindsWideIntegersAsText => true;

    public override bool SupportsJsonTypes => Probed(ref _jsonbFunction) ?? IsVersionAtLeast(3, 45);
    public override bool SupportsWindowFunctions => Probed(ref _rowNumberFunction) ?? IsVersionAtLeast(3, 25);
    public override bool SupportsCommonTableExpressions => IsVersionAtLeast(3, 8, 3);

    public override bool SupportsInsertReturning => IsVersionAtLeast(3, 35);

    // TYPE-003, confirmed live 2026-09-30: SByte/UInt16/UInt32 widen to signed integers, which
    // SQLite stores as-is; UInt64 is bound as exact text in CreateDbParameter (the provider casts it
    // to Int64 unchecked: ulong.MaxValue was stored as -1).
    internal override bool BindsSByteAndUnsignedNatively => false;

    /// <summary>
    /// SQLite 3.35+ uses the inline RETURNING plan (best option, atomic).
    /// Older SQLite falls to CompoundStatement: INSERT ...; SELECT last_insert_rowid()
    /// to ensure both statements run on the same connection, preventing the two-lease
    /// correctness hazard of the SessionScopedFunction plan.
    /// Microsoft.Data.Sqlite supports multiple statements in a single ExecuteReader call
    /// without any connection string changes.
    /// </summary>
    public override GeneratedKeyPlan GetGeneratedKeyPlan()
        => SupportsInsertReturning ? GeneratedKeyPlan.Returning : GeneratedKeyPlan.CompoundStatement;

    /// <inheritdoc/>
    public override string GetCompoundInsertIdSuffix() => "; SELECT last_insert_rowid()";

    public override string GetLastInsertedIdQuery()
    {
        return "SELECT last_insert_rowid()";
    }

    public override string GetVersionQuery()
    {
        return "SELECT sqlite_version()";
    }

    // foreign_keys and query_only are per-connection state, so both are set on every checkout, read and write alike.
    // The provider's pool hands a returned physical connection to the next checkout, so whatever one caller set
    // is still there for the next unless it is put back. query_only is always OFF: pengdows.crud never turns it on
    // (read-only is Mode=ReadOnly, below), and a connection left query_only by a caller would fail the next write
    // with SQLITE_READONLY, or fail a read transaction at BEGIN (SQLite refuses BEGIN IMMEDIATE on a query_only
    // connection, and Microsoft.Data.Sqlite begins every transaction that way). Both pragmas travel in the one
    // session command. journal_mode = WAL is stored in the database file: it runs once per context
    // (GetDatabaseInitializationSql), on a write-capable connection only (REL-005; it ran on every checkout,
    // read-only ones included).
    //
    // synchronous = NORMAL is added when, and only when, the database really is in WAL: there it keeps every committed
    // transaction through an application crash and risks only the newest commits in a power failure (never corruption),
    // and it saves the sync FULL does on every commit. In a rollback journal NORMAL can corrupt on power loss, so a
    // database that could not get WAL (memory, some network file systems) keeps SQLite's own default. It is
    // per-connection state like the other two, so it is put back on every checkout too.
    public override string GetBaseSessionSettings()
    {
        return _walActive
            ? "PRAGMA foreign_keys = ON; PRAGMA query_only = OFF; PRAGMA synchronous = NORMAL;"
            : "PRAGMA foreign_keys = ON; PRAGMA query_only = OFF;";
    }

    private volatile bool _walActive;

    // The writer's and the reader's captured pragma values. Null until captured; an unknown value is sent.
    private IReadOnlyDictionary<string, object?>? _sessionDefaults;
    private IReadOnlyDictionary<string, object?>? _readerSessionDefaults;

    // The pragmas pengdows requires on every connection, and how each one is read and set. synchronous = NORMAL is
    // required only in WAL, the state ObserveDatabaseInitialization records: a rollback-journal database keeps SQLite's
    // own default.
    private ManagedSessionSetting[] ManagedSettings() => new[]
    {
        new ManagedSessionSetting("PRAGMA foreign_keys", (value, _) => ValueIs(value, "1"),
            _ => "PRAGMA foreign_keys = ON;"),
        // Always sent, whatever the captured value: a query_only a caller left on would fail the next write on that
        // connection, and the pool hands connections back as they were left.
        new ManagedSessionSetting("PRAGMA query_only", (_, _) => false,
            _ => "PRAGMA query_only = OFF;"),
        new ManagedSessionSetting("PRAGMA synchronous", (value, _) => !_walActive || ValueIs(value, "1"),
            _ => _walActive ? "PRAGMA synchronous = NORMAL;" : string.Empty),
        new ManagedSessionSetting("PRAGMA ignore_check_constraints", (value, _) => ValueIs(value, "0"),
            _ => "PRAGMA ignore_check_constraints = OFF;"),
        new ManagedSessionSetting("PRAGMA locking_mode", (value, _) => ValueIs(value, "normal"),
            _ => "PRAGMA locking_mode = NORMAL;"),
        new ManagedSessionSetting("PRAGMA recursive_triggers", (value, _) => ValueIs(value, "0"),
            _ => "PRAGMA recursive_triggers = OFF;"),
        new ManagedSessionSetting("PRAGMA read_uncommitted", (value, _) => ValueIs(value, "0"),
            _ => "PRAGMA read_uncommitted = OFF;"),
        new ManagedSessionSetting("PRAGMA busy_timeout", (value, _) => ValueIs(value, "0"),
            _ => "PRAGMA busy_timeout = 0;"),
    };

    internal override async Task CaptureSessionDefaultsAsync(ITrackedConnection connection, bool readOnlyPool,
        bool useAsync)
    {
        var captured = await CaptureProbeValuesAsync(connection, ManagedSettings(), useAsync).ConfigureAwait(false);
        if (readOnlyPool)
        {
            _readerSessionDefaults = captured;
        }
        else
        {
            _sessionDefaults = captured;
        }
    }

    // Normal mode: a pragma is sent only when the pool's captured value differs from what pengdows requires.
    public override string GetFinalSessionSettings(bool readOnly, string? applicationName)
    {
        var captured = readOnly && _readerSessionDefaults is not null ? _readerSessionDefaults : _sessionDefaults;
        return BuildManagedSessionSettings(ManagedSettings(), captured, readOnly);
    }

    private int _probedMaxVariableNumber; // 0 = not read
    private int _jsonbFunction;           // 0 = not read, 1 = present, 2 = absent
    private int _rowNumberFunction;

    private static bool? Probed(ref int state) => Volatile.Read(ref state) switch { 1 => true, 2 => false, _ => null };

    // Both probes are one scalar query each (never a reader), so a test double's queued reader results are left alone.
    private const string MaxVariableNumberProbeSql =
        "SELECT compile_options FROM pragma_compile_options WHERE compile_options LIKE 'MAX_VARIABLE_NUMBER=%'";

    // 256 marks the answer as this probe's (a test double's canned scalar has no such bit); then bit 0: the function
    // list could be read at all; bit 1: jsonb; bit 2: row_number.
    private const int FunctionProbeMarker = 256;

    private const string FunctionProbeSql =
        "SELECT 256 + (SELECT count(*) > 0 FROM pragma_function_list)" +
        " + 2 * (SELECT count(*) > 0 FROM pragma_function_list WHERE name = 'jsonb')" +
        " + 4 * (SELECT count(*) > 0 FROM pragma_function_list WHERE name = 'row_number')";

    // Reads what this SQLite build actually has from its own catalogs, so a custom build (a larger
    // MAX_VARIABLE_NUMBER, JSON or window functions compiled out) is not mis-described by its version number. Any
    // failure leaves the value unread and the version rules apply. The compile-time limit is the one visible from SQL;
    // a host lowering it at run time with sqlite3_limit() cannot be seen from here.
    private void ProbeLibrary(ITrackedConnection connection)
    {
        try
        {
            const string prefix = "MAX_VARIABLE_NUMBER=";
            var option = Convert.ToString(ProbeScalar(connection, MaxVariableNumberProbeSql),
                CultureInfo.InvariantCulture);
            if (option != null && option.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(option.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture,
                    out var max) && max > 0)
            {
                Volatile.Write(ref _probedMaxVariableNumber, max);
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Could not read SQLite compile options; the version rules apply.");
        }

        try
        {
            var raw = ProbeScalar(connection, FunctionProbeSql);
            var mask = raw is null or DBNull ? 0L : Convert.ToInt64(raw, CultureInfo.InvariantCulture);
            if ((mask & FunctionProbeMarker) != 0 && (mask & 1) != 0)
            {
                Volatile.Write(ref _jsonbFunction, (mask & 2) != 0 ? 1 : 2);
                Volatile.Write(ref _rowNumberFunction, (mask & 4) != 0 ? 1 : 2);
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Could not read the SQLite function list; the version rules apply.");
        }
    }

    private static object? ProbeScalar(ITrackedConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    internal override string? GetDatabaseInitializationSql() => "PRAGMA journal_mode = WAL;";

    // SQLite's advice for a long-lived process is PRAGMA optimize=0x10002 when it starts (and periodically). The
    // analysis_limit keeps the work bounded on a large database and is put back so it does not stay on a connection the
    // context keeps (SingleConnection's pinned one is the initialization connection).
    internal override string? GetDatabaseMaintenanceSql() =>
        "PRAGMA analysis_limit = 400; PRAGMA optimize = 0x10002; PRAGMA analysis_limit = 0;";

    internal override bool ObserveDatabaseInitialization(ITrackedConnection connection)
    {
        ProbeLibrary(connection);
        var wal = false;
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode";
            wal = string.Equals(Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture), "wal",
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Could not read the SQLite journal mode; synchronous stays at the database default.");
        }

        var changed = wal != _walActive;
        _walActive = wal;
        return changed;
    }

    // Read-only enforcement for SQLite uses Mode=ReadOnly in the connection string (see
    // GetReadOnlyConnectionString and ApplyConnectionSettingsCore), which opens the database
    // file read-only at the OS level. This is stronger and more reliable than PRAGMA query_only,
    // which is session-scoped and can be reset by any caller on the same connection, and unlike
    // query_only it leaves BEGIN IMMEDIATE working, so a read transaction can still begin.
    // No session SQL or transaction SQL is used for read-only enforcement.
    public override string? GetReadOnlyConnectionParameter()
    {
        return "Mode=ReadOnly";
    }

    internal override void ApplyConnectionSettingsCore(
        IDbConnection connection,
        IExecutionContext context,
        bool readOnly,
        string? connectionStringOverride)
    {
        var baseConnectionString = string.IsNullOrWhiteSpace(connectionStringOverride)
            ? InternalConnectionStringAccess.GetRawConnectionString(context)
            : connectionStringOverride;

        // SQLite: Only apply read-only connection parameter if not a memory database
        if (readOnly && IsMemoryDatabase(baseConnectionString))
        {
            // For memory databases, just set the connection string without read-only parameter
            connection.ConnectionString = baseConnectionString;
        }
        else
        {
            // Use base class implementation for non-memory databases
            base.ApplyConnectionSettingsCore(connection, context, readOnly, baseConnectionString);
        }
    }

    internal override string GetReadOnlyConnectionString(string connectionString)
    {
        return IsMemoryDatabase(connectionString)
            ? connectionString
            : base.GetReadOnlyConnectionString(connectionString);
    }

    protected override bool IsMemoryDatabase(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        var lower = connectionString.ToLowerInvariant();
        return lower.Contains(":memory:") || lower.Contains("mode=memory");
    }

    // Ask the provider first: Microsoft.Data.Sqlite releases after 10.0.x implement the DataSourceInformation
    // collection themselves (from the live library version), and any other SQLite client may too. Older releases and
    // clients throw, so describe the database actually connected instead of a canned file.
    public override DataTable GetDataSourceInformationSchema(ITrackedConnection connection)
    {
        try
        {
            var schema = connection.GetSchema(DbMetaDataCollectionNames.DataSourceInformation);
            if (schema.Rows.Count > 0)
            {
                return schema;
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException)
        {
            // Providers without the collection throw this way (Microsoft.Data.Sqlite: "The requested collection ... is
            // not defined"), which is the expected case today.
            Logger.LogDebug(ex, "The SQLite provider has no DataSourceInformation schema; describing the live database.");
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex,
                "The SQLite provider's DataSourceInformation schema failed unexpectedly; describing the live database instead.");
        }

        return BuildDataSourceInformation(ReadLiveVersion(connection));
    }

    private string? ReadLiveVersion(ITrackedConnection connection)
    {
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = GetVersionQuery();
            return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Could not read sqlite_version() for the DataSourceInformation schema.");
            return null;
        }
    }

    // Same values Microsoft.Data.Sqlite reports for this collection, so the two sources agree.
    private static DataTable BuildDataSourceInformation(string? versionText)
    {
        var table = new DataTable(DbMetaDataCollectionNames.DataSourceInformation);
        table.Columns.Add(DbMetaDataColumnNames.CompositeIdentifierSeparatorPattern);
        table.Columns.Add(DbMetaDataColumnNames.DataSourceProductName);
        table.Columns.Add(DbMetaDataColumnNames.DataSourceProductVersion);
        table.Columns.Add(DbMetaDataColumnNames.DataSourceProductVersionNormalized);
        table.Columns.Add(DbMetaDataColumnNames.GroupByBehavior, typeof(int));
        table.Columns.Add(DbMetaDataColumnNames.IdentifierCase, typeof(int));
        table.Columns.Add(DbMetaDataColumnNames.IdentifierPattern);
        table.Columns.Add(DbMetaDataColumnNames.OrderByColumnsInSelect, typeof(bool));
        table.Columns.Add(DbMetaDataColumnNames.ParameterMarkerFormat);
        table.Columns.Add(DbMetaDataColumnNames.ParameterMarkerPattern);
        table.Columns.Add(DbMetaDataColumnNames.ParameterNameMaxLength, typeof(int));
        table.Columns.Add(DbMetaDataColumnNames.ParameterNamePattern);
        table.Columns.Add(DbMetaDataColumnNames.QuotedIdentifierCase, typeof(int));
        table.Columns.Add(DbMetaDataColumnNames.QuotedIdentifierPattern);
        table.Columns.Add(DbMetaDataColumnNames.StatementSeparatorPattern);
        table.Columns.Add(DbMetaDataColumnNames.StringLiteralPattern);
        table.Columns.Add(DbMetaDataColumnNames.SupportedJoinOperators, typeof(int));

        var version = TryParseSqliteVersion(versionText);
        // RIGHT and FULL OUTER JOIN arrived in SQLite 3.39; an unreadable version claims only what every SQLite has.
        var joins = SupportedJoinOperators.Inner | SupportedJoinOperators.LeftOuter;
        if (version >= new Version(3, 39))
        {
            joins |= SupportedJoinOperators.RightOuter | SupportedJoinOperators.FullOuter;
        }

        var normalized = version == null
            ? string.Empty
            : string.Format(CultureInfo.InvariantCulture, "{0:00}.{1:000}.{2:0000}.{3:0000}", version.Major,
                version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));

        table.Rows.Add(
            "\\.",
            "SQLite",
            versionText ?? string.Empty,
            normalized,
            2,
            1,
            @"[\p{L}_\x80-\uFFFF][\p{L}\p{N}_$\x80-\uFFFF]*",
            false,
            "@{0}",
            @"(\?[0-9]+|\?|[@:$][\p{L}\p{N}_\x80-\uFFFF][\p{L}\p{N}_$\x80-\uFFFF]*)",
            DBNull.Value,
            @"^[\p{L}\p{N}_\x80-\uFFFF][\p{L}\p{N}_$\x80-\uFFFF]*$",
            1,
            "^(([^\"]|\"\")*)$",
            ";",
            "'(([^']|'')*)'",
            (int)joins);

        return table;
    }

    private static Version? TryParseSqliteVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        // sqlite_version() is "3.45.1"; some builds append a suffix after a space or dash.
        var end = 0;
        while (end < text.Length && (char.IsDigit(text[end]) || text[end] == '.'))
        {
            end++;
        }

        return Version.TryParse(text.AsSpan(0, end), out var v) ? v : null;
    }

    internal override async Task<string?> GetProductNameCoreAsync(ITrackedConnection connection, bool useAsync)
    {
        try
        {
            await using var cmd = (DbCommand)connection.CreateCommand();
            cmd.CommandText = "SELECT sqlite_version()";
            await using var reader = useAsync
                ? await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow).ConfigureAwait(false)
                : cmd.ExecuteReader(CommandBehavior.SingleRow);

            if (useAsync ? await reader.ReadAsync().ConfigureAwait(false) : reader.Read())
            {
                return "SQLite";
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "SQLite product-name probe failed.");
        }

        return null;
    }

    public override string ExtractProductNameFromVersion(string versionString)
    {
        return "SQLite";
    }

    public override SqlStandardLevel DetermineStandardCompliance(Version? version)
    {
        if (version == null)
        {
            return SqlStandardLevel.Sql92;
        }

        if (version.Major == 3)
        {
            return version.Minor switch
            {
                >= 45 => SqlStandardLevel.Sql2016,
                >= 35 => SqlStandardLevel.Sql2011,
                >= 25 => SqlStandardLevel.Sql2008,
                >= 8 => SqlStandardLevel.Sql2003,
                _ => SqlStandardLevel.Sql92
            };
        }

        return SqlStandardLevel.Sql92;
    }

    public override bool IsUniqueViolation(DbException ex)
    {
        if (ex is not DbException dbEx)
        {
            return false;
        }

        return dbEx.ErrorCode == 1555 ||
               dbEx.ErrorCode == 2067 ||
               (dbEx.ErrorCode == 19 &&
                (dbEx.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) ||
                 dbEx.Message.Contains("PRIMARY KEY constraint failed", StringComparison.OrdinalIgnoreCase))) ||
               dbEx.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) ||
               dbEx.Message.Contains("PRIMARY KEY constraint failed", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsNumericDbType(DbType type)
    {
        return type is DbType.Byte or DbType.SByte
            or DbType.Int16 or DbType.UInt16
            or DbType.Int32 or DbType.UInt32
            or DbType.Int64 or DbType.UInt64
            or DbType.Single or DbType.Double
            or DbType.Decimal or DbType.Currency
            or DbType.VarNumeric;
    }

    public override DbParameter CreateDbParameter<T>(string? name, DbType type, T value)
    {
        if (type == DbType.DateTimeOffset && IsDeclaredInstant(type, value, out var instant))
        {
            return CreateDbParameter(name, type, instant);
        }

        // A DateTimeOffset declared as a time is a TIME WITH TIME ZONE: its time of day and its offset, not an instant.
        if (type == DbType.Time && value is DateTimeOffset timeWithZone)
        {
            return base.CreateDbParameter(name, DbType.String,
                timeWithZone.ToString("HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture));
        }

        if (value is bool b && IsNumericDbType(type))
        {
            return base.CreateDbParameter(name, type, b ? 1 : 0);
        }

        if (value is DateTime dt)
        {
            var utc = pengdows.crud.types.coercion.DateTimeCoercion.NormalizeDateTime(dt);
            return base.CreateDbParameter(name, DbType.String, utc.ToString("o", CultureInfo.InvariantCulture));
        }

        if (value is DateTimeOffset dto)
        {
            return base.CreateDbParameter(name, DbType.String, dto.UtcDateTime.ToString("o", CultureInfo.InvariantCulture));
        }

        // System.Data.SQLite 1.0.119 throws InvalidCastException for a TimeSpan bound as DbType.Time (confirmed
        // 2026-10-22), so bind the canonical "c" text instead. Microsoft.Data.Sqlite 6.0-10.0 bind it correctly; the
        // '' first recorded here (TYPE-001) came from an explicit Size of 0 (dotnet/efcore#39377).
        if (value is TimeSpan span)
        {
            return base.CreateDbParameter(name, DbType.String, span.ToString("c", CultureInfo.InvariantCulture));
        }

        // A Guid declared Binary is stored as its 16 bytes (base CreateDbParameter, TYPE-002).
        if (value is Guid guid && type != DbType.Binary)
        {
            return base.CreateDbParameter(name, DbType.String, guid.ToString("D"));
        }

        // TYPE-003: SQLite's integer storage stops at long.MaxValue, the provider casts a UInt64 to
        // Int64 unchecked, and decimal binding goes through double, so a UInt64 binds as exact text
        // (declare the column TEXT); reads parse it back exactly.
        if (type == DbType.UInt64)
        {
            return base.CreateDbParameter<object?>(name, DbType.String,
                value is null || value is DBNull
                    ? null
                    : Convert.ToUInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
        }

        // Only when the caller declared DbType.Decimal; other mismatches (e.g. DbType.String +
        // decimal) fall through to the base validator and throw.
        if (value is decimal decValue && type == DbType.Decimal)
        {
            return BindDecimal(name, decValue);
        }

        var p = base.CreateDbParameter(name, type, value);

        if (value is byte[] bytes && (type == DbType.Binary || type == DbType.Object))
        {
            p.Size = bytes.Length;
        }

        return p;
    }

    // A decimal reassigned through SetParameterValue gets the value CreateDbParameter binds, whichever
    // of the two representations the parameter was created with (DbTypeForReassignedValue re-types it).
    public override object? PrepareParameterValue(object? value, DbType dbType) =>
        value is decimal d && dbType is DbType.Decimal or DbType.Double or DbType.String
            ? AsExactDouble(d) is { } dbl ? dbl : d.ToString(CultureInfo.InvariantCulture)
            : base.PrepareParameterValue(value, dbType);

    // System.Data.SQLite binds by DbType, not by the value's type (confirmed live), so the DbType
    // must follow the representation PrepareParameterValue chose.
    internal override DbType? DbTypeForReassignedValue(object? newValue, object? preparedValue) =>
        newValue is decimal
            ? preparedValue is double ? DbType.Double : DbType.String
            : null;

    // A decimal binds as a REAL when a double holds it exactly, else as exact invariant text.
    // TYPE-002, confirmed live (Microsoft.Data.Sqlite 9): a decimal bound as a double lost its digits
    // (-1234567890123456.0123456789 was stored as "-1.23456789012346e+15"); text keeps every digit
    // in a TEXT column. But text has no affinity, and SQLite converts neither side of a comparison
    // when neither has one, so text compared with an arithmetic or aggregate result
    // (`price * qty > @p`, `SUM(x) > @p`) never matched (REV-058, confirmed live).
    private DbParameter BindDecimal(string? name, decimal value) =>
        AsExactDouble(value) is { } dbl
            ? base.CreateDbParameter(name, DbType.Double, dbl)
            : base.CreateDbParameter(name, DbType.String, value.ToString(CultureInfo.InvariantCulture));

    private static double? AsExactDouble(decimal value)
    {
        var dbl = (double)value;
        // The decimals nearest decimal.MaxValue/MinValue round to a double outside decimal's range,
        // which can't be cast back (it overflowed); none of them is exact.
        return Math.Abs(dbl) < (double)decimal.MaxValue && (decimal)dbl == value ? dbl : null;
    }

    // Connection pooling properties for SQLite (provider-aware)
    public override bool SupportsExternalPooling => false; // Microsoft.Data.Sqlite pools internally

    public override string? PoolingSettingName => "Pooling"; // set only if absent; harmless for M.D.Sqlite
    public override string? MinPoolSizeSettingName => null; // no min keyword
    public override string? MaxPoolSizeSettingName => null; // no max keyword
    internal override int DefaultMaxPoolSize => int.MaxValue;

    public override string UpsertIncomingColumn(string columnName)
    {
        return $"EXCLUDED.{WrapObjectName(columnName)}";
    }

    public override bool IsForeignKeyViolation(DbException ex) =>
        ex.ErrorCode == 787 ||
        ex.Message.Contains("FOREIGN KEY constraint failed", StringComparison.OrdinalIgnoreCase);

    public override bool IsNotNullViolation(DbException ex) =>
        ex.ErrorCode == 1299 ||
        ex.Message.Contains("NOT NULL constraint failed", StringComparison.OrdinalIgnoreCase);

    public override bool IsCheckConstraintViolation(DbException ex) =>
        ex.ErrorCode == 275 ||
        ex.Message.Contains("CHECK constraint failed", StringComparison.OrdinalIgnoreCase);

    protected override bool TryClassifyProviderException(DbException ex, out DbErrorCategory category)
    {
        var errorCode = TryGetProviderErrorCode(ex);

        // SQLITE_READONLY = 8: write attempted on a read-only connection.
        // SqliteExceptionTranslator already classifies this as ReadOnlyViolation.
        if (errorCode == 8)
        {
            category = DbErrorCategory.ReadOnlyViolation;
            return true;
        }

        // Checked as a generic category-level fallback, distinct from IsUniqueViolation/
        // IsForeignKeyViolation/IsNotNullViolation/IsCheckConstraintViolation (already checked
        // earlier in SqlDialect.ClassifyException, before this method is ever called) — those four
        // each require a specific extended result code (1555/2067/787/1299/275) or specific message
        // wording to identify ONE kind, so a bare SQLITE_CONSTRAINT (19, with no more specific
        // extended code and no matching message text) matches none of them individually but is
        // still, generically, a constraint violation.
        if (errorCode == 19 ||
            errorCode == 1555 ||
            errorCode == 2067 ||
            (errorCode is not null && (errorCode.Value & 0xFF) == 19))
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
            IsolationLevel.Serializable
        };

    internal override Dictionary<IsolationProfile, IsolationLevel> GetIsolationProfileMapping(bool allowSnapshotIsolation) =>
        new Dictionary<IsolationProfile, IsolationLevel>
        {
            [IsolationProfile.SafeNonBlockingReads] = IsolationLevel.ReadCommitted,
            [IsolationProfile.StrictConsistency] = IsolationLevel.Serializable,
            [IsolationProfile.FastWithRisks] = IsolationLevel.ReadCommitted
        };

    // ---- Instance-free traits (REV-039): exception translator, type mappings ----

    internal static DatabaseTraits CreateSqliteTraits() =>
        new(SupportedDatabase.Sqlite, new SqliteExceptionTranslator())
        {
            RegisterTypeMappings = RegisterSqliteTypeMappings,
            // No interval type: an interval is ISO 8601 text, which the interval converters read back exactly.
            IntervalFormat = IntervalWireFormat.Iso8601,
            TimeWithZoneIsText = true,
            // No spatial type: a geometry is its EWKB in a BLOB, which keeps the SRID (see RegisterSqliteTypeMappings).
            SpatialFormat = SpatialWireFormat.ExtendedWkb,
            // A float vector is stored as float32 bytes (see RegisterSqliteTypeMappings): read it back as the packed vector.
            RegisterCoercions = registry =>
            {
                registry.Register(SupportedDatabase.Sqlite, new PackedFloat32VectorCoercion());
                TextCollections.RegisterCoercions(registry, SupportedDatabase.Sqlite);
            }
        };

    private static void RegisterSqliteTypeMappings(AdvancedTypeRegistry registry)
    {
        // Decimals stored as Double (REAL)
        registry.RegisterMapping<decimal>(SupportedDatabase.Sqlite, new ProviderTypeMapping
        {
            DbType = DbType.Double,
            ConfigureParameter = (param, value) =>
            {
                param.DbType = DbType.Double;
                if (value != null)
                {
                    decimal dec;
                    if (value is decimal d)
                    {
                        dec = d;
                    }
                    else
                    {
                        dec = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                    }

                    param.Value = (double)dec;

                    // Maintain Precision/Scale metadata even when storing as double
                    // to satisfy unit tests and provide consistent parameter shapes.
                    var (inferredPrecision, inferredScale) = DecimalHelpers.Infer(dec);
                    param.Precision = (byte)Math.Max(inferredPrecision, 18);
                    param.Scale = (byte)inferredScale;
                }
            }
        });

        // A geometry and a geography are stored as their EWKB (the SpatialConverter's ExtendedWkb form) in a BLOB.
        var ewkb = new ProviderTypeMapping
        {
            DbType = DbType.Binary,
            ConfigureParameter = (param, value) => param.DbType = DbType.Binary
        };
        registry.RegisterMapping<pengdows.crud.types.valueobjects.Geometry>(SupportedDatabase.Sqlite, ewkb);
        registry.RegisterMapping<pengdows.crud.types.valueobjects.Geography>(SupportedDatabase.Sqlite, ewkb);

        // A list, a map and a range array stored as text (no such type on SQLite).
        TextCollections.RegisterMappings(registry, SupportedDatabase.Sqlite);

        // A bit string stored as its 0/1 text (BitStringFormat), which keeps its length exactly. SQLite has no bit type,
        // and its BIT affinity reads the text back; the BitArray coercion parses it.
        registry.RegisterMapping<System.Collections.BitArray>(SupportedDatabase.Sqlite, new ProviderTypeMapping
        {
            DbType = DbType.String,
            ConfigureParameter = (param, value) =>
            {
                param.DbType = DbType.String;
                if (value is System.Collections.BitArray bits)
                {
                    param.Value = BitStringFormat.Format(bits);
                }
            }
        });

        // An int array stored as its comma-separated text, which the int-array coercion reads back. SQLite has no array type.
        registry.RegisterMapping<int[]>(SupportedDatabase.Sqlite, new ProviderTypeMapping
        {
            DbType = DbType.String,
            ConfigureParameter = (param, value) =>
            {
                param.DbType = DbType.String;
                if (value is int[] ints)
                {
                    param.Value = string.Join(",", ints);
                }
            }
        });

        // A float vector stored as its little-endian float32 bytes, which the packed-vector coercion reads back.
        registry.RegisterMapping<float[]>(SupportedDatabase.Sqlite, new ProviderTypeMapping
        {
            DbType = DbType.Binary,
            ConfigureParameter = (param, value) =>
            {
                param.DbType = DbType.Binary;
                if (value is float[] floats)
                {
                    var bytes = new byte[floats.Length * sizeof(float)];
                    for (var i = 0; i < floats.Length; i++)
                    {
                        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * sizeof(float)), floats[i]);
                    }

                    param.Value = bytes;
                    param.Size = bytes.Length;
                }
            }
        });

        // Byte arrays stored as BLOB
        registry.RegisterMapping<byte[]>(SupportedDatabase.Sqlite, new ProviderTypeMapping
        {
            DbType = DbType.Binary,
            ConfigureParameter = (param, value) =>
            {
                param.DbType = DbType.Binary;
                if (value is byte[] bytes)
                {
                    param.Value = bytes;
                    param.Size = bytes.Length;
                }
            }
        });
    }
}
