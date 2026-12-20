#region

using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;

#endregion

namespace pengdows.crud.fakeDb;

public class fakeDbConnection : DbConnection, IFakeDbConnection
{
    /// <summary>
    /// Real ADO.NET providers confirmed (against the live driver, not guessed) to not implement
    /// <see cref="GetSchema()"/>/<see cref="GetSchema(string)"/> at all. FakeDb mirrors that by
    /// throwing the same way the real provider does, instead of returning synthesized schema
    /// data the real connection would never produce — so unit tests exercise the framework's
    /// actual fallback behavior (e.g. <c>DatabaseDetectionService.DetectFromConnection</c>,
    /// <c>SqlDialect.GetDataSourceInformationSchema</c>) rather than a fiction that happens to
    /// diverge from production the moment a real connection is involved.
    /// </summary>
    /// <remarks>
    /// Add an entry here — with a comment citing how it was verified — whenever a supported
    /// provider is confirmed to lack schema support, rather than special-casing it inline.
    /// AdoNetCore.AseClient's <c>AseConnection</c> (Sybase ASE): verified live against ASE 16 —
    /// every <c>GetSchema</c> overload throws <see cref="NotSupportedException"/>
    /// ("Specified method is not supported.").
    /// </remarks>
    private static readonly HashSet<SupportedDatabase> ProductsWithoutSchemaSupport = new()
    {
        SupportedDatabase.SybaseASE
    };

    private string? _connectionString;
    private SupportedDatabase? _emulatedProduct;
    private DataTable? _schemaTable;
    private ConnectionState _state = ConnectionState.Closed;
    private string _serverVersion = "1.0";

    /// <summary>
    /// When set, every GetSchema overload throws it: a provider that does not implement GetSchema at all, or one that
    /// refuses a collection (Microsoft.Data.Sqlite: ArgumentException "The requested collection is not defined"). Null, the
    /// default, leaves GetSchema as it was.
    /// </summary>
    public Exception? SchemaException { get; set; }

    /// Overrides the DataSourceInformation table GetSchema("DataSourceInformation") returns, bypassing the embedded
    /// Overrides the table GetSchema()/GetSchema(string) return, bypassing the embedded
    /// per-SupportedDatabase XML resource lookup entirely — lets a test fabricate an arbitrary
    /// schema (e.g. a specific DataSourceProductName/Version pair) that doesn't correspond to any
    /// real emulated product. Ignored for products in <see cref="ProductsWithoutSchemaSupport"/>,
    /// whose GetSchema overloads always throw.
    /// </summary>
    public DataTable? SchemaTable
    {
        get => _schemaTable;
        set => _schemaTable = value;
    }
    private int? _maxParameterLimit;
    private bool _shouldFailOnOpen;
    private bool _shouldFailOnCommand;
    private bool _shouldFailOnBeginTransaction;
    private Exception? _transactionCommitException;
    private Exception? _transactionRollbackException;
    private Exception? _transactionDisposeException;
    private Exception? _closeFailureException;
    private Exception? _customFailureException;
    private int _openCallCount;
    private int? _failAfterOpenCount;
    private fakeDbFactory? _sharedFactory;
    private int? _sharedFailAfterOpenCount;
    private bool _isBroken;
    private bool _skipFirstFailOnOpen;
    private fakeDbFactory? _factoryRef;
    private fakeDbFactory? _creatingFactory;
    private string? _emulatedTypeName;
    private Action? _customOpenBehavior;
    private Action? _customCommandBehavior;
    public override string DataSource =>
        GetConnectionStringValue(new[] { "Data Source", "Server", "Host" }, "FakeSource")!;
    public override string ServerVersion => GetEmulatedServerVersion();

    internal readonly Queue<fakeDbDataReader> ReaderResults = new();
    public readonly Queue<object?> ScalarResults = new();
    public readonly Queue<int> NonQueryResults = new();
    internal readonly Dictionary<string, object?> ScalarResultsByCommand = new();
    private readonly Queue<Exception> _nonQueryExecuteExceptions = new();
    internal Exception? ScalarExecuteException { get; private set; }
    internal Exception? PersistentScalarException { get; private set; }
    internal object? DefaultScalarResultOnce { get; private set; }
    internal readonly Dictionary<string, Exception> CommandFailuresByText = new();
    public readonly List<string> ExecutedNonQueryTexts = new();
    public readonly List<string> ExecutedReaderTexts = new();

    /// <summary>
    /// The <see cref="CommandBehavior"/> each ExecuteReader/ExecuteReaderAsync call on this connection
    /// was opened with, in order (parallel to <see cref="ExecutedReaderTexts"/>).
    /// </summary>
    public readonly List<CommandBehavior> ExecutedReaderBehaviors = new();

    /// <summary>
    /// Command text for every ExecuteScalar/ExecuteScalarAsync call this connection instance has
    /// run — the scalar-path equivalent of <see cref="ExecutedNonQueryTexts"/>/<see cref="ExecutedReaderTexts"/>,
    /// e.g. to prove which physical connection instance actually ran a given scalar query.
    /// </summary>
    public readonly List<string> ExecutedScalarTexts = new();

    /// <summary>
    /// Command text paired with the exact parameter names/values bound at execution time,
    /// captured before the command is disposed. EF Core (and other callers) dispose the
    /// DbCommand — clearing its Parameters collection — before an await on the executing
    /// call returns, so this is the only place a test can observe the real bound value rather
    /// than just the parameter's name token in the captured SQL text.
    /// </summary>
    public readonly List<CapturedCommand> ExecutedNonQueryCommands = new();

    /// <summary>See <see cref="ExecutedNonQueryCommands"/> — the reader-execution equivalent.</summary>
    public readonly List<CapturedCommand> ExecutedReaderCommands = new();
    public readonly List<fakeDbCommand> CreatedCommands = new();
    public fakeDbCommand? LastCreatedCommand { get; private set; }

    /// <summary>
    /// When set, every command created by this connection will have its
    /// <see cref="fakeDbCommand.LastInsertedId"/> pre-populated with this value.
    /// Used to simulate the MySqlConnector OK-packet LastInsertedId for the ReaderInsertedId plan.
    /// </summary>
    public object? NextCommandLastInsertedId { get; set; }

    /// <summary>
    /// When set, every command created by this connection is constructed via this factory instead
    /// of a plain <see cref="fakeDbCommand"/>. Lets a test supply a subclass whose type name
    /// satisfies a dialect's reflection-based provider-type check (e.g. a fake command exposing
    /// Oracle's <c>ArrayBindCount</c>), without needing a per-provider fake command hierarchy in
    /// this project for every such hook.
    /// </summary>
    public Func<fakeDbConnection, fakeDbCommand>? CommandFactory { get; set; }

    /// <summary>
    /// When set, every command created by this connection has its
    /// <see cref="fakeDbCommand.BlockSynchronousExecution"/> pre-set to this value — lets a test
    /// prove production code used the async execution path without knowing in advance which
    /// command instance will be created.
    /// </summary>
    public bool BlockSynchronousCommandExecution { get; set; }

