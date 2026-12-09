// =============================================================================
// FILE: SqlContainer.cs
// PURPOSE: The core SQL query builder and executor that handles parameterized
//          queries, stored procedures, and connection management.
//
// AI SUMMARY:
// - This is the primary class for building and executing SQL statements.
// - Created via IExecutionContext.CreateSqlContainer() - not directly instantiated.
// - Key features:
//   * Query property (SqlQueryBuilder) for building SQL dynamically
//   * AddParameterWithValue/CreateDbParameter for safe parameterization
//   * ExecuteNonQueryAsync/ExecuteScalarRequiredAsync/ExecuteScalarOrNullAsync/TryExecuteScalarAsync/ExecuteReaderAsync
//   * WrapObjectName for dialect-specific identifier quoting
//   * MakeParameterName for dialect-specific parameter naming (@p, :p, ?)
// - Manages parameter ordering for positional-parameter databases (e.g. ODBC/Access,
//   Informix, HANA) and renames repeated placeholders for Oracle, which does not allow
//   the same named parameter twice.
// - Query is a pooled (ArrayPool-backed) SqlQueryBuilder for low-allocation SQL construction.
// - Implements IDisposable/IAsyncDisposable for cleanup.
// - Not thread-safe: do not build or execute one container from multiple threads concurrently.
// - Internally uses dialects (ISqlDialect) for database-specific SQL generation.
// - Stored procedure wrapping via IProcWrappingStrategy for cross-database compat.
// - Tracks whether WHERE clause was appended (HasWhereAppended) for convenience.
// - CreateCommand() rejects queries exceeding MaxParameterLimit; gateway builders check the
//   limit via CheckParameterLimit before executing.
// =============================================================================

#region

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Data.Common;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using pengdows.crud.collections;
using pengdows.crud.dialects;
using pengdows.crud.enums;
using pengdows.crud.exceptions;
using pengdows.crud.exceptions.translators;
using pengdows.crud.infrastructure;
using pengdows.crud.strategies.proc;
using pengdows.crud.threading;
using pengdows.crud.wrappers;
using pengdows.crud.@internal;

#endregion

namespace pengdows.crud;

/// <summary>
/// A SQL query builder and executor that provides parameterized, database-agnostic SQL operations.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Creation:</strong> Always create instances via <see cref="IExecutionContext.CreateSqlContainer"/>
/// rather than direct instantiation.
/// </para>
/// <para>
/// <strong>Query Building:</strong> Use the <see cref="Query"/> property (SqlQueryBuilder) to build SQL
/// dynamically. Use <see cref="AddParameterWithValue{T}"/> to add parameters safely.
/// </para>
/// <para>
/// <strong>Execution:</strong> Choose the appropriate execution method:
/// </para>
/// <list type="bullet">
/// <item><description><see cref="ExecuteNonQueryAsync"/> - INSERT, UPDATE, DELETE returning row count</description></item>
/// <item><description><see cref="ExecuteScalarRequiredAsync{T}"/>, <see cref="ExecuteScalarOrNullAsync{T}"/>, <see cref="TryExecuteScalarAsync{T}"/> - Single value queries (COUNT, MAX, etc.)</description></item>
/// <item><description><see cref="ExecuteReaderAsync"/> - Multi-row result sets</description></item>
/// </list>
/// <para>
/// <strong>Parameter Naming:</strong> Use <see cref="MakeParameterName(string)"/> to generate
/// database-appropriate parameter markers (@param for SQL Server, :param for Oracle, etc.).
/// </para>
/// <para>
/// <strong>Identifier Quoting:</strong> Use <see cref="WrapObjectName"/> to quote table/column names
/// appropriately for the target database ("name" for most, [name] for Access).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// using var container = context.CreateSqlContainer();
/// container.Query.Append("SELECT * FROM ");
/// container.Query.Append(container.WrapObjectName("users"));
/// container.Query.Append(" WHERE ");
/// container.Query.Append(container.WrapObjectName("email"));
/// container.Query.Append(" = ");
/// var emailParam = container.AddParameterWithValue("email", DbType.String, "user@example.com");
/// container.Query.Append(container.MakeParameterName(emailParam));
///
/// await using var reader = await container.ExecuteReaderAsync();
/// while (await reader.ReadAsync())
/// {
///     // Process rows
/// }
/// </code>
/// </example>
/// <seealso cref="ISqlContainer"/>
/// <seealso cref="IExecutionContext.CreateSqlContainer"/>
/// <seealso cref="TableGateway{TEntity,TRowID}"/>
public class SqlContainer : SafeAsyncDisposableBase, ISqlContainer, ISqlDialectProvider, IReaderLifetimeListener
{
    private static readonly ActivitySource ActivitySource = new("pengdows.crud", "2.0.1");

    private static readonly ConcurrentDictionary<Type, Action<DbParameter, DbParameter>>
        ProviderSpecificCopiers = new();
    private static readonly IDbExceptionTranslatorRegistry ExceptionTranslatorRegistry = new DbExceptionTranslatorRegistry();

    private readonly IExecutionContext _context;
    private readonly ISqlDialect _dialect;

    /// <summary>
    /// Set by <c>TableGateway.BuildBatchCreate</c> when the dialect's array-binding execution
    /// strategy is used instead of a multi-row VALUES/INSERT-ALL shape (see
    /// <see cref="SqlDialect.SupportsArrayBinding"/>). Not part of <see cref="ISqlContainer"/> —
    /// purely an internal execution-strategy detail with no effect on the caller-visible contract.
    /// When set, <see cref="PrepareAndCreateCommandAsync"/> asks the dialect to configure the
    /// underlying command for that many array-bound rows right after parameters are added.
    /// </summary>
    internal int? ArrayBindRowCount { get; set; }

    private readonly ILogger<ISqlContainer> _logger;

    // The concrete type: enumerating it uses its struct enumerator, where IDictionary.Values boxed one
    // per execution (PERF-022).
    private readonly pengdows.crud.collections.OrderedDictionary<string, DbParameter> _parameters =
        new(ParameterNameComparer.Instance);

    // The command collection the parameters were last bound into, to detach them before pooling. One
    // execution binds every parameter into one collection, and a command clears its collection on
    // cleanup; a per-parameter map cost a dictionary per container (PERF-022).
    private DbParameterCollection? _parameterOwner;

    private sealed class ParameterNameComparer : IEqualityComparer<string>
    {
        public static ParameterNameComparer Instance { get; } = new();

        public bool Equals(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
            {
                return true;
            }

            if (x is null || y is null)
            {
                return false;
            }

            return NormalizedSpan(x).SequenceEqual(NormalizedSpan(y));
        }

        public int GetHashCode(string obj)
        {
            var normalized = NormalizedSpan(obj);
            var hash = new HashCode();
            foreach (var ch in normalized)
            {
                hash.Add(ch);
            }

            return hash.ToHashCode();
        }

        private static ReadOnlySpan<char> NormalizedSpan(string value)
        {
            return StripParameterPrefix(value);
        }
    }

    private static ReadOnlySpan<char> StripParameterPrefix(string parameterName)
    {
        if (parameterName.Length == 0)
        {
            return string.Empty;
        }

        return parameterName[0] switch
        {
            '@' or ':' or '?' or '$' => parameterName.AsSpan(1),
            _ => parameterName.AsSpan()
        };
    }

    // A name is written into SQL text, so it must be a plain identifier: an ASCII letter first, then ASCII letters,
    // digits or underscores, and no longer than the dialect's ParameterNameMaxLength (63 where the provider states
    // none). A hand-written loop: the rule is this small, and a regex match per parameter would cost more for no
    // extra safety.
    private void ValidateParameterName(string parameterName) =>
        pengdows.crud.@internal.ParameterNameRule.Validate(parameterName, _context.DataSourceInfo.ParameterNameMaxLength);

    private static string NormalizeParameterName(string parameterName)
    {
        if (string.IsNullOrEmpty(parameterName))
        {
            return parameterName;
        }

        var normalized = StripParameterPrefix(parameterName);
        return normalized.Length == parameterName.Length ? parameterName : normalized.ToString();
    }

    private int _outputParameterCount;
    private int _nextParameterId = -1;
    internal List<string> ParamSequence { get; } = new();
    private Dictionary<string, string>? _renderedParameterMap;

    // Performance optimization: cache rendered command text to avoid repeated Query.ToString() calls
    private string? _cachedCommandText;
    private int _cachedCommandTextVersion = -1;
    private readonly SqlQueryBuilder _query;
    private int _activeReaders;
    private int _deferParameterPooling;

    private MetricsCollector? GetMetricsCollector(ExecutionType executionType)
    {
        var accessor = _context as IMetricsCollectorAccessor;
        if (accessor == null)
        {
            return null;
        }

        return accessor.GetMetricsCollector(executionType) ?? accessor.MetricsCollector;
    }

    private TypeCoercionOptions DefaultCoercionOptions => TypeCoercionOptions.For(_dialect);

    ISqlDialect ISqlDialectProvider.Dialect => _dialect;

    // Primary private constructor (enforces creation via factory methods)
    private SqlContainer(IExecutionContext context, ISqlDialect dialect, string? query, ILogger<ISqlContainer>? logger)
    {
        _context = context;
        _dialect = dialect ?? throw new ArgumentNullException(nameof(dialect));
        _logger = logger ?? NullLogger<ISqlContainer>.Instance;
        _query = new SqlQueryBuilder(query);
    }


    // Internal factory used by DatabaseContext/TransactionContext
    internal static SqlContainer Create(IExecutionContext context, string? query = "",
        ILogger<ISqlContainer>? logger = null)
    {
        var dialect = context.GetDialect();
        return new SqlContainer(context, dialect, query, logger);
    }

    // Test support: allow explicit dialect for specialized scenarios
    internal static SqlContainer CreateForDialect(IExecutionContext context, ISqlDialect dialect, string? query = "",
        ILogger<ISqlContainer>? logger = null)
    {
        return new SqlContainer(context, dialect, query, logger);
    }

    public ISqlQueryBuilder Query => _query;

    public int ParameterCount => _parameters.Count;

    public bool HasWhereAppended { get; internal set; }

    public string QuotePrefix => _dialect.QuotePrefix;

    public string QuoteSuffix => _dialect.QuoteSuffix;

    public string CompositeIdentifierSeparator => _dialect.CompositeIdentifierSeparator;

    public string WrapObjectName(string name)
    {
        return _dialect.WrapObjectName(name);
    }

    public string MakeParameterName(DbParameter dbParameter)
    {
        return _dialect.MakeParameterName(dbParameter);
    }

    public string MakeParameterName(string parameterName)
    {
        return _dialect.MakeParameterName(parameterName);
    }

    internal string RenderParams(string sql)
    {
        ParamSequence.Clear();
        _renderedParameterMap?.Clear();

        return _dialect.SupportsNamedParameters && !_dialect.SupportsRepeatedNamedParameters
            ? RenderParamsDeduplicating(sql)
            : RenderParamsSimple(sql);
    }

