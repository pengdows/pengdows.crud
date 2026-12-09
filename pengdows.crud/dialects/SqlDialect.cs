// =============================================================================
// FILE: SqlDialect.cs
// PURPOSE: Abstract base class for all database-specific SQL dialects.
//
// AI SUMMARY:
// - Base class that all specific dialects (SqlServerDialect, etc.) inherit from.
// - Implements ISqlDialect interface with common SQL generation logic.
// - Key responsibilities:
//   * Parameter creation and naming (MakeParameterName, CreateDbParameter)
//   * Identifier quoting (WrapObjectName) - overridden by specific dialects
//   * Feature detection (SupportsMerge, SupportsInsertOnConflict, etc.)
//   * Type conversions for provider-specific quirks
//   * Database version detection (DetectDatabaseInfoAsync)
// - Performance optimizations:
//   * Caches wrapped names and parameter names
//   * Pools DbParameter instances to reduce allocations
//   * Pre-compiled type conversion delegates
//   * Pooled parameter name generation
// - Abstract property: DatabaseType. ParameterMarker, QuotePrefix/Suffix are virtual
//   with SQL-92 defaults.
// - Session settings via GetBaseSessionSettings()/GetFinalSessionSettings().
// - MERGE/UPSERT SQL generation helpers.
// =============================================================================

using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Globalization;
using System.Numerics;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using pengdows.crud.enums;
using pengdows.crud.types.valueobjects;
using pengdows.crud.exceptions;
using pengdows.crud.exceptions.translators;
using pengdows.crud.infrastructure;
using pengdows.crud.@internal;
using pengdows.crud.types;
using pengdows.crud.types.coercion;
using pengdows.crud.wrappers;

namespace pengdows.crud.dialects;

/// <summary>
/// Determines how <see cref="Guid"/> values are serialized to database parameters.
/// Each dialect declares its preferred storage format via <see cref="SqlDialect.GuidFormat"/>.
/// </summary>
internal enum GuidStorageFormat
{
    /// <summary>
    /// Leave <see cref="DbType.Guid"/> as-is and let the ADO.NET provider handle the
    /// conversion.  Correct for SQL Server (<c>uniqueidentifier</c>), MySQL/MariaDB
    /// (MySqlConnector maps <c>DbType.Guid</c> to <c>CHAR(36)</c> internally), and any
    /// provider whose driver natively understands <c>DbType.Guid</c>.
    /// </summary>
    PassThrough,

    /// <summary>
    /// Convert to <see cref="DbType.String"/> with a 36-character hyphenated UUID string
    /// (<c>"D"</c> format, e.g. <c>550e8400-e29b-41d4-a716-446655440000</c>).
    /// Used by SQLite, DuckDB, Oracle, Snowflake, Db2, Informix, SAP HANA, Spanner, and Access
    /// (and Firebird when configured for string storage).
    /// </summary>
    String,

    /// <summary>
    /// Convert to <see cref="DbType.Binary"/> with a 16-byte representation (base
    /// <c>ToByteArray()</c> layout unless the dialect overrides SerializeGuidAsBinary).
    /// Used by Firebird (default) and InterBase, which store GUIDs as <c>CHAR(16) OCTETS</c>.
    /// </summary>
    Binary,
}

/// <summary>
/// Abstract base class implementing common SQL dialect functionality.
/// </summary>
/// <remarks>
/// <para>
/// This class provides the foundation for all database-specific dialects,
/// implementing common SQL generation logic and exposing abstract properties
/// for database-specific customization.
/// </para>
/// <para>
/// <strong>Key Features:</strong>
/// </para>
/// <list type="bullet">
/// <item><description>Parameter creation with dialect-specific markers (@, :, ?, $)</description></item>
/// <item><description>Identifier quoting for reserved words and special characters</description></item>
/// <item><description>Feature detection (MERGE, ON CONFLICT, stored procedures)</description></item>
/// <item><description>Type conversion for provider-specific quirks</description></item>
/// </list>
/// <para>
/// <strong>Performance:</strong> Uses caching extensively for wrapped names,
/// parameter names, and type conversions to minimize allocations.
/// </para>
/// </remarks>
/// <seealso cref="ISqlDialect"/>
/// <seealso cref="SqlDialectFactory"/>
internal abstract class SqlDialect : IInternalSqlDialect
{
    protected readonly DbProviderFactory Factory;
    protected readonly ILogger Logger;

    /// <summary>The dialect's logger, for internal helpers that log on its behalf.</summary>
    internal ILogger DiagnosticsLogger => Logger;
    protected DbConnectionStringBuilder ConnectionStringBuilder { get; init; }
    private IDatabaseProductInfo? _productInfo;

    // Bounded (not a plain ConcurrentDictionary) so a caller feeding a large number of distinct,
    // caller-supplied identifiers through WrapObjectName cannot grow this cache without limit for
    // the lifetime of the dialect instance. Object names have extremely high locality under
    // legitimate use, so a small bound costs essentially nothing on the hot path.
    private readonly BoundedCache<string, string> _wrappedNameCache = new(WrappedNameCacheCapacity);
    private const int WrappedNameCacheCapacity = 512;

    // Cached once per instance so WrapObjectName's cache-hit path (the common case) doesn't
    // allocate a new delegate on every call for the BoundedCache.GetOrAdd factory argument.
    private readonly Func<string, string> _buildWrappedObjectName;

    // Performance: Static parameter name pool to avoid allocations
    private static readonly char[] ValidNameChars =
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_".ToCharArray();

    // Performance: Static counter for deterministic parameter naming.
    // uint avoids negative values on overflow; no modulo so names stay unique across 2^32 calls.
    private static uint _parameterNamePoolIndex;

    // Precompiled common type conversions to avoid repeated pattern matching
    private static readonly IReadOnlyDictionary<DbType, Action<DbParameter, object?>> _commonConversions =
        new Dictionary<DbType, Action<DbParameter, object?>>
        {
            [DbType.Guid] = static (p, v) =>
            {
                p.DbType = DbType.String;
                if (v is Guid guid)
                {
                    // Use string.Create with Guid.TryFormat to avoid allocations
                    p.Value = string.Create(36, guid, static (span, g) =>
                    {
                        g.TryFormat(span, out _, "D"); // "D" format: xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx
                    });
                    p.Size = 36;
                }
            },
            [DbType.Boolean] = static (p, v) =>
            {
                p.DbType = DbType.Int16;
                if (v is bool b)
                {
                    p.Value = b ? (short)1 : (short)0;
                }
            },
            [DbType.DateTimeOffset] = static (p, v) =>
            {
                p.DbType = DbType.DateTime;
                if (v is DateTimeOffset dto)
                {
                    p.Value = dto.UtcDateTime;
                }
            }
        };

    // Simple parameter pool - avoid repeated factory calls for hot paths
    private readonly ConcurrentQueue<DbParameter> _parameterPool = new();

    // Set once the provider rejects DbType.Object as a pooled-parameter reset value (Informix).
    private volatile bool _providerRejectsObjectDbTypeReset;
    private const int MaxPoolSize = 100; // Prevent unbounded growth

    /// <summary>
    /// Provider-specific parameter property names that need special handling
    /// during pooling (reset) and cloning (copy). Shared with SqlContainer.
    /// </summary>
    internal static readonly string[] ProviderSpecificPropertyNames =
    {
        "NpgsqlDbType",
        "DataTypeName",
        "SqlDbType",
        "UdtTypeName",
        "OracleDbType",
        "MySqlDbType"
    };

    private static readonly ConcurrentDictionary<Type, Action<DbParameter>> ProviderSpecificResetters = new();

    private static readonly Action<DbParameter> NoopReset = static _ => { };

    /// <summary>
    /// CLR types that are never registered in AdvancedTypeRegistry across any supported dialect.
    /// Checking this set eliminates a ConcurrentDictionary lookup per parameter for the common case.
    /// NOTE: bool, Guid, DateTime, DateTimeOffset are intentionally excluded — dialects register
    /// them in AdvancedTypeRegistry (e.g. Oracle maps bool→Int16, Guid→VARCHAR2).
    /// </summary>
    private static readonly FrozenSet<Type> s_primitiveClrTypes = new HashSet<Type>
    {
        typeof(byte), typeof(sbyte), typeof(short), typeof(ushort),
        typeof(int), typeof(uint), typeof(long), typeof(ulong),
        typeof(float), typeof(double), typeof(decimal),
        typeof(char), typeof(string)
    }.ToFrozenSet();

    // Read through, not captured in a static initializer: building the shared registry reads the
    // dialects' static traits, so a captured copy could be taken while it is still null.
    protected static AdvancedTypeRegistry AdvancedTypes => AdvancedTypeRegistry.Shared;

    protected SqlDialect(DbProviderFactory factory, ILogger logger)
    {
        Factory = factory ?? throw new ArgumentNullException(nameof(factory));
        Logger = logger ?? throw new ArgumentNullException(nameof(logger));
        ConnectionStringBuilder = Factory.CreateConnectionStringBuilder() ?? new DbConnectionStringBuilder();
        _buildWrappedObjectName = BuildWrappedObjectName;
    }

    /// <summary>
    /// Gets the detected database product information. Call DetectDatabaseInfo first.
    /// </summary>
    public IDatabaseProductInfo ProductInfo => _productInfo ??
                                               throw new InvalidOperationException(
                                                   "Database info not detected. Call DetectDatabaseInfo first.");

    /// <summary>
    /// Whether database info has been detected
    /// </summary>
    public bool IsInitialized => _productInfo != null;

    /// <inheritdoc cref="IInternalSqlDialect.CacheFingerprint"/>
    public virtual string CacheFingerprint =>
        $"{DatabaseType}|{(IsInitialized ? ProductInfo.ParsedVersion?.ToString() ?? "unversioned" : "uninitialized")}";

    // Core properties with SQL-92 defaults; override for database-specific behavior
    public abstract SupportedDatabase DatabaseType { get; }

    /// <summary>
    /// Set by SqlDialectFactory immediately after it already ran a full, live detection pass to
    /// pick THIS dialect subclass in the first place (e.g. it found "Spanner" and built a
    /// SpannerDialect) — that answer is authoritative, so DetectDatabaseInfoAsync trusts it
    /// outright rather than asking the same question again via a weaker version-string heuristic.
    /// Null when this dialect was constructed directly (e.g. via SqlDialectFactory.
    /// CreateDialectForType with only a coarse guess, or in a unit test that calls
    /// DetectDatabaseInfoAsync standalone) — in that case the original inference/redetection
    /// behavior applies. See DetectDatabaseInfoAsync's use of this for the full rationale
    /// (a real Spanner connection's version string says "PostgreSQL 15.x" with no distinguishing
    /// marker, so re-inferring from it here would silently overwrite the already-correct answer
    /// back to PostgreSql).
    /// </summary>
    internal SupportedDatabase? PreDeterminedDatabaseType { get; set; }

    /// <inheritdoc cref="ISqlDialect.IsClientServerDatabase"/>
    /// <remarks>
    /// Defaults to true: most engines added here are real client-server RDBMSes. Override to
    /// false only for embedded/single-writer engines (see SqliteDialect, DuckDbDialect) or the
    /// unrecognized-database fallback (Sql92Dialect).
    /// </remarks>
    public virtual bool IsClientServerDatabase => true;

    /// <inheritdoc cref="ISqlDialect.IsEmbeddedSingleWriterEngine"/>
    /// <remarks>
    /// Defaults to false. Override to true only for SqliteDialect/DuckDbDialect/AccessDialect — deliberately not
    /// derived from <see cref="IsClientServerDatabase"/> being false, since that's also false for
    /// the unrecognized-database fallback (Sql92Dialect), which is not an embedded engine.
    /// </remarks>
    public virtual bool IsEmbeddedSingleWriterEngine => false;

    /// <inheritdoc cref="ISqlDialect.DetectInMemoryKind"/>
    /// <remarks>
    /// Defaults to None: only SQLite and DuckDB have an in-memory concept at all. Override only
    /// there (see SqliteDialect, DuckDbDialect).
    /// </remarks>
    public virtual InMemoryKind DetectInMemoryKind(string? connectionString) => InMemoryKind.None;

    /// <inheritdoc cref="ISqlDialect.CoerceConnectionMode"/>
    /// <remarks>
    /// Base policy for an ordinary client-server engine (and the unrecognized-database fallback):
    /// <see cref="DbMode.Best"/> resolves to <see cref="DbMode.Standard"/>, and any explicit
    /// request is honored as-is — every mode is safe on a real client-server database, so there is
    /// nothing to coerce. Override only where an engine has real mode restrictions: embedded
    /// single-writer engines (SqliteDialect, DuckDbDialect, AccessDialect) or a topology-specific requirement like
    /// SQL Server LocalDB (SqlServerDialect).
    /// </remarks>
    /// <summary>
    /// Topology-aware coercion used by DatabaseContext: <see cref="DatabaseTopology"/> carries facts
    /// only the live detection connection can tell (e.g. Db2 LUW vs z/OS). Defaults to the public
    /// overload, which knows only whether the target is LocalDB.
    /// </summary>
    internal virtual (DbMode Mode, string Reason) CoerceConnectionMode(DbMode requested, string? connectionString,
        DatabaseTopology topology) =>
        CoerceConnectionMode(requested, connectionString, topology.IsLocalDb);

    /// <summary>
    /// A warning DatabaseContext logs when the detected server is a variant of this product that
    /// pengdows.crud does not support (e.g. a Db2 server that is not Db2 LUW); null when supported.
    /// Warns rather than refuses: detection can fail on a supported server too.
    /// </summary>
    internal virtual string? DescribeUnsupportedTopology(DatabaseTopology topology) => null;

    // Most expressions one IN list may hold, or null when the database sets no limit of its own.
    internal virtual int? MaxInListExpressions => null;

    public virtual (DbMode Mode, string Reason) CoerceConnectionMode(DbMode requested, string? connectionString,
        bool isLocalDb)
    {
        if (requested == DbMode.Best)
        {
            var reason = IsClientServerDatabase
                ? "Full server: Best selects Standard"
                : "Unknown provider: Best defaults to Standard";
            return (DbMode.Standard, reason);
        }

        return (requested, string.Empty);
    }

    /// <summary>
    /// Shared coercion policy for embedded, single-writer engines (SQLite, DuckDB, Access):
    /// isolated in-memory requires SingleConnection unconditionally; otherwise SingleWriter is the
    /// most functional safe mode (Best selects it, and PreventDatabaseUnload always coerces to
    /// it), while SingleConnection/SingleWriter explicit requests are honored as-is.
    /// <para>
    /// <paramref name="allowStandard"/> lets a dialect opt an explicit <see cref="DbMode.Standard"/>
    /// request out of the Standard-unsafe coercion below and have it honored instead (Best still
    /// resolves to SingleWriter either way) — Access and DuckDB opt in, since each is documented by its
    /// own vendor as supporting concurrent connections/writers, and a caller who has read that
    /// documentation should be able to choose it deliberately. SQLite and pengdows.flatfile leave this
    /// false and stay hard-coerced. See each opting-in dialect's <see cref="DescribeStandardModeRisk"/>
    /// override for the evidence <c>DatabaseContext.WarnOnModeMismatch</c> surfaces when this
    /// happens.
    /// </para>
    /// Factored out so SqliteDialect, DuckDbDialect, and AccessDialect — which only differ in how
    /// they recognize an in-memory connection string (Access has none) and whether they opt into
    /// <paramref name="allowStandard"/> — don't duplicate this decision.
    /// </summary>
    protected static (DbMode Mode, string Reason) CoerceEmbeddedSingleWriterMode(DbMode requested, InMemoryKind kind,
        bool allowStandard = false)
    {
        if (kind == InMemoryKind.Isolated)
        {
            return (DbMode.SingleConnection, "Isolated in-memory requires SingleConnection");
        }

        if (requested == DbMode.Best)
        {
            return (DbMode.SingleWriter, "SQLite/DuckDB: Best selects SingleWriter");
        }

        if (allowStandard && requested == DbMode.Standard)
        {
            return (DbMode.Standard, string.Empty);
        }

        if (requested == DbMode.Standard || requested == DbMode.PreventDatabaseUnload)
        {
            return (DbMode.SingleWriter, "SQLite/DuckDB: Standard/PreventDatabaseUnload unsafe, using SingleWriter");
        }

        return (requested, string.Empty);
    }

    /// <summary>
    /// Risk description surfaced by <c>DatabaseContext.WarnOnModeMismatch</c> (Pattern 2) when an
    /// embedded single-writer engine is actually running with an explicitly-honored
    /// <see cref="DbMode.Standard"/> — only reachable for a dialect that opts into
    /// <c>allowStandard</c> on <see cref="CoerceEmbeddedSingleWriterMode"/> (Access and DuckDB); SQLite
    /// and pengdows.flatfile never reach this, since they stay hard-coerced. Generic fallback text;
    /// override with engine-specific evidence (see <c>AccessDialect</c> and <c>DuckDbDialect</c>).
    /// </summary>
    internal virtual string DescribeStandardModeRisk() =>
        "This engine documents support for concurrent connections, but pengdows.crud has not " +
        "independently verified safe concurrent-writer behavior under Standard mode; it may cause " +
        "intermittent lock-contention or transaction-conflict errors under real write concurrency. " +
        "Consider SingleWriter mode unless you have verified your workload's concurrency safety.";

    /// <summary>
    /// True when the driver binds <see cref="DateOnly"/>/<see cref="TimeOnly"/> itself and rejects
    /// the equivalent DateTime/TimeSpan for DATE/TIME columns (FlatFile). Otherwise they are bound
    /// as their DateTime/TimeSpan equivalents.
    /// </summary>
    internal virtual bool BindsDateOnlyAndTimeOnlyNatively => false;

    /// <summary>
    /// True when a generated key is returned by wrapping the whole INSERT
    /// (<c>SELECT id FROM FINAL TABLE (INSERT ...)</c>, Db2) rather than by a clause appended to it.
    /// </summary>
    internal virtual bool InsertReturningWrapsEntireStatement => false;

    /// <summary>
    /// True when the provider's typed <c>GetInt64</c> rejects a column that <c>GetValue</c> reads as
    /// <see cref="long"/> (Informix.Net.Core on BIGSERIAL), so tracked readers read Int64 through
    /// <c>GetValue</c> instead.
    /// </summary>
    internal virtual bool ReadsInt64ThroughGetValue => false;

    /// <summary>
    /// True when the provider returns C# <c>null</c> from <c>GetValue</c> for a DECIMAL outside
    /// <see cref="decimal"/>'s range instead of throwing (Informix.Net.Core), so tracked readers turn
    /// that <c>null</c> into an <see cref="OverflowException"/> rather than a silent NULL (TYPE-008).
    /// </summary>
    internal virtual bool ReportsOutOfRangeDecimalAsNull => false;

    /// <summary>
    /// True when <paramref name="exception"/>, raised by the provider while reading one column, means
    /// the stored value has no .NET representation (a MySQL zero date, a SQL Server CLR type whose
    /// assembly isn't loaded). Tracked readers report it as <c>DataMappingException</c> naming the
    /// column (TYPE-005).
    /// </summary>
    internal virtual bool IsUnreadableStoredValue(Exception exception) => false;

    // The delegates each tracked reader takes, made once per dialect rather than per reader (PERF-022).
    private Func<Exception, bool>? _unreadableStoredValuePredicate;
    private Func<Exception, Exception?>? _queryReadFailureTranslator;
    private Func<Exception, Exception?>? _otherReadFailureTranslator;

    internal Func<Exception, bool> UnreadableStoredValuePredicate =>
        _unreadableStoredValuePredicate ??= IsUnreadableStoredValue;

    private wrappers.ReaderDialectProfile? _queryReaderProfile;
    private wrappers.ReaderDialectProfile? _otherReaderProfile;

    /// <summary>
    /// What a tracked reader takes from this dialect for <paramref name="kind"/>, made once: every reader of the dialect holds
    /// the same object.
    /// </summary>
    internal wrappers.ReaderDialectProfile GetReaderProfile(DbOperationKind kind,
        Func<SqlDialect, DbOperationKind, Func<Exception, Exception?>> createReadFailureTranslator)
    {
        if (kind == DbOperationKind.Query)
        {
            return _queryReaderProfile ??= NewReaderProfile(kind, createReadFailureTranslator);
        }

        return _otherReaderProfile ??= NewReaderProfile(kind, createReadFailureTranslator);
    }

    private wrappers.ReaderDialectProfile NewReaderProfile(DbOperationKind kind,
        Func<SqlDialect, DbOperationKind, Func<Exception, Exception?>> createReadFailureTranslator) =>
        new(GetReadFailureTranslator(kind, createReadFailureTranslator), UnreadableStoredValuePredicate,
            ReadsUnresolvedColumns ? this : null, TypeCoercionOptions.For(this));

    /// <summary>The read-failure translator for <paramref name="kind"/>, made by <paramref name="create"/> once.</summary>
    internal Func<Exception, Exception?> GetReadFailureTranslator(DbOperationKind kind,
        Func<SqlDialect, DbOperationKind, Func<Exception, Exception?>> create)
    {
        // Readers run queries or stored procedures (Unknown); any other kind would be classified as
        // Unknown here, so it must not reach this cache (REV-084).
        System.Diagnostics.Debug.Assert(kind is DbOperationKind.Query or DbOperationKind.Unknown,
            $"A reader's operation kind is Query or Unknown, not {kind}.");
        if (kind == DbOperationKind.Query)
        {
            return _queryReadFailureTranslator ??= create(this, kind);
        }

        return _otherReadFailureTranslator ??= create(this, DbOperationKind.Unknown);
    }

    /// <summary>
    /// True when the dialect can read some columns its provider reports no field type for
    /// (<see cref="GetUnresolvedColumnType"/>), so tracked readers consult it (TYPE-016).
    /// </summary>
    internal virtual bool ReadsUnresolvedColumns => false;

    /// <summary>
    /// The CLR type a column is read as when the provider reports no field type for it (SqlClient
    /// on a CLR user-defined type whose assembly isn't loaded), or null when the dialect can't read
    /// that data type; <c>UnresolvedColumnReader</c> then reads it by that type (TYPE-016).
    /// </summary>
    internal virtual Type? GetUnresolvedColumnType(string dataTypeName) => null;

    /// <summary>
    /// A transaction for a DDL statement run outside the caller's transaction, when the provider's
    /// implicit one can't wait for a lock the engine would release; null to use the implicit one.
    /// Firebird: a WAIT transaction, so DDL after writes doesn't fail on the garbage collector's
    /// hold on the table (WRT-001).
    /// </summary>
    // Declared column types (TYPE-020): learned once per table by the gateways (a zero-row SELECT's
    // GetDataTypeName) for the columns this dialect asks for, kept per dialect instance (one per
    // context) and keyed by column object.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IColumnInfo, string> _declaredTypes = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IColumnInfo, object> _declaredTypesProbed = new();
    private static readonly object ProbedMarker = new();