    /// <summary>
    /// When set, every ExecuteScalar/ExecuteScalarAsync call on this connection's commands is
    /// answered exclusively by invoking this resolver with the command text — bypassing every
    /// other canned/default scalar response below. Letting the resolver throw for an unexpected
    /// command text is intentional: it catches production code probing something a test didn't
    /// anticipate, which a fixed dictionary of responses can't express.
    /// </summary>
    public Func<string, object?>? ScalarResolver { get; set; }

    private readonly Dictionary<string, Exception> _asyncOnlyScalarFailures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Configures ExecuteScalarAsync (and only ExecuteScalarAsync — the synchronous ExecuteScalar
    /// for the same command text is unaffected) to throw <paramref name="exception"/> when a
    /// command's text exactly matches <paramref name="commandText"/>. Lets a test prove a sync
    /// entry point never accidentally routes through the async overload for a specific probe,
    /// while every other command (sync or async) keeps working normally.
    /// </summary>
    public void SetAsyncOnlyScalarFailure(string commandText, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(commandText);
        ArgumentNullException.ThrowIfNull(exception);
        _asyncOnlyScalarFailures[commandText] = exception;
    }

    internal bool TryGetAsyncOnlyScalarFailure(string commandText, [NotNullWhen(true)] out Exception? exception)
    {
        if (string.IsNullOrEmpty(commandText))
        {
            exception = null;
            return false;
        }

        return _asyncOnlyScalarFailures.TryGetValue(commandText, out exception);
    }

    /// <summary>
    /// Queue of output parameter values to apply after command execution.
    /// Each dictionary maps parameter name to its output value.
    /// </summary>
    internal readonly Queue<Dictionary<string, object?>> OutputParameterResults = new();

    // Enhanced data persistence
    internal readonly FakeDataStore DataStore;

    /// <summary>
    /// Controls whether the connection should persist DML results in-memory for subsequent queries.
    /// Tests opt-in explicitly to avoid surprising behavior changes in existing suites.
    /// </summary>
    public bool EnableDataPersistence { get; set; } = false;

    /// <summary>
    /// Creates a fakeDbConnection with an optional shared data store.
    /// If no shared store is provided, creates a new instance-level store.
    /// </summary>
    public fakeDbConnection(FakeDataStore? sharedDataStore = null)
    {
        DataStore = sharedDataStore ?? new FakeDataStore();
    }

    /// <summary>
    /// Enqueues an already-constructed, fully-configured reader as-is — an escape hatch for
    /// combining multiple fakeDbDataReader settings (e.g. both <see cref="fakeDbDataReader.FailException"/>
    /// and <see cref="fakeDbDataReader.RecordsAffectedException"/> on one instance) that the
    /// narrower convenience overloads below don't compose, without proliferating further
    /// parameter combinations here.
    /// </summary>
    public void EnqueueReaderResult(fakeDbDataReader reader)
    {
        ReaderResults.Enqueue(reader);
    }

    /// <summary>
    /// Enqueues a reader whose <see cref="fakeDbDataReader.RecordsAffected"/> reports
    /// <paramref name="recordsAffected"/> instead of the default 0 — needed for providers whose
    /// modification-command-batch implementation reads that property directly rather than a
    /// row/column value (see <see cref="fakeDbDataReader.RecordsAffectedOverride"/>).
    /// </summary>
    public void EnqueueReaderResult(IEnumerable<Dictionary<string, object?>> rows, int recordsAffected)
    {
        var reader = new fakeDbDataReader(ConvertRows(rows)) { RecordsAffectedOverride = recordsAffected };
        ReaderResults.Enqueue(reader);
    }

    /// <summary>
    /// Enqueues a reader whose <see cref="fakeDbDataReader.RecordsAffected"/> access throws
    /// <paramref name="recordsAffectedException"/> — simulates a raw provider failure for a
    /// provider whose rows-affected check reads that property directly and never calls
    /// Read()/ReadAsync() at all (see <see cref="fakeDbDataReader.RecordsAffectedException"/>).
    /// </summary>
    public void EnqueueReaderResult(IEnumerable<Dictionary<string, object?>> rows, Exception recordsAffectedException)
    {
        var reader = new fakeDbDataReader(ConvertRows(rows)) { RecordsAffectedException = recordsAffectedException };
        ReaderResults.Enqueue(reader);
    }

    public void EnqueueReaderResult(IEnumerable<Dictionary<string, object?>> rows)
    {
        ReaderResults.Enqueue(new fakeDbDataReader(ConvertRows(rows)));
    }

    /// <summary>
    /// Enqueues a reader that returns <paramref name="rows"/> successfully up to
    /// <paramref name="failAfterRowCount"/> rows, then throws <paramref name="exception"/> on the
    /// next read attempt — simulating a stream that fails partway through enumeration.
    /// </summary>
    public void EnqueueReaderResult(
        IEnumerable<Dictionary<string, object?>> rows,
        int failAfterRowCount,
        Exception exception)
    {
        var reader = new fakeDbDataReader(ConvertRows(rows))
        {
            FailAfterReadCount = failAfterRowCount,
            FailException = exception
        };
        ReaderResults.Enqueue(reader);
    }

    /// <summary>
    /// Enqueues a reader that returns <paramref name="rows"/> successfully up to
    /// <paramref name="cancelAfterRowCount"/> rows, then cancels <paramref name="cancellationTokenSource"/>
    /// on the next read attempt and honors that cancellation — simulating a caller cancelling the
    /// real, ambient <see cref="CancellationToken"/> mid-stream rather than a canned failure.
    /// </summary>
    public void EnqueueReaderResult(
        IEnumerable<Dictionary<string, object?>> rows,
        int cancelAfterRowCount,
        CancellationTokenSource cancellationTokenSource)
    {
        var reader = new fakeDbDataReader(ConvertRows(rows))
        {
            CancelAfterReadCount = cancelAfterRowCount,
            CancelSource = cancellationTokenSource
        };
        ReaderResults.Enqueue(reader);
    }

    /// <summary>
    /// Enqueues a reader with multiple result sets, allowing <see cref="fakeDbDataReader.NextResult"/>
    /// to advance to subsequent sets. Used to test compound batch queries such as
    /// INSERT followed by SELECT LAST_INSERT_ID().
    /// </summary>
    public void EnqueueMultiResultReader(IEnumerable<IEnumerable<Dictionary<string, object?>>> resultSets)
    {
        var converted = resultSets
            .Select(rs => ConvertRows(rs).ToList())
            .ToList<IEnumerable<Dictionary<string, object>>>();
        ReaderResults.Enqueue(new fakeDbDataReader(converted));
    }

    private static IEnumerable<Dictionary<string, object>> ConvertRows(
        IEnumerable<Dictionary<string, object?>> rows)
    {
        foreach (var row in rows)
        {
            var map = new Dictionary<string, object>(row.Count);
            foreach (var kvp in row)
            {
                map[kvp.Key] = kvp.Value!;
            }

            yield return map;
        }
    }

    public void EnqueueScalarResult(object? value)
    {
        ScalarResults.Enqueue(value);
    }

    public void EnqueueNonQueryResult(int value)
    {
        NonQueryResults.Enqueue(value);
    }

    /// <summary>
    /// Enqueues output parameter values to be applied after the next command execution.
    /// The dictionary maps parameter names to their output values.
    /// </summary>
    public void EnqueueOutputParameterResult(Dictionary<string, object?> outputValues)
    {
        OutputParameterResults.Enqueue(outputValues);
    }

    public void SetScalarResultForCommand(string commandText, object? value)
    {
        ScalarResultsByCommand[commandText] = value;
    }

    public void SetNonQueryExecuteException(Exception? exception)
    {
        _nonQueryExecuteExceptions.Clear();
        if (exception != null)
        {
            _nonQueryExecuteExceptions.Enqueue(exception);
        }
    }

    /// <summary>
    /// Queues exceptions to throw on the next N ExecuteNonQuery(Async) calls, one per call and in
    /// order, after which execution proceeds normally. Lets a test prove a real EF Core execution
    /// strategy (e.g. a custom retrying <c>ExecutionStrategy</c>) actually retries a transient
    /// failure through StormGate-gated fakeDb connections, rather than surfacing on the first
    /// attempt — unlike <see cref="SetNonQueryExecuteException"/>, which only primes a single call.
    /// </summary>
    public void EnqueueTransientNonQueryFailures(params Exception[] exceptions)
    {
        foreach (var exception in exceptions)
        {
            _nonQueryExecuteExceptions.Enqueue(exception);
        }
    }

    internal bool TryDequeueNonQueryExecuteException([NotNullWhen(true)] out Exception? exception)
    {
        if (_nonQueryExecuteExceptions.Count > 0)
        {
            exception = _nonQueryExecuteExceptions.Dequeue();
            return true;
        }

        exception = null;
        return false;
    }

    public void SetScalarExecuteException(Exception? exception)
    {
        ScalarExecuteException = exception;
    }

    public void SetPersistentScalarException(Exception? exception)
    {
        PersistentScalarException = exception;
    }

    public void SetDefaultScalarOnce(object? value)
    {
        DefaultScalarResultOnce = value;
    }

    internal object? ConsumeDefaultScalarOnce()
    {
        var v = DefaultScalarResultOnce;
        DefaultScalarResultOnce = null;
        return v;
    }

    public void SetCommandFailure(string commandText, Exception exception)
    {
        CommandFailuresByText[commandText] = exception;
    }

    public void SetServerVersion(string version)
    {
        _serverVersion = version;
    }

    internal bool HasExplicitServerVersion => !string.IsNullOrEmpty(_serverVersion) && _serverVersion != "1.0";

    public void SetMaxParameterLimit(int limit)
    {
        _maxParameterLimit = limit;
    }

    public int? GetMaxParameterLimit()
    {
        return _maxParameterLimit;
    }

    /// <summary>
    /// Sets the emulated type name for the connection (e.g., "Npgsql.NpgsqlConnection")
    /// This affects GetType().FullName behavior to simulate different connection types
    /// </summary>
    public void SetEmulatedTypeName(string typeName)
    {
        _emulatedTypeName = typeName;
    }

    /// <summary>
    /// Gets the emulated type name if set, otherwise returns the actual type name
    /// </summary>
    public string GetEmulatedTypeName()
    {
        return _emulatedTypeName ?? GetType().FullName ?? "fakeDbConnection";
    }

    /// <summary>
    /// Override for testing purposes - checks if the type name starts with the specified prefix
    /// This is used by dialects to check connection types (e.g., "Npgsql.")
    /// </summary>
    public bool TypeNameStartsWith(string prefix)
    {
        var typeName = _emulatedTypeName ?? GetType().FullName ?? "";
        return typeName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Sets the connection to fail on Open()/OpenAsync() calls until reset
    /// </summary>
    /// <param name="shouldFail">Whether opens fail.</param>
    /// <param name="skipFirstOpen">When true, the next open succeeds and every open after it fails.</param>
    public void SetFailOnOpen(bool shouldFail = true, bool skipFirstOpen = false)
    {
        _shouldFailOnOpen = shouldFail;
        _skipFirstFailOnOpen = skipFirstOpen;
    }

    /// <summary>
    /// Sets the connection to fail when creating commands
    /// </summary>
    public void SetFailOnCommand(bool shouldFail = true)
    {
        _shouldFailOnCommand = shouldFail;
    }

    /// <summary>
    /// Sets the connection to fail when beginning transactions
    /// </summary>
    public void SetFailOnBeginTransaction(bool shouldFail = true)
    {
        _shouldFailOnBeginTransaction = shouldFail;
    }

    /// <summary>
    /// Sets an exception to be thrown when the transaction's Commit() is called.
    /// </summary>
    public void SetTransactionCommitException(Exception exception)
    {
        _transactionCommitException = exception;
    }

    /// <summary>
    /// Sets an exception to be thrown when the transaction is disposed.
    /// </summary>
    public void SetTransactionDisposeException(Exception exception)
    {
        _transactionDisposeException = exception;
    }

    /// <summary>
    /// Sets an exception to be thrown when the transaction's Rollback() is called.
    /// </summary>
    public void SetTransactionRollbackException(Exception exception)
    {
        _transactionRollbackException = exception;
    }

    /// <summary>
    /// The most recently created <see cref="fakeDbTransaction"/> on this connection (null if none
    /// has been created yet), so a test can assert on it directly (e.g. CommitCallCount,
    /// RollbackCallCount) rather than only observing its side effects indirectly.
    /// </summary>
    public fakeDbTransaction? LastTransaction { get; private set; }

    /// <summary>
    /// Sets a custom exception to throw instead of the default InvalidOperationException
    /// </summary>
    public void SetCustomFailureException(Exception exception)
    {
        _customFailureException = exception;
    }

    /// <summary>
    /// Sets the connection to fail after N successful open operations
    /// </summary>
    public void SetFailAfterOpenCount(int openCount)
    {
        _failAfterOpenCount = openCount;
        _openCallCount = 0;
    }

    /// <summary>
    /// Marks the connection as permanently broken - all operations will fail
    /// </summary>
    public void SetBroken()
    {
        SetFailOnOpen(true);
        SetFailOnCommand(true);
        SetFailOnBeginTransaction(true);
    }

    /// <summary>
    /// Sets custom behavior for Open() calls
    /// </summary>
    public void SetCustomOpenBehavior(Action customBehavior)
    {
        _customOpenBehavior = customBehavior;
    }

    /// <summary>
    /// Sets custom behavior for CreateCommand() calls
    /// </summary>
    public void SetCustomCommandBehavior(Action customBehavior)
    {
        _customCommandBehavior = customBehavior;
    }

    /// <summary>
    /// Sets the connection to fail after N successful open operations across the entire factory
    /// </summary>
    internal void SetSharedFailAfterOpenCount(fakeDbFactory factory, int openCount)
    {
        _sharedFactory = factory;
        _sharedFailAfterOpenCount = openCount;
    }

    /// <summary>
    /// Sets a reference to the factory for factory-level failure coordination
    /// </summary>
    internal void SetFactoryReference(fakeDbFactory factory)
    {
        _creatingFactory = factory;
        _factoryRef = factory;
    }

    /// <summary>The factory that created this connection, when one did.</summary>
    internal fakeDbFactory? FactoryReference => _factoryRef;

    /// <summary>
    /// Simulates a broken connection by setting state to Broken
    /// </summary>
    public void BreakConnection(bool skipFirst = false)
    {
        if (!skipFirst)
        {
            var original = _state;
            _state = ConnectionState.Broken;
            _isBroken = true;
            RaiseStateChangedEvent(original);
        }
        else
        {
            // Mark as broken but don't change state yet - factory will control when it breaks
            _isBroken = true;
        }
    }

    /// <summary>
    /// Resets all failure conditions
    /// </summary>
    public void ResetFailureConditions()
    {
        _shouldFailOnOpen = false;
        _shouldFailOnCommand = false;
        _shouldFailOnBeginTransaction = false;
        _customFailureException = null;
        _failAfterOpenCount = null;
        _sharedFactory = null;
        _sharedFailAfterOpenCount = null;
        _openCallCount = 0;
        _isBroken = false;
        _skipFirstFailOnOpen = false;
        _factoryRef = null;
    }

    internal bool TryGetCommandFailure(string commandText, [NotNullWhen(true)] out Exception? exception)
    {
        if (CommandFailuresByText.TryGetValue(commandText, out exception))
        {
            return true;
        }

        if (_factoryRef?.TryGetCommandFailure(commandText, out exception) == true)
        {
            return true;
        }

        exception = null;
        return false;
    }

    IReadOnlyCollection<IEnumerable<Dictionary<string, object>>> IFakeDbConnection.RemainingReaderResults
    {
        get
        {
            if (ReaderResults.Count == 0)
            {
                return Array.Empty<IEnumerable<Dictionary<string, object>>>();
            }

            var copies = new List<IEnumerable<Dictionary<string, object>>>(ReaderResults.Count);
            foreach (var reader in ReaderResults)
            {
                var clonedRows = new List<Dictionary<string, object>>();
                foreach (var row in reader.FirstResultSet)
                {
                    var clone = new Dictionary<string, object>(row.Count);
                    foreach (var kvp in row)
                    {
                        clone[kvp.Key] = kvp.Value;
                    }

                    clonedRows.Add(clone);
                }

                copies.Add(clonedRows);
            }

            return copies;
        }
    }

    IReadOnlyCollection<object?> IFakeDbConnection.RemainingScalarResults => ScalarResults.ToArray();

    IReadOnlyCollection<int> IFakeDbConnection.RemainingNonQueryResults => NonQueryResults.ToArray();

    IReadOnlyCollection<string> IFakeDbConnection.ExecutedNonQueryTexts => ExecutedNonQueryTexts.ToArray();
    IReadOnlyCollection<fakeDbCommand> IFakeDbConnection.CreatedCommands => CreatedCommands.ToArray();

    private static Dictionary<string, object> CloneRow(Dictionary<string, object?> row)
    {
        var clone = new Dictionary<string, object>(row.Count);
        foreach (var kvp in row)
        {
            clone[kvp.Key] = kvp.Value!;
        }

        return clone;
    }

    void IFakeDbConnection.EnqueueMultiResultReader(IEnumerable<IEnumerable<Dictionary<string, object>>> resultSets)
    {
        var converted = resultSets.Select(rs => rs.Select(row =>
        {
            var newRow = new Dictionary<string, object?>(row.Count);
            foreach (var kvp in row)
            {
                newRow[kvp.Key] = kvp.Value;
            }

            return newRow;
        }));
        EnqueueMultiResultReader(converted);
    }

    void IFakeDbConnection.EnqueueReaderResult(IEnumerable<Dictionary<string, object>> rows)
    {
        var converted =
            new List<Dictionary<string, object?>>(rows is ICollection<Dictionary<string, object>> collection
                ? collection.Count
                : 0);
        foreach (var row in rows)
        {
            var newRow = new Dictionary<string, object?>(row.Count);
            foreach (var kvp in row)
            {
                newRow[kvp.Key] = kvp.Value;
            }

            converted.Add(newRow);
        }

        EnqueueReaderResult(converted);
    }

    private string GetEmulatedServerVersion()
    {
        if (!string.IsNullOrEmpty(_serverVersion) && _serverVersion != "1.0")
        {
            return _serverVersion;
        }

        return EmulatedProduct switch
        {
            SupportedDatabase.SqlServer => "Microsoft SQL Server 2019",
            SupportedDatabase.PostgreSql => "PostgreSQL 15.0",
            SupportedDatabase.MySql => "8.0.33",
            SupportedDatabase.MariaDb => "10.11.0",
            SupportedDatabase.Sqlite => "3.42.0",
            SupportedDatabase.Oracle => "Oracle Database 19c",
            SupportedDatabase.Firebird => "4.0.0",
            SupportedDatabase.CockroachDb => "v23.1.0",
            SupportedDatabase.DuckDB => "DuckDB 0.9.2",
            SupportedDatabase.Db2 => "DB2 11.05.0800",
            // Confirmed live: OleDbConnection.ServerVersion returns this exact string against a
            // real .accdb via Microsoft.ACE.OLEDB.16.0 — the same Jet-compatibility version
            // reported by DataSourceProductVersion, unchanged across ACE 12.0 and 16.0.
            SupportedDatabase.Access => "04.00.0000",
            // Products without a case here (e.g. SybaseASE, Informix, SapHana, InterBase)
            // report the generic "1.0"; use SetServerVersion when a test needs a specific version.
            _ => "1.0"
        };
    }

    public SupportedDatabase EmulatedProduct
    {
        get
        {
            _emulatedProduct ??= SupportedDatabase.Unknown;
            return _emulatedProduct.Value;
        }
        set
        {
            if (_emulatedProduct == null || _emulatedProduct == SupportedDatabase.Unknown)
            {
                _emulatedProduct = value;
                DataStore.Product = value;
            }
        }
    }

    /// <summary>
    /// Every value ever assigned to <see cref="ConnectionString"/>, in order — lets a test verify
    /// what connection string(s) production code actually built and assigned (e.g. a read-only
    /// variant with extra parameters) without needing its own recording DbConnection subclass.
    /// </summary>
    public List<string> ConnectionStringHistory { get; } = new();

    // The factory that created this connection, or the provider's singleton for one constructed directly, as
    // DbConnection.DbProviderFactory (and so DbProviderFactories.GetFactory(connection)) reports it. Kept apart from
    // FactoryReference, which ResetFailureConditions clears.
    protected override DbProviderFactory DbProviderFactory => _creatingFactory ?? fakeDbFactory.Instance;

    /// <summary>
    /// Accepts an ambient transaction enlistment. fakeDb does not persist data transactionally, but accepting the
    /// enlistment matches providers that support <see cref="DbConnection.EnlistTransaction(Transaction?)"/> and lets
    /// callers exercise TransactionScope setup without inheriting DbConnection's NotSupportedException.
    /// </summary>
    public override void EnlistTransaction(System.Transactions.Transaction? transaction)
    {
        EnlistedTransaction = transaction;
    }

    /// <summary>The transaction most recently passed to <see cref="EnlistTransaction"/>, or null.</summary>
    internal System.Transactions.Transaction? EnlistedTransaction { get; private set; }

    private fakeDbDriverQuirks? _driverQuirks;

    /// <summary>
    /// The driver defects this connection, and the commands and transactions it creates, reproduce: its own when set,
    /// otherwise the factory's that created it (<see cref="fakeDbFactory.DriverQuirks"/>). Conformant by default.
    /// </summary>
    public fakeDbDriverQuirks DriverQuirks
    {
        get => _driverQuirks ?? _creatingFactory?.DriverQuirks ?? (_driverQuirks = new fakeDbDriverQuirks());
        set => _driverQuirks = value;
    }

    [AllowNull]
    public override string ConnectionString
    {
        get => _connectionString ?? string.Empty;
        set
        {
            // Every provider refuses a new connection string on an open connection (SqlClient: "Not allowed to change
            // the 'ConnectionString' property. The connection's current state is open.").
            if (_state == ConnectionState.Open && !DriverQuirks.ConnectionStringSettableWhileOpen)
            {
                throw DriverQuirks.ConnectionStringWhileOpenException?.Invoke() ?? new InvalidOperationException(
                    "Not allowed to change the 'ConnectionString' property. The connection's current state is open.");
            }

            var normalized = value ?? string.Empty;
            ConnectionStringHistory.Add(normalized);
            if (EmulatedProduct is SupportedDatabase.SqlServer or SupportedDatabase.Db2)
            {
                ThrowIfMinPoolSizeExceedsMax(normalized);
            }
            _connectionString = normalized;
        }
    }

    /// <summary>
    /// Opt-in, like every other fakeDb failure injection (<see cref="SetFailOnOpen"/>,
    /// <see cref="SetFailOnCommand"/>, ...): when true, <see cref="IsReadOnly"/> is computed from
    /// this connection's own connection string instead of always reading false. Off by default so
    /// turning this feature on cannot change behavior for existing tests that reuse a bare
    /// connection string (many unit tests send write-shaped SQL through a default/read-intent
    /// overload purely as a vehicle to get a RETURNING value back, with no interest in read/write
    /// routing) -- only a test that explicitly opts in exercises read-only rejection.
    /// </summary>
    public bool EnforceReadOnlyFromConnectionString { get; set; }

    /// <summary>
    /// True when <see cref="EnforceReadOnlyFromConnectionString"/> is set and this connection's own
    /// connection string carries the real read-only marker the matching <c>SqlDialect</c> would
    /// have applied for read intent (docs/read-only-enforcement.md, docs/supported-databases.md's
    /// Read-Only Enforcement Matrix) -- SQLite's <c>Mode=ReadOnly</c>, PostgreSQL-family's
    /// <c>default_transaction_read_only=on</c> (carried inside <c>Options=</c>), DuckDB's
    /// <c>access_mode=READ_ONLY</c>, Access's <c>Mode=Read</c>, FlatFile's <c>readonly=true</c>, or
    /// SQL Server's <c>ApplicationIntent=ReadOnly</c>; AND, separately,
    /// <see cref="FakeDbReadOnlyEnforcement.ProductEnforcesConnectionStringReadOnly"/> for that
    /// marker's product -- Spanner and SQL Server apply the same marker their family does but their
    /// real database does not actually refuse the write for it, so a test can still confirm the
    /// marker was applied (G7) independently of whether a write is rejected (G7b) for those two.
    /// Or, true when <see cref="EnforceReadOnlySessionSql"/> is set, <see cref="SessionMarkedReadOnly"/>
    /// is set, AND <see cref="FakeDbReadOnlyEnforcement.ProductEnforcesSessionReadOnly"/> for that
    /// product -- the same split, for the session/transaction-SQL providers (SingleStore is the one
    /// exception there: the SQL is sent, but SingleStore's real server ignores it).
    /// Recomputed on every read rather than cached, so setting <see cref="ConnectionString"/> to a
    /// different (writer vs. reader) string before each checkout -- exactly what DatabaseContext
    /// does -- is reflected immediately.
    /// </summary>
    public bool IsReadOnly => (EnforceReadOnlyFromConnectionString &&
                                FakeDbReadOnlyEnforcement.IsReadOnlyConnectionString(_connectionString, EmulatedProduct) &&
                                FakeDbReadOnlyEnforcement.ProductEnforcesConnectionStringReadOnly(EmulatedProduct)) ||
                               (EnforceReadOnlySessionSql && SessionMarkedReadOnly &&
                                FakeDbReadOnlyEnforcement.ProductEnforcesSessionReadOnly(EmulatedProduct));

    /// <summary>
    /// Opt-in, same convention as <see cref="EnforceReadOnlyFromConnectionString"/>: when true,
    /// <see cref="IsReadOnly"/> also reflects <see cref="SessionMarkedReadOnly"/> (further gated by
    /// <see cref="FakeDbReadOnlyEnforcement.ProductEnforcesSessionReadOnly"/>), which fakeDbCommand
    /// flips on when this connection executes the exact session/transaction SQL text the real
    /// dialect sends for MySQL/MariaDB/AuroraMySql/SingleStore/Oracle/Informix/SAP HANA/Firebird's
    /// read-only enforcement (G7b/CONCURRENCY.md) -- these mark a connection or transaction
    /// read-only via a SQL statement (<c>SET SESSION transaction_read_only = 1;</c>, MariaDB's own
    /// <c>tx_read_only</c> variant, or <c>SET TRANSACTION READ ONLY</c>), not a connection-string
    /// marker, so <see cref="EnforceReadOnlyFromConnectionString"/> cannot represent them.
    /// </summary>
    public bool EnforceReadOnlySessionSql { get; set; }

    /// <summary>
    /// Set by fakeDbCommand when this connection executes the real dialect's read-only
    /// session/transaction-entry SQL text (see <see cref="EnforceReadOnlySessionSql"/>), and
    /// cleared for MySQL-family when it executes the matching reset text. Oracle/Informix/SAP
    /// HANA have no SQL-text reset in production -- their read-only state ends at COMMIT/ROLLBACK,
    /// not via a statement -- so it is never cleared here for them; a test exercising one of those
    /// three uses a fresh connection per scenario, same as a real pooled connection tainted
    /// read-only would need the pool's reader/writer discriminator to keep separate (not a reset).
    /// </summary>
    public bool SessionMarkedReadOnly { get; set; }

    /// <summary>
    /// Microsoft.Data.SqlClient ("Invalid min or max pool size values, min pool size cannot be greater
    /// than the max pool size") and IBM.Data.Db2 (ArgumentException "Invalid argument") reject a
    /// connection string whose Min Pool Size exceeds its Max Pool Size when it is assigned (both
    /// confirmed), so fakeDb does too when emulating them. MySql.Data accepts it at assignment.
    /// </summary>
    private static void ThrowIfMinPoolSizeExceedsMax(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        DbConnectionStringBuilder builder;
        try
        {
            builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
        }
        catch (ArgumentException)
        {
            return;
        }

        if (TryGetInt(builder, "Min Pool Size", out var min) && TryGetInt(builder, "Max Pool Size", out var max) &&
            min > max)
        {
            throw new ArgumentException(
                $"Invalid min or max pool size values: Min Pool Size ({min}) cannot be greater than Max Pool Size ({max}).");
        }

        static bool TryGetInt(DbConnectionStringBuilder b, string key, out int value)
        {
            value = 0;
            return b.TryGetValue(key, out var raw) && int.TryParse(Convert.ToString(raw), out value);
        }
    }

    // Parsed from the connection string, matching real ADO.NET provider behavior (SqlConnection,
    // NpgsqlConnection, etc. all reflect their actual configured timeout/database/server rather
    // than a fixed placeholder) -- found during a fakeDb audit that these three were previously
    // hardcoded/mismatched (ConnectionTimeout always 0, Database returned the emulated product
    // name instead of an actual database name, DataSource ignored the connection string
    // entirely), which is misleading for any application code reading these standard
    // DbConnection properties directly (ITrackedConnection passes them straight through).
    public override int ConnectionTimeout
    {
        get
        {
            var text = GetConnectionStringValue(new[] { "Connect Timeout", "Connection Timeout", "Timeout" }, null);
            return text != null && int.TryParse(text, out var value) ? value : 15;
        }
    }

    // What the emulated provider reports (confirmed against the real drivers, DEC-009):
    // Microsoft.Data.Sqlite always "main", DuckDB.NET its data source, the rest the named database
    // or "".
    public override string Database => _changedDatabase ?? EmulatedProduct switch
    {
        SupportedDatabase.Sqlite => "main",
        SupportedDatabase.DuckDB => GetConnectionStringValue(new[] { "Data Source", "DataSource" }, string.Empty)!,
        _ => GetConnectionStringValue(new[] { "Database", "Initial Catalog" }, string.Empty)!
    };

    private string? _changedDatabase;

    private readonly OperationLog _log = new();

    /// <summary>
    /// The provider-contract members called on this connection, in order: Open, OpenAsync, Close, CloseAsync,
    /// ChangeDatabase(name), BeginTransaction(level), BeginTransactionAsync(level), CreateCommand, Dispose and DisposeAsync. A
    /// sync member and its async twin are different entries, so a test of a wrapper can tell which route it took; a member the
    /// fake runs on behalf of another (Dispose closing the connection) is not logged separately.
    /// </summary>
    public IReadOnlyList<string> Operations => _log.Snapshot();

    /// <summary>Empties <see cref="Operations"/>, to look only at what a test does next.</summary>
    public void ClearOperations() => _log.Clear();

    private string? GetConnectionStringValue(string[] keys, string? defaultValue)
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = ConnectionString };
        foreach (var key in keys)
        {
            if (builder.TryGetValue(key, out var raw) && raw is not null)
            {
                var text = raw.ToString();
                if (!string.IsNullOrEmpty(text))
                {
                    return text;
                }
            }
        }

        return defaultValue;
    }