    // True for [A-Za-z_] — valid first char of a {P} parameter name.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsIdentStart(char c) =>
        (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '_';

    // True for [A-Za-z0-9_] — valid continuation char of a {P} parameter name.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsIdentContinue(char c) =>
        IsIdentStart(c) || (c >= '0' && c <= '9');

    /// <summary>
    /// Scans <paramref name="sql"/> for <c>{P}NAME</c> placeholders and replaces each with
    /// the dialect's parameter marker (e.g. <c>@NAME</c> for SQL Server/PostgreSQL/SQLite,
    /// <c>:NAME</c> for Snowflake, <c>?</c> for positional providers).
    /// Used for all dialects that allow the same named parameter to appear multiple times
    /// in one statement (virtually all except Oracle).
    /// Avoids Regex overhead: no Match/Group allocations, no per-match string.Concat.
    /// </summary>
    private string RenderParamsSimple(string sql)
    {
        var span = sql.AsSpan();
        var cursor = 0;
        SqlQueryBuilder? sb = null;
        try
        {
            while (cursor < sql.Length)
            {
                var relIdx = span[cursor..].IndexOf("{P}", StringComparison.Ordinal);
                if (relIdx < 0)
                {
                    break;
                }

                var matchStart = cursor + relIdx;
                var nameStart = matchStart + 3; // skip past "{P}"

                // Not a valid identifier start — emit "{P}" literally and continue scanning
                if (nameStart >= sql.Length || !IsIdentStart(sql[nameStart]))
                {
                    sb ??= new SqlQueryBuilder(sql.Length + 32);
                    sb.Append(span[cursor..(nameStart)]);
                    cursor = nameStart;
                    continue;
                }

                // Scan to end of identifier: [A-Za-z_][A-Za-z0-9_]*
                var nameEnd = nameStart + 1;
                while (nameEnd < sql.Length && IsIdentContinue(sql[nameEnd]))
                {
                    nameEnd++;
                }

                sb ??= new SqlQueryBuilder(sql.Length + 32);
                sb.Append(span[cursor..matchStart]); // literal text before {P}NAME

                var name = sql[nameStart..nameEnd];
                ParamSequence.Add(name);

                sb.Append(_dialect.MakeParameterName(name));

                cursor = nameEnd;
            }

            if (sb == null)
            {
                return sql; // no placeholders found — return original without allocation
            }

            if (cursor < sql.Length)
            {
                sb.Append(span[cursor..]);
            }

            return sb.ToString();
        }
        finally
        {
            sb?.Dispose();
        }
    }

    /// <summary>
    /// Oracle-specific rendering path: repeated uses of the same <c>{P}NAME</c> in one
    /// statement are rewritten to unique names (<c>:p</c>, <c>:p_2</c>, <c>:p_3</c>, …)
    /// because Oracle's ODP.NET treats each bind position as a distinct parameter slot.
    /// Maintains <see cref="_renderedParameterMap"/> for the original→rendered name mapping
    /// so <c>AddParametersToCommand</c> can clone parameters correctly.
    /// Avoids Regex overhead: no Match/Group allocations, no per-match string.Concat.
    /// </summary>
    private string RenderParamsDeduplicating(string sql)
    {
        var span = sql.AsSpan();
        var cursor = 0;
        SqlQueryBuilder? sb = null;
        Dictionary<string, int>? counts = null;
        HashSet<string>? usedNames = null;

        try
        {
            while (cursor < sql.Length)
            {
                var relIdx = span[cursor..].IndexOf("{P}", StringComparison.Ordinal);
                if (relIdx < 0)
                {
                    break;
                }

                var matchStart = cursor + relIdx;
                var nameStart = matchStart + 3;

                if (nameStart >= sql.Length || !IsIdentStart(sql[nameStart]))
                {
                    sb ??= new SqlQueryBuilder(sql.Length + 32);
                    sb.Append(span[cursor..nameStart]);
                    cursor = nameStart;
                    continue;
                }

                var nameEnd = nameStart + 1;
                while (nameEnd < sql.Length && IsIdentContinue(sql[nameEnd]))
                {
                    nameEnd++;
                }

                sb ??= new SqlQueryBuilder(sql.Length + 32);
                sb.Append(span[cursor..matchStart]);

                var name = sql[nameStart..nameEnd];
                counts ??= new Dictionary<string, int>(ParameterNameComparer.Instance);
                counts.TryGetValue(name, out var count);
                count++;
                counts[name] = count;

                var rendered = count == 1
                    ? name
                    : MakeDuplicateParameterName(name, count,
                        usedNames ??= new HashSet<string>(ParamSequence, ParameterNameComparer.Instance));

                usedNames?.Add(rendered);
                ParamSequence.Add(rendered);

                if (!string.Equals(rendered, name, StringComparison.Ordinal))
                {
                    _renderedParameterMap ??= new Dictionary<string, string>(ParameterNameComparer.Instance);
                    _renderedParameterMap[rendered] = name;
                }

                sb.Append(_dialect.MakeParameterName(rendered));

                cursor = nameEnd;
            }

            if (sb == null)
            {
                return sql;
            }

            if (cursor < sql.Length)
            {
                sb.Append(span[cursor..]);
            }

            return sb.ToString();
        }
        finally
        {
            sb?.Dispose();
        }
    }

    private string MakeDuplicateParameterName(string baseName, int occurrence, HashSet<string> usedNames)
    {
        var maxLength = Math.Max(1, _context.DataSourceInfo.ParameterNameMaxLength);
        var attempt = occurrence;

        while (true)
        {
            var suffix = "_" + attempt.ToString(CultureInfo.InvariantCulture);
            if (suffix.Length >= maxLength)
            {
                return GenerateUniqueParameterName(usedNames);
            }

            var maxBaseLength = maxLength - suffix.Length;
            var trimmed = baseName.Length > maxBaseLength ? baseName[..maxBaseLength] : baseName;
            if (string.IsNullOrEmpty(trimmed))
            {
                trimmed = "p";
            }

            var candidate = string.Concat(trimmed, suffix);
            if (!usedNames.Contains(candidate) && !_parameters.ContainsKey(candidate))
            {
                return candidate;
            }

            attempt++;
        }
    }

    private string GenerateUniqueParameterName(HashSet<string> usedNames)
    {
        string name;
        do
        {
            name = GenerateParameterName();
        } while (usedNames.Contains(name) || _parameters.ContainsKey(name));

        return name;
    }


    public DbParameter CreateDbParameter<T>(string? name, DbType type, T value)
    {
        return _dialect.CreateDbParameter(name, type, value);
    }

    public DbParameter CreateDbParameter<T>(DbType type, T value)
    {
        return _dialect.CreateDbParameter(type, value);
    }


    public void AddParameter(DbParameter parameter)
    {
        if (parameter == null)
        {
            return;
        }

        if (string.IsNullOrEmpty(parameter.ParameterName))
        {
            parameter.ParameterName = GenerateParameterName();
        }
        else
        {
            // Strip any dialect prefix (@, :, ?, $) — parameters must be stored without prefix
            // Validate the name we stored, not the value read back: some drivers read a name back with a marker.
            var name = NormalizeParameterName(parameter.ParameterName);
            parameter.ParameterName = name;
            ValidateParameterName(name);
        }

        var isOutput = parameter.Direction switch
        {
            ParameterDirection.Output => true,
            ParameterDirection.InputOutput => true,
            ParameterDirection.ReturnValue => true,
            _ => false
        };

        if (isOutput)
        {
            var next = _outputParameterCount + 1;
            var maxOut = _context.DataSourceInfo.MaxOutputParameters;
            if (next > maxOut)
            {
                throw new InvalidOperationException(
                    $"Query exceeds the maximum output parameter limit of {maxOut} for {_context.DatabaseProductName}.");
            }

            _outputParameterCount = next;
        }

        _parameters.Add(parameter.ParameterName, parameter);
    }

    public DbParameter AddParameterWithValue<T>(DbType type, T value,
        ParameterDirection direction = ParameterDirection.Input)
    {
        if (value is DbParameter)
        {
            throw new ArgumentException("Parameter type can't be DbParameter.");
        }

        return AddParameterWithValue(null, type, value, direction);
    }

    public DbParameter AddParameterWithValue<T>(string? name, DbType type, T value,
        ParameterDirection direction = ParameterDirection.Input)
    {
        // Validate parameter direction before creating parameter
        if (direction == ParameterDirection.Output && _context.DataSourceInfo.MaxOutputParameters == 0)
        {
            throw new ArgumentException($"Output parameters are not supported by {_dialect.DatabaseType}.");
        }

        name ??= GenerateParameterName();
        var parameter = _context.CreateDbParameter(name, type, value);
        parameter.Direction = direction;

        AddParameter(parameter);
        return parameter;
    }

    // Back-compat overloads (interface surface)
    public DbParameter AddParameterWithValue<T>(DbType type, T value)
    {
        return AddParameterWithValue(type, value, ParameterDirection.Input);
    }

    public DbParameter AddParameterWithValue<T>(string? name, DbType type, T value)
    {
        return AddParameterWithValue(name, type, value, ParameterDirection.Input);
    }

    private static bool TryBuildAlternateParameterName(string parameterName, out string alternateName)
    {
        var normalizedSpan = StripParameterPrefix(parameterName);
        var normalized = normalizedSpan.ToString();
        if (normalized.Length < 2)
        {
            alternateName = string.Empty;
            return false;
        }

        var prefix = normalized[0];
        if (prefix != 'p' && prefix != 'w')
        {
            alternateName = string.Empty;
            return false;
        }

        alternateName = string.Create(normalized.Length, normalized, static (span, source) =>
        {
            span[0] = source[0] == 'p' ? 'w' : 'p';
            source.AsSpan(1).CopyTo(span.Slice(1));
        });

        return true;
    }

    public void SetParameterValue(string parameterName, object? newValue)
    {
        if (!_parameters.TryGetValue(parameterName, out var parameter))
        {
            // Allow cross-prefix lookup between pN and wN for tests that use a different
            // prefix when asserting parameter values vs where they were created.
            if (_dialect.SupportsNamedParameters &&
                TryBuildAlternateParameterName(parameterName, out var alternate) &&
                _parameters.TryGetValue(alternate, out parameter))
            {
                // proceed with found alternate
            }
            else
            {
                throw new KeyNotFoundException($"Parameter '{parameterName}' not found.");
            }
        }

        // Allow dialect to transform value
        var preparedValue = _dialect.PrepareParameterValue(newValue, parameter.DbType);
        if (_dialect is SqlDialect reassigningDialect &&
            reassigningDialect.DbTypeForReassignedValue(newValue, preparedValue) is { } reassignedType)
        {
            parameter.DbType = reassignedType;
        }

        // If switching to an array value on providers that support set-valued parameters
        // (e.g., PostgreSQL ANY(@p)), coerce DbType to Object so the provider
        // can infer the correct array type during preparation.
        if (preparedValue is Array arrayValue && _dialect.SupportsSetValuedParameters)
        {
            parameter.DbType = DbType.Object;
            if (_dialect is SqlDialect setValuedDialect)
            {
                setValuedDialect.ConfigureSetValuedParameter(parameter, arrayValue);
            }
        }

        parameter.Value = preparedValue ?? DBNull.Value;

        // Update Size for string parameters to match the new value length,
        // preventing truncation when cloned templates had shorter initial values.
        if (preparedValue is string str && parameter.Size > 0)
        {
            parameter.Size = Math.Max(str.Length, 1);
        }

        // A decimal keeps the caller's Precision/Scale unless the new value needs more, and is sent
        // without trailing zeros (as SqlDialect.CreateDbParameter does): with the first value's
        // smaller Precision, SAP HANA refused a larger value or, given trailing zeros, cut it short
        // silently (confirmed live).
        if (parameter.DbType == DbType.Decimal && parameter.Value is decimal dec)
        {
            var (precision, scale) = DecimalHelpers.Infer(dec);
            if (dec.Scale > scale)
            {
                parameter.Value = decimal.Round(dec, scale);
            }

            var newScale = Math.Max(parameter.Scale, (byte)scale);
            parameter.Scale = newScale;
            parameter.Precision = (byte)Math.Max(parameter.Precision, precision - scale + newScale);
        }
    }

    public object? GetParameterValue(string parameterName)
    {
        if (!_parameters.TryGetValue(parameterName, out var parameter))
        {
            if (_dialect.SupportsNamedParameters &&
                TryBuildAlternateParameterName(parameterName, out var alternate) &&
                _parameters.TryGetValue(alternate, out parameter))
            {
                // proceed with found alternate
            }
            else
            {
                throw new KeyNotFoundException($"Parameter '{parameterName}' not found.");
            }
        }

        return parameter.Value;
    }

    public T GetParameterValue<T>(string parameterName)
    {
        var value = GetParameterValue(parameterName);
        var sourceType = value?.GetType() ?? typeof(object);
        var coerced = TypeCoercionHelper.Coerce(value, sourceType, typeof(T), DefaultCoercionOptions);

        return (T)coerced!;
    }


    internal DbCommand CreateCommand(ITrackedConnection conn)
    {
        var dbCommand = CreateRawCommand(conn);

        if (_query.Length == 0)
        {
            return dbCommand;
        }

        // Mirror the normal execution path so manually-created commands are usable.
        var cmdText = _query.ToString();
        if (cmdText.Contains("{P}"))
        {
            cmdText = RenderParams(cmdText);
        }
        else if (ParamSequence.Count > 0)
        {
            // No {P} placeholders — clear any stale sequence from a previous render
            // so AddParametersToCommand doesn't bind using an outdated mapping.
            ParamSequence.Clear();
            _renderedParameterMap?.Clear();
        }

        dbCommand.CommandType = CommandType.Text;
        dbCommand.CommandText = cmdText;

        if (_parameters.Count > _context.MaxParameterLimit)
        {
            throw new InvalidOperationException(
                $"Query exceeds the maximum parameter limit of {_context.MaxParameterLimit} for {_context.DatabaseProductName}.");
        }

        AddParametersToCommand(dbCommand);
        if (_dialect is SqlDialect validatingDialect)
        {
            validatingDialect.PrepareCommandParameters(dbCommand);
            validatingDialect.ValidateCommandParameters(dbCommand);
        }

        return dbCommand;
    }

    private DbCommand CreateRawCommand(ITrackedConnection conn)
    {
        var cmd = conn.CreateCommand();
        if (_context is TransactionContext transactionContext)
        {
            cmd.Transaction = transactionContext.Transaction as DbTransaction
                              ?? throw new InvalidOperationException("Transaction is not a transaction");
        }

        var dbCommand = cmd as DbCommand
                        ?? throw new InvalidOperationException("Command is not a DbCommand");
        if (_dialect is SqlDialect configuringDialect)
        {
            configuringDialect.ConfigureCommand(dbCommand);
        }

        return dbCommand;
    }

    private void AddParametersToCommand(DbCommand dbCommand)
    {
        if (_parameters.Count == 0)
        {
            return;
        }

        if (_context.SupportsNamedParameters && _context.SupportsRepeatedNamedParameters)
        {
            // Named provider that supports repeated placeholders — each parameter
            // appears once and the provider resolves duplicate references in SQL.
            foreach (var (_, param) in _parameters)
            {
                dbCommand.Parameters.Add(param);
                RegisterParameterOwner(param, dbCommand.Parameters);
            }

            return;
        }

        if (_context.SupportsNamedParameters && ParamSequence.Count == 0)
        {
            // Named provider but no ParamSequence recorded (e.g., manual SQL).
            // Fall back to adding all parameters once.
            foreach (var (_, param) in _parameters)
            {
                dbCommand.Parameters.Add(param);
                RegisterParameterOwner(param, dbCommand.Parameters);
            }

            return;
        }

        if (!_context.SupportsNamedParameters && ParamSequence.Count == 0)
        {
            // Positional provider but no ParamSequence recorded. Confirmed live against a real
            // Informix container: TableGateway builds SQL by calling
            // dialect.MakeParameterName(name) directly and appending the result (always "?"
            // for a positional dialect) into the query text — it never goes through the
            // {P}NAME placeholder form that RenderParams()/ParamSequence tracking depends on.
            // Since each "?" in the rendered text corresponds 1:1, in order, with one
            // AddParameterWithValue call, binding _parameters in insertion order is correct —
            // mirrors the named-provider fallback immediately above for the same reason.
            foreach (var (_, param) in _parameters)
            {
                dbCommand.Parameters.Add(param);
                RegisterParameterOwner(param, dbCommand.Parameters);
            }

            return;
        }

        // Positional path or named provider that does NOT support repeated placeholders:
        // ParamSequence may reference the same name multiple times (e.g., a value used
        // in both SET and WHERE). Each occurrence needs its own DbParameter instance
        // because ADO.NET providers reject adding the same object twice.
        HashSet<string>? seenSource = null;
        foreach (var renderedName in ParamSequence)
        {
            var sourceName = renderedName;
            if (_renderedParameterMap != null &&
                _renderedParameterMap.TryGetValue(renderedName, out var originalName))
            {
                sourceName = originalName;
            }

            if (!_parameters.TryGetValue(sourceName, out var param))
            {
                continue;
            }

            seenSource ??= new HashSet<string>(ParameterNameComparer.Instance);
            var isFirst = seenSource.Add(sourceName);
            var sameName = ParameterNameComparer.Instance.Equals(renderedName, sourceName);
            if (isFirst && sameName)
            {
                // First occurrence — use the original parameter
                dbCommand.Parameters.Add(param);
                RegisterParameterOwner(param, dbCommand.Parameters);
            }
            else
            {
                // Duplicate occurrence (or renamed placeholder) — clone the parameter preserving metadata
                var cloneName = _context.SupportsNamedParameters ? renderedName : null;
                var clone = CreateParameterClone(param, cloneName);
                dbCommand.Parameters.Add(clone);
                RegisterParameterOwner(clone, dbCommand.Parameters);
            }
        }
    }

    private DbParameter CreateParameterClone(DbParameter source, string? nameOverride)
    {
        // Re-materialize through the dialect factory. This goes through the same
        // AdvancedTypeRegistry / _commonConversions path as the original, so
        // provider-specific configuration (OracleDbType, NpgsqlDbType, etc.) is
        // applied by the dialect — no ICloneable dependency needed.
        // A dialect that leaves an Object parameter's DbType unset (SqlDialect.AssignsObjectDbType,
        // Informix) leaves the provider's default on it, which may not hold the value (AnsiString for a
        // TimeSpan): such a parameter is re-created as the original was, as DbType.Object (WRT-004).
        var dbType = source.DbType;
        if (_dialect is SqlDialect { AssignsObjectDbType: false } && !DbTypeValidator.IsCompatible(dbType, source.Value))
        {
            dbType = DbType.Object;
        }

        var clone = _dialect.CreateDbParameter<object?>(nameOverride, dbType, source.Value);
        clone.Direction = source.Direction;
        clone.Size = source.Size;
        clone.Precision = source.Precision;
        clone.Scale = source.Scale;
        if (!string.IsNullOrEmpty(source.SourceColumn))
        {
            clone.SourceColumn = source.SourceColumn;
        }

        clone.SourceVersion = source.SourceVersion;
        clone.IsNullable = source.IsNullable;
        clone.SourceColumnNullMapping = source.SourceColumnNullMapping;

        // Copy provider-specific properties (OracleDbType, NpgsqlDbType, etc.)
        // that CreateDbParameter may not re-derive if the CLR type is not
        // registered in AdvancedTypeRegistry.
        CopyProviderSpecificProperties(source, clone);

        return clone;
    }

    /// <summary>
    /// Copies provider-specific properties from source to target using cached
    /// reflection. The source's values unconditionally overwrite the target so
    /// that explicitly-set provider properties (e.g., OracleDbType) survive cloning.
    /// </summary>
    private static void CopyProviderSpecificProperties(DbParameter source, DbParameter target)
    {
        var sourceType = source.GetType();
        var targetType = target.GetType();

        // Only copy if both parameters are the same provider type
        if (sourceType != targetType)
        {
            return;
        }

        var copier = ProviderSpecificCopiers.GetOrAdd(sourceType, BuildProviderSpecificCopier);
        copier(source, target);
    }

    private static Action<DbParameter, DbParameter> BuildProviderSpecificCopier(Type parameterType)
    {
        List<PropertyInfo>? properties = null;
        foreach (var propertyName in SqlDialect.ProviderSpecificPropertyNames)
        {
            var property = parameterType.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
            if (property == null || !property.CanRead || !property.CanWrite ||
                property.GetIndexParameters().Length != 0)
            {
                continue;
            }

            properties ??= new List<PropertyInfo>();
            properties.Add(property);
        }

        if (properties == null)
        {
            return static (_, _) => { };
        }

        var propArray = properties.ToArray();
        return (source, target) =>
        {
            foreach (var prop in propArray)
            {
                try
                {
                    var sourceValue = prop.GetValue(source);
                    prop.SetValue(target, sourceValue);
                }
                catch
                {
                    // Copying one provider property is best effort: a provider may reject a value (or throw from its getter or setter)
                    // in some states, and the property keeps the target's own default, so the remaining properties still copy.
                }
            }
        };
    }

    private void RegisterParameterOwner(DbParameter parameter, DbParameterCollection owner)
    {
        _parameterOwner = owner;
    }

    private void RemoveParameterFromOwner(DbParameter parameter)
    {
        var owner = _parameterOwner;
        if (owner == null)
        {
            return;
        }

        try
        {
            if (owner.Contains(parameter))
            {
                owner.Remove(parameter);
            }
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
        {
            // Already removed or not owned, ignore.
        }
    }

    public void Clear()
    {
        _query.Clear();
        ReturnParametersToPool();
        _outputParameterCount = 0;
        ParamSequence.Clear();
        _renderedParameterMap?.Clear();

        // Invalidate cached command text when query is cleared
        _cachedCommandText = null;
        _cachedCommandTextVersion = -1;
    }

    public string WrapForStoredProc(ExecutionType executionType, bool includeParameters = true,
        bool captureReturn = false)
    {
        var procName = _query.ToString().Trim();

        if (string.IsNullOrWhiteSpace(procName))
        {
            throw new InvalidOperationException("Procedure name is missing from the query.");
        }

        if (_context.ProcWrappingStyle == ProcWrappingStyle.None)
        {
            throw new NotSupportedException(
                $"Stored procedures are not supported for {_context.Product}.");
        }

        var args = includeParameters ? BuildProcedureArguments() : string.Empty;

        if (captureReturn)
        {
            // Only Exec style (e.g., SQL Server) supports capturing a return value in our abstraction
            if (_context.ProcWrappingStyle != ProcWrappingStyle.Exec)
            {
                throw new NotSupportedException("Capturing return value is not supported for this provider.");
            }

            return FormatExecWithReturn();
        }

        var strategy = ProcWrappingStrategyFactory.Create(_context.ProcWrappingStyle);
        return strategy.Wrap(procName, executionType, args, WrapObjectName);

        string FormatExecWithReturn()
        {
            var paramList = string.IsNullOrWhiteSpace(args) ? string.Empty : $" {args}";
            var wrappedProcName = WrapObjectName(procName);

            if (!_context.Dialect.SupportsSemicolonStatementSeparator())
            {
                return $"DECLARE @__ret INT\nEXEC @__ret = {wrappedProcName}{paramList}\nSELECT @__ret";
            }

            return $"DECLARE @__ret INT;\nEXEC @__ret = {wrappedProcName}{paramList};\nSELECT @__ret;";
        }

        string BuildProcedureArguments()
        {
            if (_parameters.Count == 0)
            {
                return string.Empty;
            }

            if (_context.SupportsNamedParameters)
            {
                // Trust that dev has set correct names
                var sb = SbLite.Create(stackalloc char[SbLite.DefaultStack]);
                var index = 0;
                foreach (var (_, param) in _parameters)
                {
                    if (index++ > 0)
                    {
                        sb.Append(", ");
                    }

                    sb.Append(_context.MakeParameterName(param));

                    // SQL Server EXEC requires an explicit OUTPUT marker for output-capable
                    // parameters. Without it the procedure executes, but the provider leaves
                    // the DbParameter unchanged. Other wrapping styles encode OUT semantics
                    // differently (or through provider binding alone), so keep this T-SQL-only.
                    if (_context.ProcWrappingStyle == ProcWrappingStyle.Exec &&
                        (param.Direction == ParameterDirection.Output ||
                         param.Direction == ParameterDirection.InputOutput))
                    {
                        sb.Append(" OUTPUT");
                    }
                }

                return sb.ToString();
            }

            if (_parameters.Count == 0)
            {
                return string.Empty;
            }

            var positional = SbLite.Create(stackalloc char[SbLite.DefaultStack]);
            for (var i = 0; i < _parameters.Count; i++)
            {
                if (i > 0)
                {
                    positional.Append(", ");
                }

                positional.Append('?');
            }

            return positional.ToString();
        }
    }

    // Overload without defaults to avoid ambiguity with the 3-arg version
    [Obsolete("Use an ExecuteScalarAsync or ExecuteNonQueryAsync overload with CommandType.StoredProcedure instead; removed in 3.0.", false)]
    public string WrapForStoredProc(ExecutionType executionType, bool includeParameters)
    {
        return WrapForStoredProc(executionType, includeParameters, false);
    }

    public string WrapForCreateWithReturn(bool includeParameters = true)
    {
        return WrapForStoredProc(ExecutionType.Write, includeParameters, true);
    }

    public string WrapForUpdateWithReturn(bool includeParameters = true)
    {
        return WrapForStoredProc(ExecutionType.Write, includeParameters, true);
    }

    public string WrapForDeleteWithReturn(bool includeParameters = true)
    {
        return WrapForStoredProc(ExecutionType.Write, includeParameters, true);
    }

    private string GenerateParameterName()
    {
        // Generated names are 8 characters: short enough to read in a log, and room for 2^28 counter values per
        // container. A dialect whose limit is shorter than 8 still wins.
        const int GeneratedNameLength = 8;
        var maxLength = Math.Max(1, Math.Min(GeneratedNameLength, _context.DataSourceInfo.ParameterNameMaxLength));
        const string basePrefix = "p";

        if (maxLength <= basePrefix.Length)
        {
            return basePrefix[..maxLength];
        }

        var available = maxLength - basePrefix.Length;
        var next = Interlocked.Increment(ref _nextParameterId);

        // Use string.Create to avoid allocations
        return string.Create(maxLength, (next, available, basePrefix.Length), static (span, state) =>
        {
            var (counter, availableSpace, prefixLen) = state;

            // Write prefix
            "p".AsSpan().CopyTo(span);

            // Format counter as hex into stack buffer
            Span<char> hexBuffer = stackalloc char[16]; // Max hex digits for long
            counter.TryFormat(hexBuffer, out var written, "x", CultureInfo.InvariantCulture);
            var hexSpan = hexBuffer[..written];

            if (hexSpan.Length > availableSpace)
            {
                // Truncate from left (take last N chars)
                hexSpan[(hexSpan.Length - availableSpace)..].CopyTo(span[prefixLen..]);
            }
            else if (hexSpan.Length < availableSpace)
            {
                // Pad with zeros on the left
                var paddingCount = availableSpace - hexSpan.Length;
                span.Slice(prefixLen, paddingCount).Fill('0');
                hexSpan.CopyTo(span[(prefixLen + paddingCount)..]);
            }
            else
            {
                // Exact fit
                hexSpan.CopyTo(span[prefixLen..]);
            }
        });
    }

    public ValueTask<int> ExecuteNonQueryAsync(CommandType commandType = CommandType.Text)
    {
        return ExecuteNonQueryAsync(ExecutionType.Write, commandType, CancellationToken.None);
    }

    public ValueTask<int> ExecuteNonQueryAsync(CommandType commandType, CancellationToken cancellationToken)
    {
        return ExecuteNonQueryAsync(ExecutionType.Write, commandType, cancellationToken);
    }

    public ValueTask<int> ExecuteNonQueryAsync(ExecutionType executionType, CommandType commandType = CommandType.Text)
    {
        return ExecuteNonQueryAsync(executionType, commandType, CancellationToken.None);
    }

    public async ValueTask<int> ExecuteNonQueryAsync(ExecutionType executionType, CommandType commandType,
        CancellationToken cancellationToken)
    {
        var operationKind = DetermineOperationKind(commandType, executionType);
        if (executionType == ExecutionType.Write)
        {
            // Check if context is configured as read-only (exactly ReadWriteMode.ReadOnly, not ReadWrite)
            if (_context.ReadWriteMode == ReadWriteMode.ReadOnly)
            {
                throw new ReadOnlyContextException("Write operations are not supported in read-only mode.");
            }

            _context.AssertIsWriteConnection();
        }
        else
        {
            _context.AssertIsReadConnection();
        }

        ITrackedConnection? conn = null;
        DbCommand? cmd = null;
        ILockerAsync? contextLocker = null;
        var metrics = GetMetricsCollector(executionType);
        var startTimestamp = metrics?.CommandStarted(_parameters.Count) ?? 0;
        var commandFailed = false;
        DatabaseContext? suspendedSentinelOwner = null;
        System.Data.Common.DbTransaction? ddlTransaction = null;
        using var activity = StartActivity("ExecuteNonQuery");
        try
        {
            var acquiringContextLocker = _context.GetLock();
            if (acquiringContextLocker != NoOpAsyncLocker.Instance)
            {
                await acquiringContextLocker.LockAsync(cancellationToken).ConfigureAwait(false);
            }

            // Assigned only once held: a transaction hands every caller the same locker, so
            // releasing it after a failed LockAsync released the holder's lock (REV-041).
            contextLocker = acquiringContextLocker;

            var isPoolResetDdl = executionType == ExecutionType.Write && _dialect is SqlDialect
            {
                RequiresConnectionPoolResetForDdl: true
            } && IsDdlStatement(_query.AsSpan());
            if (isPoolResetDdl && _dialect is SqlDialect ddlDialect)
            {
                // A stale idle connection in EITHER pool can block a DDL commit. Reader and writer
                // are, in general, distinct ADO.NET pools (ApplicationName/pool discriminator), so
                // clear both. When they share one connection string this is skipped.
                //
                // PreventDatabaseUnload sentinels block the DDL too (confirmed live), so close them
                // first and keep them closed until it finishes: a sentinel returned to its pool
                // after the pool was cleared would stay a live attachment. The construction-time
                // sentinel was opened with the caller's raw string, so its pool is cleared as well.
                var poolsToReset = new List<string>
                {
                    InternalConnectionStringAccess.GetRawConnectionString(_context),
                    InternalConnectionStringAccess.GetRawReaderConnectionString(_context)
                };
                var owner = (_context is TransactionContext tx ? tx.OwningContext : _context) as DatabaseContext;
                if (owner != null && owner.SuspendSentinelsForDdl(poolsToReset))
                {
                    suspendedSentinelOwner = owner;
                }

                foreach (var pool in poolsToReset.Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.Ordinal))
                {
                    ddlDialect.ResetConnectionPoolForDdl(pool);
                }
            }

            var isTransaction = _context is ITransactionContext;
            var isShared = ShouldUseSharedConnection(_context, executionType, isTransaction);
            conn = await GetConnectionAsync(executionType, isShared, cancellationToken).ConfigureAwait(false);
            RetainIfRequested(conn, isTransaction);

            await using var singleConnectionTxGate = GetSingleConnectionTransactionGateForOrdinaryOp(isTransaction);
            if (singleConnectionTxGate != NoOpAsyncLocker.Instance)
            {
                await singleConnectionTxGate.LockAsync(cancellationToken).ConfigureAwait(false);
            }

            // Note: SingleWriter mode now uses Standard lifecycle with governor policy.
            // The governor (WriteSlots=1) ensures only one write at a time.
            await using var connectionLocker = conn.GetLock();
            await connectionLocker.LockAsync(cancellationToken).ConfigureAwait(false);
            cmd = await PrepareAndCreateCommandAsync(conn, commandType, executionType, cancellationToken)
                .ConfigureAwait(false);

            // WRT-001: DDL outside the caller's transaction runs in the dialect's own transaction
            // when the provider's implicit one can't wait for a lock (Firebird); the command's
            // timeout bounds the wait.
            if (isPoolResetDdl && !isTransaction && _dialect is SqlDialect ddlTxDialect &&
                conn is IInternalConnectionWrapper ddlWrapper)
            {
                ddlTransaction = ddlTxDialect.BeginDdlTransaction(ddlWrapper.UnderlyingConnection,
                    cmd.CommandTimeout > 0 ? TimeSpan.FromSeconds(cmd.CommandTimeout) : null);
                if (ddlTransaction != null)
                {
                    cmd.Transaction = ddlTransaction;
                }
            }

            var result = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (ddlTransaction != null)
            {
                await ddlTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            // CommandSucceeded records the rows affected; recording them again doubled the total.
            metrics?.CommandSucceeded(startTimestamp, result);

            if (activity != null)
            {
                activity.SetTag("db.rows_affected", result);
                activity.SetStatus(ActivityStatusCode.Ok);
            }

            // Type-catalog DDL (Npgsql: CREATE EXTENSION/TYPE/DOMAIN, ...) leaves every data source
            // with a stale type cache. Outside a transaction the change is already visible, so
            // reload now; inside one it only becomes visible at commit.
            if (executionType == ExecutionType.Write && _context is not ITransactionContext &&
                _context is DatabaseContext typeOwner && _dialect is SqlDialect typeDialect &&
                typeDialect.InvalidatesProviderTypeCache(RenderedOrQueryText()))
            {
                await typeOwner.ReloadProviderTypesAsync(cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            commandFailed = true;
            metrics?.CommandCancelled(startTimestamp);
            activity?.SetStatus(ActivityStatusCode.Error, "Canceled");
            throw;
        }
        catch (Exception ex) when (ex is not DatabaseException && IsCancellation(ex, cancellationToken))
        {
            commandFailed = true;
            throw CommandCanceled(ex, metrics, startTimestamp, activity, cancellationToken);
        }
        catch (Exception ex) when (ex is not DatabaseException && IsTimeout(ex))
        {
            commandFailed = true;
            throw CommandTimedOut(ex, metrics, startTimestamp, activity, operationKind);
        }
        catch (Exception ex) when (ex is not DatabaseException)
        {
            commandFailed = true;
            if (CommandFailed(ex, metrics, startTimestamp, activity, operationKind) is { } translated)
            {
                throw translated;
            }

            throw;
        }
        finally
        {
            if (ddlTransaction != null)
            {
                await EndDdlTransactionAsync(ddlTransaction, commandFailed).ConfigureAwait(false);
            }

            if (commandFailed && executionType == ExecutionType.Write)
            {
                // The caller's token may be the reason the write failed; the compensating rollback must
                // still run, or the provider's implicit transaction and its locks stay on the pooled connection.
                await TryRollBackFailedWriteAsync(conn).ConfigureAwait(false);
            }

            Cleanup(cmd, conn);
            if (suspendedSentinelOwner != null)
            {
                await suspendedSentinelOwner.ResumeSentinelsAfterDdlAsync().ConfigureAwait(false);
            }

            // Released last, so the context stays guarded through the rollback and cleanup, and a
            // failing release can neither skip them nor mask the original exception.
            await ReleaseLockBestEffortAsync(contextLocker, _logger, "context lock").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// See <see cref="SqlDialect.RequiresExplicitRollbackAfterFailedWrite"/>. Issues a bare
    /// <c>ROLLBACK</c> on the connection when the dialect needs it and the connection is still
    /// usable — best-effort: any failure here (e.g. no transaction was actually active) is
    /// swallowed, since the alternative (a lingering server-side lock on a pooled connection) is
    /// strictly worse than a harmless no-op rollback attempt.
    ///
    /// Never fires when <see cref="_context"/> is an <see cref="ITransactionContext"/>: that
    /// connection is pinned to an explicit, caller-owned transaction whose commit/rollback
    /// lifecycle is entirely the transaction's own responsibility (see
    /// <c>TransactionContext.Dispose</c>/<c>DisposeAsync</c>) — issuing a bare, un-enlisted
    /// ROLLBACK here would race or interfere with that ownership.
    /// </summary>
    // A failed release must never throw out of a finally block (it would skip the cleanup that
    // follows and mask the original exception), but it is never silent either: a lock or gate left
    // held makes later operations wait.
    internal static async ValueTask ReleaseLockBestEffortAsync(ILockerAsync? locker, ILogger logger, string description)
    {
        if (locker == null || ReferenceEquals(locker, NoOpAsyncLocker.Instance))
        {
            return;
        }

        try
        {
            await locker.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Releasing the {Lock} failed; later operations may wait on it.", description);
        }
    }

    // A failed DDL's transaction is rolled back (best effort: the original failure is what surfaces);
    // either way it is disposed before the connection goes back to its pool.
    private async ValueTask EndDdlTransactionAsync(System.Data.Common.DbTransaction transaction, bool failed)
    {
        try
        {
            if (failed)
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Rolling back a failed DDL statement's transaction did not complete");
        }
        finally
        {
            await transaction.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask TryRollBackFailedWriteAsync(ITrackedConnection? conn)
    {
        if (conn == null || _context is ITransactionContext || _dialect is not SqlDialect concreteDialect ||
            !concreteDialect.RequiresExplicitRollbackAfterFailedWrite ||
            conn.State != ConnectionState.Open)
        {
            return;
        }

        try
        {
            if (conn is not IInternalConnectionWrapper wrapper)
            {
                return;
            }

            await using var rollbackCommand = wrapper.UnderlyingConnection.CreateCommand();
            rollbackCommand.CommandText = "ROLLBACK";
            await rollbackCommand.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Best-effort — nothing to roll back is the common case for every other dialect path
            // that could theoretically reach here, and a failure here must never mask the
            // original exception already in flight. Still worth a breadcrumb: if this ever
            // misfires against a real provider, there'd otherwise be zero trace of it.
            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug(ex, "Best-effort rollback after a failed write did not complete");
            }
        }
    }

    // ── ExecuteScalarRequiredAsync ─────────────────────────────────────────────
    // Throws if no rows. Throws if null/DBNull and T is a non-nullable value type.

    public async ValueTask<T> ExecuteScalarRequiredAsync<T>(CommandType commandType = CommandType.Text)
    {
        return await ExecuteScalarRequiredAsync<T>(ExecutionType.Read, commandType, CancellationToken.None)
            .ConfigureAwait(false);
    }

    public async ValueTask<T> ExecuteScalarRequiredAsync<T>(CommandType commandType,
        CancellationToken cancellationToken)
    {
        return await ExecuteScalarRequiredAsync<T>(ExecutionType.Read, commandType, cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask<T> ExecuteScalarRequiredAsync<T>(ExecutionType executionType,
        CommandType commandType = CommandType.Text)
    {
        return await ExecuteScalarRequiredAsync<T>(executionType, commandType, CancellationToken.None)
            .ConfigureAwait(false);
    }

    public async ValueTask<T> ExecuteScalarRequiredAsync<T>(ExecutionType executionType, CommandType commandType,
        CancellationToken cancellationToken)
    {
        var result = await ExecuteScalarCore<T>(executionType, commandType, cancellationToken)
            .ConfigureAwait(false);

        switch (result.Status)
        {
            case ScalarStatus.None:
                throw new InvalidOperationException("Query returned no rows.");

            case ScalarStatus.Null:
                {
                    var isNullable = !typeof(T).IsValueType || Nullable.GetUnderlyingType(typeof(T)) != null;
                    if (!isNullable)
                    {
                        throw new InvalidOperationException(
                            $"Query returned a null value but the target type {typeof(T).Name} is non-nullable.");
                    }

                    return default!;
                }

            case ScalarStatus.Value:
                return result.Value!;

            default:
                throw new InvalidOperationException($"Unexpected ScalarStatus: {result.Status}");
        }
    }

    // ── ExecuteScalarOrNullAsync ─────────────────────────────────────────────
    // Returns null for no rows or DBNull. Never throws for data absence.

    public ValueTask<T?> ExecuteScalarOrNullAsync<T>(CommandType commandType = CommandType.Text)
    {
        return ExecuteScalarOrNullAsync<T>(ExecutionType.Read, commandType, CancellationToken.None);
    }

    public ValueTask<T?> ExecuteScalarOrNullAsync<T>(CommandType commandType, CancellationToken cancellationToken)
    {
        return ExecuteScalarOrNullAsync<T>(ExecutionType.Read, commandType, cancellationToken);
    }

    public ValueTask<T?> ExecuteScalarOrNullAsync<T>(ExecutionType executionType,
        CommandType commandType = CommandType.Text)
    {
        return ExecuteScalarOrNullAsync<T>(executionType, commandType, CancellationToken.None);
    }

    public async ValueTask<T?> ExecuteScalarOrNullAsync<T>(ExecutionType executionType, CommandType commandType,
        CancellationToken cancellationToken)
    {
        var result = await ExecuteScalarCore<T>(executionType, commandType, cancellationToken)
            .ConfigureAwait(false);
        return result.Value;
    }

    // ── TryExecuteScalarAsync ───────────────────────────────────────────────
    // Returns ScalarResult<T> with unambiguous Status. Never throws for data absence.

    public ValueTask<ScalarResult<T>> TryExecuteScalarAsync<T>(CommandType commandType = CommandType.Text)
    {
        return TryExecuteScalarAsync<T>(ExecutionType.Read, commandType, CancellationToken.None);
    }

    public ValueTask<ScalarResult<T>> TryExecuteScalarAsync<T>(CommandType commandType,
        CancellationToken cancellationToken)
    {
        return TryExecuteScalarAsync<T>(ExecutionType.Read, commandType, cancellationToken);
    }

    public ValueTask<ScalarResult<T>> TryExecuteScalarAsync<T>(ExecutionType executionType,
        CommandType commandType = CommandType.Text)
    {
        return TryExecuteScalarAsync<T>(executionType, commandType, CancellationToken.None);
    }

    public ValueTask<ScalarResult<T>> TryExecuteScalarAsync<T>(ExecutionType executionType, CommandType commandType,
        CancellationToken cancellationToken)
    {
        return ExecuteScalarCore<T>(executionType, commandType, cancellationToken);
    }

    // ── Core scalar implementation ──────────────────────────────────────────
    // Reader-based: uses ExecuteReaderAsync, reads exactly one row/one column.
    // Never calls provider ExecuteScalar (avoids TimesTen/ODBC quirks).

    private async ValueTask<ScalarResult<T>> ExecuteScalarCore<T>(
        ExecutionType executionType, CommandType commandType, CancellationToken cancellationToken)
    {
        if (executionType == ExecutionType.Write &&
            _context.ReadWriteMode == ReadWriteMode.ReadOnly)
        {
            throw new ReadOnlyContextException("Write operations are not supported in read-only mode.");
        }

        await using var reader = await ExecuteReaderAsync(executionType, commandType, cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync().ConfigureAwait(false))
        {
            return new ScalarResult<T>(ScalarStatus.None, default);
        }

        var targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        // ODP.NET 21 returns a TIMESTAMP WITH TIME ZONE's wall time from GetValue; read its offset.
        var value = targetType == typeof(DateTimeOffset) && DefaultCoercionOptions.OffsetTimestampDataTypeName is { } offsetType
            ? OffsetTimestampFieldReader.Read(reader, 0, offsetType)
            : reader.GetValue(0);

        if (Utils.IsNullOrDbNull(value))
        {
            return new ScalarResult<T>(ScalarStatus.Null, default);
        }

        if (typeof(T) == typeof(object))
        {
            return new ScalarResult<T>(ScalarStatus.Value, (T)value);
        }

        var coerced = (T?)TypeCoercionHelper.Coerce(value, reader.GetFieldType(0), targetType,
            DefaultCoercionOptions);
        return new ScalarResult<T>(ScalarStatus.Value, coerced);
    }

    public ValueTask<ITrackedReader> ExecuteReaderAsync(CommandType commandType = CommandType.Text)
    {
        return ExecuteReaderAsync(ExecutionType.Read, commandType, CancellationToken.None);
    }

    public ValueTask<ITrackedReader> ExecuteReaderAsync(CommandType commandType, CancellationToken cancellationToken)
    {
        return ExecuteReaderAsync(ExecutionType.Read, commandType, cancellationToken);
    }

    public ValueTask<ITrackedReader> ExecuteReaderAsync(ExecutionType executionType,
        CommandType commandType = CommandType.Text)
    {
        return ExecuteReaderAsync(executionType, commandType, CancellationToken.None);
    }

    public async ValueTask<ITrackedReader> ExecuteReaderAsync(ExecutionType executionType, CommandType commandType,
        CancellationToken cancellationToken)
    {
        return await ExecuteReaderAsyncInternal(executionType, commandType, cancellationToken, singleRow: false)
            .ConfigureAwait(false);
    }

    // Optimized single-row reader to hint providers/ADO.NET for minimal result shape
    public ValueTask<ITrackedReader> ExecuteReaderSingleRowAsync(CancellationToken cancellationToken = default)
    {
        return ExecuteReaderSingleRowAsync(ExecutionType.Read, cancellationToken);
    }

    public async ValueTask<ITrackedReader> ExecuteReaderSingleRowAsync(ExecutionType executionType,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteReaderAsyncInternal(executionType, CommandType.Text, cancellationToken, singleRow: true)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The reader gateway hydration uses (DEC-013): <see cref="CommandBehavior.SequentialAccess"/>
    /// where the dialect asks for it, since the compiled mapper reads each column once, in order.
    /// </summary>
    internal ValueTask<ITrackedReader> ExecuteReaderForHydrationAsync(bool singleRow,
        CancellationToken cancellationToken, ExecutionType executionType = ExecutionType.Read) =>
        ExecuteReaderAsyncInternal(executionType, CommandType.Text, cancellationToken, singleRow,
            sequentialAccess: _dialect is SqlDialect { HydratesWithSequentialAccess: true });

    private async ValueTask<ITrackedReader> ExecuteReaderAsyncInternal(
        ExecutionType executionType,
        CommandType commandType,
        CancellationToken cancellationToken,
        bool singleRow,
        bool sequentialAccess = false)
    {
        var operationKind = commandType == CommandType.StoredProcedure ? DbOperationKind.Unknown : DbOperationKind.Query;
        if (executionType == ExecutionType.Write)
        {
            // A write that returns a result set (generated-key retrieval) is still a write: reject
            // it on a read-only context with the same exception type as every other write path.
            if (_context.ReadWriteMode == ReadWriteMode.ReadOnly)
            {
                throw new ReadOnlyContextException("Write operations are not supported in read-only mode.");
            }

            _context.AssertIsWriteConnection();
        }
        else
        {
            _context.AssertIsReadConnection();
        }

        ITrackedConnection? conn = null;
        DbCommand? cmd = null;
        ILockerAsync? connectionLocker = null;
        ILockerAsync? contextLocker = null;
        ILockerAsync? singleConnectionTxGate = null;
        var metrics = GetMetricsCollector(executionType);
        var startTimestamp = metrics?.CommandStarted(_parameters.Count) ?? 0;
        using var activity = StartActivity("ExecuteReader");
        var lockTransferred = false;
        var commandFailed = false;
        try
        {
            var isTransaction = _context is ITransactionContext;

            // DbMode.SingleConnection: a read through the context while a transaction is open on
            // the shared connection is rejected (it would run outside that transaction, or be
            // silently enlisted in it). Otherwise the reader holds the gate for its lifetime, so
            // a transaction can't begin underneath it; writes through this path (e.g. the
            // compound INSERT ...; SELECT create) wait their turn exactly as ExecuteNonQueryAsync's do.
            singleConnectionTxGate = GetSingleConnectionTransactionGateForOrdinaryOp(isTransaction);
            if (singleConnectionTxGate != NoOpAsyncLocker.Instance)
            {
                if (executionType == ExecutionType.Read && _context is DatabaseContext singleConnectionContext)
                {
                    singleConnectionContext.ThrowIfSingleConnectionTransactionOpen();
                }

                await singleConnectionTxGate.LockAsync(cancellationToken).ConfigureAwait(false);
            }

            var acquiringContextLocker = _context.GetLock();
            if (acquiringContextLocker != NoOpAsyncLocker.Instance)
            {
                await acquiringContextLocker.LockAsync(cancellationToken).ConfigureAwait(false);
            }

            // Assigned only once held: a transaction hands every caller the same locker, so
            // releasing it after a failed LockAsync released the holder's lock (REV-041).
            contextLocker = acquiringContextLocker;

            var isShared = ShouldUseSharedConnection(_context, executionType, isTransaction);
            conn = await GetConnectionAsync(executionType, isShared, cancellationToken).ConfigureAwait(false);
            RetainIfRequested(conn, isTransaction);
            connectionLocker = conn.GetLock();
            await connectionLocker.LockAsync(cancellationToken).ConfigureAwait(false);
            cmd = await PrepareAndCreateCommandAsync(conn, commandType, executionType, cancellationToken)
                .ConfigureAwait(false);

            // unless the databaseContext is in a transaction or SingleConnection mode,
            // a new connection is returned for every READ operation, therefore, we
            // are going to set the connection to close and dispose when the reader is
            // closed. This prevents leaking
            var isSingleConnection = _context.ConnectionMode == DbMode.SingleConnection;
            var closesConnectionAfterRead = !(isTransaction || isSingleConnection || (PinnedConnection != null) ||
                                              ReferenceEquals(conn, _connectionHold));
            // A dialect whose provider mishandles CloseConnection (DuckDB) gets a plain reader;
            // TrackedReader still closes the connection, after disposing the reader and command.
            var useCloseConnectionBehavior = closesConnectionAfterRead &&
                                             (_dialect is not SqlDialect readerDialect ||
                                              readerDialect.SupportsCloseConnectionReaderBehavior);
            var behavior = useCloseConnectionBehavior
                ? (singleRow ? CommandBehavior.CloseConnection | CommandBehavior.SingleRow : CommandBehavior.CloseConnection)
                : (singleRow ? CommandBehavior.SingleRow : CommandBehavior.Default);
            if (sequentialAccess)
            {
                behavior |= CommandBehavior.SequentialAccess;
            }

            var dr = await cmd.ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false);
            if (_dialect is SqlDialect { UnreadableColumnTypes: { } unreadableTypes } &&
                FindUnreadableColumn(dr, unreadableTypes) is { } unreadable)
            {
                // The provider can't read this column (Access's Date/Time Extended through OLE DB): refuse before any value is
                // read, by name. The provider reader holds the connection, so it is closed first; the cleanup below does the rest.
                await dr.DisposeAsync().ConfigureAwait(false);
                commandFailed = true;
                metrics?.CommandFailed(startTimestamp);
                activity?.SetStatus(ActivityStatusCode.Error);
                var refusal = new DataMappingException(unreadable, _dialect.DatabaseType);
                AddSanitizedExceptionEvent(activity, refusal);
                throw refusal;
            }

            metrics?.CommandSucceeded(startTimestamp, 0);
            Interlocked.Increment(ref _activeReaders);
            var readerProfile = _dialect is SqlDialect profileDialect
                ? profileDialect.GetReaderProfile(operationKind, CreateReadFailureTranslatorFor)
                : new ReaderDialectProfile(CreateReadFailureTranslator(_dialect, operationKind), null, null,
                    DefaultCoercionOptions);
            var trackedReader = new TrackedReader(
                dr,
                conn,
                connectionLocker,
                closesConnectionAfterRead,
                readerProfile,
                cmd,
                metrics,
                this,
                contextLocker,
                singleConnectionTxGate == NoOpAsyncLocker.Instance ? null : singleConnectionTxGate,
                _dialect is SqlDialect { ReadsInt64ThroughGetValue: true },
                _dialect is SqlDialect { ReportsOutOfRangeDecimalAsNull: true })
            {
                IsSequentialAccess = sequentialAccess
            };
            cmd = null;
            singleConnectionTxGate = null; // TrackedReader owns it until the reader is disposed
            lockTransferred = true; // TrackedReader now owns both the connection and context locks

            // A transaction's context lock now guards a reader that stays open for as long as
            // the caller iterates it. Mark it so any further command, commit or rollback on the
            // transaction fails fast instead of deadlocking (see ReusableAsyncLocker.MarkHeldByActiveReader).
            if (contextLocker is ReusableAsyncLocker readerAwareLocker)
            {
                readerAwareLocker.MarkHeldByActiveReader();
            }

            if (activity != null)
            {
                activity.SetStatus(ActivityStatusCode.Ok);
            }

            return trackedReader;
        }
        catch (OperationCanceledException)
        {
            commandFailed = true;
            metrics?.CommandCancelled(startTimestamp);
            activity?.SetStatus(ActivityStatusCode.Error, "Canceled");
            throw;
        }
        catch (Exception ex) when (ex is not DatabaseException && IsCancellation(ex, cancellationToken))
        {
            commandFailed = true;
            throw CommandCanceled(ex, metrics, startTimestamp, activity, cancellationToken);
        }
        catch (Exception ex) when (ex is not DatabaseException && IsTimeout(ex))
        {
            commandFailed = true;
            throw CommandTimedOut(ex, metrics, startTimestamp, activity, operationKind);
        }
        catch (OverflowException ex) when (_dialect is SqlDialect { DecodesResultRowsAtExecute: true })
        {
            // TYPE-008: this provider decodes every result row while executing, so a stored value
            // its .NET type can't hold fails here rather than in Read or a getter.
            commandFailed = true;
            metrics?.CommandFailed(startTimestamp);
            activity?.SetStatus(ActivityStatusCode.Error);
            var mapping = new DataMappingException(
                $"Could not read the query's rows: a stored value can't be converted to its .NET type ({ex.Message})",
                SupportedDatabase.Unknown, ex);
            AddSanitizedExceptionEvent(activity, mapping);
            throw mapping;
        }
        catch (Exception ex) when (ex is not DatabaseException)
        {
            commandFailed = true;
            if (CommandFailed(ex, metrics, startTimestamp, activity, operationKind) is { } translated)
            {
                throw translated;
            }

            throw;
        }
        finally
        {
            // lockTransferred is only ever set true on the success path, after every catch block
            // above that could set commandFailed has already been passed — the two are mutually
            // exclusive by construction, so conn is always still SqlContainer-owned here when
            // commandFailed is true.
            if (commandFailed && executionType == ExecutionType.Write)
            {
                // The caller's token may be the reason the write failed; the compensating rollback must
                // still run, or the provider's implicit transaction and its locks stay on the pooled connection.
                await TryRollBackFailedWriteAsync(conn).ConfigureAwait(false);
            }

            // On success (lockTransferred), TrackedReader owns the connection — pass null.
            // On failure, pass the actual connection so Cleanup can dispose it.
            Cleanup(cmd, lockTransferred ? null : conn);

            // Locks are released last, so the connection stays guarded through the rollback and cleanup.
            // If they weren't transferred to the TrackedReader, they are released here.
            if (!lockTransferred)
            {
                await ReleaseLockBestEffortAsync(connectionLocker, _logger, "connection lock").ConfigureAwait(false);
                await ReleaseLockBestEffortAsync(contextLocker, _logger, "context lock").ConfigureAwait(false);
            }

            await ReleaseLockBestEffortAsync(singleConnectionTxGate, _logger, "single-connection transaction gate")
                .ConfigureAwait(false);
        }
    }

    // The message for the first column of the result whose provider data type the dialect cannot read (UnreadableColumnTypes),
    // or null. Only the schema is consulted; no value is read.
    private static string? FindUnreadableColumn(DbDataReader reader, IReadOnlyDictionary<string, string> unreadable)
    {
        for (var i = 0; i < reader.FieldCount; i++)
        {
            if (unreadable.TryGetValue(reader.GetDataTypeName(i), out var reason))
            {
                return $"Column '{reader.GetName(i)}' is {reason}.";
            }
        }

        return null;
    }

    public void AddParameters(IEnumerable<DbParameter> list)
    {
        if (list != null)
        {
            foreach (var p in list)
            {
                AddParameter(p);
            }
        }
    }

    public void AddParameters(IList<DbParameter> list)
    {
        if (list == null)
        {
            return;
        }

        // Optimize for the common case of monolithic binders
        for (var i = 0; i < list.Count; i++)
        {
            AddParameter(list[i]);
        }
    }

    private async ValueTask<DbCommand> PrepareAndCreateCommandAsync(
        ITrackedConnection conn,
        CommandType commandType,
        ExecutionType executionType,
        CancellationToken cancellationToken)
    {
        var traceTimings = _logger.IsEnabled(LogLevel.Debug);
        long tStart = 0;
        long tOpened = 0;
        long tCmdText = 0;
        long tCmdCreated = 0;
        long tParamsAdded = 0;
        long tPrepared = 0;
        if (traceTimings)
        {
            tStart = Stopwatch.GetTimestamp();
        }

        if (commandType == CommandType.TableDirect)
        {
            throw new NotSupportedException("TableDirect isn't supported.");
        }

        if (_query.Length == 0)
        {
            throw new InvalidOperationException("SQL query is empty.");
        }

        await OpenConnectionAsync(conn, cancellationToken).ConfigureAwait(false);
        if (traceTimings)
        {
            tOpened = Stopwatch.GetTimestamp();
        }

        // Performance optimization: cache command text to avoid repeated Query.ToString() calls
        string cmdText;
        if (commandType == CommandType.StoredProcedure)
        {
            cmdText = WrapForStoredProc(executionType, true);
        }
        else if (_cachedCommandText != null && _cachedCommandTextVersion == _query.Version)
        {
            // Reuse cached command text - huge win for template reuse patterns
            cmdText = _cachedCommandText;
        }
        else
        {
            cmdText = RenderCommandText();
        }

        if (traceTimings)
        {
            tCmdText = Stopwatch.GetTimestamp();
        }

        var cmd = CreateRawCommand(conn);
        if (traceTimings)
        {
            tCmdCreated = Stopwatch.GetTimestamp();
        }

        // Stored procedures are wrapped into provider-specific text (EXEC/CALL/etc.)
        // so we always execute as CommandType.Text for consistent behavior across providers.
        cmd.CommandType = CommandType.Text;

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug("Executing SQL: {Sql}", cmdText);
        }

        if (_parameters.Count > 0 && _logger.IsEnabled(LogLevel.Debug))
        {
            // SECURITY: Never log parameter values - they may contain credentials, tokens, PII
            // Log only metadata: name, type, direction
            using var paramDump = new SqlQueryBuilder();
            var index = 0;
            foreach (var (_, param) in _parameters)
            {
                if (index++ > 0)
                {
                    paramDump.Append(", ");
                }

                var dirInfo = param.Direction != ParameterDirection.Input ? $" {param.Direction}" : "";
                paramDump.Append(param.ParameterName);
                paramDump.Append(':');
                paramDump.Append(param.DbType.ToString());
                paramDump.Append(dirInfo);
            }

            _logger.LogDebug("Parameters: {Parameters}", paramDump.ToString());
        }

        cmd.CommandText = cmdText;
        // Bind parameters consistently with CreateCommand
        AddParametersToCommand(cmd);
        if (_dialect is SqlDialect validatingExecDialect)
        {
            validatingExecDialect.PrepareCommandParameters(cmd);
            validatingExecDialect.ValidateCommandParameters(cmd);
        }

        if (ArrayBindRowCount.HasValue && _dialect is SqlDialect arrayBindDialect)
        {
            arrayBindDialect.ConfigureArrayBinding(cmd, ArrayBindRowCount.Value);
        }

        // WRT-006: a dialect may move values out of the command first (Informix BLOB/CLOB staging).
        if (_dialect is SqlDialect { PreparesCommands: true } preparingDialect)
        {
            await preparingDialect.PrepareCommandAsync(cmd, cancellationToken).ConfigureAwait(false);
        }

        if (traceTimings)
        {
            tParamsAdded = Stopwatch.GetTimestamp();
        }

        // Apply per-text prepare logic
        MaybePrepareCommand(cmd, conn, executionType);
        if (traceTimings)
        {
            tPrepared = Stopwatch.GetTimestamp();
        }

        if (traceTimings)
        {
            var openUs = TicksToMicroseconds(tOpened - tStart);
            var textUs = TicksToMicroseconds(tCmdText - tOpened);
            var cmdUs = TicksToMicroseconds(tCmdCreated - tCmdText);
            var paramsUs = TicksToMicroseconds(tParamsAdded - tCmdCreated);
            var prepareUs = TicksToMicroseconds(tPrepared - tParamsAdded);
            var totalUs = TicksToMicroseconds(tPrepared - tStart);
            _logger.LogDebug(
                "SQL timing [{ExecutionType}/{CommandType}] params={ParamCount} open={OpenUs:0.000}us text={TextUs:0.000}us cmd={CmdUs:0.000}us params={ParamsUs:0.000}us prepare={PrepareUs:0.000}us total={TotalUs:0.000}us",
                executionType,
                commandType,
                _parameters.Count,
                openUs,
                textUs,
                cmdUs,
                paramsUs,
                prepareUs,
                totalUs);
        }

        return cmd;
    }

    /// <summary>
    /// Applies prepare logic: prepares once per connection per SQL text,
    /// with fallback to disable prepare on provider failures.
    /// </summary>
    private void MaybePrepareCommand(DbCommand cmd, ITrackedConnection conn, ExecutionType executionType)
    {
        var shouldPrepare = ComputeEffectivePrepareSettings();

        if (!shouldPrepare || conn.LocalState.PrepareDisabled)
        {
            return;
        }

        var sqlText = cmd.CommandText;
        if (conn.LocalState.IsAlreadyPreparedForShape(sqlText))
        {
            return;
        }

        if (_dialect is SqlDialect { PreparesMultiStatementCommands: false } &&
            SqlStatementScanner.HasMultipleStatements(sqlText))
        {
            return;
        }

        try
        {
            cmd.Prepare();
            GetMetricsCollector(executionType)?.RecordPreparedStatement();
            var (added, evicted) = conn.LocalState.MarkShapePrepared(sqlText);
            if (added)
            {
                GetMetricsCollector(executionType)?.RecordStatementCached();
                if (evicted > 0)
                {
                    GetMetricsCollector(executionType)?.RecordStatementEvicted(evicted);
                }
            }
        }
        catch (Exception ex)
        {
            if (_dialect.ShouldDisablePrepareOn(ex))
            {
                conn.LocalState.DisablePrepare();
                _logger?.LogDebug(ex,
                    "Disabled prepare for connection due to provider exception: {ExceptionType}",
                    ex.GetType().Name);
            }
            else
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Computes the effective prepare setting based on configuration overrides and dialect defaults
    /// </summary>
    private bool ComputeEffectivePrepareSettings()
    {
        // Hard veto from dialect (e.g. MySQL max_prepared_stmt_count exhaustion).
        // Overrides configuration — retrying after server exhaustion only makes things worse.
        if (_dialect.IsPrepareExhausted)
        {
            return false;
        }

        return _context.PrepareMode switch
        {
            CommandPrepareMode.Always => true,
            CommandPrepareMode.Never => false,
            _ => _dialect.PrepareStatements // Auto: use dialect recommendation
        };
    }

    // Backward-compatible helper for tests using reflection to invoke a simplified prepare
    // signature. Intentionally minimal: the public execution paths perform full preparation.
    private Task PrepareCommandAsync(DbCommand _)
    {
        return Task.CompletedTask;
    }

    // TEST-001 discovery: PoolSaturatedException and ModeContentionException are deliberately
    // NOT part of the DatabaseException hierarchy (a catch (DatabaseException) will not catch
    // them) and must propagate to the caller as themselves. Both extend TimeoutException directly, so without this exclusion the
    // ex is not DatabaseException && IsTimeout(ex) catch clause below treats them as a raw
    // provider timeout and silently translates them into CommandTimeoutException whenever they
    // originate from inside an actual command execution (as opposed to, e.g., BeginTransaction,
    // which never reaches this code path) — destroying the documented type-identity contract.
    // The translators' check (DRY-017): it walks the inner exceptions, so a provider timeout wrapped
    // as Npgsql wraps a client-side CommandTimeout is counted as the CommandTimeoutException it becomes.
    private static bool IsTimeout(Exception exception) =>
        exception is not (PoolSaturatedException or ModeContentionException) &&
        pengdows.crud.exceptions.translators.DbExceptionTranslationSupport.LooksLikeTimeout(exception);

    // G5 (CONCURRENCY.md): confirmed live against a real SQL Server container that cancelling a
    // command genuinely stops it on the server, but Microsoft.Data.SqlClient reports that as its
    // own SqlException ("...Operation cancelled by user.") rather than a real
    // OperationCanceledException -- silently breaking the documented contract that cancellation
    // is never wrapped. Gated on the caller's own token actually being canceled (not just the
    // exception's wording) so a provider exception that happens to use similar phrasing for an
    // unrelated reason is never misreported as this caller's own cancellation.
    private static bool IsCancellation(Exception exception, CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested &&
        pengdows.crud.exceptions.translators.DbExceptionTranslationSupport.LooksLikeCancellation(exception);

    /// <summary>
    /// Known non-<see cref="DbException"/> provider exception types that must still be routed
    /// through translation. Checked by full type name rather than a hard type reference so this
    /// project never takes a compile-time dependency on the provider assembly.
    /// </summary>
    private static readonly string[] KnownNonDbExceptionProviderExceptionTypeNames =
    {
        // AdoNetCore.AseClient's AseException (Sybase ASE) derives from SystemException
        // directly, not DbException — see SybaseExceptionTranslator.cs.
        "AdoNetCore.AseClient.AseException"
    };

    /// <summary>
    /// Whether an exception looks like a database provider error worth translating into the
    /// typed <see cref="DatabaseException"/> hierarchy, as opposed to an unrelated application
    /// exception that happened to be thrown during command execution.
    /// </summary>
    /// <remarks>
    /// This deliberately checks type identity, not structural shape: treating any exception that
    /// exposes a property named "Number"/"SqlState"/"NativeError" (or an "Errors" collection) as
    /// provider-originated would misclassify an unrelated application exception that merely
    /// happens to expose a similarly-named property — discarding its real type and mistaking an
    /// application bug for a database failure to a caller doing <c>catch (DatabaseException)</c>.
    /// Almost every real ADO.NET provider's exception type derives from <see cref="DbException"/>;
    /// the only known exception is checked explicitly via
    /// <see cref="KnownNonDbExceptionProviderExceptionTypeNames"/>.
    /// </remarks>
    private static bool LooksLikeProviderException(Exception exception, ISqlDialect dialect)
    {
        if (exception is DbException || dialect is SqlDialect sqlDialect && sqlDialect.IsProviderValueRefusal(exception))
        {
            return true;
        }

        var typeName = exception.GetType().FullName;
        return typeName != null && Array.IndexOf(KnownNonDbExceptionProviderExceptionTypeNames, typeName) >= 0;
    }

    // The failure handling ExecuteNonQueryAsync and ExecuteReaderAsyncInternal share (DRY-017): each
    // records the metrics and the activity and returns what to throw, so the catch keeps its throw.

    private DatabaseException CommandTimedOut(Exception ex, MetricsCollector? metrics, long startTimestamp,
        Activity? activity, DbOperationKind operationKind)
    {
        metrics?.CommandTimedOut(startTimestamp);
        activity?.SetStatus(ActivityStatusCode.Error, "Timeout");
        var translated = TranslateDatabaseException(ex, operationKind);
        AddSanitizedExceptionEvent(activity, translated);
        return translated;
    }

    // Mirrors CommandTimedOut, but produces the real OperationCanceledException the documented
    // contract promises (see IsCancellation above) instead of a DatabaseException -- the provider
    // exception becomes the InnerException, so nothing about the original error is lost.
    private OperationCanceledException CommandCanceled(Exception ex, MetricsCollector? metrics,
        long startTimestamp, Activity? activity, CancellationToken cancellationToken)
    {
        metrics?.CommandCancelled(startTimestamp);
        activity?.SetStatus(ActivityStatusCode.Error, "Canceled");
        var canceled = new OperationCanceledException(
            "The operation was canceled; the provider reported it as a non-cancellation exception (see InnerException).",
            ex, cancellationToken);
        AddSanitizedExceptionEvent(activity, canceled);
        return canceled;
    }

    // The translated provider failure, or null for an exception that isn't the provider's, which
    // propagates as itself.
    private DatabaseException? CommandFailed(Exception ex, MetricsCollector? metrics, long startTimestamp,
        Activity? activity, DbOperationKind operationKind)
    {
        metrics?.CommandFailed(startTimestamp);
        activity?.SetStatus(ActivityStatusCode.Error);
        if (!LooksLikeProviderException(ex, _context.GetDialect()))
        {
            metrics?.RecordDbError(_context.GetDialect().ClassifyException(ex));
            AddSanitizedExceptionEvent(activity, ex);
            return null;
        }

        var translated = TranslateDatabaseException(ex, operationKind);
        metrics?.RecordDbError(ClassifyTranslatedException(translated));
        AddSanitizedExceptionEvent(activity, translated);
        return translated;
    }

    // The translated provider failure, or null for an exception that isn't the provider's (or is already
    // translated). Lets the transaction paths, which open and begin outside a command, surface the same types.
    internal static DatabaseException? TranslateProviderFailure(ISqlDialect dialect, Exception exception,
        DbOperationKind operationKind) =>
        exception is not DatabaseException && LooksLikeProviderException(exception, dialect)
            ? TranslateDatabaseException(dialect, exception, operationKind)
            : null;

    private DatabaseException TranslateDatabaseException(Exception exception, DbOperationKind operationKind)
    {
        return TranslateDatabaseException(_dialect, exception, operationKind);
    }

    private static DatabaseException TranslateDatabaseException(ISqlDialect dialect, Exception exception,
        DbOperationKind operationKind) =>
        ExceptionTranslatorRegistry.Get(dialect.DatabaseType).Translate(dialect, exception, operationKind);

    private static readonly Func<SqlDialect, DbOperationKind, Func<Exception, Exception?>> CreateReadFailureTranslatorFor =
        static (dialect, kind) => CreateReadFailureTranslator(dialect, kind);

    // A provider failure while a reader reads becomes the database exception it means; anything else
    // passes through. Depends only on the dialect and kind, so SqlDialect keeps one (PERF-022).
    private static Func<Exception, Exception?> CreateReadFailureTranslator(ISqlDialect dialect, DbOperationKind kind) =>
        readFailure => readFailure is not DatabaseException && LooksLikeProviderException(readFailure, dialect)
            ? TranslateDatabaseException(dialect, readFailure, kind)
            : null;

    private static DbErrorCategory ClassifyTranslatedException(DatabaseException exception)
    {
        return exception switch
        {
            DeadlockException => DbErrorCategory.Deadlock,
            SerializationConflictException => DbErrorCategory.SerializationFailure,
            ConstraintViolationException => DbErrorCategory.ConstraintViolation,
            CommandTimeoutException => DbErrorCategory.Timeout,
            AmbiguousResultException => DbErrorCategory.AmbiguousResult,
            _ => DbErrorCategory.Unknown
        };
    }

    // The statement text without copying it again: the rendered command text when current, which
    // has the same leading keywords (PERF-018).
    private string RenderedOrQueryText() =>
        (_cachedCommandText != null && _cachedCommandTextVersion == _query.Version) ? _cachedCommandText : _query.ToString();

    private DbOperationKind DetermineOperationKind(CommandType commandType, ExecutionType executionType)
    {
        if (commandType == CommandType.StoredProcedure)
        {
            return executionType == ExecutionType.Write ? DbOperationKind.Unknown : DbOperationKind.Query;
        }

        // The leading keyword, read in place: copying the statement for this cost a full copy of
        // every write's text (PERF-018).
        var sql = _query.AsSpan().TrimStart();
        if (sql.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) ||
            sql.StartsWith("MERGE", StringComparison.OrdinalIgnoreCase) ||
            sql.StartsWith("UPSERT", StringComparison.OrdinalIgnoreCase))
        {
            return DbOperationKind.Insert;
        }

        if (sql.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase))
        {
            return DbOperationKind.Update;
        }

        if (sql.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase))
        {
            return DbOperationKind.Delete;
        }

        return executionType == ExecutionType.Write ? DbOperationKind.Unknown : DbOperationKind.Query;
    }

    /// <summary>
    /// Detects a DDL statement by leading keyword, for dialects that need
    /// <see cref="SqlDialect.ResetConnectionPoolForDdl"/> called before executing one. Only
    /// meaningful for that hook — not used for exception-message operation-kind labeling
    /// (<see cref="DetermineOperationKind"/> is separate and unaffected).
    /// </summary>
    private static bool IsDdlStatement(ReadOnlySpan<char> sql)
    {
        // Read in place: this runs before the command text is rendered, so a string here copied
        // every Firebird write (PERF-018).
        var trimmed = sql.TrimStart();
        return trimmed.StartsWith("CREATE", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("DROP", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("ALTER", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("TRUNCATE", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldUseSharedConnection(IExecutionContext context, ExecutionType executionType,
        bool isTransaction)
    {
        if (isTransaction)
        {
            return true;
        }

        return context.ConnectionMode switch
        {
            DbMode.SingleConnection => true,
            _ => false
        };
    }

    // CORE-024: bounds for what StartActivity/AddSanitizedExceptionEvent record. db.statement is
    // parameterized SQL by default, but a caller can append raw literals via Query directly, and
    // nothing previously stopped a pathologically large custom statement from ballooning trace
    // storage. Provider exception messages can carry server names, connection internals, or SQL
    // fragments; a full exception.ToString() (a stack trace) is the worst offender for that and
    // belongs in logs, not a trace tag, so it is not recorded here at all.
    //
    // For this same reason, every catch block calls activity.SetStatus(ActivityStatusCode.Error)
    // with NO description on a real command failure — never ex.Message/translated.Message. The
    // bounded, truncated exception.message event tag added by AddSanitizedExceptionEvent already
    // carries that diagnostic information; passing the raw message to SetStatus as well would
    // bypass this bound entirely via a second, independent path.
    private const int MaxTelemetryStatementLength = 4000;
    private const int MaxTelemetryMessageLength = 1000;

    /// <summary>
    /// DbMode.SingleConnection shares one physical connection across the entire context. A
    /// transaction holds this gate for its whole lifetime (see
    /// <c>TransactionContext.AcquireSingleConnectionTransactionGate</c>); an ordinary
    /// non-transactional write acquires it briefly, so it waits behind an active transaction
    /// instead of being absorbed into its uncommitted scope, and an ordinary reader holds it for
    /// the reader's lifetime (a read while a transaction is open is rejected instead — see
    /// <c>DatabaseContext.ThrowIfSingleConnectionTransactionOpen</c>). A no-op for
    /// transaction-scoped calls (the transaction already holds it — re-acquiring the same
    /// non-reentrant semaphore would deadlock) and for every other mode.
    /// </summary>
    private ILockerAsync GetSingleConnectionTransactionGateForOrdinaryOp(bool isTransaction)
    {
        if (isTransaction || _context is not DatabaseContext dbContext)
        {
            return NoOpAsyncLocker.Instance;
        }

        return dbContext.GetSingleConnectionTransactionGate();
    }

    private Activity? StartActivity(string operationName)
    {
        var activity = ActivitySource.StartActivity(operationName, ActivityKind.Client);
        if (activity != null)
        {
            activity.SetTag("db.system", _context.Product.ToString().ToLowerInvariant());
            activity.SetTag("db.name", _context.Name);
            // Only the kept prefix is copied: a large statement was copied whole first (PERF-018).
            var statement = _query.AsSpan();
            activity.SetTag("db.statement", statement.Length <= MaxTelemetryStatementLength
                ? _query.ToString()
                : string.Concat(statement[..MaxTelemetryStatementLength], "...(truncated)"));
            activity.SetTag("db.operation", operationName);
            activity.SetTag("pengdows.context_id", _context.RootId.ToString());
        }
        return activity;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (value == null || value.Length <= maxLength)
        {
            return value;
        }

        return string.Concat(value.AsSpan(0, maxLength), "...(truncated)");
    }

    /// <summary>
    /// Records a sanitized "exception" activity event: type and a truncated message only.
    /// Deliberately omits exception.stacktrace — see the remarks on MaxTelemetryStatementLength
    /// above for why (CORE-024).
    /// </summary>
    private static void AddSanitizedExceptionEvent(Activity? activity, Exception ex)
    {
        if (activity == null)
        {
            return;
        }

        activity.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
        {
            { "exception.type", ex.GetType().FullName },
            { "exception.message", Truncate(ex.Message, MaxTelemetryMessageLength) }
        }));
    }

    /// <summary>
    /// A connection held for a sequence of commands outside a transaction (GEN-001). When set, every
    /// execution on this container uses it and none releases it: the lease owns and releases it.
    /// </summary>
    internal connection.PinnedConnectionLease? PinnedConnection
    {
        get => _connectionHold as connection.PinnedConnectionLease;
        set => _connectionHold = value;
    }

    // Either the PinnedConnection lease or a connection this container retained (DEC-014); one field,
    // so a container is no larger for either.
    private object? _connectionHold;

    /// <summary>
    /// DEC-014: when set, the first execution outside a transaction keeps the connection it used
    /// instead of releasing it, so a follow-up command (a generated-id fallback query) can run on it
    /// without a lease taken up front for the rare case. The caller either adopts it
    /// (<see cref="AdoptRetainedConnection"/>) or lets disposal release it.
    /// </summary>
    internal bool RetainsConnection { get; set; }

    private ITrackedConnection? RetainedConnection => _connectionHold as ITrackedConnection;

    private void RetainIfRequested(ITrackedConnection conn, bool isTransaction)
    {
        if (RetainsConnection && !isTransaction && _connectionHold == null)
        {
            _connectionHold = conn;
        }
    }

    /// <summary>
    /// Hands the retained connection over as a lease the caller disposes; null when nothing was
    /// retained (a transaction's connection, or no execution yet).
    /// </summary>
    internal connection.PinnedConnectionLease? AdoptRetainedConnection()
    {
        if (_connectionHold is not ITrackedConnection conn || _context is not IInternalConnectionProvider provider)
        {
            return null; // anything retained stays with the container, which releases it on disposal
        }

        _connectionHold = null;
        return connection.PinnedConnectionLease.Adopt(provider, conn);
    }

    private void ReleaseRetainedConnection()
    {
        if (_connectionHold is ITrackedConnection conn)
        {
            _connectionHold = null;
            _context.CloseAndDisposeConnection(conn);
        }
    }

    private ITrackedConnection GetConnection(ExecutionType executionType, bool isShared)
    {
        if (PinnedConnection != null)
        {
            return PinnedConnection.Connection;
        }

        if (_context is not IInternalConnectionProvider provider)
        {
            throw new InvalidOperationException("IExecutionContext must provide internal connection access.");
        }

        return provider.GetConnection(executionType, isShared);
    }

    /// <summary>
    /// Async counterpart of <see cref="GetConnection"/> -- genuinely awaits pool-slot
    /// acquisition instead of blocking the calling thread. Used by every async execution path
    /// below (ExecuteReaderAsyncInternal, ExecuteNonQueryAsync, etc.) in place of the
    /// synchronous <see cref="GetConnection"/>. See AsyncConnectionAcquisitionTests for the
    /// regression this exists to prevent (sync-over-async CLR ThreadPool starvation).
    /// </summary>
    private ValueTask<ITrackedConnection> GetConnectionAsync(ExecutionType executionType, bool isShared,
        CancellationToken cancellationToken)
    {
        if (PinnedConnection != null)
        {
            return ValueTask.FromResult(PinnedConnection.Connection);
        }

        if (RetainedConnection is { } retained)
        {
            return ValueTask.FromResult(retained);
        }

        if (_context is not IInternalConnectionProvider provider)
        {
            throw new InvalidOperationException("IExecutionContext must provide internal connection access.");
        }

        return provider.GetConnectionAsync(executionType, isShared, cancellationToken);
    }

    private static double TicksToMicroseconds(long ticks)
    {
        if (ticks <= 0)
        {
            return 0d;
        }

        return ticks * 1_000_000d / Stopwatch.Frequency;
    }

    private ValueTask OpenConnectionAsync(ITrackedConnection conn, CancellationToken cancellationToken) =>
        DatabaseContext.OpenConnectionAsync(_context, conn, cancellationToken);

    private void Cleanup(DbCommand? cmd, ITrackedConnection? conn)
    {
        if (cmd != null)
        {
            try
            {
                cmd.Parameters?.Clear();
                try
                {
                    cmd.Connection = null;
                }
                catch
                {
                    // Some providers refuse Connection = null on a command that already ran; the command is being returned and its other state is cleared anyway.
                }

                cmd.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Command disposal failed");
                // We're intentionally not retrying here anymore — disposal failure is generally harmless in this case
            }
        }

        // For reads, the TrackedReader owns the connection on success (conn will be null here).
        // For writes, or if a read failed before TrackedReader took ownership (conn is non-null),
        // we must dispose the connection to prevent leaks.
        // A retained connection is released by the container's disposal or adopted (DEC-014).
        if (_context is not TransactionContext && conn is not null && PinnedConnection == null &&
            !ReferenceEquals(conn, _connectionHold))
        {
            _context.CloseAndDisposeConnection(conn);
        }
    }

    public ISqlContainer Clone()
    {
        return Clone(null);
    }

    public ISqlContainer Clone(IExecutionContext? context)
    {
        // Use the provided context or fallback to the original context
        var targetContext = context ?? _context;

        // Route the clone's creation through the target context's own CreateSqlContainer()
        // entrypoint, rather than constructing a SqlContainer directly, so any context-specific
        // behavior tied to that entrypoint fires for a clone exactly as it would for a container
        // built the normal way. Today ContextBase.CreateSqlContainer() has no side effects beyond
        // what direct construction would do, so this is a consistency measure: it keeps Clone()
        // correct if a context with stateful container creation is ever added.
        var clone = (SqlContainer)targetContext.CreateSqlContainer();

        // OPTIMIZATION: Share cached command text instead of re-rendering
        // This is a massive win for template cloning patterns - avoids Query.ToString() on every clone
        var canShareCache = _cachedCommandText != null && _cachedCommandTextVersion == _query.Version;
        if (canShareCache)
        {
            // Template has been rendered - share the immutable command text
            clone._cachedCommandText = _cachedCommandText;
            clone._cachedCommandTextVersion = _cachedCommandTextVersion;
        }
        else
        {
            clone._cachedCommandText = null;
            clone._cachedCommandTextVersion = -1;
        }

        // Copy query text and version
        clone._query.CopyFrom(_query);

        // Copy the WHERE flag
        clone.HasWhereAppended = HasWhereAppended;

        // Clone all parameters with the same names and types but allow value updates
        clone._parameters.EnsureCapacity(_parameters.Count); // PERF-031: exactly as many entries
        foreach (var kvp in _parameters)
        {
            clone.AddParameter(CloneParameter(kvp.Value, clone._dialect));
        }

        // Copy parameter sequence for rendering (reuse cached if available)
        if (ParamSequence.Count > 0)
        {
            clone.ParamSequence.AddRange(ParamSequence);
        }

        if (_renderedParameterMap is { Count: > 0 })
        {
            clone._renderedParameterMap = new Dictionary<string, string>(_renderedParameterMap,
                ParameterNameComparer.Instance);
        }

        clone._outputParameterCount = _outputParameterCount;
        clone._nextParameterId = _nextParameterId;

        return clone;
    }

    // Renders and caches the command text. RenderParams populates ParamSequence and replaces
    // {P}name with the dialect marker (? for positional providers such as ODBC/Access and Informix,
    // @name/:name for named ones).
    private string RenderCommandText()
    {
        var cmdText = _query.ToString();
        if (cmdText.Contains("{P}"))
        {
            cmdText = RenderParams(cmdText);
        }
        else if (ParamSequence.Count > 0)
        {
            // No {P} placeholders — clear any stale sequence from a previous render
            // so AddParametersToCommand doesn't bind using an outdated mapping.
            ParamSequence.Clear();
            _renderedParameterMap?.Clear();
        }

        _cachedCommandText = cmdText;
        _cachedCommandTextVersion = _query.Version;
        return cmdText;
    }

    /// <summary>
    /// Renders a cached template's command text once, while it is built (single-threaded), so the
    /// clones made from it share the text instead of rendering it again per call (PERF-019).
    /// </summary>
    internal void RenderTemplateText() => RenderCommandText();

    /// <summary>True when the command text for the current query is rendered and cached (tests).</summary>
    internal bool IsCommandTextRendered => _cachedCommandText != null && _cachedCommandTextVersion == _query.Version;

    /// <summary>
    /// A copy of this container's query with no parameters, as <see cref="Clone(IExecutionContext?)"/>
    /// followed by clearing the parameters would leave it, without building and discarding the
    /// parameter copies (PERF-013: BuildCreate's template path).
    /// </summary>
    internal SqlContainer CloneQueryOnly(IExecutionContext? context)
    {
        var clone = (SqlContainer)(context ?? _context).CreateSqlContainer();
        clone._query.CopyFrom(_query);
        clone.HasWhereAppended = HasWhereAppended;
        clone._nextParameterId = _nextParameterId;

        // Share the template's rendered text and its parameter order, as Clone does (PERF-019).
        if (_cachedCommandText != null && _cachedCommandTextVersion == _query.Version)
        {
            clone._cachedCommandText = _cachedCommandText;
            clone._cachedCommandTextVersion = _cachedCommandTextVersion;
            if (ParamSequence.Count > 0)
            {
                clone.ParamSequence.AddRange(ParamSequence);
            }

            if (_renderedParameterMap is { Count: > 0 })
            {
                clone._renderedParameterMap = new Dictionary<string, string>(_renderedParameterMap,
                    ParameterNameComparer.Instance);
            }
        }

        return clone;
    }

    private static DbParameter CloneParameter(DbParameter param, ISqlDialect dialect)
    {
        DbParameter cloned;
        try
        {
            cloned = dialect.CreateDbParameter(param.ParameterName, param.DbType, param.Value);
        }
        catch (ArgumentException) when (param.Value is not null and not DBNull)
        {
            // Some providers expose a provider-specific type through a DbType that does not
            // describe the value (ODP.NET reports OracleDbType.IntervalYM parameters as Int64
            // while they carry the provider's string representation). Provider metadata is
            // copied below; use Object only to get through portable validation when cloning
            // the cached template.
            cloned = dialect.CreateDbParameter(param.ParameterName, DbType.Object, param.Value);
        }

        // Only set non-default properties to avoid unnecessary provider overhead
        if (param.Direction != ParameterDirection.Input)
        {
            cloned.Direction = param.Direction;
        }

        if (param.Size > 0)
        {
            cloned.Size = param.Size;
        }

        if (param.Scale > 0)
        {
            cloned.Scale = param.Scale;
        }

        if (param.Precision > 0)
        {
            cloned.Precision = param.Precision;
        }

        CopyProviderSpecificProperties(param, cloned);

        return cloned;
    }

    /// <summary>
    /// Internal method to reset execution state for container reuse.
    /// Preserves query and parameters but clears execution-specific state.
    /// Not currently called by library code.
    /// </summary>
    internal void Reset()
    {
        // Don't clear ParamSequence or cached command text - those are reusable
        // Just reset output parameter count
        _outputParameterCount = 0;

        // Note: Query, parameters, HasWhereAppended, and cached command text are preserved
        // This allows the container to be reused with the same query/parameters
    }

    protected override void DisposeManaged()
    {
        ReleaseRetainedConnection();
        Clear();
        _query.Dispose();
    }

    private void ReturnParametersToPool()
    {
        if (_parameters.Count == 0)
        {
            _parameters.Clear();
            _parameterOwner = null;
            return;
        }

        if (_activeReaders > 0)
        {
            Volatile.Write(ref _deferParameterPooling, 1);
            _logger.LogWarning(
                "SqlContainer disposed while {ActiveReaders} reader(s) still active; skipping parameter pooling.",
                _activeReaders);
            return;
        }

        foreach (var (_, parameter) in _parameters)
        {
            RemoveParameterFromOwner(parameter);
            if (_dialect is SqlDialect sqlDialect)
            {
                sqlDialect.ReturnParameterToPool(parameter);
            }
        }

        _parameters.Clear();
        _parameterOwner = null;
        Volatile.Write(ref _deferParameterPooling, 0);
    }

    void IReaderLifetimeListener.OnReaderDisposed()
    {
        var remaining = Interlocked.Decrement(ref _activeReaders);
        if (remaining == 0 && Volatile.Read(ref _deferParameterPooling) == 1)
        {
            ReturnParametersToPool();
        }
    }
}