    /// <summary>
    /// True when writing (<paramref name="forRead"/> false) or reading this column correctly depends on
    /// its declared database type, so the gateways learn it (<see cref="DeclaredTypeOf"/>) before such
    /// an operation. Default: never.
    /// </summary>
    internal virtual bool NeedsDeclaredType(IColumnInfo column, bool forRead) => false;

    /// <summary>The column's declared database type as the provider names it, once learned; else null.</summary>
    internal string? DeclaredTypeOf(IColumnInfo column) =>
        _declaredTypes.TryGetValue(column, out var declared) ? declared : null;

    /// <summary>True when every column in <paramref name="columns"/> already has its declared type learned (per column, so a
    /// column learned for one row type does not stop another row type's columns on the same table being probed).</summary>
    internal bool HasProbedDeclaredTypes(IEnumerable<IColumnInfo> columns) =>
        columns.All(column => _declaredTypes.TryGetValue(column, out _) || _declaredTypesProbed.TryGetValue(column, out _));

    /// <summary>Marks columns as probed whether or not the metadata named a type for them, so an unnamed column is not asked again.</summary>
    internal void MarkDeclaredTypesProbed(IEnumerable<IColumnInfo> columns)
    {
        foreach (var column in columns)
        {
            _declaredTypesProbed.AddOrUpdate(column, ProbedMarker);
        }
    }

    internal void RecordDeclaredTypes(IEnumerable<(IColumnInfo Column, string DeclaredType)> types)
    {
        foreach (var (column, declared) in types)
        {
            _declaredTypes.AddOrUpdate(column, declared);
        }
    }

    /// <summary>
    /// True when <see cref="MarkColumnParameter"/> changes this column's parameter, so a compiled
    /// binder calls it (it skips the call otherwise): JSON, enums, a provider-typed NULL, and whatever
    /// a dialect adds (Sybase ASE time columns, TYPE-022).
    /// </summary>
    internal virtual bool MarksColumnParameter(IColumnInfo column) =>
        column.IsJsonType || column.IsEnum || NullParameterDbType(column) != null ||
        TemporalUnitsPerMinute(column) != null ||
        (SendsOffsetToOffsetColumns && column.DbType == DbType.DateTimeOffset);

    /// <summary>
    /// DRY-029: true when the dialect sends a DateTimeOffset parameter as its UTC instant (any column
    /// type stores that correctly) while some of its column types keep an offset: the type mapping notes
    /// the value (<see cref="OffsetParameterValues"/>), and the gateways re-bind it with its offset
    /// (<see cref="BindWithOffset"/>) for a column whose learned declared type keeps one
    /// (<see cref="DeclaredTypeKeepsOffset"/>). Oracle, Snowflake.
    /// </summary>
    internal virtual bool SendsOffsetToOffsetColumns => false;

    /// <summary>True when a learned declared type (lower case, without its scale) keeps an offset.</summary>
    internal virtual bool DeclaredTypeKeepsOffset(string declaredName) => false;

    /// <summary>Binds <paramref name="value"/> with its offset, for a column that keeps one.</summary>
    private protected virtual void BindWithOffset(DbParameter parameter, DateTimeOffset value)
    {
        parameter.Value = value;
    }

    /// <summary>
    /// Releases the connections pooled by a data source the context created, just before the context
    /// disposes it. Default: nothing, since a provider's pool is shared by connection string and
    /// outlives any one context by design. A provider whose data source owns a private pool that
    /// disposal leaves open overrides it (Oracle, HARN-016).
    /// </summary>
    internal virtual void ClearOwnedDataSourcePool(System.Data.Common.DbDataSource dataSource)
    {
    }

    /// <summary>
    /// True when the declared types this dialect learns (<see cref="DeclaredTypeOf"/>) carry the
    /// column's scale from the provider's schema table, as "name(scale)": SqlClient and ODP.NET report a
    /// temporal column's fractional digits there (DRY-028).
    /// </summary>
    internal virtual bool DeclaredTypeIncludesScale => false;

    /// <summary>
    /// DRY-028: how many units a minute holds in this column, once its declared type is known, when it
    /// holds less than .NET's ticks (60 x 10^scale, 18,000 for SQL Server DATETIME's 1/300 s, 1 for
    /// SMALLDATETIME); null when the column holds every tick or isn't temporal. Per minute so each is a
    /// whole number. A value is truncated to it before it is bound (<see cref="MarkColumnParameter"/>):
    /// a database that rounds the digits it can't hold could carry one tick before midnight into the
    /// next day.
    /// </summary>
    internal virtual decimal? TemporalUnitsPerMinute(IColumnInfo column) => null;