    public override ConnectionState State => _state;

    private void ThrowConfiguredException(string defaultMessage)
    {
        throw _customFailureException ?? new InvalidOperationException(defaultMessage);
    }

    public int OpenCount { get; private set; }

    public int OpenAsyncCount { get; private set; }

    public int CloseCount { get; private set; }

    public int DisposeCount { get; private set; }

    public override void Open()
    {
        _log.Record("Open");
        OpenCore(countAsSyncOpen: true);
    }

    /// <summary>
    /// Shared open state-machine (failure simulation, broken-connection handling, the
    /// ParseEmulatedProduct/state-transition side effects) used by both the sync <see cref="Open"/>
    /// and the successful-completion path of <see cref="OpenAsync"/>. OpenAsync's fake
    /// implementation has no real I/O to await, so it performs the identical state transition
    /// synchronously under the hood -- but it must NOT inflate the public <see cref="OpenCount"/>
    /// counter when it does, or a test asserting "this code path used OpenAsync, not Open" (e.g.
    /// verifying a sync-over-async regression fix) can never distinguish the two: every OpenAsync
    /// call would silently also count as a sync Open call. <paramref name="countAsSyncOpen"/>
    /// keeps that counter meaningful for its actual purpose (detecting a real, caller-issued
    /// synchronous Open() call) while OpenAsyncCount remains the source of truth for async calls.
    /// </summary>
    private void OpenCore(bool countAsSyncOpen)
    {
        if (_state == ConnectionState.Open)
        {
            // Matches the emulated provider (confirmed against the real drivers, DEC-009):
            // SqlConnection, NpgsqlConnection and DuckDBConnection throw InvalidOperationException
            // on Open() while already Open; SqliteConnection returns without doing anything. A fake
            // that always allowed it let a double-open bug pass every fakeDb test on a provider that
            // throws.
            if (EmulatedProduct == SupportedDatabase.Sqlite)
            {
                return;
            }

            throw new InvalidOperationException(
                "Connection is already open. The connection's current state is open.");
        }

        if (_isBroken)
        {
            throw new InvalidOperationException("Connection is broken");
        }

        _openCallCount++;

        if (_factoryRef != null && _factoryRef.TryGetFailOnOpenForConnectionString(ConnectionString, out var csFailure))
        {
            var originalCsState = _state;
            _state = ConnectionState.Broken;
            _isBroken = true;
            RaiseStateChangedEvent(originalCsState);
            throw csFailure;
        }

        // Check if we should use shared factory counter
        if (_sharedFactory != null && _sharedFailAfterOpenCount.HasValue)
        {
            var sharedCount = _sharedFactory.IncrementSharedOpenCount();
            if (sharedCount > _sharedFailAfterOpenCount.Value)
            {
                var original = _state;
                _state = ConnectionState.Broken;
                _isBroken = true;
                RaiseStateChangedEvent(original);
                ThrowConfiguredException("Connection failed after " + _sharedFailAfterOpenCount.Value + " opens");
            }
        }
        // Check if we should fail after a specific number of opens (per connection)
        else if (_failAfterOpenCount.HasValue && _openCallCount > _failAfterOpenCount.Value)
        {
            var original = _state;
            _state = ConnectionState.Broken;
            _isBroken = true;
            RaiseStateChangedEvent(original);
            ThrowConfiguredException("Connection failed after " + _failAfterOpenCount.Value + " opens");
        }

        // Check if we should fail on open
        if (_shouldFailOnOpen)
        {
            if (_skipFirstFailOnOpen)
            {
                // SetFailOnOpen(skipFirstOpen: true): let this one open through, fail from the next.
                _skipFirstFailOnOpen = false;
            }
            else if (_factoryRef?.ShouldSkipThisOpen() == true)
            {
                // Skip this open (factory-level first open)
            }
            else
            {
                ThrowConfiguredException("Simulated connection open failure");
            }
        }

        // Check if connection should be broken (factory decides)
        if (_isBroken)
        {
            if (_factoryRef?.ShouldSkipThisOpen() == true)
            {
                // Allow this open, but mark as broken for future opens
                _isBroken = false; // Temporarily allow this open
                var original = _state;
                _state = ConnectionState.Open;
                RaiseStateChangedEvent(original);
                return; // Exit early, don't do normal open logic
            }

            throw new InvalidOperationException("Connection is broken");
        }

        // Invoke custom open behavior if set
        _customOpenBehavior?.Invoke();

        if (countAsSyncOpen)
        {
            OpenCount++;
        }

        ParseEmulatedProduct(ConnectionString);
        var originalState = _state;

        _state = ConnectionState.Open;
        RaiseStateChangedEvent(originalState);
    }

    public override void Close()
    {
        _log.Record("Close");
        if (_closeFailureException != null)
        {
            throw _closeFailureException;
        }

        // Matches real DbConnection.Close(), which is a no-op on an already-closed connection —
        // and keeps CloseCount an accurate count of real caller-initiated closes rather than
        // being inflated by an internal redundant call (e.g. Dispose(bool) unconditionally
        // calling Close()).
        if (_state == ConnectionState.Closed)
        {
            return;
        }

        CloseCount++;
        var original = _state;
        _state = ConnectionState.Closed;
        RaiseStateChangedEvent(original);
    }

    public override void ChangeDatabase(string databaseName)
    {
        // As a real provider does: the connection now reports that database. (pengdows.crud does not use this; its tracked
        // connection refuses it, because another database means another context.)
        _log.Record($"ChangeDatabase({databaseName})");
        _changedDatabase = databaseName;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _log.Record("Dispose");
            DisposeCount++;
        }

        try
        {
            _log.Unlogged(Close);
        }
        catch
        {
            // Dispose should not throw, even if Close is configured to fail.
        }
        finally
        {
            base.Dispose(disposing);
            _disposedForEvents = true;
        }

        if (disposing && _disposeFailureException != null)
        {
            throw _disposeFailureException;
        }
    }

    public override async ValueTask DisposeAsync()
    {
        // Not counted here: base.DisposeAsync() below runs Dispose(true), which counts the disposal.
        _log.Record("DisposeAsync");
        try
        {
            await _log.Unlogged(CloseAsync);
        }
        catch
        {
            // Dispose should not throw, even if Close is configured to fail — matches
            // Dispose(bool)'s existing swallow-on-close-failure behavior.
        }

        await _log.Unlogged(BaseDisposeAsync);
        _disposedForEvents = true;
    }

    private ValueTask BaseDisposeAsync() => base.DisposeAsync();

    public override Task CloseAsync()
    {
        _log.Record("CloseAsync");
        _log.Unlogged(Close);
        return Task.CompletedTask;
    }

    private TaskCompletionSource<bool>? _openGate;

    /// <summary>
    /// Makes OpenAsync await a test-controlled gate before performing the physical open, instead
    /// of completing immediately. Lets a test hold a connection's open "in flight" indefinitely
    /// and release it deterministically by completing the returned TaskCompletionSource — used to
    /// prove genuine concurrent-open behavior (e.g. an admission-control semaphore actually
    /// permitting N simultaneous opens, not serializing them) against real overlapping async
    /// calls, without relying on a fixed delay.
    /// </summary>
    public TaskCompletionSource<bool> SetOpenGate()
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _openGate = tcs;
        return tcs;
    }

    private TaskCompletionSource<bool>? _executeGate;

    /// <summary>
    /// The command-execution analogue of <see cref="SetOpenGate"/>: makes the next async execute
    /// call on any <see cref="fakeDbCommand"/> created against this connection
    /// (ExecuteNonQueryAsync, ExecuteScalarAsync, or the reader's ExecuteDbDataReaderAsync) await
    /// this test-controlled gate before running the fake execution logic, instead of completing
    /// immediately. Lets a test hold an async command execution "in flight" and then cancel or
    /// release it deterministically, proving genuine mid-flight cancellation (the fake execution
    /// never actually runs) rather than a completed-then-discarded result. Stays set for every
    /// subsequent command on this connection, same as <see cref="SetOpenGate"/> does for opens —
    /// callers targeting a single operation should use <see cref="DbMode.SingleConnection"/> (or
    /// otherwise ensure this connection instance is only used once) so the gate is unambiguous.
    /// </summary>
    public TaskCompletionSource<bool> SetExecuteGate()
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _executeGateEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _executeGate = tcs;
        return tcs;
    }

    private TaskCompletionSource<bool> _executeGateEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Completes when the first command reaches the gate set by <see cref="SetExecuteGate"/>, so a
    /// test can act while it is in flight without guessing with a delay.
    /// </summary>
    public Task ExecuteGateEntered => _executeGateEntered.Task;

    internal TaskCompletionSource<bool>? ExecuteGate => _executeGate;

    internal void SignalExecuteGateEntered() => _executeGateEntered.TrySetResult(true);

    /// <summary>
    /// When set, a genuine mid-flight cancellation on this connection's <see cref="SetExecuteGate"/>
    /// throws this exception instead of letting the real <see cref="OperationCanceledException"/>
    /// WaitAsync(ct) raises propagate. Simulates a provider that reports a cancelled command as
    /// its own DbException instead of the CLR type ADO.NET callers are expected to be able to rely
    /// on — confirmed live for Microsoft.Data.SqlClient against a real server (G5,
    /// CONCURRENCY.md): a cancelled command there surfaces as a SqlException whose message is
    /// "...Operation cancelled by user.", not an OperationCanceledException. Null (the default)
    /// keeps the normal, well-behaved cancellation path every other fakeDb test relies on.
    /// </summary>
    public Exception? CancellationThrowsAs { get; set; }

    public override Task OpenAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        _log.Record("OpenAsync");
        OpenAsyncCount++;

        var gate = _openGate;
        if (gate == null && _factoryRef != null &&
            _factoryRef.TryGetOpenGateForConnectionString(ConnectionString, out var csGate))
        {
            gate = csGate;
        }

        if (gate == null)
        {
            try
            {
                OpenCore(countAsSyncOpen: false);
                return Task.CompletedTask;
            }
            catch (Exception ex)
            {
                return Task.FromException(ex);
            }
        }

        return OpenAsyncWithGate(gate, cancellationToken);
    }

    private async Task OpenAsyncWithGate(TaskCompletionSource<bool> gate, CancellationToken cancellationToken)
    {
        await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        OpenCore(countAsSyncOpen: false);
    }

    private SupportedDatabase ParseEmulatedProduct(string? connStr)
    {
        if (EmulatedProduct == SupportedDatabase.Unknown)
        {
            var builder = new DbConnectionStringBuilder { ConnectionString = connStr ?? string.Empty };
            if (!builder.TryGetValue("EmulatedProduct", out var raw))
            {
                EmulatedProduct = SupportedDatabase.Unknown;
            }
            else
            {
                // If parsing fails, default to Unknown rather than throwing
                var rawText = raw?.ToString();
                EmulatedProduct = Enum.TryParse<SupportedDatabase>(rawText, true, out var result)
                    ? result
                    : SupportedDatabase.Unknown;
            }
        }

        return EmulatedProduct;
    }

    /// <summary>
    /// When false, this connection never raises <see cref="DbConnection.StateChange"/>, like drivers
    /// that don't implement it (Snowflake.Data's SnowflakeDbConnection). Default true.
    /// </summary>
    public bool RaiseStateChangeEvents { get; set; } = true;

    /// <summary>
    /// When true, adding or removing a <see cref="DbConnection.StateChange"/> handler after this connection
    /// has been disposed throws <see cref="ObjectDisposedException"/>, as AdoNetCore.AseClient's
    /// AseConnection does. Default false.
    /// </summary>
    public bool ThrowOnStateChangeAccessAfterDispose { get; set; }

    private bool _disposedForEvents;
    private StateChangeEventHandler? _stateChange;

    /// <summary>
    /// The number of handlers currently subscribed to <see cref="DbConnection.StateChange"/>.
    /// </summary>
    public int StateChangeSubscriberCount => _stateChange?.GetInvocationList().Length ?? 0;

    public override event StateChangeEventHandler? StateChange
    {
        add
        {
            ThrowIfStateChangeAccessRefused();
            _stateChange += value;
        }
        remove
        {
            ThrowIfStateChangeAccessRefused();
            _stateChange -= value;
        }
    }

    private void ThrowIfStateChangeAccessRefused()
    {
        if (ThrowOnStateChangeAccessAfterDispose && _disposedForEvents)
        {
            throw new ObjectDisposedException(nameof(fakeDbConnection));
        }
    }

    protected override void OnStateChange(StateChangeEventArgs stateChange)
    {
        _stateChange?.Invoke(this, stateChange);
    }

    private void RaiseStateChangedEvent(ConnectionState originalState)
    {
        if (RaiseStateChangeEvents && _state != originalState)
        {
            OnStateChange(new StateChangeEventArgs(originalState, _state));
        }
    }

    /// <summary>
    /// Configure the connection to throw an exception on Close/CloseAsync. Dispose/DisposeAsync
    /// swallow it.
    /// </summary>
    public void SetFailOnClose(Exception? exception)
    {
        _closeFailureException = exception;
    }

    private Exception? _disposeFailureException;

    /// <summary>
    /// Makes <c>Dispose</c> throw <paramref name="exception"/> after the connection has been closed and disposed, as a provider
    /// whose cleanup fails does. Unlike <see cref="SetFailOnClose"/>, whose failure Dispose swallows.
    /// </summary>
    public void SetFailOnDispose(Exception? exception)
    {
        _disposeFailureException = exception;
    }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        _log.Record($"BeginTransaction({isolationLevel})");
        return CreateTransaction(isolationLevel);
    }

    // A provider with a native async begin does not run its sync one: the fake keeps the two routes apart too.
    protected override ValueTask<DbTransaction> BeginDbTransactionAsync(IsolationLevel isolationLevel,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<DbTransaction>(cancellationToken);
        }

        _log.Record($"BeginTransactionAsync({isolationLevel})");
        try
        {
            return new ValueTask<DbTransaction>(CreateTransaction(isolationLevel));
        }
        catch (Exception ex)
        {
            return ValueTask.FromException<DbTransaction>(ex);
        }
    }

    private DbTransaction CreateTransaction(IsolationLevel isolationLevel)
    {
        if (_shouldFailOnBeginTransaction)
        {
            ThrowConfiguredException("Simulated transaction begin failure");
        }

        if (_isBroken)
        {
            throw new InvalidOperationException("Cannot begin transaction on broken connection");
        }

        if (_state != ConnectionState.Open)
        {
            throw new InvalidOperationException("Connection must be open to begin transaction");
        }

        var tx = new fakeDbTransaction(this, isolationLevel);
        if (_transactionCommitException != null)
        {
            tx.CommitException = _transactionCommitException;
        }

        if (_transactionRollbackException != null)
        {
            tx.RollbackException = _transactionRollbackException;
        }

        if (_transactionDisposeException != null)
        {
            tx.DisposeException = _transactionDisposeException;
        }

        LastTransaction = tx;
        return tx;
    }

    protected override DbCommand CreateDbCommand()
    {
        _log.Record("CreateCommand");
        if (_shouldFailOnCommand)
        {
            ThrowConfiguredException("Simulated command creation failure");
        }

        if (_isBroken)
        {
            throw new InvalidOperationException("Cannot create command on broken connection");
        }

        // Invoke custom command behavior if set
        _customCommandBehavior?.Invoke();

        var command = CommandFactory?.Invoke(this) ?? new fakeDbCommand(this);
        if (NextCommandLastInsertedId != null)
        {
            command.LastInsertedId = NextCommandLastInsertedId;
        }

        command.BlockSynchronousExecution = BlockSynchronousCommandExecution;
        if (DriverQuirks.CommandTypeDefaultsToZero)
        {
            command.CommandType = 0;
        }

        CreatedCommands.Add(command);
        LastCreatedCommand = command;
        return command;
    }

    // With no collection named, GetSchema returns MetaDataCollections, the list of collections the provider serves
    // (DbConnection.GetSchema()).
    public override DataTable GetSchema()
    {
        return GetSchema(DbMetaDataCollectionNames.MetaDataCollections);
    }

    public override DataTable GetSchema(string collectionName, string?[] restrictionValues)
    {
        if (SchemaException != null)
        {
            throw SchemaException;
        }

        return base.GetSchema(collectionName, restrictionValues);
    }

    public override DataTable GetSchema(string meta)
    {
        if (SchemaException != null)
        {
            throw SchemaException;
        }

        if (_emulatedProduct.HasValue && ProductsWithoutSchemaSupport.Contains(_emulatedProduct.Value))
        {
            throw new NotSupportedException("Specified method is not supported.");
        }

        if (string.Equals(meta, DbMetaDataCollectionNames.MetaDataCollections, StringComparison.OrdinalIgnoreCase))
        {
            return CreateMetaDataCollections();
        }

        // Real providers refuse a collection they do not serve (SqlClient: "The requested collection (x) is not defined.").
        if (!string.Equals(meta, DbMetaDataCollectionNames.DataSourceInformation, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"The requested collection ({meta}) is not defined.", nameof(meta));
        }

        if (_schemaTable != null)
        {
            return _schemaTable;
        }

        if (_emulatedProduct is null)
        {
            throw new InvalidOperationException("EmulatedProduct must be configured via connection string.");
        }

        if (_emulatedProduct == SupportedDatabase.Unknown)
        {
            _schemaTable = new DataTable(DbMetaDataCollectionNames.DataSourceInformation);
            _schemaTable.Columns.Add("DataSourceProductName", typeof(string));
            _schemaTable.Columns.Add("DataSourceProductVersion", typeof(string));
            _schemaTable.Columns.Add("ParameterMarkerPattern", typeof(string));
            _schemaTable.Columns.Add("ParameterMarkerFormat", typeof(string));
            _schemaTable.Columns.Add("ParameterNameMaxLength", typeof(int));
            _schemaTable.Columns.Add("ParameterNamePattern", typeof(string));
            _schemaTable.Columns.Add("ParameterNamePatternRegex", typeof(string));
            _schemaTable.Columns.Add("SupportsNamedParameters", typeof(bool));
            _schemaTable.Rows.Add("UnknownDb", "1", "@p[0-9]+", "@{0}", 64, "@\\w+", "@\\w+", true);
            return _schemaTable;
        }

        var resourceName = $"pengdows.crud.fakeDb.xml.{_emulatedProduct}.schema.xml";

        using var stream = typeof(fakeDbConnection).Assembly
                               .GetManifestResourceStream(resourceName)
                           ?? throw new FileNotFoundException($"Embedded schema not found: {resourceName}");

        var table = new DataTable();
        table.ReadXml(stream);
        _schemaTable = table;
        return _schemaTable;
    }

    // The common schema collections page's MetaDataCollections shape: the two collections fakeDb serves.
    private static DataTable CreateMetaDataCollections()
    {
        var table = new DataTable(DbMetaDataCollectionNames.MetaDataCollections);
        table.Columns.Add(DbMetaDataColumnNames.CollectionName, typeof(string));
        table.Columns.Add(DbMetaDataColumnNames.NumberOfRestrictions, typeof(int));
        table.Columns.Add(DbMetaDataColumnNames.NumberOfIdentifierParts, typeof(int));
        table.Rows.Add(DbMetaDataCollectionNames.MetaDataCollections, 0, 0);
        table.Rows.Add(DbMetaDataCollectionNames.DataSourceInformation, 0, 0);
        return table;
    }
}