    /// <summary>A column whose property holds a date, time or duration .NET keeps to the tick.</summary>
    private protected static bool IsTemporalColumn(IColumnInfo column)
    {
        var type = Nullable.GetUnderlyingType(column.PropertyInfo.PropertyType) ?? column.PropertyInfo.PropertyType;
        return type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan) ||
               type == typeof(TimeOnly) || type == typeof(types.valueobjects.IntervalDaySecond);
    }

    /// <summary>A declared type learned with its scale ("datetime2(3)"), split; the name in lower case.</summary>
    private protected static (string Name, int? Scale) SplitDeclaredType(string? declared)
    {
        if (string.IsNullOrEmpty(declared))
        {
            return (string.Empty, null);
        }

        var open = declared.LastIndexOf('(');
        if (open > 0 && declared[^1] == ')' &&
            int.TryParse(declared.AsSpan(open + 1, declared.Length - open - 2), NumberStyles.None,
                CultureInfo.InvariantCulture, out var scale))
        {
            return (declared[..open].Trim().ToLowerInvariant(), scale);
        }

        return (declared.Trim().ToLowerInvariant(), null);
    }

    /// <summary>60 x 10^scale units a minute for a scale below seven fractional digits; else null.</summary>
    private protected static decimal? UnitsPerMinuteForScale(int? scale) =>
        scale is >= 0 and < 7 ? 60 * (decimal)Math.Pow(10, scale.Value) : null;

    /// <summary>
    /// <paramref name="value"/> truncated (toward zero, never rounded) to whole units of
    /// 1/<paramref name="unitsPerMinute"/> minute; null when it isn't a value this applies to.
    /// </summary>
    internal static object? TruncateTemporal(object? value, decimal unitsPerMinute)
    {
        long Truncate(long ticks)
        {
            var units = decimal.Truncate(ticks * unitsPerMinute / TimeSpan.TicksPerMinute);
            return (long)decimal.Truncate(units * TimeSpan.TicksPerMinute / unitsPerMinute);
        }

        return value switch
        {
            DateTime dt => new DateTime(Truncate(dt.Ticks), dt.Kind),
            DateTimeOffset dto => new DateTimeOffset(Truncate(dto.Ticks), dto.Offset),
            TimeSpan ts => TimeSpan.FromTicks(Truncate(ts.Ticks)),
            TimeOnly t => new TimeOnly(Truncate(t.Ticks)),
            _ => null
        };
    }

    /// <summary>
    /// Runs on a command after its parameters are bound and before it executes, on its own connection
    /// and transaction; a dialect that must move a value out of the command first does it here
    /// (Informix stages BLOB/CLOB values, WRT-006). Default: nothing.
    /// </summary>
    internal virtual ValueTask PrepareCommandAsync(System.Data.Common.DbCommand command, CancellationToken cancellationToken) =>
        default;

    /// <summary>True when <see cref="PrepareCommandAsync"/> may do anything, so other dialects skip the call.</summary>
    internal virtual bool PreparesCommands => false;

    /// <summary>
    /// For <see cref="PrepareCommandAsync"/>: replaces the rendered argument
    /// <c>CommandText[start..end)</c> with <c>NULL</c> and drops parameter <paramref name="parameterIndex"/>,
    /// whose only marker was inside it. Used where no expression keeps a NULL value NULL (a SAP HANA
    /// ARRAY, a Snowflake VECTOR).
    /// </summary>
    private protected static void ReplaceArgumentWithNull(DbCommand command, int parameterIndex, int start, int end)
    {
        command.CommandText = string.Concat(command.CommandText.AsSpan(0, start), "NULL", command.CommandText.AsSpan(end));
        command.Parameters.RemoveAt(parameterIndex);
    }

    internal virtual System.Data.Common.DbTransaction? BeginDdlTransaction(System.Data.Common.DbConnection connection,
        TimeSpan? lockWait) => null;

    /// <summary>
    /// True when <see cref="GetUnresolvedColumnType"/> is consulted for every column, not only those
    /// the provider reports no field type for: the provider reports a type but can't convert some of
    /// its values (DuckDB.NET's INTERVAL as TimeSpan, TYPE-022).
    /// </summary>
    internal virtual bool ReadsResolvedColumnsByDataTypeName => false;

    private Func<IDataRecord, int, Type, object>? _unresolvedColumnReader;

    /// <summary>
    /// <see cref="ReadUnresolvedColumn"/> (NULL as DBNull) as one delegate per dialect, so plans
    /// cached across readers hold the dialect, not a reader (COR-006).
    /// </summary>
    internal Func<IDataRecord, int, Type, object> UnresolvedColumnReadDelegate =>
        _unresolvedColumnReader ??= (record, ordinal, type) =>
            record.IsDBNull(ordinal) ? DBNull.Value : ReadUnresolvedColumn(record, ordinal, type);

    internal static readonly Func<IDataRecord, int, Type, object> DefaultUnresolvedColumnReader =
        static (record, ordinal, type) =>
            record.IsDBNull(ordinal) ? DBNull.Value : @internal.UnresolvedColumnReader.Read(record, ordinal, type);

    /// <summary>
    /// Reads a column <see cref="GetUnresolvedColumnType"/> named, as that type; the dialect knows
    /// its database's encoding (SQL Server's stored spatial format, PostgreSQL's EWKB).
    /// </summary>
    internal virtual object ReadUnresolvedColumn(IDataRecord record, int ordinal, Type type) =>
        UnresolvedColumnReader.Read(record, ordinal, type);

    /// <summary>
    /// True when the provider can't bind the full Int128/UInt128 range as BigInteger (DuckDB.NET
    /// rejects Int128.MinValue and UInt128 above Int128.MaxValue), so both are bound as exact decimal
    /// text, which the database casts to its 128-bit type (TYPE-005).
    /// </summary>
    internal virtual bool BindsWideIntegersAsText => false;

    /// <summary>
    /// A 128-bit integer is sent as its text when this is true. By default it follows <see cref="BindsWideIntegersAsText"/>; a
    /// database whose 128-bit column takes the typed value (Firebird's INT128) but whose NUMERIC column refuses a BigInteger
    /// keeps the typed value.
    /// </summary>
    internal virtual bool BindsInt128AsText => BindsWideIntegersAsText;

    private static string FormatVectorText(object vector)
    {
        var sb = new System.Text.StringBuilder("[");
        switch (vector)
        {
            case float[] floats:
                for (var i = 0; i < floats.Length; i++)
                {
                    sb.Append(i == 0 ? "" : ",").Append(floats[i].ToString("R", CultureInfo.InvariantCulture));
                }

                break;
            case double[] doubles:
                for (var i = 0; i < doubles.Length; i++)
                {
                    sb.Append(i == 0 ? "" : ",").Append(doubles[i].ToString("R", CultureInfo.InvariantCulture));
                }

                break;
        }

        return sb.Append(']').ToString();
    }

    /// <summary>
    /// True when the database's vector type is bound from text: SqlClient and ODP.NET (without
    /// OracleDbType.Vector) reject a float[] parameter but both servers convert "[1.5,2,-3]" to
    /// VECTOR implicitly (confirmed live on SQL Server 2025 and Oracle 23ai/26ai). A float[] or
    /// double[] is then sent as that text, each element in shortest round-trip form (TYPE-015).
    /// </summary>
    internal virtual bool BindsVectorsAsText => false;

    /// <summary>
    /// True when the provider decodes every result row while executing the command (before the
    /// reader is returned), so a stored value its .NET type can't hold surfaces as an
    /// <see cref="OverflowException"/> from command execution (AdoNetCore.AseClient). The reader
    /// path reports it as <c>DataMappingException</c> (TYPE-008).
    /// </summary>
    internal virtual bool DecodesResultRowsAtExecute => false;

    /// <summary>
    /// True when the engine rounds, rather than truncates, fractional seconds a column can't hold,
    /// so a time or timestamp can be stored later than written (23:59:59.9999999 into TIME(0) as
    /// 24:00:00). The library can't prevent it without the column's precision.
    /// </summary>
    internal virtual bool RoundsFractionalSecondsOnWrite => false;

    /// <summary>
    /// True when the TIME type holds only a time of day and the driver doesn't reject a
    /// <see cref="TimeSpan"/> outside [00:00:00, 24:00:00): it wraps it (Sybase ASE, Informix) or
    /// stores a value it can't read back (FlatFile). Such a value is rejected before binding.
    /// </summary>
    internal virtual bool TimeColumnHoldsOnlyATimeOfDay => false;

    /// <summary>
    /// True when the database has no way to return a database-generated id other than a
    /// <c>[CorrelationToken]</c> column (no RETURNING, sequence prefetch or last-id function), so
    /// <c>CreateAsync</c> refuses such an entity without one instead of leaving its id unset
    /// (DEC-007). False for the generic dialect, which keeps the old behavior.
    /// </summary>
    internal virtual bool RequiresCorrelationTokenForGeneratedIds => false;

    /// <summary>
    /// The provider key for type mappings, converters and read coercion: the engine the database
    /// runs, which is <see cref="DatabaseType"/> except for a detection label such as Aurora
    /// (VAR-001), whose DatabaseType names the service but whose behavior is its engine's.
    /// </summary>
    internal virtual SupportedDatabase TypeMappingProvider => DatabaseType;

    /// <summary>
    /// False when the provider rejects <see cref="DbType.SByte"/>/<see cref="DbType.UInt16"/>/
    /// <see cref="DbType.UInt32"/>/<see cref="DbType.UInt64"/> (Npgsql, SqlClient, ODP.NET,
    /// Informix.Net.Core); such parameters then bind as the smallest signed type that holds the full
    /// range: Int16, Int32, Int64 and Decimal (TYPE-003).
    /// </summary>
    internal virtual bool BindsSByteAndUnsignedNatively => true;

    /// <summary>
    /// True when the provider treats <see cref="DbType.Byte"/> as binary data rather than a small
    /// integer (IBM's Db2 driver casts the value to byte[]), so a byte binds as Int16 (TYPE-003).
    /// </summary>
    internal virtual bool BindsByteAsBinary => false;

    /// <summary>
    /// False when the provider rejects <see cref="DbType.Object"/> as a parameter type
    /// (Informix.Net.Core: "No mapping exists from DbType Object to a known IfxType"); such a
    /// parameter's DbType is left unset so the provider infers it from the value (TYPE-004).
    /// </summary>
    internal virtual bool AssignsObjectDbType => true;

    private static bool TryWidenUnsignedParameter<T>(DbType type, T value, out DbType wideType, out object? wideValue)
    {
        wideType = type switch
        {
            DbType.SByte => DbType.Int16,
            DbType.UInt16 => DbType.Int32,
            DbType.UInt32 => DbType.Int64,
            DbType.UInt64 => DbType.Decimal,
            _ => type
        };
        if (wideType == type)
        {
            wideValue = null;
            return false;
        }

        wideValue = value is null || value is DBNull
            ? null
            : wideType switch
            {
                DbType.Int16 => Convert.ToInt16(value, CultureInfo.InvariantCulture),
                DbType.Int32 => Convert.ToInt32(value, CultureInfo.InvariantCulture),
                DbType.Int64 => Convert.ToInt64(value, CultureInfo.InvariantCulture),
                _ => (object)Convert.ToDecimal(value, CultureInfo.InvariantCulture)
            };
        return true;
    }

    public virtual string ParameterMarker => "?";

    /// <inheritdoc cref="ISqlDialect.CurrentUtcTimestampExpression"/>
    public virtual string CurrentUtcTimestampExpression => "CURRENT_TIMESTAMP";

    /// <inheritdoc cref="ISqlDialect.SelectWithoutTableSuffix"/>
    public virtual string SelectWithoutTableSuffix => string.Empty;

    /// <inheritdoc cref="ISqlDialect.SkipLockedTableHint"/>
    public virtual string? SkipLockedTableHint => null;

    /// <inheritdoc cref="ISqlDialect.SkipLockedClause"/>
    public virtual string? SkipLockedClause => null;

    public virtual string ParameterMarkerAt(int ordinal)
    {
        return ParameterMarker;
    }

    public virtual bool SupportsNamedParameters => true;

    // Named-parameter providers allow the same @name to appear multiple times in SQL
    // with a single parameter object. Override to false for positional providers.
    public virtual bool SupportsRepeatedNamedParameters => SupportsNamedParameters;

    public virtual string RenderJsonArgument(string parameterMarker, IColumnInfo column)
    {
        return parameterMarker;
    }

    /// <inheritdoc cref="IInternalSqlDialect.MarkColumnParameter"/>
    public virtual void MarkColumnParameter(DbParameter parameter, IColumnInfo column)
    {
        if (column.IsJsonType)
        {
            TryMarkJsonParameter(parameter, column);
        }

        // WRT-011: a NULL bound as DbType.Object carries no type a driver can use (SQL Server sent
        // sql_variant to a VECTOR column, Oracle refused it with ORA-50028, Snowflake.Data threw), so
        // it takes the DbType a value of this column binds with.
        if (parameter.DbType == DbType.Object && Utils.IsNullOrDbNull(parameter.Value) &&
            NullParameterDbType(column) is { } nullType)
        {
            parameter.DbType = nullType;
        }

        // DRY-029: a column that keeps an offset gets the value with it (a parameter is its UTC instant,
        // which a column with no offset needs).
        if (SendsOffsetToOffsetColumns && column.DbType == DbType.DateTimeOffset &&
            DeclaredTypeOf(column) is { } declared && DeclaredTypeKeepsOffset(SplitDeclaredType(declared).Name) &&
            OffsetParameterValues.TryGet(parameter, out var original))
        {
            BindWithOffset(parameter, original);
        }

        // DRY-028: truncated to what the column holds, so the database has nothing to round.
        if (TemporalUnitsPerMinute(column) is { } unitsPerMinute &&
            TruncateTemporal(parameter.Value, unitsPerMinute) is { } truncated)
        {
            parameter.Value = truncated;
        }
    }

    /// <summary>
    /// The DbType for a NULL in <paramref name="column"/> when a value of the column's property type
    /// binds with a DbType other than Object (vectors on databases that bind them as text);
    /// <c>null</c> keeps DbType.Object.
    /// </summary>
    internal virtual DbType? NullParameterDbType(IColumnInfo column)
    {
        var type = Nullable.GetUnderlyingType(column.PropertyInfo.PropertyType) ?? column.PropertyInfo.PropertyType;
        return BindsVectorsAsText && (type == typeof(float[]) || type == typeof(double[])) ? DbType.String : null;
    }

    /// <summary>
    /// True when the dialect's upsert incoming-row reference (<see cref="UpsertIncomingColumn"/>)
    /// can't be trusted for this column, so a single-row upsert sets it from its own bound parameter
    /// and a batch upsert runs one statement per row (DEC-012: TiDB's VALUES() byte-reverses BIT(64)).
    /// </summary>
    internal virtual bool UpsertIncomingValueUnreliable(IColumnInfo column) => false;

    /// <summary>
    /// True when gateway hydration (which reads each column once, in ordinal order) should open its
    /// reader with <see cref="CommandBehavior.SequentialAccess"/> because the provider buffers every
    /// row without it (DEC-013). Readers handed to callers always keep the default behavior.
    /// </summary>
    internal virtual bool HydratesWithSequentialAccess => false;

    /// <summary>
    /// The isolation levels this database's provider accepts (DEC-010: dialect-owned, as on 3.0).
    /// The base is the generic fallback for a database without its own mapping.
    /// </summary>
    internal virtual HashSet<IsolationLevel> GetSupportedIsolationLevels(bool allowSnapshotIsolation) =>
        new HashSet<IsolationLevel>
        {
            IsolationLevel.ReadCommitted,
            IsolationLevel.RepeatableRead,
            IsolationLevel.Serializable
        };

    /// <summary>The level each portable <see cref="IsolationProfile"/> maps to on this database.</summary>
    internal virtual Dictionary<IsolationProfile, IsolationLevel> GetIsolationProfileMapping(bool allowSnapshotIsolation) =>
        new Dictionary<IsolationProfile, IsolationLevel>
        {
            [IsolationProfile.SafeNonBlockingReads] = IsolationLevel.ReadCommitted,
            [IsolationProfile.StrictConsistency] = IsolationLevel.Serializable,
            [IsolationProfile.FastWithRisks] = IsolationLevel.ReadCommitted
        };

    /// <summary>
    /// True when <paramref name="level"/> falls short of <paramref name="profile"/>'s guarantee on this
    /// database even though it is the mapped level (SQL Server: ReadCommitted for SafeNonBlockingReads).
    /// </summary>
    internal virtual bool IsDegradedForProfile(IsolationProfile profile, IsolationLevel level, bool readCommittedSnapshot) => false;

    /// <summary>
    /// What an operator can enable so that <paramref name="profile"/> can be guaranteed on this database, appended to the
    /// refusal message; null when there is nothing to enable.
    /// </summary>
    internal virtual string? EnableHintForProfile(IsolationProfile profile) => null;

    /// <inheritdoc cref="IInternalSqlDialect.RendersColumnArgument"/>
    public virtual bool RendersColumnArgument(IColumnInfo column) =>
        column.IsJsonType || (IsWideIntegerColumn(column) && WideIntegerArgument("p") != null) ||
        (column.NativeType != null && NativeTypeArgument("p", column.NativeType) != null);

    /// <summary>
    /// The statement's expression for a value written to a column whose declared native type is <paramref name="nativeType"/>
    /// (<see cref="pengdows.crud.attributes.ColumnAttribute.NativeType"/>), or null when the database takes the value as bound.
    /// </summary>
    internal virtual string? NativeTypeArgument(string parameterMarker, string nativeType) => null;

    /// <summary>
    /// The statement's expression for a wide integer written as its text (<paramref name="parameterMarker"/>), or null when
    /// the database converts the text by itself. Sybase ASE refuses the implicit conversion to NUMERIC.
    /// </summary>
    internal virtual string? WideIntegerArgument(string parameterMarker) => null;

    // A column with no property (a test double) is not a wide integer.
    private static bool IsWideIntegerColumn(IColumnInfo column) =>
        column.PropertyInfo?.PropertyType is { } type && IsWideInteger(type);

    /// <summary>
    /// The expression a gateway SELECT list reads <paramref name="column"/> with: the column reference
    /// itself, or a conversion the provider needs (Oracle SDO_GEOMETRY as EWKT text, TYPE-021), named
    /// <paramref name="wrappedName"/> so the row maps by name as before.
    /// </summary>
    internal virtual string RenderColumnSelect(string columnReference, string wrappedName, IColumnInfo column) =>
        columnReference;

    /// <summary>
    /// The SELECT expression for one column. A wide integer column (BigInteger, Int128, UInt128) whose driver cannot return
    /// its digits (a numeric wider than the driver's decimal) is selected as its exact text, when the dialect has a text
    /// cast (<see cref="WideIntegerTextCast"/>); every other column is <see cref="RenderColumnSelect"/>.
    /// </summary>
    internal string RenderColumnSelectFor(string columnReference, string wrappedName, IColumnInfo column)
    {
        if (IsWideIntegerColumn(column) && WideIntegerTextCast(columnReference) is { } cast)
        {
            return string.Concat(cast, " AS ", wrappedName);
        }

        return RenderColumnSelect(columnReference, wrappedName, column);
    }

    /// <summary>
    /// The text cast of a column reference for a wide integer, or null when the driver returns the digits as they are.
    /// </summary>
    internal virtual string? WideIntegerTextCast(string columnReference) => null;

    private static bool IsWideInteger(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying == typeof(BigInteger) || underlying == typeof(Int128) || underlying == typeof(UInt128);
    }

    /// <inheritdoc cref="IInternalSqlDialect.RenderColumnArgument"/>
    public virtual string RenderColumnArgument(string parameterMarker, IColumnInfo column) =>
        column.IsJsonType ? RenderJsonArgument(parameterMarker, column)
        : column.NativeType is { } nativeType && NativeTypeArgument(parameterMarker, nativeType) is { } native ? native
        : IsWideIntegerColumn(column) && WideIntegerArgument(parameterMarker) is { } wide ? wide
        : parameterMarker;

    /// <summary>
    /// False when the database refuses a function call (<see cref="RenderColumnArgument"/>) inside
    /// INSERT ... VALUES (Snowflake: PARSE_JSON(:p)). The gateways then take the row's values from a
    /// SELECT (UNION ALL for several rows) whenever a column renders one.
    /// </summary>
    internal virtual bool AllowsColumnArgumentsInValues => true;

    /// <summary>
    /// True when the driver reports an offset timestamp column's field type as DateTime while
    /// GetValue returns the exact DateTimeOffset (Snowflake.Data, TIMESTAMP_LTZ/TZ), so a
    /// DateTimeOffset property must read the value rather than the DateTime.
    /// </summary>
    internal virtual bool ReportsOffsetTimestampsAsDateTime => false;

    /// <summary>
    /// Provider data type names (GetDataTypeName) of columns this database stores correctly but whose provider returns a wrong
    /// value, or fails, when it reads them (Access's Date/Time Extended through OLE DB), each with the reason. A result set holding
    /// one is refused when its reader opens, before any value is read, so the caller gets a typed error and never a wrong value;
    /// null when the database has none.
    /// </summary>
    internal virtual IReadOnlyDictionary<string, string>? UnreadableColumnTypes => null;

    /// <summary>
    /// The provider data type name (GetDataTypeName) of an offset timestamp column whose GetValue may
    /// return only the wall time, as a DateTime, while the reader's GetDateTimeOffset(int) returns the
    /// value (ODP.NET 21 on TIMESTAMP WITH TIME ZONE); null when the driver has no such column type.
    /// </summary>
    internal virtual string? OffsetTimestampDataTypeName => null;

    /// <summary>
    /// True when the driver returns collection columns as their literal text (Informix.Net.Core:
    /// "LIST{1          ,2          }"), so an array property is read by parsing the literal.
    /// </summary>
    internal virtual bool ReturnsCollectionsAsLiteralText => false;

    /// <summary>
    /// True when a collection column arrives as a JSON array text (Oracle VARRAY: JSON_ARRAYAGG of its elements). An array
    /// property is read by deserializing that text, so text elements as well as numbers come back typed.
    /// </summary>
    internal virtual bool ReturnsCollectionsAsJsonText => false;

    /// <summary>
    /// Opening connections must be serialized: concurrent opens corrupt the provider (DuckDB).
    /// </summary>
    internal virtual bool RequiresSerializedConnectionOpen => false;

    /// <summary>
    /// A read-only connection to the same database can lock out concurrent writers (a DuckDB file),
    /// so read intent must not route to a read-only connection.
    /// </summary>
    internal virtual bool ReadOnlyConnectionsCanBlockConcurrentWriters => false;

    /// <summary>
    /// The provider rejects an explicit IsolationLevel on BeginTransaction (DuckDB.NET); the
    /// transaction begins with the provider default and keeps the resolved level for reporting.
    /// </summary>
    internal virtual bool RejectsExplicitIsolationLevelOnBeginTransaction => false;

    /// <summary>
    /// A read-intent transaction is read-only at the database, so a write through it is refused by
    /// the server (ReadOnlyViolationException). Where false, read intent is enforced only by
    /// pengdows.crud's own guards (REV-051; checked live 2026-10-03).
    /// </summary>
    internal virtual bool EnforcesReadOnlyTransactions => false;

    internal readonly record struct SessionCapabilityPrefetch(bool Rcsi, bool SnapshotIsolation);

    /// <summary>
    /// Best-effort read of session capabilities from a raw, open connection, before the dialect is
    /// otherwise initialized (SQL Server: read-committed snapshot and snapshot isolation). Never
    /// throws except for cancellation; a failed probe reports "off".
    /// </summary>
    internal virtual ValueTask<SessionCapabilityPrefetch> DetectSessionCapabilitiesAsync(
        ITrackedConnection connection, bool useAsync, CancellationToken cancellationToken) =>
        ValueTask.FromResult(default(SessionCapabilityPrefetch));

    /// <summary>
    /// True when an insert of these columns must take its values from a SELECT
    /// (<see cref="AllowsColumnArgumentsInValues"/>).
    /// </summary>
    internal bool InsertsFromSelect(IReadOnlyList<IColumnInfo>? columns)
    {
        if (AllowsColumnArgumentsInValues || columns == null)
        {
            return false;
        }

        for (var i = 0; i < columns.Count; i++)
        {
            if (RendersColumnArgument(columns[i]))
            {
                return true;
            }
        }

        return false;
    }

    public virtual void TryMarkJsonParameter(DbParameter parameter, IColumnInfo column)
    {
        if (parameter == null)
        {
            throw new ArgumentNullException(nameof(parameter));
        }

        // The JSON value is bound as its serialized text. Left as DbType.Object, SqlClient sends
        // sql_variant, which a SQL Server json column refuses (confirmed live, TYPE-002).
        if (parameter.DbType == DbType.Object)
        {
            parameter.DbType = DbType.String;
        }

        if (parameter.Value is string text)
        {
            parameter.Size = Math.Max(text.Length, 1);
        }
    }

    public virtual bool SupportsSetValuedParameters => false;

    /// <summary>
    /// Reapplies provider-specific metadata after a cached parameter receives a new set-valued
    /// (array) value. Providers such as Npgsql encode the element type in addition to DbType.Object.
    /// </summary>
    internal virtual void ConfigureSetValuedParameter(DbParameter parameter, Array value)
    {
    }
    public virtual int MaxParameterLimit => 2000;

    /// <inheritdoc />
    public virtual int MaxRowsPerBatch => 1000;

    /// <inheritdoc />
    public virtual bool SupportsBatchInsert => true;

    /// <inheritdoc />
    public virtual bool SupportsBatchUpdate => false;

    /// <inheritdoc />
    public virtual void BuildBatchUpdateSql(string tableName, IReadOnlyList<string> columnNames,
        IReadOnlyList<string> keyColumns, int rowCount, ISqlQueryBuilder query, Func<int, int, object?>? getValue)
    {
        throw new NotSupportedException($"{DatabaseType} does not support optimized batch updates.");
    }

    /// <inheritdoc />
    public virtual void BuildBatchInsertSql(string tableName, IReadOnlyList<string> columnNames, int rowCount,
        ISqlQueryBuilder query)
    {
        BuildBatchInsertSql(tableName, columnNames, rowCount, query, null);
    }

    /// <summary>
    /// Specialized multi-row insert with optional value inspection for NULL inlining.
    /// </summary>
    public virtual void BuildBatchInsertSql(string tableName, IReadOnlyList<string> columnNames, int rowCount,
        ISqlQueryBuilder query, Func<int, int, object?>? getValue)
    {
        AppendAnsiBatchInsert(tableName, columnNames, rowCount, query, getValue, null);
    }

    /// <summary>
    /// The gateways' multi-row insert, given each column's metadata so a dialect can write a value
    /// as an expression around its placeholder (<see cref="RenderColumnArgument"/>). Default: the
    /// public builder, unchanged.
    /// </summary>
    internal virtual void BuildBatchInsertSql(string tableName, IReadOnlyList<string> columnNames, int rowCount,
        ISqlQueryBuilder query, Func<int, int, object?>? getValue, IReadOnlyList<IColumnInfo> columns)
    {
        BuildBatchInsertSql(tableName, columnNames, rowCount, query, getValue);
    }

    /// <summary>
    /// The gateways' batch update, given the metadata of the key columns followed by the updated
    /// columns (the order of <paramref name="getValue"/>'s column index). Default: the public builder.
    /// </summary>
    internal virtual void BuildBatchUpdateSql(string tableName, IReadOnlyList<string> columnNames,
        IReadOnlyList<string> keyColumns, int rowCount, ISqlQueryBuilder query, Func<int, int, object?>? getValue,
        IReadOnlyList<IColumnInfo> columns)
    {
        BuildBatchUpdateSql(tableName, columnNames, keyColumns, rowCount, query, getValue);
    }

    private protected static void ValidateBatchInsertArguments(string tableName, IReadOnlyList<string> columnNames,
        int rowCount)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            throw new ArgumentException("Table name cannot be null or empty.", nameof(tableName));
        }

        if (columnNames == null || columnNames.Count == 0)
        {
            throw new ArgumentException("Column names cannot be null or empty.", nameof(columnNames));
        }

        if (rowCount <= 0)
        {
            throw new ArgumentException("Row count must be greater than zero.", nameof(rowCount));
        }
    }

    /// <summary>
    /// A multi-row insert written as one INSERT per row inside a wrapper: <paramref name="prefix"/>,
    /// then per row <paramref name="rowStart"/> table (columns) VALUES (...) <paramref name="rowEnd"/>,
    /// then <paramref name="suffix"/> (Oracle's INSERT ALL ... SELECT 1 FROM DUAL, Firebird's
    /// EXECUTE BLOCK). A NULL value is written inline; the others are b0, b1, ... parameters.
    /// </summary>
    private protected void AppendStatementPerRowBatchInsert(string tableName, IReadOnlyList<string> columnNames,
        int rowCount, ISqlQueryBuilder query, Func<int, int, object?>? getValue, string prefix, string rowStart,
        string rowEnd, string suffix)
    {
        ValidateBatchInsertArguments(tableName, columnNames, rowCount);
        query.Append(prefix);
        var colList = string.Join(", ", columnNames);
        var paramIdx = 0;
        for (var row = 0; row < rowCount; row++)
        {
            query.Append(rowStart).Append(tableName).Append(" (").Append(colList).Append(") VALUES (");
            for (var col = 0; col < columnNames.Count; col++)
            {
                if (col > 0)
                {
                    query.Append(", ");
                }

                AppendBatchCell(query, getValue?.Invoke(row, col), null, col, ref paramIdx);
            }

            query.Append(rowEnd);
        }

        query.Append(suffix);
    }

    /// <summary>
    /// Appends an ANSI multi-row INSERT ... VALUES; with <paramref name="columns"/>, each value is
    /// written through <see cref="RenderColumnArgument"/> where the dialect asks for it.
    /// </summary>
    private protected void AppendAnsiBatchInsert(string tableName, IReadOnlyList<string> columnNames, int rowCount,
        ISqlQueryBuilder query, Func<int, int, object?>? getValue, IReadOnlyList<IColumnInfo>? columns)
    {
        ValidateBatchInsertArguments(tableName, columnNames, rowCount);

        query.Append("INSERT INTO ");
        query.Append(tableName);
        query.Append(" (");

        for (var i = 0; i < columnNames.Count; i++)
        {
            if (i > 0)
            {
                query.Append(", ");
            }

            query.Append(columnNames[i]);
        }

        var fromSelect = InsertsFromSelect(columns);
        query.Append(fromSelect ? ")" : ") VALUES ");

        var paramIdx = 0;
        for (var row = 0; row < rowCount; row++)
        {
            if (fromSelect)
            {
                query.Append(row > 0 ? " UNION ALL SELECT " : " SELECT ");
            }
            else
            {
                if (row > 0)
                {
                    query.Append(", ");
                }

                query.Append('(');
            }

            for (var col = 0; col < columnNames.Count; col++)
            {
                if (col > 0)
                {
                    query.Append(", ");
                }

                AppendBatchCell(query, getValue?.Invoke(row, col), columns, col, ref paramIdx);
            }

            if (!fromSelect)
            {
                query.Append(')');
            }
        }
    }

    /// <summary>
    /// Appends batch parameter b{index}, wrapped by <see cref="RenderColumnArgument"/> when the
    /// column's dialect asks for it.
    /// </summary>
    /// <summary>
    /// One batch value: NULL inline (no parameter), otherwise the next b{n} parameter, written through
    /// the column's argument rendering where it has one (DRY-019: copied in five builders).
    /// </summary>
    private protected void AppendBatchCell(ISqlQueryBuilder query, object? value, IReadOnlyList<IColumnInfo>? columns,
        int column, ref int index)
    {
        if (value == null || value == DBNull.Value)
        {
            query.Append("NULL");
            return;
        }

        AppendBatchValue(query, columns, column, index++);
    }

    private protected void AppendBatchValue(ISqlQueryBuilder query, IReadOnlyList<IColumnInfo>? columns, int column,
        int index)
    {
        if (columns != null && RendersColumnArgument(columns[column]))
        {
            var name = string.Concat(ParameterMarker, "b", index.ToString(CultureInfo.InvariantCulture));
            query.Append(RenderColumnArgument(name, columns[column]));
            return;
        }

        // Appended in pieces: a marker string per cell was 56 B (PERF-012).
        query.Append(ParameterMarker).Append('b').Append(index);
    }

    public virtual int MaxOutputParameters => 0;
    // The fallback for a provider that states no limit. A dialect that knows its provider's limit overrides this.
    public virtual int ParameterNameMaxLength => 63;
    public virtual ProcWrappingStyle ProcWrappingStyle => ProcWrappingStyle.None;

    /// <summary>
    /// The highest SQL standard level this database/version supports
    /// </summary>
    [Obsolete("MaxSupportedStandard is a coarse heuristic, removed in 3.0; query the specific Supports* capability instead.", false)]
    public virtual SqlStandardLevel MaxSupportedStandard =>
        IsInitialized ? ProductInfo.StandardCompliance : SqlStandardLevel.Sql92;

    // SQL standard defaults - can be overridden for database-specific behavior
    public virtual string QuotePrefix => "\""; // SQL-92 standard
    public virtual string QuoteSuffix => "\""; // SQL-92 standard
    public virtual string CompositeIdentifierSeparator => "."; // SQL-92 standard
    public virtual bool PrepareStatements => false;

    /// <summary>
    /// False when a prepared command holding more than one statement fails on execute (CockroachDB:
    /// "34000: unknown portal"); such a command then runs unprepared.
    /// </summary>
    internal virtual bool PreparesMultiStatementCommands => true;

    // Overridden by MySqlDialect to veto prepare after error 1461 fires, even when ForceManualPrepare is set.
    public virtual bool IsPrepareExhausted => false;

    /// <summary>
    /// Declares how this dialect serializes <see cref="Guid"/> values to database parameters.
    /// The base implementation returns <see cref="GuidStorageFormat.PassThrough"/>, which leaves
    /// <see cref="DbType.Guid"/> untouched and delegates to the ADO.NET provider (correct for
    /// SQL Server, MySQL, and MariaDB).  Dialects that need a specific wire format override this.
    /// </summary>
    protected virtual GuidStorageFormat GuidFormat => GuidStorageFormat.PassThrough;

    /// <summary>
    /// Serializes a <see cref="Guid"/> to the 16-byte representation used when
    /// <see cref="GuidFormat"/> is <see cref="GuidStorageFormat.Binary"/>.
    /// <para>
    /// The base implementation returns <see cref="Guid.ToByteArray()"/>, which uses .NET's
    /// mixed-endian layout (Data1/Data2/Data3 are little-endian, Data4 is big-endian).
    /// Dialects whose driver reads binary Guid columns using RFC 4122 big-endian byte order
    /// (e.g. Firebird's <c>CHAR(16) CHARACTER SET OCTETS</c>) must override this and return
    /// bytes in the big-endian layout so the round-trip is correct.
    /// </para>
    /// <para>
    /// <strong>Read-side note:</strong> If a driver returns binary Guid columns as
    /// <see cref="byte[]"/> (rather than a native <see cref="Guid"/>), the deserializer
    /// reconstructs the Guid via <c>new Guid(bytes)</c> which also expects mixed-endian.
    /// A dialect that overrides this method to write big-endian bytes must therefore also
    /// ensure its driver returns a native <see cref="Guid"/> on reads (as Firebird does for
    /// <c>CHAR(16) CHARACTER SET OCTETS</c>), or add a matching read-side coercion.
    /// </para>
    /// </summary>
    protected virtual byte[] SerializeGuidAsBinary(Guid guid) => guid.ToByteArray(StoresGuidBytesBigEndian);

    /// <summary>
    /// Byte order of a Guid stored as 16 bytes (a Guid declared <see cref="DbType.Binary"/>, and a
    /// 16-byte column read into a Guid): RFC 4122 big-endian by default, as MySQL's
    /// UUID_TO_BIN/BIN_TO_UUID and most databases' own UUID bytes; false where the database's GUID
    /// bytes use .NET's mixed-endian <see cref="Guid.ToByteArray()"/> order (TYPE-002).
    /// </summary>
    internal virtual bool StoresGuidBytesBigEndian => true;

    // SQL standard parameter name pattern (SQL-92)
    // One instance: a new compiled Regex per access compiled IL every time (PERF-015).
    private static readonly Regex DefaultParameterNamePattern = new("^[a-zA-Z][a-zA-Z0-9_]*$", RegexOptions.Compiled);

    public virtual Regex ParameterNamePattern => DefaultParameterNamePattern;

    /// <summary>
    /// Controls whether the common type coercions (Guid → string, bool → Int16,
    /// DateTimeOffset → UtcDateTime) are applied during parameter creation.
    /// <para>
    /// Defaults to <c>!SupportsNamedParameters</c> so positional providers (ODBC-style)
    /// always get conversions. Named-parameter dialects that require the same coercions
    /// (e.g., a vendor driver that rejects <see cref="System.Data.DbType.Guid"/> natively)
    /// can override this to <c>true</c>.
    /// </para>
    /// </summary>
    protected virtual bool NeedsCommonConversions => !SupportsNamedParameters;

    /// <summary>
    /// Indicates that offset-aware values must be normalized to UTC because the provider family
    /// stores them in a non-offset-aware temporal type.
    /// </summary>
    protected virtual bool NormalizeDateTimeOffsetToUtc => false;

    /// <summary>
    /// The instant a value declared <see cref="DbType.DateTimeOffset"/> holds: a DateTimeOffset's own,
    /// a DateTime's as every write path normalizes it (Unspecified is UTC), timestamp text's as every
    /// read path parses it (TypeCoercionHelper).
    /// </summary>
    /// <summary>
    /// A timestamp as invariant text in <paramref name="format"/>, for a driver that loses precision
    /// on a typed DateTime but converts text exactly (SAP HANA, Sybase ASE): a DateTimeOffset as its
    /// UTC wall time, a DateOnly at midnight, text as given, NULL as NULL; null for anything else.
    /// The format truncates, never rounds.
    /// </summary>
    protected static object? TimestampText(object? value, string format) => value switch
    {
        null or DBNull => DBNull.Value,
        DateTime dt => dt.ToString(format, CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.UtcDateTime.ToString(format, CultureInfo.InvariantCulture),
        DateOnly day => day.ToDateTime(TimeOnly.MinValue).ToString(format, CultureInfo.InvariantCulture),
        string already => already,
        _ => null
    };

    /// <summary>
    /// A value declared <see cref="DbType.DateTimeOffset"/> that is not one (a DateTime, timestamp
    /// text), read as its instant so it binds as a DateTimeOffset does. Re-dispatch it with
    /// <c>CreateDbParameter(name, type, instant)</c> before handling DateTime or text values.
    /// </summary>
    protected static bool IsDeclaredInstant<T>(DbType type, T value, out DateTimeOffset instant)
    {
        instant = default;
        return type == DbType.DateTimeOffset && value is not DateTimeOffset && TryGetInstant(value, out instant);
    }

    protected static bool TryGetInstant(object? value, out DateTimeOffset instant)
    {
        switch (value)
        {
            case DateTimeOffset dto:
                instant = dto;
                return true;
            case DateTime dt:
                instant = new DateTimeOffset(pengdows.crud.types.coercion.DateTimeCoercion.NormalizeDateTime(dt), TimeSpan.Zero);
                return true;
            case string s:
                return pengdows.crud.types.coercion.DateTimeCoercion.TryParseTimestampText(s.Trim(), out instant);
            default:
                instant = default;
                return false;
        }
    }

    /// <summary>
    /// What a database with no offset-aware type (or a driver with no DateTimeOffset mapping) stores
    /// for a value declared <see cref="DbType.DateTimeOffset"/>: its instant's UTC wall time, Unspecified
    /// so no provider applies its own time-zone adjustment; NULL stays NULL. Anything else is passed
    /// on for the provider to bind or refuse, never sent as NULL (Db2, Informix and Access sent a
    /// DateTime or text declared DateTimeOffset as NULL).
    /// </summary>
    protected static object UtcWallTime(object? value) =>
        value is null or DBNull
            ? DBNull.Value
            : TryGetInstant(value, out var instant)
                ? DateTime.SpecifyKind(instant.UtcDateTime, DateTimeKind.Unspecified)
                : value;

    // Feature support based on SQL standards and database capabilities
    public virtual bool SupportsJoins => MaxSupportedStandard >= SqlStandardLevel.Sql92;
    public virtual bool SupportsOuterJoins => MaxSupportedStandard >= SqlStandardLevel.Sql92;
    public virtual JoinParenthesization JoinParenthesization => JoinParenthesization.Optional;
    public virtual bool SupportsSubqueries => MaxSupportedStandard >= SqlStandardLevel.Sql92;
    public virtual bool SupportsUnion => MaxSupportedStandard >= SqlStandardLevel.Sql92;

    // SQL:1999 (SQL3) features
    public virtual bool SupportsUserDefinedTypes => MaxSupportedStandard >= SqlStandardLevel.Sql99;
    public virtual bool SupportsArrayTypes => MaxSupportedStandard >= SqlStandardLevel.Sql99;
    public virtual bool SupportsRegularExpressions => MaxSupportedStandard >= SqlStandardLevel.Sql99;

    // SQL:2003 features
    public virtual bool SupportsMerge => MaxSupportedStandard >= SqlStandardLevel.Sql2003;
    public virtual bool SupportsXmlTypes => MaxSupportedStandard >= SqlStandardLevel.Sql2003;
    public virtual bool SupportsReadOnlyTransactions => false;
    public virtual IsolationLevel ReadCommittedCompatibleIsolationLevel => IsolationLevel.ReadCommitted;
    public virtual bool EnforcesConstraints => true;
    public virtual bool EnforcesForeignKeyConstraints => true;
    public virtual bool SupportsUniqueConstraints => true;
    public virtual bool SupportsCheckConstraints => true;
    public virtual DbType BooleanDbType => DbType.Boolean;
    public virtual bool SupportsWindowFunctions => MaxSupportedStandard >= SqlStandardLevel.Sql2003;
    public virtual bool SupportsCommonTableExpressions => MaxSupportedStandard >= SqlStandardLevel.Sql2003;

    // SQL:2008 features
    public virtual bool SupportsInsteadOfTriggers => MaxSupportedStandard >= SqlStandardLevel.Sql2008;
    public virtual bool SupportsTruncateTable => MaxSupportedStandard >= SqlStandardLevel.Sql2008;

    // SQL:2011 features
    public virtual bool SupportsTemporalData => MaxSupportedStandard >= SqlStandardLevel.Sql2011;
    public virtual bool SupportsEnhancedWindowFunctions => MaxSupportedStandard >= SqlStandardLevel.Sql2011;

    // SQL:2016 features
    public virtual bool SupportsJsonTypes => MaxSupportedStandard >= SqlStandardLevel.Sql2016;
    public virtual bool SupportsRowPatternMatching => MaxSupportedStandard >= SqlStandardLevel.Sql2016;

    // SQL:2019 features
    public virtual bool SupportsMultidimensionalArrays => MaxSupportedStandard >= SqlStandardLevel.Sql2019;

    // SQL:2023 features
    public virtual bool SupportsPropertyGraphQueries => MaxSupportedStandard >= SqlStandardLevel.Sql2023;

    // Modern SQL/JSON feature gates (safe defaults)
    public virtual bool SupportsSqlJsonConstructors => false;
    public virtual bool SupportsJsonTable => false;

    // Database-specific extensions (override as needed)
    public virtual bool SupportsMergeReturning => false;
    public virtual bool SupportsInsertOnConflict => false; // PostgreSQL, SQLite extension

    // Internal (not on ISqlDialect in 2.0.x): true when INSERT may carry the SQL-standard
    // OVERRIDING SYSTEM VALUE clause so an explicit value reaches a GENERATED ALWAYS AS IDENTITY
    // column. PostgreSQL 10+ and YugabyteDB only; CockroachDB does not implement the clause.
    internal virtual bool SupportsOverridingSystemValue => false;
    public virtual bool SupportsOnConflictWhere => false; // e.g. PostgreSQL family, SQLite, DuckDB

    /// <inheritdoc cref="IInternalSqlDialect.MergeMatchedConditionAsUpdateWhere"/>
    public virtual bool MergeMatchedConditionAsUpdateWhere => false;

    /// <inheritdoc cref="IInternalSqlDialect.SupportsMergeMatchedCondition"/>
    public virtual bool SupportsMergeMatchedCondition => true;

    /// <inheritdoc cref="IInternalSqlDialect.EmitsAnsiMergeSyntax"/>
    public virtual bool EmitsAnsiMergeSyntax => true;

    /// <inheritdoc cref="IInternalSqlDialect.SupportsPureKeyUpsert"/>
    public virtual bool SupportsPureKeyUpsert => false;

    /// <inheritdoc cref="IInternalSqlDialect.RequiresOutputParameterForReturning"/>
    public virtual bool RequiresOutputParameterForReturning => false;

    /// <inheritdoc cref="IInternalSqlDialect.RenderOutputInsertClauses"/>
    public virtual (string Prefix, string Output, string Returning) RenderOutputInsertClauses(string idWrapped,
        string clause) => (string.Empty, clause, string.Empty);

    /// <inheritdoc cref="IInternalSqlDialect.MergeUpsertReportsSkippedVersionRow"/>
    public virtual bool MergeUpsertReportsSkippedVersionRow => true;

    /// <inheritdoc cref="IInternalSqlDialect.UpsertPrefersOnConflict"/>
    public virtual bool UpsertPrefersOnConflict => false;

    /// <inheritdoc cref="IInternalSqlDialect.MergeTargetLockHint"/>
    public virtual string? MergeTargetLockHint => null;

    /// <inheritdoc cref="IInternalSqlDialect.UpsertRetriesOnUniqueViolation"/>
    public virtual bool UpsertRetriesOnUniqueViolation => false;

    /// <inheritdoc cref="IInternalSqlDialect.PreservesEmptyBinary"/>
    public virtual bool PreservesEmptyBinary => true;

    /// <inheritdoc cref="IInternalSqlDialect.SupportsSupplementaryCharacters"/>
    public virtual bool SupportsSupplementaryCharacters => true;

    /// <inheritdoc cref="IInternalSqlDialect.SupportsSpacesInIdentifiers"/>
    public virtual bool SupportsSpacesInIdentifiers => true;

    /// <inheritdoc cref="IInternalSqlDialect.SupportsOnConflictOnSecondaryUniqueKey"/>
    public virtual bool SupportsOnConflictOnSecondaryUniqueKey => true;

    /// <inheritdoc cref="IInternalSqlDialect.QualifiesColumnReferences"/>
    public virtual bool QualifiesColumnReferences => false;
    public virtual bool SupportsOnDuplicateKey => false; // MySQL, MariaDB extension
    public virtual bool SupportsSavepoints => false;

    /// <summary>
    /// Defaults to full ANSI-style support (Create|Rollback|Release) whenever
    /// <see cref="SupportsSavepoints"/> is true, since every dialect that doesn't override this
    /// property uses the base ANSI SAVEPOINT/ROLLBACK TO SAVEPOINT/RELEASE SAVEPOINT syntax
    /// (PostgreSQL, MySQL/MariaDB/TiDB, CockroachDB/YugabyteDB, SQLite, Firebird, Db2). T-SQL
    /// dialects (SQL Server, Sybase) override this to Create|Rollback — SAVE TRANSACTION has no
    /// explicit release statement — and Oracle overrides it the same way for the same reason
    /// (Oracle savepoints have no RELEASE SAVEPOINT statement either).
    /// </summary>
    public virtual SavepointCapabilities SavepointCapabilities => SupportsSavepoints
        ? SavepointCapabilities.Create | SavepointCapabilities.Rollback | SavepointCapabilities.Release
        : SavepointCapabilities.None;

    public virtual bool SupportsDropTableIfExists => true;

    /// <summary>
    /// Gets the SQL statement to create a savepoint with the given name.
    /// Override for databases with non-standard syntax (e.g., SQL Server uses SAVE TRANSACTION).
    /// </summary>
    public virtual string GetSavepointSql(string name)
    {
        return $"SAVEPOINT {WrapObjectName(name)}";
    }

    /// <summary>
    /// Gets the SQL statement to rollback to a savepoint with the given name.
    /// Override for databases with non-standard syntax (e.g., SQL Server uses ROLLBACK TRANSACTION).
    /// </summary>
    public virtual string GetRollbackToSavepointSql(string name)
    {
        return $"ROLLBACK TO SAVEPOINT {WrapObjectName(name)}";
    }

    /// <summary>
    /// Gets the SQL statement to release a savepoint with the given name.
    /// Only called when <see cref="SavepointCapabilities"/> includes
    /// <see cref="enums.SavepointCapabilities.Release"/> — override for databases with
    /// non-standard syntax, or don't override at all for dialects (SQL Server, Sybase, Oracle)
    /// that override <see cref="SavepointCapabilities"/> to exclude Release entirely, since this
    /// is then never called.
    /// </summary>
    public virtual string GetReleaseSavepointSql(string name)
    {
        return $"RELEASE SAVEPOINT {WrapObjectName(name)}";
    }

    public virtual bool RequiresStoredProcParameterNameMatch => false;
    public virtual bool SupportsNamespaces => false; // SQL-92 does not require schema support

    /// <summary>
    /// Indicates whether MERGE UPDATE SET clause requires table alias prefix on target columns.
    /// SQL Server, Oracle: true (allows `UPDATE SET t.col = value`)
    /// PostgreSQL: false (requires `UPDATE SET col = value`, will error with alias prefix)
    /// </summary>
    public virtual bool MergeUpdateRequiresTargetAlias => true; // SQL-92 MERGE allows it (SQL Server, Oracle)

    // See ISqlDialect.RequiresMergeStatementTerminator for the full rationale — Oracle and Sybase
    // override this to false.
    public virtual bool RequiresMergeStatementTerminator => true;

    // Internal, not part of ISqlDialect: true when a failed write command on this dialect can
    // leave an uncommitted provider-managed implicit transaction on the connection that an
    // explicit ROLLBACK is needed to clear before the connection is returned to the pool/disposed.
    // Most ADO.NET providers (SQL Server, PostgreSQL, MySQL, SQLite, etc.) roll back a pending
    // transaction automatically when the connection is closed/disposed — this is purely a
    // SqlContainer connection-cleanup implementation detail, not a caller-observable capability,
    // so it stays off the public interface (see ApplyConnectionSettingsCore for the same pattern).
    // Firebird and InterBase override this to true — see FirebirdDialect for the full rationale.
    internal virtual bool RequiresExplicitRollbackAfterFailedWrite => false;

    // Internal, not part of ISqlDialect: true when this dialect can insert a whole batch through
    // one parameterized, single-row-shaped statement by binding each column to an array of
    // per-row values (e.g. Oracle's OracleCommand.ArrayBindCount), instead of a multi-row VALUES
    // list or a container per entity. TableGateway.BuildBatchCreate checks this before
    // SupportsBatchInsert. An internal execution-strategy choice with no effect on the
    // caller-visible contract. False for every dialect except Oracle (BP-309).
    internal virtual bool SupportsArrayBinding => false;

    // Internal, not part of ISqlDialect: called by SqlContainer right after parameters are bound,
    // before a command built for array binding executes. No-op for every dialect except Oracle —
    // see OracleDialect for the ArrayBindCount reflection hook (no hard package reference to
    // Oracle.ManagedDataAccess.Core). Only invoked when SupportsArrayBinding is true.
    /// <summary>Provider settings every command needs (Oracle fetches LONG data with the row).</summary>
    internal virtual void ConfigureCommand(DbCommand command)
    {
    }

    internal virtual void ConfigureArrayBinding(DbCommand cmd, int rowCount)
    {
    }

    // Internal, not part of ISqlDialect: true when this dialect needs ResetConnectionPoolForDdl
    // called before executing DDL. SqlContainer checks this cheap property first, before doing
    // any string work (Query.ToString() + leading-keyword scan) to detect a DDL statement — false
    // for every dialect except Firebird, so no write on any other database pays that cost.
    internal virtual bool RequiresConnectionPoolResetForDdl => false;

    // Internal, not part of ISqlDialect: true when a non-DbException from the provider is a refusal of the value being
    // written (for example DuckDB.NET 2.0's bind-time "value is out of range"), so it is surfaced as a typed exception
    // rather than escaping raw. Only the dialect knows the provider's message shape; the default recognizes none.
    internal virtual bool IsProviderValueRefusal(Exception exception) => false;

    // Internal, not part of ISqlDialect: false when the provider mishandles
    // CommandBehavior.CloseConnection, so a per-operation read opens its reader without it and
    // TrackedReader closes the connection itself after disposing the reader and command.
    // DuckDbDialect overrides this; see its comment for the evidence.
    internal virtual bool SupportsCloseConnectionReaderBehavior => true;

    /// <summary>
    /// True when <paramref name="sql"/> changes the database's type catalog in a way a provider
    /// caches per data source (Npgsql: CREATE/ALTER/DROP EXTENSION, TYPE, DOMAIN). The context then
    /// reloads the provider's types on every data source it owns after the statement runs.
    /// </summary>
    internal virtual bool InvalidatesProviderTypeCache(string sql) => false;

    // Internal, not part of ISqlDialect: called before executing a DDL statement (CREATE/DROP/
    // ALTER/TRUNCATE) so a dialect can clear stale ADO.NET connection-pool state that would
    // otherwise block the DDL's commit. No-op for every dialect except Firebird — see
    // FirebirdDialect for the full rationale. Only ever invoked when
    // RequiresConnectionPoolResetForDdl is true.
    internal virtual void ResetConnectionPoolForDdl(string connectionString)
    {
    }

    public virtual bool SupportsSemicolonStatementSeparator => true;

    /// <summary>
    /// Indicates whether this dialect represents an unknown database using the SQL-92 fallback.
    /// </summary>
    public bool IsFallbackDialect => DatabaseType == SupportedDatabase.Unknown;

    /// <summary>
    /// Returns a warning if the SQL-92 fallback dialect is in use.
    /// </summary>
    public string GetCompatibilityWarning()
    {
        return IsFallbackDialect
            ? "Using SQL-92 fallback dialect - some features may be unavailable"
            : string.Empty;
    }

    /// <summary>
    /// Initializes the dialect with a safe default product info when detection cannot run.
    /// Intended for contexts that defer connection opening (e.g., Standard mode construction).
    /// </summary>
    public void InitializeUnknownProductInfo()
    {
        _productInfo ??= new DatabaseProductInfo
        {
            ProductName = "Unknown",
            ProductVersion = string.Empty,
            DatabaseType = DatabaseType,
            StandardCompliance = SqlStandardLevel.Sql92
        };
    }

    /// <summary>
    /// Indicates whether SQL:2003 or later features may be used.
    /// </summary>
    public bool CanUseModernFeatures => MaxSupportedStandard >= SqlStandardLevel.Sql2003;

    /// <summary>
    /// Indicates whether the database meets SQL-92 compatibility.
    /// </summary>
    public bool HasBasicCompatibility => MaxSupportedStandard >= SqlStandardLevel.Sql92;

    public virtual string WrapSimpleName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var prefix = QuotePrefix;
        var suffix = QuoteSuffix;

        // Fast path for clean identifiers: if it doesn't contain the quote char, simple concat.
        // We only care about the suffix char (the closer), as that's the one that breaks the string.
        var quoteChar = suffix.Length == 1 ? suffix[0] : (char)0;
        if (quoteChar == 0 || name.IndexOf(quoteChar) < 0)
        {
            return prefix + name + suffix;
        }

        var builder = SbLite.Create(stackalloc char[name.Length + prefix.Length + suffix.Length + 4]);
        builder.Append(prefix);
        AppendWithEscaping(ref builder, name.AsSpan(), prefix.AsSpan(), suffix.AsSpan());
        builder.Append(suffix);
        return builder.ToString();
    }

    public virtual string WrapObjectName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var span = name.AsSpan();
        var trimmed = span.Trim();
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        var canonical = trimmed.Length == span.Length ? name : trimmed.ToString();
        return _wrappedNameCache.GetOrAdd(canonical, _buildWrappedObjectName);
    }

    private string BuildWrappedObjectName(string identifier)
    {
        var prefix = QuotePrefix;
        var suffix = QuoteSuffix;
        var separator = CompositeIdentifierSeparator;

        var capacityHint = identifier.Length + ((prefix.Length + suffix.Length) << 1);
        var stackSize = capacityHint > SbLite.DefaultStack ? capacityHint : SbLite.DefaultStack;
        var builder = SbLite.Create(stackalloc char[stackSize]);
        var separatorSpan = separator.AsSpan();
        var prefixSpan = prefix.AsSpan();
        var suffixSpan = suffix.AsSpan();
        var value = identifier.AsSpan();
        var hasSeparator = separatorSpan.Length > 0;

        var consumed = 0;
        var wroteSegment = false;

        while (consumed < value.Length)
        {
            var remaining = value.Slice(consumed);
            var separatorIndex = hasSeparator ? IndexOf(remaining, separatorSpan) : -1;

            ReadOnlySpan<char> segment;
            if (separatorIndex >= 0)
            {
                segment = remaining.Slice(0, separatorIndex);
                consumed += separatorIndex + separatorSpan.Length;
            }
            else
            {
                segment = remaining;
                consumed = value.Length;
            }

            segment = TrimWhitespace(segment);
            if (segment.Length == 0)
            {
                continue;
            }

            if (wroteSegment)
            {
                builder.Append(separator);
            }

            // IDEMPOTENCY: If segment is already a validly-wrapped, validly-escaped identifier,
            // leave it alone rather than double-wrapping it. Merely starting/ending with the
            // quote char is NOT sufficient - a segment like `"a"; DROP TABLE Users;--"` also
            // starts and ends with `"` but contains an unescaped quote in the middle, which would
            // let it break out of the identifier if passed through verbatim. IsValidlyPreWrapped
            // additionally verifies every quote char between the outer prefix/suffix appears as
            // a properly-doubled (escaped) pair, matching AppendWithEscaping's own scheme.
            if (IsValidlyPreWrapped(segment, prefixSpan, suffixSpan))
            {
                builder.Append(segment);
            }
            else
            {
                builder.Append(prefix);
                AppendWithEscaping(ref builder, segment, prefixSpan, suffixSpan);
                builder.Append(suffix);
            }

            wroteSegment = true;
        }

        var result = wroteSegment ? builder.ToString() : string.Empty;
        return result;
    }

    /// <summary>
    /// Gets the final, optimized session initialization string for the given read-only intent.
    /// Dialects should override this to combine baseline and intent settings into a single
    /// SQL statement (where supported) to ensure 1 RTT and 1 execution on the server.
    /// </summary>
    public virtual string GetFinalSessionSettings(bool readOnly)
    {
        return GetFinalSessionSettings(readOnly, null);
    }

    // Captures the server defaults of one pool: the writer's at detection (readOnlyPool false) and the reader's
    // on the reader pool's connection at creation (readOnlyPool true). Every dialect goes through this; the probes
    // and the comparison are the dialect's own.
    internal virtual Task CaptureSessionDefaultsAsync(ITrackedConnection connection, bool readOnlyPool, bool useAsync)
        => Task.CompletedTask;

    public virtual string GetFinalSessionSettings(bool readOnly, string? applicationName)
    {
        var baseline = GetBaseSessionSettings(applicationName);
        var intent = readOnly ? GetReadOnlySessionSettings() : GetReadOnlyTransactionResetSql();

        if (string.IsNullOrWhiteSpace(baseline))
        {
            return intent ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(intent))
        {
            return baseline;
        }

        // Default: Multiple statements in a single command batch (1 RTT)
        return baseline.TrimEnd(';') + ";\n" + intent;
    }

    /// <summary>
    /// Builds a session settings script from the expected and current values.
    /// Since pengdows.crud 2.0 enforces an "Always SET" policy for session integrity in pooled
    /// environments, this method always returns the full set of expected settings to ensure
    /// that any session pollution from prior pool users is overwritten.
    /// </summary>
    protected static string BuildSessionSettingsScript(
        IReadOnlyDictionary<string, string> expected,
        IReadOnlyDictionary<string, string> current,
        Func<string, string, string> formatter,
        string separator = "\n")
    {
        if (expected.Count == 0)
        {
            return string.Empty;
        }

        var sb = SbLite.Create(stackalloc char[SbLite.DefaultStack]);
        try
        {
            var first = true;
            foreach (var kvp in expected)
            {
                if (!first)
                {
                    sb.Append(separator);
                }

                sb.Append(formatter(kvp.Key, kvp.Value));
                first = false;
            }

            return sb.ToString();
        }
        finally
        {
            sb.Dispose();
        }
    }

    protected SessionSettingsResult EvaluateSessionSettings(
        IDbConnection connection,
        Func<IDbConnection, SessionSettingsResult> evaluator,
        Func<SessionSettingsResult> fallback,
        string failureMessage)
    {
        try
        {
            return evaluator(connection);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, failureMessage);
            return fallback();
        }
    }

    protected async Task<T?> ExecuteScalarQueryAsync<T>(
        ITrackedConnection connection,
        string query,
        Func<object?, T?> converter,
        bool useAsync,
        Func<Exception, T?>? onError = null)
    {
        try
        {
            await using var cmd = (DbCommand)connection.CreateCommand();
            cmd.CommandText = query;
            var result = await ScalarAsync(cmd, useAsync).ConfigureAwait(false);
            return converter(result);
        }
        catch (Exception ex) when (onError != null && ex is not OperationCanceledException)
        {
            return onError(ex);
        }
    }

    /// <summary>
    /// Version-detection scalar (REV-044): <paramref name="useAsync"/> false runs the command
    /// synchronously, so the synchronous detection path never blocks on async ADO.NET I/O.
    /// </summary>
    protected static async Task<object?> ScalarAsync(DbCommand command, bool useAsync)
        => useAsync ? await command.ExecuteScalarAsync().ConfigureAwait(false) : command.ExecuteScalar();

    // A setting pengdows needs on every connection. Probe is the SQL that reads the server's current value; the value
    // is compared with what the setting requires for this pool (readOnly), and Statement is sent only when it differs.
    // A probe that failed has a null value, which is never compliant, so the setting is sent.
    protected sealed record ManagedSessionSetting(
        string Probe,
        Func<object?, bool, bool> IsCompliant,
        Func<bool, string> Statement);

    // Reads each distinct probe once, best effort: a failed read is null (unknown), and nothing is thrown, since startup
    // must not depend on it.
    protected async Task<IReadOnlyDictionary<string, object?>> CaptureProbeValuesAsync(
        ITrackedConnection connection,
        IEnumerable<ManagedSessionSetting> settings,
        bool useAsync)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var setting in settings)
        {
            if (values.ContainsKey(setting.Probe))
            {
                continue;
            }

            values[setting.Probe] = await ReadProbeValueAsync(connection, setting.Probe, useAsync).ConfigureAwait(false);
        }

        return values;
    }

    // Set by DatabaseContext from SessionSettingsMode before the settings are cached. Paranoid sends every managed
    // setting that applies on every checkout; normal sends only the ones whose captured value differs.
    internal bool ParanoidSessionSettings { get; set; }

    // The statements for the settings that differ from the pool's captured values, one per line (one batch, one RTT).
    // Paranoid ignores the captured values and sends each applicable statement.
    protected string BuildManagedSessionSettings(
        IEnumerable<ManagedSessionSetting> settings,
        IReadOnlyDictionary<string, object?>? captured,
        bool readOnly)
    {
        var statements = new List<string>();
        foreach (var setting in settings)
        {
            var current = captured is not null && captured.TryGetValue(setting.Probe, out var value) ? value : null;
            if (!ParanoidSessionSettings && setting.IsCompliant(current, readOnly))
            {
                continue;
            }

            var statement = setting.Statement(readOnly);
            if (!string.IsNullOrWhiteSpace(statement))
            {
                statements.Add(statement);
            }
        }

        return string.Join("\n", statements);
    }

    // Compliance helper: a probe value that reads as the expected text (case-insensitive). Unknown (null) never matches.
    protected static bool ValueIs(object? value, string expected) =>
        value is not null && string.Equals(value.ToString(), expected, StringComparison.OrdinalIgnoreCase);

    protected async Task<object?> ReadProbeValueAsync(ITrackedConnection connection, string probe, bool useAsync)
    {
        try
        {
            await using var cmd = (DbCommand)connection.CreateCommand();
            cmd.CommandText = probe;
            return await ScalarAsync(cmd, useAsync).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unknown value is never compliant, so the setting this probe guards is sent on each open. The failure is
            // still reported: a probe that cannot be read is an operational fact the operator should see.
            Logger.LogWarning(ex, "Session probe {Probe} failed; the setting it reads is sent on every open.", probe);
            return null;
        }
    }

    protected readonly record struct SessionSettingsResult(
        string Settings,
        IReadOnlyDictionary<string, string> Snapshot,
        bool UsedFallback);

    private static ReadOnlySpan<char> TrimWhitespace(ReadOnlySpan<char> span)
    {
        var start = 0;
        var end = span.Length - 1;

        while (start <= end && char.IsWhiteSpace(span[start]))
        {
            start++;
        }

        while (end >= start && char.IsWhiteSpace(span[end]))
        {
            end--;
        }

        return start > end ? ReadOnlySpan<char>.Empty : span.Slice(start, end - start + 1);
    }

    private static void AppendWithEscaping(ref StringBuilderLite builder, ReadOnlySpan<char> value,
        ReadOnlySpan<char> prefix, ReadOnlySpan<char> suffix)
    {
        // SQL standard escaping: double the quote char inside the identifier.
        // We only escape the suffix char (the closer), as that's the one that breaks the string.
        // For "[" prefix, suffix is "]". For most, prefix=suffix="\"".
        var quoteChar = suffix.Length == 1 ? suffix[0] : (char)0;

        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            builder.Append(c);

            if (quoteChar != 0 && c == quoteChar)
            {
                builder.Append(c); // Double it
            }
        }
    }

    private static bool StartsWith(ReadOnlySpan<char> span, ReadOnlySpan<char> value, int start)
    {
        if (start < 0 || start + value.Length > span.Length)
        {
            return false;
        }

        return span.Slice(start, value.Length).SequenceEqual(value);
    }

    // Returns true only if `segment` is a genuinely well-formed, already-escaped quoted
    // identifier: starts with prefix, ends with suffix, and every occurrence of the quote
    // (suffix) char strictly between those outer delimiters is part of a doubled ("escaped")
    // pair - never a lone, unescaped quote. A lone unescaped quote anywhere before the true
    // final character means the segment is not one single valid identifier (it would let an
    // attacker-controlled string terminate the identifier early), so it must fall through to
    // the normal escape-and-wrap path instead of being appended verbatim.
    private static bool IsValidlyPreWrapped(ReadOnlySpan<char> segment, ReadOnlySpan<char> prefix,
        ReadOnlySpan<char> suffix)
    {
        if (segment.Length < prefix.Length + suffix.Length ||
            !segment.StartsWith(prefix) ||
            !segment.EndsWith(suffix))
        {
            return false;
        }

        var quoteChar = suffix.Length == 1 ? suffix[0] : (char)0;
        var interior = segment.Slice(prefix.Length, segment.Length - prefix.Length - suffix.Length);

        if (quoteChar == 0)
        {
            // Multi-char suffix: no shipped dialect uses one today, so there is no doubling
            // scheme to validate against. Be conservative - only accept it if the suffix
            // literal doesn't reappear anywhere in the interior at all.
            return IndexOf(interior, suffix) < 0;
        }

        var i = 0;
        while (i < interior.Length)
        {
            if (interior[i] == quoteChar)
            {
                if (i + 1 >= interior.Length || interior[i + 1] != quoteChar)
                {
                    return false;
                }

                i += 2;
            }
            else
            {
                i++;
            }
        }

        return true;
    }

    private static int IndexOf(ReadOnlySpan<char> span, ReadOnlySpan<char> value)
    {
        if (value.Length == 0)
        {
            return -1;
        }

        if (value.Length == 1)
        {
            return span.IndexOf(value[0]);
        }

        for (var i = 0; i <= span.Length - value.Length; i++)
        {
            if (span.Slice(i, value.Length).SequenceEqual(value))
            {
                return i;
            }
        }

        return -1;
    }

    public virtual string MakeParameterName(string parameterName)
    {
        if (!SupportsNamedParameters)
        {
            return "?";
        }

        if (parameterName is null)
        {
            return ParameterMarker;
        }

        parameterName = parameterName.Replace("@", string.Empty)
            .Replace(":", string.Empty)
            .Replace("?", string.Empty);

        // The name is written into SQL text, so it gets the same rule AddParameter applies.
        pengdows.crud.@internal.ParameterNameRule.Validate(parameterName, ParameterNameMaxLength);

        return string.Concat(ParameterMarker, parameterName);
    }

    public virtual string MakeParameterName(DbParameter dbParameter)
    {
        return MakeParameterName(dbParameter.ParameterName);
    }

    public virtual string UpsertIncomingColumn(string columnName)
    {
        throw new NotSupportedException(
            $"UpsertIncomingColumn is dialect-specific. Override required for {DatabaseType}.");
    }

    /// <summary>
    /// Optional alias used to reference the incoming row during upsert operations.
    /// </summary>
    public virtual string? UpsertIncomingAlias => null;

    /// <summary>
    /// Builds the MERGE source clause (USING ...) for MERGE-based upserts.
    /// </summary>
    /// <summary>
    /// A one-row MERGE source as a derived table: <c>USING (SELECT v AS col, ...{fromClause}){alias}</c>,
    /// each value its parameter through <see cref="MergeSourceValue"/> (Oracle, SAP HANA, Snowflake,
    /// Sybase ASE; DRY-019).
    /// </summary>
    private protected string RenderSelectMergeSource(IReadOnlyList<IColumnInfo> columns,
        IReadOnlyList<string> parameterNames, string fromClause, string alias)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(parameterNames);
        if (columns.Count != parameterNames.Count)
        {
            throw new ArgumentException("Column and parameter counts must match.");
        }

        var select = SbLite.Create(stackalloc char[SbLite.DefaultStack]);
        for (var i = 0; i < columns.Count; i++)
        {
            if (i > 0)
            {
                select.Append(", ");
            }

            select.Append(MergeSourceValue(MakeParameterName(parameterNames[i]), columns[i]));
            select.Append(" AS ");
            select.Append(WrapObjectName(columns[i].Name));
        }

        return string.Concat("USING (SELECT ", select.ToString(), fromClause, ")", alias);
    }

    /// <summary>A value in a derived-table MERGE source: its placeholder, rendered for the column.</summary>
    private protected virtual string MergeSourceValue(string placeholder, IColumnInfo column) =>
        RendersColumnArgument(column) ? RenderColumnArgument(placeholder, column) : placeholder;

    public virtual string RenderMergeSource(IReadOnlyList<IColumnInfo> columns,
        IReadOnlyList<string> parameterNames)
    {
        if (columns == null)
        {
            throw new ArgumentNullException(nameof(columns));
        }

        if (parameterNames == null)
        {
            throw new ArgumentNullException(nameof(parameterNames));
        }

        if (columns.Count != parameterNames.Count)
        {
            throw new ArgumentException("Column and parameter counts must match.");
        }

        var values = SbLite.Create(stackalloc char[SbLite.DefaultStack]);
        var names = SbLite.Create(stackalloc char[SbLite.DefaultStack]);

        for (var i = 0; i < columns.Count; i++)
        {
            if (i > 0)
            {
                values.Append(", ");
                names.Append(", ");
            }

            var placeholder = MakeParameterName(parameterNames[i]);
            if (RendersColumnArgument(columns[i]))
            {
                placeholder = RenderColumnArgument(placeholder, columns[i]);
            }

            values.Append(placeholder);
            names.Append(WrapObjectName(columns[i].Name));
        }

        return string.Concat("USING (VALUES (", values.ToString(), ")) AS s (", names.ToString(), ")");
    }

    /// <summary>
    /// The MERGE source for an upsert into <paramref name="tableName"/> (wrapped); a dialect that
    /// types the source from the target table overrides this. Default: <see cref="RenderMergeSource(IReadOnlyList{IColumnInfo}, IReadOnlyList{string})"/>.
    /// </summary>
    internal virtual string RenderMergeSource(IReadOnlyList<IColumnInfo> columns, IReadOnlyList<string> parameterNames,
        string tableName) =>
        RenderMergeSource(columns, parameterNames);

    /// <summary>
    /// True when a MERGE upsert carries only its key columns in the source and binds every other
    /// value directly in UPDATE SET and INSERT VALUES, where the target column types it (Informix:
    /// a source value needs a CAST to its declared type, WRT-004/WRT-005).
    /// </summary>
    internal virtual bool MergeBindsValuesDirectly => false;

    /// <summary>
    /// With <see cref="MergeBindsValuesDirectly"/>: true for a non-key column whose value must still go
    /// through the MERGE source (UPDATE SET and INSERT VALUES then read <c>s.column</c>), as Informix
    /// needs for BYTE/TEXT.
    /// </summary>
    internal virtual bool MergeSourcesColumn(IColumnInfo column) => false;

    /// <summary>
    /// The MERGE source for <paramref name="columns"/> with the given placeholders (already rendered
    /// through <see cref="RenderColumnArgument"/>); used with <see cref="MergeBindsValuesDirectly"/>.
    /// </summary>
    internal virtual string RenderMergeSourceFromPlaceholders(IReadOnlyList<IColumnInfo> columns,
        IReadOnlyList<string> placeholders) =>
        throw new NotSupportedException($"{DatabaseType} does not bind MERGE values directly.");

    /// <summary>
    /// Formats the MERGE ON clause predicate for the dialect.
    /// </summary>
    public virtual string RenderMergeOnClause(string predicate)
    {
        if (predicate == null)
        {
            throw new ArgumentNullException(nameof(predicate));
        }

        return predicate;
    }

    private static void ResetProviderSpecificMetadata(DbParameter parameter)
    {
        var resetter = ProviderSpecificResetters.GetOrAdd(parameter.GetType(), BuildProviderSpecificResetter);
        resetter(parameter);
    }

    private static Action<DbParameter> BuildProviderSpecificResetter(Type parameterType)
    {
        List<Action<DbParameter>>? resets = null;
        foreach (var propertyName in ProviderSpecificPropertyNames)
        {
            var property = parameterType.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
            if (property == null || !property.CanWrite || property.GetIndexParameters().Length != 0)
            {
                continue;
            }

            // A compiled typed assignment of the property's default: about 2 ns, where
            // PropertyInfo.SetValue cost about 18 ns per property per pooled parameter (PERF-015).
            var parameter = System.Linq.Expressions.Expression.Parameter(typeof(DbParameter), "p");
            var assign = System.Linq.Expressions.Expression.Assign(
                System.Linq.Expressions.Expression.Property(
                    System.Linq.Expressions.Expression.Convert(parameter, parameterType), property),
                System.Linq.Expressions.Expression.Default(property.PropertyType));
            resets ??= new List<Action<DbParameter>>();
            resets.Add(System.Linq.Expressions.Expression.Lambda<Action<DbParameter>>(assign, parameter).Compile());
        }

        if (resets == null)
        {
            return NoopReset;
        }

        var resetArray = resets.ToArray();
        return parameter =>
        {
            foreach (var reset in resetArray)
            {
                try
                {
                    reset(parameter);
                }
                catch
                {
                    // Ignore provider-specific reset failures; pooled parameters should remain usable.
                }
            }
        };
    }

    /// <summary>
    /// Get a parameter from the pool or create a new one. For internal use by hot paths.
    /// </summary>
    private DbParameter GetPooledParameter(out bool pooled)
    {
        if (_parameterPool.TryDequeue(out var param))
        {
            pooled = true;
            // Reset pooled parameter to clean state.
            // IMPORTANT: ResetProviderSpecificMetadata must be called BEFORE ResetDbType.
            // Setting NpgsqlDbType=0 via reflection marks it as "explicitly set" internally;
            // ResetDbType() clears that flag. If called in the wrong order, Npgsql will
            // attempt to resolve NpgsqlDbType=0 and throw ArgumentOutOfRangeException.
            ResetProviderSpecificMetadata(param);
            try
            {
                param.ResetDbType();
            }
            catch
            {
                // Ignore providers that don't support ResetDbType.
            }

            param.ParameterName = string.Empty;
            param.Value = null;
            // A dialect may mark a parameter through SourceColumn (Informix's staged LOBs, WRT-006).
            param.SourceColumn = string.Empty;
            // CONFIRMED live: Informix.Net.Core's IfxParameter.set_DbType eagerly validates against
            // its own TypeMap and throws on DbType.Object ("No mapping exists from DbType Object to
            // a known IfxType"). The reset value is transient (CreateDbParameter<T> overwrites it with
            // the caller's DbType moments later), so a provider that rejects it skips the reset: the
            // dialect learns that once, logs it, and stops attempting it.
            if (!_providerRejectsObjectDbTypeReset)
            {
                try
                {
                    param.DbType = DbType.Object;
                }
                catch (Exception ex)
                {
                    _providerRejectsObjectDbTypeReset = true;
                    Logger.LogDebug(ex,
                        "The provider's parameter rejects DbType.Object as a reset value; pooled parameters skip that reset.");
                }
            }
            param.Direction = ParameterDirection.Input;
            param.Size = 0;
            param.Precision = 0;
            param.Scale = 0;
            return param;
        }

        pooled = false;
        return Factory.CreateParameter() ?? throw new InvalidOperationException("Failed to create parameter.");
    }

    /// <summary>
    /// Return a parameter to the pool for reuse. Call this when parameter is no longer needed.
    /// </summary>
    internal void ReturnParameterToPool(DbParameter parameter)
    {
        if (_parameterPool.Count < MaxPoolSize)
        {
            // Clear value eagerly to avoid holding references to potentially large
            // objects (strings, byte arrays, etc.) while the parameter sits in the pool.
            parameter.Value = DBNull.Value;
            _parameterPool.Enqueue(parameter);
        }
        // If pool is full, let it get garbage collected
    }

    // Whether a value of type T can be one of the types CreateDbParameter's value-based checks look for, decided once per T
    // (a generic static initializer): an object, an interface or an open class can hold any of them, so its runtime type
    // decides; a concrete type can only be itself.
    private static class ExoticParameterValue<T>
    {
        internal static readonly bool Possible = Compute();

        private static bool Compute()
        {
            var type = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            if (!type.IsValueType && !type.IsSealed)
            {
                return true;
            }

            return type == typeof(RowVersion) || type == typeof(DateOnly) || type == typeof(TimeOnly) ||
                   type == typeof(char) || type == typeof(float[]) || type == typeof(double[]) ||
                   type == typeof(HierarchyId) || type == typeof(Int128) || type == typeof(UInt128) ||
                   type == typeof(BigInteger);
        }
    }

    [SuppressMessage("Security", "cs/exposure-of-private-information",
        Justification = "This method's purpose is to store user-supplied values in DbParameters. " +
                        "No parameter values are written to logs — only timing metadata (DbType, elapsed).")]
    public virtual DbParameter CreateDbParameter<T>(string? name, DbType type, T value) =>
        CreateDbParameterCore(name, type, value, wideIntegersAsText: true);

    // The parameter for a value. A 128-bit integer is bound as its BigInteger value without the text rule (a driver whose
    // INT128 column takes the typed value, Firebird), so that path calls this with wideIntegersAsText false.
    private DbParameter CreateDbParameterCore<T>(string? name, DbType type, T value, bool wideIntegersAsText)
    {
        // Re-dispatched virtually, so each dialect's DateTimeOffset handling applies to it. The DbType is tested before the generic
        // call: for a reference-typed T (a string) the call goes through a runtime generic lookup, and almost no parameter needs it.
        if (type == DbType.DateTimeOffset && IsDeclaredInstant(type, value, out var instant))
        {
            return CreateDbParameter(name, type, instant);
        }

        // A DateTimeOffset declared DateTime/DateTime2 (a column with no offset) is its UTC wall time:
        // drivers given the DateTimeOffset itself store its local wall time, so 13:45+02:00 was stored
        // as 13:45 and read back two hours off (SQL Server, Firebird, Db2, DuckDB, ...; confirmed live).
        if (type is DbType.DateTime or DbType.DateTime2 && value is DateTimeOffset offsetValue)
        {
            return CreateDbParameter(name, type, offsetValue.UtcDateTime);
        }

        // TYPE-002: a Guid declared Binary is sent as its 16 bytes in the database's Guid byte order
        // (StoresGuidBytesBigEndian), whatever the dialect's own Guid handling.
        // The DbType is tested first: for a generic T that is Guid, `value is Guid` boxes the value, and every Guid parameter
        // (declared Guid, not Binary) paid for a box it never used.
        if (type == DbType.Binary && value is Guid binaryGuid)
        {
            return CreateDbParameter(name, type, SerializeGuidAsBinary(binaryGuid));
        }

        // The value-based checks below look for a handful of value types. A T that can never be one of them (a string, an int, a
        // long, a decimal, nearly every parameter) skips all of them: each was a type-handle compare per call.
        // A string can't be any of them, and testing for one is cheaper than the generic static's runtime lookup.
        if (value is not string && ExoticParameterValue<T>.Possible)
        {
            // RowVersion is an opaque 8-byte version token: bind its raw bytes (re-dispatched
            // virtually so per-dialect byte[] handling still applies), the same DbType.Binary
            // payload every provider already accepts for a byte[] [Version] column.
            // default(RowVersion) holds no bytes and binds as NULL.
            if (value is RowVersion rowVersion)
            {
                byte[]? bytes = rowVersion.Equals(default) ? null : rowVersion.ToArray();
                return CreateDbParameter(name, type, bytes);
            }

            // TYPE-001: DateOnly/TimeOnly bind exactly as the equivalent midnight DateTime / TimeSpan
            // (re-dispatched virtually), so every dialect's existing DateTime/TimeSpan handling applies,
            // unless the dialect's driver takes them natively for a DATE/TIME column.
            if (value is DateOnly dateOnly &&
                !(BindsDateOnlyAndTimeOnlyNatively && (type is DbType.Date or DbType.Object)))
            {
                return CreateDbParameter(name, type, dateOnly.ToDateTime(TimeOnly.MinValue));
            }

            if (value is TimeOnly timeOnly &&
                !(BindsDateOnlyAndTimeOnlyNatively && (type is DbType.Time or DbType.Object)))
            {
                return CreateDbParameter(name, type, timeOnly.ToTimeSpan());
            }

            // TYPE-003: a char bound as a string type is sent as its one-character string; some providers
            // mishandle a raw System.Char (System.Data.SQLite 1.0.119 stores '~' as the integer 126; confirmed
            // 2026-10-22. Microsoft.Data.Sqlite 6.0-10.0 store it correctly: its earlier "" came from the Size reset below).
            if (value is char character &&
                type is DbType.String or DbType.StringFixedLength or DbType.AnsiString or DbType.AnsiStringFixedLength)
            {
                return CreateDbParameter(name, type, character.ToString());
            }

            // TYPE-015: a float[]/double[] on a database whose VECTOR binds from text.
            // The type test comes before the dialect's flag in each check below: the flag is a virtual call, and a parameter
            // that is not that type (nearly all of them) paid for it on every call.
            if (value is float[] or double[] && BindsVectorsAsText)
            {
                var textType = type is DbType.AnsiString or DbType.StringFixedLength or DbType.AnsiStringFixedLength
                    ? type
                    : DbType.String;
                return CreateDbParameter(name, textType, FormatVectorText(value));
            }

            // TYPE-016: a HierarchyId is sent as its text form, which SQL Server converts to hierarchyid
            // implicitly and other databases store as is; declared Binary, it is sent as SQL Server's
            // stored encoding, which SQL Server also converts implicitly (both confirmed live).
            if (value is HierarchyId hierarchyId)
            {
                return type == DbType.Binary
                    ? CreateDbParameter(name, type, hierarchyId.ToSqlServerBytes())
                    : CreateDbParameter(name, type == DbType.Object ? DbType.String : type, hierarchyId.ToString());
            }

            // A provider with no native integer that wide refuses a BigInteger parameter ("No mapping exists from
            // object type System.Numerics.BigInteger"); such a dialect binds the exact decimal text, which its
            // column stores without loss.
            if (wideIntegersAsText && value is BigInteger bigInteger && BindsWideIntegersAsText)
            {
                return CreateDbParameter(name, DbType.String, bigInteger.ToString(CultureInfo.InvariantCulture));
            }

            // TYPE-005: 128-bit integers reach providers as BigInteger, the type DuckDB.NET, FirebirdClient
            // and Npgsql bind for HUGEINT/INT128/NUMERIC (both rejected a raw Int128, confirmed live).
            if (value is Int128 int128)
            {
                return BindsInt128AsText
                    ? CreateDbParameter(name, DbType.String, int128.ToString(CultureInfo.InvariantCulture))
                    : CreateDbParameterCore(name, type, (BigInteger)int128, wideIntegersAsText: false);
            }

            if (value is UInt128 uint128)
            {
                return BindsInt128AsText
                    ? CreateDbParameter(name, DbType.String, uint128.ToString(CultureInfo.InvariantCulture))
                    : CreateDbParameterCore(name, type, (BigInteger)uint128, wideIntegersAsText: false);
            }
        }

        if (type is DbType.SByte or DbType.UInt16 or DbType.UInt32 or DbType.UInt64 && !BindsSByteAndUnsignedNatively &&
            TryWidenUnsignedParameter(type, value, out var wideType, out var wideValue))
        {
            return CreateDbParameter(name, wideType, wideValue);
        }

        if (type == DbType.Byte && BindsByteAsBinary)
        {
            return CreateDbParameter(name, DbType.Int16,
                value is null || value is DBNull ? (short?)null : Convert.ToInt16(value, CultureInfo.InvariantCulture));
        }

        if (type == DbType.Time && TimeColumnHoldsOnlyATimeOfDay && value is TimeSpan span &&
            (span < TimeSpan.Zero || span >= TimeSpan.FromDays(1)))
        {
            throw new ArgumentOutOfRangeException(nameof(value),
                $"{DatabaseType} TIME holds a time of day (00:00:00 to 23:59:59.9999999); its driver would store {span:c} as a different value.");
        }

        var traceTimings = Logger.IsEnabled(LogLevel.Debug) && IsParameterTimingEnabled();
        var start = traceTimings ? Stopwatch.GetTimestamp() : 0;
        var parameter = GetPooledParameter(out var pooled);

        // Treat empty/whitespace names as null (auto-generate)
        if (string.IsNullOrWhiteSpace(name))
        {
            name = null;
        }

        // Strip dialect-specific parameter prefixes (@, :, ?, $) if present.
        // Fast path: check first char before doing any allocation. Skip entirely if clean.
        if (name != null)
        {
            if (name.Length > 0 && name[0] is '@' or ':' or '?' or '$')
            {
                name = name.TrimStart('@', ':', '?', '$');
            }

            if (!IsValidParameterName(name))
            {
                throw new ArgumentException(
                    $"Parameter name '{name}' contains invalid characters. Only alphanumeric characters and underscores are allowed.",
                    nameof(name));
            }
        }

        parameter.ParameterName = name ?? GenerateParameterName();

        // Performance: Inline null check to avoid method call overhead
        var valueIsNull = value == null || value is DBNull;

        // Resolve CLR type first (uses typeof(T) — no boxing for value types).
        // Then validate using the pre-resolved type to avoid boxing T into object?.
        var runtimeType = valueIsNull ? null : ResolveClrType(value);

        if (!valueIsNull)
        {
            // Validate CLR type compatibility with DbType before setting the value.
            // Catches mismatches early with clear messages instead of deferring to
            // provider-specific errors at execution time.
            // Pass runtimeType (already resolved) to avoid boxing value types.
            DbTypeValidator.Validate(type, runtimeType);
        }

        // Fast path: well-known primitive CLR types are never registered in AdvancedTypeRegistry.
        // Skip the IsMappedType() ConcurrentDictionary lookup for the common case.
        // PrepareParameterValue is still called — some dialects transform primitives
        // (e.g. Oracle converts bool→Int16 via PrepareParameterValue).
        bool handled;
        // A value type is boxed to be passed as an object, and the calls below each need one: box it once and hand the same
        // object to all of them (a Guid, DateTime or bool was boxed twice, 32 B or 24 B each).
        object? boxedValue = null;
        if (runtimeType != null && s_primitiveClrTypes.Contains(runtimeType))
        {
            // Primitive fast path: skip AdvancedTypes lookup, go straight to PrepareParameterValue.
            handled = false;
        }
        else
        {
            // A Stream/TextReader subclass is mapped as Stream/TextReader, as its mappings are keyed.
            var mappedType = runtimeType == null ? null : AdvancedTypeRegistry.WriteType(runtimeType);
            handled = mappedType != null &&
                      ((AdvancedTypes.IsMappedType(mappedType) &&
                        AdvancedTypes.TryConfigureParameter(parameter, mappedType, boxedValue ??= value, TypeMappingProvider,
                            AssignsObjectDbType)) ||
                       // A database with no LOB mapping gets the bytes or text, never a raw instance
                       // it cannot bind. A value type is never a Stream or TextReader, and passing it as an
                       // object would box it (a Guid, DateTime or bool parameter paid 32 B for the answer no).
                       (!runtimeType!.IsValueType && LargeObjectParameter.TryMaterialize(parameter, value)));
        }

        if (!handled)
        {
            if (type != DbType.Object || AssignsObjectDbType)
            {
                parameter.DbType = RemapDbType(type);
            }

            // A decimal is sent without trailing zeros (see the Precision/Scale block below), trimmed
            // before it is boxed so it is boxed once.
            var preparedValue = type == DbType.Decimal && value is decimal decimalValue &&
                                TryTrimTrailingZeros(decimalValue, out var trimmed)
                ? PrepareParameterValue(trimmed, type)
                : PrepareParameterValue(boxedValue ?? value, type);
            parameter.Value = preparedValue ?? DBNull.Value;
        }

        // Apply the dialect's declared Guid storage format when the caller passed DbType.Guid
        // and the AdvancedTypeRegistry did not already handle the parameter (e.g. PostgreSQL
        // sets NpgsqlDbType.Uuid via reflection — we must not overwrite that).
        if (!handled && !valueIsNull && type == DbType.Guid
                && runtimeType == typeof(Guid) && GuidFormat != GuidStorageFormat.PassThrough)
        {
            ApplyGuidFormat(parameter, (Guid)(object)value!);
        }

        // NOTE: positional (!SupportsNamedParameters) dialects render every parameter
        // reference in SQL text as a bare "?" (see MakeParameterName) regardless of the name
        // passed here — the name is never sent to the provider as text. This used to blank
        // parameter.ParameterName to reflect that, but that broke pengdows.crud's own internal
        // bookkeeping: SqlContainer.AddParameter treats an empty name as "none given" and
        // substitutes a random generated one, so a caller's chosen name (e.g. "p0") was never
        // actually the key anything got stored under — SetParameterValue/Clone/dictionary
        // lookups by that name then failed. Confirmed live against a real Informix container
        // ("Parameter 'p0' not found."). Real positional ADO.NET providers bind by ordinal
        // position and tolerate a non-empty ParameterName on the wire, so the name is now kept
        // for internal use only — nothing about actual provider binding needs it blank.

        // Apply common type coercions (Guid→string, bool→int16, DateTimeOffset→UtcDateTime).
        // Controlled by NeedsCommonConversions so dialects can opt in independently of
        // whether they use named or positional parameters. A NULL gets the same converted type
        // (the converters leave its DBNull value alone): Informix rejects a NULL typed Boolean
        // for the SMALLINT column a non-null bool binds to ("No cast from boolean to smallint",
        // confirmed live).
        if (!handled && NeedsCommonConversions &&
            _commonConversions.TryGetValue(parameter.DbType, out var converter))
        {
            converter(parameter, value);
        }

        if (!valueIsNull && value is DateTimeOffset dto && NormalizeDateTimeOffsetToUtc)
        {
            parameter.DbType = DbType.DateTime;
            parameter.Value = dto.UtcDateTime;
        }

        if (!valueIsNull)
        {
            // Every value the parameter carries as text is sized to fit, whatever its DbType and whatever it was before
            // conversion: a pooled parameter keeps the Size of its last use, and Microsoft.Data.Sqlite truncates text to that
            // size (a string bound as DbType.Object was stored as "", confirmed live, TYPE-002). A value that becomes text
            // through its converter (an IPAddress) is sized by the text it is sent as, not the object it was.
            if (parameter.Value is string sent)
            {
                parameter.Size = Math.Max(sent.Length, 1);
            }
        }

        // Microsoft.Data.SqlClient 6.x validates that the decimal value fits
        // within the parameter's declared Precision/Scale before sending to the
        // server.  When Precision=0, SqlClient treats the parameter as DECIMAL(1,0)
        // (the minimum valid SQL decimal), which rejects any value requiring more
        // than one significant digit (e.g. 10, 19.99, 100).
        //
        // Fix: always set Precision to at least 18 (the standard SQL Server
        // DECIMAL column precision) so any value that fits in a typical column
        // is accepted.  Scale is set to the value's natural fractional digits
        // (e.g. 2 for 19.99m, 0 for 10m) so no silent rounding occurs.
        //
        // Using Precision=18 is the industry convention (used by Dapper, EF Core).
        // All supported databases (SQL Server, PostgreSQL, Oracle, MySQL, etc.)
        // accept DECIMAL(18,S) parameters for columns declared with P≤18.
        //
        // The value is sent without trailing zeros (TryTrimTrailingZeros, above) so its own scale
        // matches Scale. The SAP HANA driver mis-sends one that doesn't: 12345678901234567.00m at
        // Precision 18 / Scale 0 was stored as 2345678901234567, silently (confirmed live).
        if (!valueIsNull && parameter.DbType == DbType.Decimal && parameter.Value is decimal dec)
        {
            var (inferredPrecision, inferredScale) = DecimalHelpers.Infer(dec);
            parameter.Precision = (byte)Math.Max(inferredPrecision, 18);
            parameter.Scale = (byte)inferredScale;
        }

        if (traceTimings)
        {
            var elapsedUs = TicksToMicroseconds(Stopwatch.GetTimestamp() - start);
            Logger.LogDebug(
                "DbParameter timing pooled={Pooled} dbType={DbType} handled={Handled} elapsed={ElapsedUs:0.000}us",
                pooled,
                type,
                handled,
                elapsedUs);
        }

        return parameter;
    }

    /// <summary>The same number without trailing fractional zeros, when it has any.</summary>
    private static bool TryTrimTrailingZeros(decimal value, out decimal trimmed)
    {
        trimmed = value;
        if (value.Scale == 0)
        {
            return false;
        }

        var (_, scale) = DecimalHelpers.Infer(value);
        if (value.Scale <= scale)
        {
            return false;
        }

        trimmed = decimal.Round(value, scale);
        return true;
    }

    // Read once per dialect: with Debug logging on, it was read from the environment for every
    // parameter (PERF-015).
    private readonly bool _parameterTimingEnabled = ReadParameterTimingSetting();

    private bool IsParameterTimingEnabled() => _parameterTimingEnabled;

    private static bool ReadParameterTimingSetting()
    {
        var value = Environment.GetEnvironmentVariable("PENGDOWS_PARAM_TIMING");
        return value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }

    private static double TicksToMicroseconds(long ticks)
    {
        if (ticks <= 0)
        {
            return 0d;
        }

        return ticks * 1_000_000d / Stopwatch.Frequency;
    }

    private static Type? ResolveClrType<T>(T value)
    {
        var type = typeof(T);
        if (type != typeof(object))
        {
            return Nullable.GetUnderlyingType(type) ?? type;
        }

        return value?.GetType();
    }

    public virtual DbParameter CreateDbParameter(string? name, DbType type, object? value)
    {
        return CreateDbParameter<object?>(name, type, value);
    }

    public virtual DbParameter CreateDbParameter<T>(DbType type, T value)
    {
        return CreateDbParameter(null, type, value);
    }

    public virtual DbParameter CreateDbParameter(string? name, DbType dbType, int value)
        => CreateDbParameter<int>(name, dbType, value);

    public virtual DbParameter CreateDbParameter(string? name, DbType dbType, long value)
        => CreateDbParameter<long>(name, dbType, value);

    public virtual DbParameter CreateDbParameter(string? name, DbType dbType, string value)
        => CreateDbParameter<string>(name, dbType, value);

    public virtual DbParameter CreateDbParameter(string? name, DbType dbType, Guid value)
        => CreateDbParameter<Guid>(name, dbType, value);

    public virtual DbParameter CreateDbParameter(string? name, DbType dbType, DateTime value)
        => CreateDbParameter<DateTime>(name, dbType, value);

    public virtual DbParameter CreateDbParameter(string? name, DbType dbType, DateTimeOffset value)
        => CreateDbParameter<DateTimeOffset>(name, dbType, value);


    // Methods for database-specific operations
    public virtual string GetVersionQuery()
    {
        return string.Empty;
    }

    public virtual string GetDatabaseVersion(ITrackedConnection connection)
    {
        try
        {
            // Completes synchronously: useAsync false issues only synchronous commands (REV-044).
            return GetDatabaseVersionCoreAsync(connection, false).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Failed to retrieve database version");
            return $"Error retrieving version: {ex.Message}";
        }
    }

    // Optional hook for dialect initialization after connection is established
    public virtual Task PostInitialize(ITrackedConnection connection)
    {
        return Task.CompletedTask;
    }

    public virtual DataTable GetDataSourceInformationSchema(ITrackedConnection connection)
    {
        try
        {
            var schema = connection.GetSchema(DbMetaDataCollectionNames.DataSourceInformation);
            if (schema.Rows.Count > 0)
            {
                return schema;
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Data source information schema unavailable; using SQL-92 defaults");
        }

        return DataSourceInformation.BuildEmptySchema(
            "Unknown Database (SQL-92 Compatible)",
            "Unknown Version",
            Regex.Escape(ParameterMarker),
            ParameterMarker,
            ParameterNameMaxLength,
            ParameterNamePattern.ToString(),
            ParameterNamePattern.ToString(),
            SupportsNamedParameters);
    }

    public virtual string GetConnectionSessionSettings(IExecutionContext context, bool readOnly)
    {
        return BuildSessionSettings(GetBaseSessionSettings(null), GetReadOnlySessionSettings(), readOnly);
    }

    public virtual void ApplyConnectionSettings(IDbConnection connection, IExecutionContext context, bool readOnly)
    {
        ApplyConnectionSettingsCore(connection, context, readOnly, null);
    }

    internal virtual void ApplyConnectionSettingsCore(
        IDbConnection connection,
        IExecutionContext context,
        bool readOnly,
        string? connectionStringOverride)
    {
        var connectionString = string.IsNullOrWhiteSpace(connectionStringOverride)
            ? InternalConnectionStringAccess.GetRawConnectionString(context)
            : connectionStringOverride;

        if (readOnly && !ConnectionStringHasReadOnlyParameter(connectionString))
        {
            connectionString = GetReadOnlyConnectionString(connectionString);
        }

        connection.ConnectionString = connectionString;
        ConfigureProviderSpecificSettings(connection, context, readOnly);
    }

    internal virtual string GetReadOnlyConnectionString(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return connectionString;
        }

        var readOnlyParam = GetReadOnlyConnectionParameter();
        if (string.IsNullOrEmpty(readOnlyParam))
        {
            return connectionString;
        }

        return BuildReadOnlyConnectionString(connectionString, readOnlyParam);
    }

    /// <summary>
    /// Default implementation checks for NotSupportedException and InvalidOperationException
    /// </summary>
    public virtual bool ShouldDisablePrepareOn(Exception ex)
    {
        return ex is NotSupportedException or InvalidOperationException;
    }

    /// <summary>
    /// The statement that makes a read-only transaction read-only at the database, sent when one
    /// begins (a failure throws); none by default.
    /// </summary>
    protected virtual string? ReadOnlyTransactionSql => null;

    public virtual void TryEnterReadOnlyTransaction(ITransactionContext transaction)
    {
        if (ReadOnlyTransactionSql is { } sql)
        {
            ExecuteReadOnlySql(transaction, sql, DatabaseType.ToString());
        }
    }

    public virtual ValueTask TryEnterReadOnlyTransactionAsync(ITransactionContext transaction,
        CancellationToken cancellationToken = default) =>
        ReadOnlyTransactionSql is { } sql
            ? ExecuteReadOnlySqlAsync(transaction, sql, DatabaseType.ToString(), cancellationToken)
            : ValueTask.CompletedTask;

    /// <summary>
    /// Returns SQL to reset the session back to read-write after a read-only transaction completes.
    /// Dialects that set session-scoped read-only state in <see cref="TryEnterReadOnlyTransaction"/>
    /// should override this to provide the corresponding reset statement.
    /// </summary>
    internal virtual string? GetReadOnlyTransactionResetSql()
    {
        return null;
    }

    /// <summary>
    /// Executes the statement that makes a transaction read-only at the database.
    /// Used by MySQL/MariaDB, Oracle, Informix, SAP HANA and flat files. A failure throws: a
    /// read-intent transaction that the database would still let write must not be handed out.
    /// </summary>
    protected void ExecuteReadOnlySql(ITransactionContext transaction, string sql, string dialectName)
    {
        try
        {
            if (transaction is TransactionContext tx)
            {
                tx.ExecuteSessionNonQuery(sql);
                return;
            }

            using var sc = transaction.CreateSqlContainer(sql);
            sc.ExecuteNonQueryAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw ReadOnlyEntryFailed(dialectName, ex);
        }
    }

    /// <summary>
    /// Async version of <see cref="ExecuteReadOnlySql"/>.
    /// </summary>
    protected async ValueTask ExecuteReadOnlySqlAsync(ITransactionContext transaction, string sql,
        string dialectName, CancellationToken cancellationToken = default)
    {
        try
        {
            if (transaction is TransactionContext tx)
            {
                await tx.ExecuteSessionNonQueryAsync(sql).ConfigureAwait(false);
                return;
            }

            await using var sc = transaction.CreateSqlContainer(sql);
            await sc.ExecuteNonQueryAsync(CommandType.Text, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw ReadOnlyEntryFailed(dialectName, ex);
        }
    }

    private TransactionException ReadOnlyEntryFailed(string dialectName, Exception ex)
    {
        Logger.LogWarning(ex, "Failed to make the {DialectName} transaction read-only", dialectName);
        return new TransactionException(
            $"Could not make the transaction read-only on {dialectName}: {ex.Message}",
            DatabaseType, ex);
    }

    public virtual bool IsReadCommittedSnapshotOn(ITrackedConnection connection)
    {
        return false;
    }

    public virtual bool IsSnapshotIsolationOn(ITrackedConnection connection)
    {
        return false;
    }

    // Default: generic message-based heuristic. Each dialect with its own real error-code/SQLSTATE
    // signal overrides this — see PostgreSqlDialect (covers Spanner/CockroachDb/YugabyteDb/
    // AuroraPostgreSql via inheritance), MySqlDialect (covers MariaDb/TiDb/AuroraMySql), Oracle,
    // DuckDb, Firebird, Db2, Snowflake, SqlServer dialects. SqliteDialect and SybaseAseDialect already
    // had their own pre-existing overrides before this method was a switch, unrelated to this list.
    public virtual bool IsUniqueViolation(DbException ex)
    {
        return MessageIndicatesUniqueViolation(ex.Message);
    }

    // Default: generic message-based heuristic. This is also what Firebird relies on (no override
    // needed — its real message, "violation of FOREIGN KEY constraint...", already matches). Each
    // dialect with its own real error-code/SQLSTATE signal overrides this — see PostgreSqlDialect
    // (covers Spanner/CockroachDb/YugabyteDb/AuroraPostgreSql via inheritance), MySqlDialect
    // (covers MariaDb/TiDb/AuroraMySql), Oracle, Sqlite, DuckDb, Db2, Snowflake, SqlServer dialects.
    public virtual bool IsForeignKeyViolation(DbException ex)
    {
        return ex.Message.Contains("foreign key", StringComparison.OrdinalIgnoreCase);
    }

    // Default: generic message-based heuristic. Each dialect with its own real error-code/SQLSTATE
    // signal overrides this — see PostgreSqlDialect (covers Spanner/CockroachDb/YugabyteDb/
    // AuroraPostgreSql via inheritance), MySqlDialect (covers MariaDb/TiDb/AuroraMySql), Oracle,
    // Sqlite, DuckDb, Firebird, Db2, Snowflake, SqlServer dialects.
    public virtual bool IsNotNullViolation(DbException ex)
    {
        return ex.Message.Contains("not-null", StringComparison.OrdinalIgnoreCase) ||
               ex.Message.Contains("not null", StringComparison.OrdinalIgnoreCase);
    }

    // Default: generic message-based heuristic. This is also what Firebird relies on (no override
    // needed — its real message, "check constraint failed", already matches). Each dialect with
    // its own real error-code/SQLSTATE signal overrides this — see PostgreSqlDialect (covers
    // Spanner/CockroachDb/YugabyteDb/AuroraPostgreSql via inheritance), MySqlDialect (covers
    // MariaDb/TiDb/AuroraMySql), Oracle, Sqlite, DuckDb, Db2, Snowflake, SqlServer dialects.
    public virtual bool IsCheckConstraintViolation(DbException ex)
    {
        return ex.Message.Contains("check constraint", StringComparison.OrdinalIgnoreCase);
    }

    // Single source of truth for "what category is this raw provider exception" — consumed by
    // both this method's own callers (metrics/AnalyzeException) AND, as of the exception-
    // classification unification, every IDbExceptionTranslator.Translate implementation for
    // Deadlock/SerializationFailure/Timeout/ReadOnlyViolation/AmbiguousResult dispatch, the same
    // way constraint-kind (Unique/FK/NotNull/Check) was already unified via IsXxxViolation
    // delegation (see CLAUDE.md "Adding a New Database" checklist item 11). Previously,
    // TryClassifyProviderException and each translator's own hardcoded SqlState/error-code
    // switch were two independently hand-maintained lists for the same raw-exception → category
    // question — the same kind of drift risk that already bit the constraint-kind system once
    // (SqliteExceptionTranslator's old bare message check disagreeing with SqliteDialect.
    // IsUniqueViolation). Constraint-kind is checked first here (via the same IsXxxViolation
    // predicates the translators already delegate to) so a dialect's TryClassifyProviderException
    // override no longer needs its own redundant SqlState-range check for "is this some kind of
    // constraint violation" — see each dialect's override, simplified accordingly.
    public virtual DbErrorCategory ClassifyException(Exception exception)
    {
        if (exception is OperationCanceledException)
        {
            return DbErrorCategory.None;
        }

        if (exception is DbException dbEx)
        {
            if (IsUniqueViolation(dbEx) || IsForeignKeyViolation(dbEx) || IsNotNullViolation(dbEx) ||
                IsCheckConstraintViolation(dbEx))
            {
                return DbErrorCategory.ConstraintViolation;
            }

            if (TryClassifyProviderException(dbEx, out var providerCategory))
            {
                return providerCategory;
            }
        }

        // DbExceptionTranslationSupport.LooksLikeTimeout walks the InnerException chain and checks
        // the exception's real type (not just its own message) — strictly more capable than a bare
        // message.Contains("timeout") here, and it's what every translator already uses, so this
        // fallback now agrees with them instead of independently under-detecting timeouts.
        if (pengdows.crud.exceptions.translators.DbExceptionTranslationSupport.LooksLikeTimeout(exception))
        {
            return DbErrorCategory.Timeout;
        }

        // The message heuristics below guess from free text, which also holds identifiers and
        // values ("column serialized_at"). An error the provider identified with its own SQLSTATE
        // or error number is not re-guessed from its text: it is Unknown unless the checks above
        // recognized it (REV-045).
        if (IsProviderIdentified(exception))
        {
            return DbErrorCategory.Unknown;
        }

        var message = exception.Message;

        if (message.Contains("deadlock", StringComparison.OrdinalIgnoreCase))
        {
            return DbErrorCategory.Deadlock;
        }

        if (message.Contains("serializ", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("serialize", StringComparison.OrdinalIgnoreCase))
        {
            return DbErrorCategory.SerializationFailure;
        }

        if (message.Contains("constraint", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("unique ", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("foreign key", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("not-null", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("violates", StringComparison.OrdinalIgnoreCase))
        {
            return DbErrorCategory.ConstraintViolation;
        }

        return DbErrorCategory.Unknown;
    }

    public virtual DbExceptionInfo AnalyzeException(Exception exception)
    {
        if (exception is OperationCanceledException)
        {
            return new DbExceptionInfo(
                DbErrorCategory.None,
                DbConstraintKind.None,
                false,
                false,
                null,
                null);
        }

        var category = ClassifyException(exception);
        var constraintKind = DbConstraintKind.None;
        int? providerErrorCode = null;
        string? sqlState = null;

        if (exception is DbException dbEx)
        {
            providerErrorCode = TryGetProviderErrorCode(dbEx);
            sqlState = TryGetProviderSqlState(dbEx);

            if (category == DbErrorCategory.ConstraintViolation)
            {
                if (IsUniqueViolation(dbEx))
                {
                    constraintKind = DbConstraintKind.Unique;
                }
                else if (IsForeignKeyViolation(dbEx))
                {
                    constraintKind = DbConstraintKind.ForeignKey;
                }
                else if (IsNotNullViolation(dbEx))
                {
                    constraintKind = DbConstraintKind.NotNull;
                }
                else if (IsCheckConstraintViolation(dbEx))
                {
                    constraintKind = DbConstraintKind.Check;
                }
                else
                {
                    constraintKind = DbConstraintKind.Unknown;
                }
            }
        }

        var isTransient = category is DbErrorCategory.Deadlock or
            DbErrorCategory.SerializationFailure or
            DbErrorCategory.Timeout;
        var isRetryable = isTransient;

        return new DbExceptionInfo(
            category,
            constraintKind,
            isTransient,
            isRetryable,
            providerErrorCode,
            sqlState);
    }

    /// <summary>
    /// Detects database product information from the connection
    /// </summary>
    public Task<IDatabaseProductInfo> DetectDatabaseInfoAsync(ITrackedConnection connection)
        => DetectDatabaseInfoCoreAsync(connection, true);

    /// <summary>
    /// The one detection path (REV-044): <paramref name="useAsync"/> false issues only synchronous
    /// commands, so <see cref="DetectDatabaseInfo"/> gets an already-completed task instead of
    /// blocking on async I/O.
    /// </summary>
    internal virtual async Task<IDatabaseProductInfo> DetectDatabaseInfoCoreAsync(ITrackedConnection connection,
        bool useAsync)
    {
        if (_productInfo != null)
        {
            return _productInfo;
        }

        try
        {
            var versionString = await GetDatabaseVersionCoreAsync(connection, useAsync).ConfigureAwait(false);
            var productName = await GetProductNameCoreAsync(connection, useAsync).ConfigureAwait(false)
                              ?? ExtractProductNameFromVersion(versionString);
            var parsedVersion = ParseVersion(versionString);

            // Enrich version string with schema DataSourceProductVersion for more accurate inference.
            // Real drivers report meaningful version strings; fakeDb returns literal "version()" which
            // lacks product markers. The schema DataSourceProductVersion (e.g. "11.7.2-MariaDB-ubu2404")
            // provides a reliable fallback.
            string? schemaProductVersion = null;
            try
            {
                var schema = connection.GetSchema(DbMetaDataCollectionNames.DataSourceInformation);
                if (schema.Rows.Count > 0)
                {
                    schemaProductVersion = schema.Rows[0].Field<string>("DataSourceProductVersion");
                }
            }
            catch
            {
                // Schema may not be available for all connections; fall back to runtime version string.
            }

            var versionForInference = !string.IsNullOrEmpty(schemaProductVersion) &&
                                      !versionString.Contains(schemaProductVersion,
                                          StringComparison.OrdinalIgnoreCase)
                ? $"{versionString} {schemaProductVersion}"
                : versionString;

            // PreDeterminedDatabaseType short-circuits this whole inference/redetection dance:
            // SqlDialectFactory sets it immediately after it already ran a full, live detection
            // pass to pick THIS dialect subclass in the first place (e.g. it found "Spanner" and
            // built a SpannerDialect) — that answer is authoritative, so trust it outright rather
            // than asking the same question again. Re-asking is not just redundant: confirmed
            // live, for a real Spanner connection, an unconditional re-inference here (via
            // InferDatabaseTypeFromInfo's version-string text matching) silently overwrote
            // ProductInfo.DatabaseType (and thus IExecutionContext.Product) back to PostgreSql —
            // Spanner's PGAdapter reports its version as literally "PostgreSQL 15.x" with no
            // distinguishing marker, so InferDatabaseTypeFromInfo's "postgres" text match fires
            // and returns PostgreSql directly, which is DIFFERENT from DatabaseType (Spanner for
            // a SpannerDialect instance) — so the `databaseType == DatabaseType` fallback below
            // (designed to catch "no specific marker found, ask the live-probe-based detection
            // service instead") never triggers, even though the dialect instance itself
            // (SpannerDialect, still used for all actual SQL generation) remained correct — a
            // "two independent systems can disagree" bug, the same class CLAUDE.md documents for
            // exception classification, but for product detection instead.
            //
            // When there is no pre-determined hint (this dialect was constructed directly, e.g.
            // via SqlDialectFactory.CreateDialectForType with only a coarse guess, or in a unit
            // test that calls this method standalone), fall back to the original behavior: infer
            // from version/name text, and if that can't tell a flavor apart from the dialect's
            // own assumed base type, ask the detection service to look deeper.
            SupportedDatabase databaseType;
            if (PreDeterminedDatabaseType is { } known)
            {
                databaseType = known;
            }
            else
            {
                databaseType = InferDatabaseTypeFromInfo(productName, versionForInference);
                if (databaseType == DatabaseType)
                {
                    databaseType = useAsync
                        ? await DatabaseDetectionService.DetectProductAsync(connection, Factory, CancellationToken.None)
                            .ConfigureAwait(false)
                        : DatabaseDetectionService.DetectProduct(connection, Factory);
                }
            }

            var standardCompliance = DetermineStandardCompliance(parsedVersion);

            _productInfo = new DatabaseProductInfo
            {
                ProductName = productName,
                ProductVersion = versionString,
                ParsedVersion = parsedVersion,
                DatabaseType = databaseType,
                StandardCompliance = standardCompliance
            };

            Logger.LogInformation("Detected database: {ProductName} {Version} (SQL Standard: {Standard})", productName,
                versionString, standardCompliance);
            return _productInfo;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to detect database information");

            _productInfo = new DatabaseProductInfo
            {
                ProductName = "Unknown",
                // Surface meaningful context for tests/diagnostics when version retrieval fails
                ProductVersion = $"Error retrieving version: {ex.Message}",
                DatabaseType = DatabaseType,
                StandardCompliance = SqlStandardLevel.Sql92
            };
            return _productInfo;
        }
    }

    #region Centralized Utility Methods for Derived Dialects

    /// <summary>
    /// Gets the base session settings for this dialect. Override to provide database-specific settings.
    /// </summary>
    /// <returns>Base session settings SQL string</returns>
    public virtual string GetBaseSessionSettings()
    {
        return string.Empty;
    }

    // Overload that passes the application name to dialects that can embed it in session SQL
    // (e.g. Oracle via DBMS_APPLICATION_INFO). Default implementation ignores applicationName
    // and delegates to the parameterless override so all existing dialect overrides still work.
    public virtual string GetBaseSessionSettings(string? applicationName)
    {
        return GetBaseSessionSettings();
    }

    /// <summary>
    /// Gets the read-only specific session settings. Override to provide database-specific read-only settings.
    /// </summary>
    /// <returns>Read-only session settings SQL string</returns>
    public virtual string GetReadOnlySessionSettings()
    {
        return string.Empty;
    }

    /// <summary>
    /// Gets the connection string parameter for read-only mode. Override to provide database-specific parameter.
    /// </summary>
    /// <returns>Connection string parameter for read-only mode, or null if not supported</returns>
    public virtual string? GetReadOnlyConnectionParameter()
    {
        return null;
    }

    /// <summary>
    /// Builds session settings by combining base and read-only settings
    /// </summary>
    /// <param name="baseSettings">Base session settings</param>
    /// <param name="readOnlySettings">Read-only specific settings</param>
    /// <param name="readOnly">Whether read-only mode is enabled</param>
    /// <returns>Combined session settings</returns>
    protected virtual string BuildSessionSettings(string baseSettings, string? readOnlySettings, bool readOnly)
    {
        if (readOnly && !string.IsNullOrEmpty(readOnlySettings))
        {
            return string.IsNullOrEmpty(baseSettings)
                ? readOnlySettings
                : $"{baseSettings}\n{readOnlySettings}";
        }

        return baseSettings;
    }

    /// <summary>
    /// Builds a read-only connection string by appending the read-only parameter
    /// </summary>
    /// <param name="connectionString">Base connection string</param>
    /// <param name="readOnlyParameter">Read-only parameter to append</param>
    /// <returns>Modified connection string</returns>
    protected virtual string BuildReadOnlyConnectionString(string connectionString, string readOnlyParameter)
    {
        return $"{connectionString};{readOnlyParameter}";
    }

    private bool ConnectionStringHasReadOnlyParameter(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        var readOnlyParam = GetReadOnlyConnectionParameter();
        if (string.IsNullOrWhiteSpace(readOnlyParam))
        {
            return false;
        }

        return connectionString.IndexOf(readOnlyParam, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// Checks if the connection string represents a memory database
    /// </summary>
    /// <param name="connectionString">Connection string to check</param>
    /// <returns>True if this is a memory database</returns>
    protected virtual bool IsMemoryDatabase(string connectionString)
    {
        return connectionString.Contains(":memory:", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Checks if the database version is at least the specified version
    /// </summary>
    /// <param name="major">Required major version</param>
    /// <param name="minor">Required minor version (default: 0)</param>
    /// <param name="build">Required build/patch version (default: 0)</param>
    /// <returns>True if version meets requirements</returns>
    protected virtual bool IsVersionAtLeast(int major, int minor = 0, int build = 0)
    {
        if (!IsInitialized || ProductInfo.ParsedVersion == null)
        {
            return false;
        }

        var v = ProductInfo.ParsedVersion;
        var vMinor = v.Minor < 0 ? 0 : v.Minor;
        var vBuild = v.Build < 0 ? 0 : v.Build;

        return v.Major > major ||
               (v.Major == major && vMinor > minor) ||
               (v.Major == major && vMinor == minor && vBuild >= build);
    }

    /// <summary>
    /// Gets a mapping of major versions to SQL standard levels. Override in derived classes.
    /// </summary>
    /// <returns>Dictionary mapping major version numbers to standard compliance levels</returns>
    public virtual Dictionary<int, SqlStandardLevel> GetMajorVersionToStandardMapping()
    {
        return new Dictionary<int, SqlStandardLevel>();
    }

    /// <summary>
    /// Gets the default SQL standard level when version information is unavailable
    /// </summary>
    /// <returns>Default SQL standard level</returns>
    public virtual SqlStandardLevel GetDefaultStandardLevel()
    {
        return SqlStandardLevel.Sql92;
    }

    /// <summary>
    /// Hook for database-specific connection configuration. Override to provide custom logic.
    /// </summary>
    /// <param name="connection">Database connection to configure</param>
    /// <param name="context">Database context</param>
    /// <param name="readOnly">Whether this is a read-only connection</param>
    public virtual void ConfigureProviderSpecificSettings(IDbConnection connection, IExecutionContext context,
        bool readOnly)
    {
        // Default implementation does nothing - override in derived classes
    }

    /// <summary>
    /// Prepares a connection string with provider-specific settings that must be present
    /// before the DataSource is created (e.g. auto-prepare, multiplexing, startup options).
    /// Override in dialect subclasses; base is a no-op.
    /// </summary>
    /// <param name="connectionString">The connection string to prepare.</param>
    /// <param name="readOnly">
    /// When <see langword="true"/>, the DataSource will be used exclusively for read-only
    /// operations; dialects that support startup-parameter baking should embed the
    /// read-only variant of their session settings.
    /// </param>
    internal virtual string PrepareConnectionStringForDataSource(string connectionString, bool readOnly = false)
    {
        return connectionString;
    }

    /// <summary>
    /// Returns <see langword="true"/> when the dialect has successfully baked session
    /// settings into the connection string as startup parameters (e.g. PostgreSQL
    /// <c>Options=-c param=value</c>).  When <see langword="true"/>, the per-checkout
    /// <c>ExecuteSessionSettings</c> round-trip can be skipped for the corresponding
    /// DataSource because the pool-return reset restores the parameters to those
    /// startup values.
    /// </summary>
    internal virtual bool SessionSettingsBakedIntoDataSource => false;

    // Async convenience for tests; default is no-op
    public virtual Task ConfigureProviderSpecificSettingsAsync(IDbConnection connection)
    {
        return Task.CompletedTask;
    }

    #endregion

    /// <summary>
    /// Determines SQL standard compliance based on database version.
    /// Default implementation uses version mapping from GetMajorVersionToStandardMapping().
    /// Override for complex version logic.
    /// </summary>
    public virtual SqlStandardLevel DetermineStandardCompliance(Version? version)
    {
        if (version == null)
        {
            return GetDefaultStandardLevel();
        }

        var mapping = GetMajorVersionToStandardMapping();
        if (mapping.Count == 0)
        {
            return GetDefaultStandardLevel();
        }

        // Find the highest version that the current version meets or exceeds
        var applicableVersions = mapping
            .Where(kvp => version.Major >= kvp.Key)
            .OrderByDescending(kvp => kvp.Key)
            .ToList();

        if (applicableVersions.Count == 0)
        {
            return GetDefaultStandardLevel();
        }

        return applicableVersions[0].Value;
    }

    public virtual IDatabaseProductInfo DetectDatabaseInfo(ITrackedConnection connection)
    {
        // Completes synchronously: useAsync false issues only synchronous commands (REV-044).
        return DetectDatabaseInfoCoreAsync(connection, false).GetAwaiter().GetResult();
    }

    public Task<string> GetDatabaseVersionAsync(ITrackedConnection connection)
        => GetDatabaseVersionCoreAsync(connection, true);

    internal virtual async Task<string> GetDatabaseVersionCoreAsync(ITrackedConnection connection, bool useAsync)
    {
        // Minimal, test-friendly behavior:
        // - Try dialect-provided query if any; otherwise, try SELECT version()
        // - If it throws, let the exception propagate so higher levels can decide how to handle
        // - If it returns null/empty, return empty
        var preferred = GetVersionQuery();
        var query = !string.IsNullOrWhiteSpace(preferred) ? preferred : "SELECT version()";

        var result = await ExecuteScalarQueryAsync(connection, query, static value => value?.ToString() ?? string.Empty,
                useAsync)
            .ConfigureAwait(false);

        return result ?? string.Empty;
    }

    /// <summary>
    /// How many connections this server is configured to let an ordinary client hold, or null when
    /// that is unknown: the dialect has no probe, the server reports no limit, or the query failed
    /// (for example for lack of privileges). Never throws — startup must not depend on the answer.
    /// </summary>
    internal async Task<int?> ProbeServerConnectionLimitAsync(ITrackedConnection connection, bool useAsync)
    {
        try
        {
            return await ProbeServerConnectionLimitCoreAsync(connection, useAsync).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogDebug(ex, "Could not read the server's connection limit; treating it as unknown.");
            return null;
        }
    }

    /// <summary>Parses a server-reported connection count; null when it is not a number.</summary>
    protected static int? ParseConnectionCount(object? value) =>
        int.TryParse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture), out var n) ? n : null;

    /// <summary>
    /// The TCP port a server of this kind listens on when a connection string names none; null when the
    /// dialect has no fixed default. Lets "Host=db1" and "Host=db1;Port=5432" be recognised as one server.
    /// </summary>
    internal virtual int? DefaultServerPort => null;

    /// <summary>Dialects with a readable server connection limit override this; the default is "unknown".</summary>
    internal virtual Task<int?> ProbeServerConnectionLimitCoreAsync(ITrackedConnection connection, bool useAsync)
        => Task.FromResult<int?>(null);

    public Task<string?> GetProductNameAsync(ITrackedConnection connection)
        => GetProductNameCoreAsync(connection, true);

    internal virtual Task<string?> GetProductNameCoreAsync(ITrackedConnection connection, bool useAsync)
    {
        try
        {
            var schema = connection.GetSchema(DbMetaDataCollectionNames.DataSourceInformation);
            if (schema.Rows.Count > 0)
            {
                var productName = schema.Rows[0].Field<string>("DataSourceProductName");
                if (!string.IsNullOrEmpty(productName))
                {
                    if (DatabaseType == SupportedDatabase.Unknown)
                    {
                        Logger.LogWarning(
                            "Using SQL-92 fallback dialect for detected database: {ProductName}",
                            productName);
                    }

                    return Task.FromResult<string?>(productName);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Could not get product name from schema metadata");
        }

        if (DatabaseType == SupportedDatabase.Unknown)
        {
            Logger.LogWarning(
                "Using SQL-92 fallback dialect for unknown database product");
        }

        return Task.FromResult<string?>(null);
    }

    public virtual string ExtractProductNameFromVersion(string versionString)
    {
        var lower = versionString?.ToLowerInvariant() ?? string.Empty;

        if (lower.Contains("microsoft sql server"))
        {
            return "Microsoft SQL Server";
        }

        if (lower.Contains("mysql"))
        {
            return "MySQL";
        }

        if (lower.Contains("mariadb"))
        {
            return "MariaDB";
        }

        if (lower.Contains("postgresql"))
        {
            return "PostgreSQL";
        }

        if (lower.Contains("cockroach"))
        {
            return "CockroachDB";
        }

        if (lower.Contains("oracle"))
        {
            return "Oracle Database";
        }

        if (lower.Contains("sqlite"))
        {
            return "SQLite";
        }

        if (lower.Contains("firebird"))
        {
            return "Firebird";
        }

        return "Unknown Database (SQL-92 Compatible)";
    }

    protected virtual SupportedDatabase InferDatabaseTypeFromInfo(string productName, string versionString)
    {
        var combined = $"{productName} {versionString}".ToLowerInvariant();

        if (combined.Contains("sql server"))
        {
            return SupportedDatabase.SqlServer;
        }

        if (combined.Contains("mariadb"))
        {
            return SupportedDatabase.MariaDb;
        }

        if (combined.Contains("tidb"))
        {
            return SupportedDatabase.TiDb;
        }

        if (combined.Contains("aurora") && combined.Contains("mysql"))
        {
            return SupportedDatabase.AuroraMySql;
        }

        if (combined.Contains("mysql"))
        {
            return SupportedDatabase.MySql;
        }

        if (combined.Contains("cockroach"))
        {
            return SupportedDatabase.CockroachDb;
        }

        if (combined.Contains("aurora") && (combined.Contains("npgsql") || combined.Contains("postgres")))
        {
            return SupportedDatabase.AuroraPostgreSql;
        }

        if (combined.Contains("npgsql") || combined.Contains("postgres"))
        {
            return SupportedDatabase.PostgreSql;
        }

        if (combined.Contains("oracle"))
        {
            return SupportedDatabase.Oracle;
        }

        if (combined.Contains("sqlite"))
        {
            return SupportedDatabase.Sqlite;
        }

        if (combined.Contains("firebird"))
        {
            return SupportedDatabase.Firebird;
        }

        if (combined.Contains("duckdb") || combined.Contains("duck db"))
        {
            return SupportedDatabase.DuckDB;
        }

        return DatabaseType;
    }

    public virtual Version? ParseVersion(string versionString) => ParseLastDottedVersion(versionString);

    // The last dotted number in the banner: right for banners that end with the server version,
    // wrong for packaged builds that append an OS or package version (dialects override).
    protected Version? ParseLastDottedVersion(string versionString)
    {
        if (string.IsNullOrWhiteSpace(versionString))
        {
            return null;
        }

        var matches = Regex.Matches(versionString, @"\d+(?:\.\d+)+");
        if (matches.Count > 0)
        {
            var candidate = matches[^1].Value;

            // System.Version supports at most 4 dot-separated components and Version.TryParse
            // rejects anything longer outright. Some products report more (Oracle's 5-part
            // scheme, e.g. "23.26.2.0.0") — truncate to the first 4 rather than failing and
            // falling through to the fragile single-number fallback below.
            var parts = candidate.Split('.');
            if (parts.Length > 4)
            {
                candidate = string.Join('.', parts, 0, 4);
            }

            if (Version.TryParse(candidate, out var detailed))
            {
                return detailed;
            }
        }

        var fallback = Regex.Match(versionString, @"\d+");
        if (fallback.Success && Version.TryParse(fallback.Value, out var simple))
        {
            return simple;
        }

        if (!string.IsNullOrWhiteSpace(versionString))
        {
            Logger.LogWarning(
                "Unable to parse database version '{Version}' for {DatabaseType}; falling back to default SQL compliance.",
                versionString, DatabaseType);
        }

        return null;
    }

    /// <summary>
    /// Fast validation that parameter names start with a letter and contain only
    /// alphanumeric characters and underscores. This aligns with <see cref="ParameterNamePattern"/>.
    /// No parameter markers (@, :, ?, $) are allowed.
    /// </summary>
    private static bool IsValidParameterName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        // First character must be [a-zA-Z] — matches ParameterNamePattern: ^[a-zA-Z][a-zA-Z0-9_]*$
        var first = name[0];
        if (!((first >= 'a' && first <= 'z') || (first >= 'A' && first <= 'Z')))
        {
            return false;
        }

        // Remaining characters: alphanumeric or underscore
        for (var i = 1; i < name.Length; i++)
        {
            var c = name[i];
            if (!((c >= 'a' && c <= 'z') ||
                  (c >= 'A' && c <= 'Z') ||
                  (c >= '0' && c <= '9') ||
                  c == '_'))
            {
                return false;
            }
        }

        return true;
    }

    public virtual int? GetMajorVersion(string versionString)
    {
        return ParseVersion(versionString)?.Major;
    }

    public string GenerateParameterName()
    {
        // No modulo — uint wraps at 2^32 which is effectively collision-free in practice.
        var index = Interlocked.Increment(ref _parameterNamePoolIndex);
        return string.Concat("p", index.ToString(CultureInfo.InvariantCulture));
    }

    public string GenerateRandomName(int length, int parameterNameMaxLength)
    {
        // Slow path: Generate on demand for non-standard lengths
        var len = Math.Min(Math.Max(length, 2), parameterNameMaxLength);
        Span<char> buffer = stackalloc char[len];
        const int firstCharMax = 52; // a-zA-Z
        var anyOtherMax = ValidNameChars.Length;

        buffer[0] = ValidNameChars[Random.Shared.Next(firstCharMax)];
        for (var i = 1; i < len; i++)
        {
            buffer[i] = ValidNameChars[Random.Shared.Next(anyOtherMax)];
        }

        return new string(buffer);
    }

    /// <summary>
    /// SQL whose effect is stored in the database itself rather than the session (e.g. SQLite's
    /// <c>PRAGMA journal_mode = WAL</c>), run once per context on its initialization connection and
    /// never on a read-only context. <c>null</c> when there is none.
    /// </summary>
    internal virtual string? GetDatabaseInitializationSql() => null;

    /// <summary>
    /// Maintenance run once per context right after the database initialization SQL, as its own best-effort command with
    /// a short timeout (it may need a lock; a locked database must not stall or fail startup). <c>null</c> when there is
    /// none. Never run on a read-only context.
    /// </summary>
    internal virtual string? GetDatabaseMaintenanceSql() => null;

    /// <summary>
    /// Called once on the initialization connection after the database initialization SQL ran, so a dialect can read
    /// what that SQL actually did (SQLite: whether the database went into WAL, which decides whether
    /// <c>synchronous = NORMAL</c> is safe). Returns <c>true</c> when the session settings this dialect builds changed
    /// and must be computed again.
    /// </summary>
    internal virtual bool ObserveDatabaseInitialization(ITrackedConnection connection) => false;

    /// <summary>
    /// The DbType a parameter must take after <see cref="ISqlContainer.SetParameterValue"/> gave it
    /// <paramref name="newValue"/>, prepared as <paramref name="preparedValue"/>; <c>null</c> keeps
    /// the parameter's DbType. For a dialect whose prepared value's representation depends on the
    /// value itself (SQLite's decimal: REAL or exact text).
    /// </summary>
    internal virtual DbType? DbTypeForReassignedValue(object? newValue, object? preparedValue) => null;

    /// <summary>
    /// Called with a command whose parameters are all set, just before <see cref="ValidateCommandParameters"/>.
    /// A dialect adjusts a parameter its provider would send wrongly given its final value (a NULL may arrive at
    /// creation, through SetParameterValue on a reused statement, or on a clone, and this sees every one).
    /// </summary>
    internal virtual void PrepareCommandParameters(DbCommand command)
    {
    }

    /// <summary>
    /// Called with a command whose parameters are all set, just before it is executed. A dialect throws
    /// here for a value its database would silently store as a different one (a date below the column
    /// type's range, a time of day past 24h) so it fails loudly instead (TYPE-008). Runs at execution,
    /// not at parameter creation, because a template's placeholder parameters sit at a type's default.
    /// </summary>
    internal virtual void ValidateCommandParameters(DbCommand command)
    {
    }

    public virtual object? PrepareParameterValue(object? value, DbType dbType)
    {
        if (value is Guid guid)
        {
            return dbType switch
            {
                DbType.String or DbType.AnsiString or DbType.StringFixedLength or DbType.AnsiStringFixedLength
                    => string.Create(36, guid, static (span, g) => g.TryFormat(span, out _, "D")),
                DbType.Binary => SerializeGuidAsBinary(guid),
                _ => value
            };
        }

        return value;
    }

    /// <summary>
    /// Maps a <see cref="DbType"/> to the effective type this dialect's provider accepts.
    /// Override in dialects whose drivers reject certain <see cref="DbType"/> values natively
    /// (e.g., Oracle ODP.NET throws on <see cref="DbType.Boolean"/>).
    /// </summary>
    protected virtual DbType RemapDbType(DbType type) => type;

    /// <summary>
    /// Applies the dialect's <see cref="GuidFormat"/> to an already-created <see cref="DbParameter"/>.
    /// Called from <see cref="CreateDbParameter{T}"/> for non-handled Guid parameters whose
    /// <see cref="GuidFormat"/> is not <see cref="GuidStorageFormat.PassThrough"/>.
    /// </summary>
    private void ApplyGuidFormat(DbParameter param, Guid guid)
    {
        switch (GuidFormat)
        {
            case GuidStorageFormat.String:
                param.DbType = DbType.String;
                param.Size = 36;
                // Use string.Create to avoid heap allocation for the formatted string.
                param.Value = string.Create(36, guid, static (span, g) => g.TryFormat(span, out _, "D"));
                break;
            case GuidStorageFormat.Binary:
                param.DbType = DbType.Binary;
                param.Value = SerializeGuidAsBinary(guid);
                break;
                // PassThrough: DbType.Guid + raw Guid value are already set — nothing to do.
        }
    }

    /// <summary>
    /// Gets the database-specific query for retrieving the last inserted identity value.
    /// This is a fallback method - prefer using RETURNING/OUTPUT clauses when supported.
    /// </summary>
    /// <returns>SQL query to get the last inserted identity value</returns>
    public virtual string GetLastInsertedIdQuery()
    {
        throw new NotSupportedException($"GetLastInsertedIdQuery not implemented for {DatabaseType}. " +
                                        $"Prefer using RETURNING/OUTPUT clauses, or implement parameter-based row lookup.");
    }

    /// <summary>
    /// Gets the SQL statement suffix to append to an INSERT for compound execution.
    /// Used by the <see cref="GeneratedKeyPlan.CompoundStatement"/> path to retrieve
    /// the generated key in the same round-trip as the INSERT, on the same connection.
    /// Example (MySQL): "; SELECT LAST_INSERT_ID()"
    /// Example (SQLite): "; SELECT last_insert_rowid()"
    /// Note: MySql.Data needs "Allow Multiple Statements=true" (MySqlDialect injects it);
    /// SQLite supports it without any extra option.
    /// </summary>
    public virtual string GetCompoundInsertIdSuffix()
    {
        throw new NotSupportedException(
            $"{DatabaseType} does not support compound INSERT+SELECT statements. " +
            $"Override GetCompoundInsertIdSuffix() or use a different GeneratedKeyPlan.");
    }

    /// <summary>
    /// Reads the generated key from the command via provider-specific reflection.
    /// Base returns null; override in dialects where the provider exposes a LastInsertedId property.
    /// </summary>
    [System.Obsolete("Takes a raw DbCommand, and DbCommand.Connection exposes a connection, so this member leaves the public surface in 3.0 (it becomes internal). It is only used by the library for generated keys.")]
    public virtual object? GetLastInsertedIdFromCommand(System.Data.Common.DbCommand? command)
    {
        return null;
    }

    /// <summary>
    /// Gets the SQL query to retrieve the next value from a sequence.
    /// Default implementation is for Oracle; override for other sequence-supporting databases.
    /// </summary>
    /// <param name="sequenceName">The name of the sequence.</param>
    /// <returns>The SQL query text.</returns>
    public virtual string GetSequenceNextValQuery(string sequenceName)
    {
        return $"SELECT {WrapObjectName(sequenceName)}.NEXTVAL FROM DUAL";
    }

    /// <summary>
    /// Indicates whether INSERT statements support RETURNING or OUTPUT clauses for retrieving generated values.
    /// This is the preferred method for getting inserted IDs as it's atomic and race-condition free.
    /// </summary>
    public virtual bool SupportsInsertReturning => false;

    /// <summary>
    /// Gets the SQL syntax for RETURNING/OUTPUT clause to retrieve the inserted ID.
    /// Only valid when SupportsInsertReturning is true.
    /// </summary>
    /// <param name="idColumnName">The name of the identity/auto-increment column</param>
    /// <returns>The RETURNING/OUTPUT clause SQL</returns>
    public virtual string GetInsertReturningClause(string idColumnName)
    {
        if (!SupportsInsertReturning)
        {
            throw new NotSupportedException($"{DatabaseType} does not support INSERT RETURNING/OUTPUT clauses.");
        }

        return $"RETURNING {WrapObjectName(idColumnName)}";
    }

    /// <summary>
    /// Gets the preferred strategy for retrieving generated primary key values after INSERT.
    /// This determines the hierarchy: inline RETURNING > session functions > correlation tokens > natural key lookup.
    /// </summary>
    public virtual GeneratedKeyPlan GetGeneratedKeyPlan()
    {
        // Oracle special case: sequence prefetch is preferred even though it supports RETURNING.
        // Not reached by OracleDialect itself, which overrides this method to return Returning.
        if (DatabaseType == SupportedDatabase.Oracle)
        {
            return GeneratedKeyPlan.PrefetchSequence;
        }

        // First preference: inline RETURNING/OUTPUT clauses (atomic, single round-trip)
        if (SupportsInsertReturning)
        {
            return DatabaseType switch
            {
                SupportedDatabase.SqlServer => GeneratedKeyPlan.OutputInserted,
                SupportedDatabase.Firebird => GeneratedKeyPlan.Returning,
                _ => GeneratedKeyPlan.Returning
            };
        }

        // Second preference: session-scoped functions (safe on same connection)
        if (HasSessionScopedLastIdFunction())
        {
            return GeneratedKeyPlan.SessionScopedFunction;
        }

        // Universal fallback: correlation token (works everywhere, requires two round-trips)
        return GeneratedKeyPlan.CorrelationToken;
    }

    /// <summary>
    /// Determines if this database has a safe session-scoped last insert ID function.
    /// </summary>
    public virtual bool HasSessionScopedLastIdFunction()
    {
        return TypeMappingProvider switch
        {
            SupportedDatabase.MySql => true, // LAST_INSERT_ID() is per-connection safe
            SupportedDatabase.MariaDb => true, // LAST_INSERT_ID() is per-connection safe
            SupportedDatabase.Sqlite => true, // last_insert_rowid() is per-connection safe
            SupportedDatabase.SqlServer => true, // SCOPE_IDENTITY() is per-batch/scope safe
            SupportedDatabase.SybaseASE => true, // @@IDENTITY is per-connection safe (verified live)
            SupportedDatabase.PostgreSql => false, // lastval() can point at wrong sequence
            SupportedDatabase.DuckDB => false, // prefer RETURNING over lastval()
            _ => false
        };
    }

    /// <summary>
    /// Generates a correlation token query to retrieve the ID of an inserted row.
    /// This is the safest universal fallback that works on any database.
    /// </summary>
    /// <param name="tableName">The name of the table</param>
    /// <param name="idColumnName">The name of the identity/ID column</param>
    /// <param name="correlationTokenColumn">The name of the correlation token column</param>
    /// <param name="tokenParameterName">The parameter name for the token value</param>
    /// <returns>SQL query to find the inserted row by correlation token</returns>
    public virtual string GetCorrelationTokenLookupQuery(string tableName, string idColumnName,
        string correlationTokenColumn, string tokenParameterName)
    {
        return $"SELECT {WrapObjectName(idColumnName)} FROM {WrapObjectName(tableName)} " +
               $"WHERE {WrapObjectName(correlationTokenColumn)} = {tokenParameterName}";
    }

    /// <inheritdoc/>
    public virtual bool SupportsOffsetFetch => true;

    /// <inheritdoc/>
    public virtual bool SupportsLimitOffset => true;

    /// <inheritdoc/>
    public virtual bool SupportsPaging => SupportsOffsetFetch || SupportsLimitOffset;

    /// <inheritdoc/>
    public virtual bool PreservesTrailingWhitespace => true;

    /// <inheritdoc/>
    /// <summary>Every dialect's paging accepts a non-negative offset and a positive limit.</summary>
    protected static void ValidatePagingArguments(int offset, int limit)
    {
        if (offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "Must be >= 0.");
        }

        if (limit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Must be > 0.");
        }
    }

    public virtual void AppendPaging(ISqlQueryBuilder query, int offset, int limit)
    {
        ValidatePagingArguments(offset, limit);

        if (SupportsOffsetFetch)
        {
            query.Append(" OFFSET ").Append(offset)
                 .Append(" ROWS FETCH NEXT ").Append(limit).Append(" ROWS ONLY");
        }
        else
        {
            query.Append(" LIMIT ").Append(limit);
            if (offset > 0)
            {
                query.Append(" OFFSET ").Append(offset);
            }
        }
    }

    /// <summary>
    /// Generates a natural key lookup query (last resort, requires unique constraints).
    /// Only safe when the lookup columns have a unique constraint and no data transformation occurs.
    /// </summary>
    /// <param name="tableName">The name of the table</param>
    /// <param name="idColumnName">The name of the identity/ID column</param>
    /// <param name="columnNames">List of non-identity column names (must have unique constraint)</param>
    /// <param name="parameterNames">List of parameter names corresponding to the columns</param>
    /// <returns>SQL query to find the inserted row by natural key</returns>
    /// <exception cref="InvalidOperationException">Thrown when natural key lookup is unsafe</exception>
    public virtual string GetNaturalKeyLookupQuery(string tableName, string idColumnName,
        IReadOnlyList<string> columnNames, IReadOnlyList<string> parameterNames)
    {
        if (columnNames.Count != parameterNames.Count)
        {
            throw new ArgumentException("Column names and parameter names must have the same count");
        }

        if (columnNames.Count == 0)
        {
            throw new InvalidOperationException(
                "Natural key lookup requires at least one column. Consider using correlation token fallback instead.");
        }

        // This is a dangerous operation - require explicit acknowledgment
        Logger.LogWarning(
            "Using natural key lookup for table {TableName} with columns [{Columns}]. " +
            "This is only safe if these columns have a unique constraint and no data transformation occurs during INSERT. " +
            "Consider using correlation token fallback for better safety.",
            tableName, string.Join(", ", columnNames));

        var whereConditions = columnNames
            .Zip(parameterNames, (col, param) => $"{WrapObjectName(col)} = {param}")
            .ToList();

        var selectClause = DatabaseType switch
        {
            // Access: CONFIRMED live (see AccessDialect.cs's file-level AI SUMMARY) — SELECT TOP
            // n, mirroring SqlServer/Sybase, not the generic LIMIT-based fallback below.
            SupportedDatabase.SqlServer or SupportedDatabase.SybaseASE or SupportedDatabase.Access =>
                $"SELECT TOP 1 {WrapObjectName(idColumnName)}",
            _ => $"SELECT {WrapObjectName(idColumnName)}"
        };

        var query = $"{selectClause} FROM {WrapObjectName(tableName)} WHERE " +
                    string.Join(" AND ", whereConditions);

        // For databases that support ORDER BY with identity columns, get the most recent
        if (SupportsIdentityColumns && DatabaseType != SupportedDatabase.Oracle)
        {
            query += $" ORDER BY {WrapObjectName(idColumnName)} DESC";
        }

        // Add LIMIT clause for databases that need one (TOP-based dialects — SQL Server, Sybase, Access —
        // were already limited above; Oracle uses ROWNUM instead)
        if (DatabaseType == SupportedDatabase.Oracle)
        {
            query += " AND ROWNUM = 1";
        }
        else if (DatabaseType == SupportedDatabase.Db2)
        {
            // Db2 has no LIMIT syntax; the ANSI equivalent is FETCH FIRST n ROWS ONLY.
            query += " FETCH FIRST 1 ROWS ONLY";
        }
        else if (DatabaseType == SupportedDatabase.InterBase)
        {
            // InterBase's own paging idiom is ROWS n, not LIMIT n - CONFIRMED live (see
            // InterBaseDialect.cs's file-level AI SUMMARY). Same hook Firebird/Oracle use for
            // their own non-default first-row clauses via GetNaturalKeyFirstRowOnlyClause on
            // 3.0; inlined here since that hook doesn't exist on this branch.
            query += " ROWS 1";
        }
        else if (DatabaseType != SupportedDatabase.SqlServer && DatabaseType != SupportedDatabase.SybaseASE &&
                 DatabaseType != SupportedDatabase.Access)
        {
            query += " LIMIT 1";
        }

        return query;
    }


    /// <summary>
    /// Generates the RETURNING or OUTPUT clause for INSERT statements to capture identity values.
    /// </summary>
    /// <param name="idColumnWrapped">Quoted identity column name</param>
    /// <returns>SQL clause like " RETURNING id" or " OUTPUT INSERTED.id"</returns>
    public virtual string RenderInsertReturningClause(string idColumnWrapped)
    {
        // Keyed on the capability, not a database list: a list silently emitted nothing for a
        // dialect it didn't name (MariaDB 10.5+, and earlier Aurora PostgreSQL). SQL Server's
        // OUTPUT INSERTED and Oracle's RETURNING INTO are their dialects' overrides.
        return SupportsInsertReturning ? $" RETURNING {idColumnWrapped}" : string.Empty;
    }

    /// <summary>
    /// Indicates whether the RETURNING/OUTPUT clause must appear before the VALUES keyword.
    /// </summary>
    public virtual bool InsertReturningClauseBeforeValues => false;

    // Connection pooling properties - safe defaults for SQL-92 compatibility
    /// <summary>
    /// True when the database provider supports external connection pooling.
    /// Default: true for most server databases, override to false for in-process databases.
    /// </summary>
    public virtual bool SupportsExternalPooling => true;

    /// <summary>
    /// The connection string parameter name for enabling/disabling pooling.
    /// Default: "Pooling" for most providers.
    /// </summary>
    public virtual string? PoolingSettingName => "Pooling";

    /// <summary>
    /// The connection string parameter name for minimum pool size.
    /// Default: null (no standard), must be overridden in provider-specific dialects.
    /// </summary>
    public virtual string? MinPoolSizeSettingName => null;

    /// <summary>
    /// The connection string parameter name for maximum pool size.
    /// Default: null (no standard), may be overridden in provider-specific dialects.
    /// </summary>
    public virtual string? MaxPoolSizeSettingName => null;

    /// <summary>
    /// The connection string parameter name for application/client identification.
    /// Used for telemetry and connection tagging in database monitoring tools.
    /// Default: null (not supported), override in provider-specific dialects.
    /// </summary>
    public virtual string? ApplicationNameSettingName => null;

    /// <summary>
    /// Connection string attribute name used to discriminate reader vs writer pool keys
    /// when <see cref="ApplicationNameSettingName"/> is not supported by the provider.
    /// Default: null (no discriminator needed — ApplicationName suffix is sufficient).
    /// </summary>
    internal virtual string? ReadOnlyPoolDiscriminatorSettingName => null;

    /// <summary>
    /// Value to set for <see cref="ReadOnlyPoolDiscriminatorSettingName"/> on reader connection strings.
    /// </summary>
    internal virtual string? ReadOnlyPoolDiscriminatorSettingValue => null;

    // Dialect defaults used when pool settings are not discoverable from the connection string.
    // These are intentionally internal (not part of the public API surface).
    internal const int FallbackMaxPoolSize = 100;
    internal virtual int DefaultMaxPoolSize => FallbackMaxPoolSize;

    // ---- Legacy utility helpers (kept for test compatibility) ----
    public virtual bool SupportsIdentityColumns => false;
    public virtual bool SupportsReturningClause => SupportsInsertReturning;
    public SqlStandardLevel SqlStandardLevel => MaxSupportedStandard;

    public virtual bool IsUniqueViolation(Exception ex)
    {
        if (ex is DbException dbEx)
        {
            return IsUniqueViolation(dbEx);
        }

        return false;
    }

    // Default: no provider-specific classification. Each dialect with real error-code/SQLSTATE
    // signals overrides this — see PostgreSqlDialect (covers CockroachDb/YugabyteDb/
    // AuroraPostgreSql via inheritance; Spanner has its own), MySqlDialect (covers
    // MariaDb/TiDb/AuroraMySql), Oracle, Sqlite, DuckDb, Firebird, Db2, Informix, Hana, Access and
    // SqlServer dialects. Promoted from a private, non-virtual switch(DatabaseType) block to this
    // protected virtual hook; the translators reach it through ClassifyException (CLAUDE.md
    // "Adding a New Database" checklist item 11).
    protected virtual bool TryClassifyProviderException(DbException ex, out DbErrorCategory category)
    {
        category = DbErrorCategory.Unknown;
        return false;
    }

    private static bool MessageIndicatesUniqueViolation(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        return message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("duplicate entry", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("unique constraint", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("PRIMARY KEY constraint", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase);
    }

    // Delegates to DbExceptionTranslationSupport rather than maintaining a parallel
    // reflection-based extraction here — that implementation is the more complete one
    // (also checks "SqliteErrorCode"/"NativeError" properties and falls back to an
    // "Errors" collection for provider exceptions, e.g. AdoNetCore.AseClient's
    // AseException for Sybase, that aren't DbException at all). Architecture-cleanup
    // session: this used to be an independent, weaker duplicate that silently returned
    // null for exactly those shapes — see SqlDialectEdgeCaseTests.cs's
    // TryGetProviderErrorCode/TryGetProviderSqlState "OnlyErrorsCollection" tests.
    // A SQLSTATE, or an error number other than the exception's default HRESULT.
    private static bool IsProviderIdentified(Exception exception)
    {
        if (!string.IsNullOrEmpty(TryGetProviderSqlState(exception)))
        {
            return true;
        }

        var code = TryGetProviderErrorCode(exception);
        return code is { } number && number != 0 && number != exception.HResult;
    }

    protected static int? TryGetProviderErrorCode(Exception ex)
    {
        return pengdows.crud.exceptions.translators.DbExceptionTranslationSupport.TryGetErrorCode(ex);
    }

    /// <summary>The magnitude of the provider's error code (negative SQLCODEs), or null.</summary>
    protected static int? TryGetProviderErrorMagnitude(Exception ex) =>
        pengdows.crud.exceptions.translators.DbExceptionTranslationSupport.Magnitude(TryGetProviderErrorCode(ex));

    /// <summary>Whether the provider reported SQLSTATE <paramref name="sqlState"/> (case-insensitive).</summary>
    protected static bool HasSqlState(DbException ex, string sqlState) =>
        string.Equals(TryGetProviderSqlState(ex), sqlState, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// ANSI SQLSTATE class 23, integrity constraint violation: a constraint violation even when no
    /// kind check names it (a bare "23000", PostgreSQL's "23P01" exclusion_violation).
    /// </summary>
    protected static bool IsIntegrityConstraintSqlState(string? sqlState) =>
        !string.IsNullOrWhiteSpace(sqlState) && sqlState.StartsWith("23", StringComparison.Ordinal);

    protected static string? TryGetProviderSqlState(Exception ex)
    {
        return pengdows.crud.exceptions.translators.DbExceptionTranslationSupport.TryGetSqlState(ex);
    }

    // These helpers are intentionally private to match historical usage in tests via reflection.
    private static bool TryParseMajorVersion(string? version, out int major)
    {
        major = 0;
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        var match = Regex.Match(version, "(\\d+)");
        if (!match.Success)
        {
            return false;
        }

        return int.TryParse(match.Groups[1].Value, out major);
    }

    private static bool IsPrime(int n)
    {
        if (n < 2)
        {
            return false;
        }

        if (n % 2 == 0)
        {
            return n == 2;
        }

        var limit = (int)Math.Sqrt(n);
        for (var i = 3; i <= limit; i += 2)
        {
            if (n % i == 0)
            {
                return false;
            }
        }

        return true;
    }

    private static int GetPrime(int min)
    {
        if (min <= 2)
        {
            return 2;
        }

        var candidate = min % 2 == 0 ? min + 1 : min;
        while (!IsPrime(candidate))
        {
            candidate += 2;
        }

        return candidate;
    }
}
