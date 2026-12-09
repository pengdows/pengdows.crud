namespace pengdows.crud.metrics;

/// <summary>
/// Snapshot of cheap database metrics collected per <see cref="IExecutionContext"/> instance.
/// </summary>
/// <param name="Read">Metrics scoped to read operations.</param>
/// <param name="Write">Metrics scoped to write operations.</param>
/// <param name="ConnectionsCurrent">Connection leases the context currently holds. A lease is a connection the context has handed out, from acquisition until it is disposed (opened or not); it is not a count of the provider's physical connections.</param>
/// <param name="PeakOpenConnections">Most connection leases held at the same time since context creation.</param>
/// <param name="ConnectionsOpened">Connection leases acquired since context creation.</param>
/// <param name="ConnectionsClosed">Connection leases released since context creation.</param>
/// <param name="AvgConnectionHoldMs">Exponential weighted moving average of how long a connection lease is held, in milliseconds.</param>
/// <param name="AvgConnectionOpenMs">Exponential weighted moving average of connection open duration in milliseconds.</param>
/// <param name="AvgConnectionCloseMs">Exponential weighted moving average of connection close duration in milliseconds.</param>
/// <param name="LongLivedConnections">Count of connection leases held longer than the configured threshold.</param>
/// <param name="CommandsExecuted">Total commands that completed successfully.</param>
/// <param name="CommandsFailed">Total commands that failed.</param>
/// <param name="CommandsTimedOut">Commands that failed due to a timeout.</param>
/// <param name="CommandsCancelled">Commands cancelled via <see cref="CancellationToken"/>.</param>
/// <param name="AvgCommandMs">Exponential weighted moving average of command duration in milliseconds.</param>
/// <param name="P95CommandMs">Approximate 95th percentile command duration (milliseconds).</param>
/// <param name="P99CommandMs">Approximate 99th percentile command duration (milliseconds).</param>
/// <param name="MaxParametersObserved">Maximum parameter count observed on a command.</param>
/// <param name="RowsReadTotal">Total rows read by data readers.</param>
/// <param name="RowsAffectedTotal">Total rows affected by non-query operations.</param>
/// <param name="PreparedStatements">Number of commands successfully prepared.</param>
/// <param name="StatementsCached">Number of unique prepared statement shapes cached.</param>
/// <param name="StatementsEvicted">Number of cached statement shapes evicted.</param>
/// <param name="TransactionsActive">Current active transactions.</param>
/// <param name="TransactionsMax">Historical max concurrent transactions.</param>
/// <param name="AvgTransactionMs">Exponential weighted moving average of transaction duration in milliseconds.</param>
/// <param name="TransactionsCommitted">Total transactions successfully committed.</param>
/// <param name="TransactionsRolledBack">Total transactions rolled back.</param>
/// <param name="SlowCommandsTotal">Total commands that exceeded the slow-command threshold.</param>
/// <param name="P95TransactionMs">Approximate 95th percentile transaction duration (milliseconds).</param>
/// <param name="P99TransactionMs">Approximate 99th percentile transaction duration (milliseconds).</param>
/// <param name="ErrorDeadlocks">Total deadlock errors detected.</param>
/// <param name="ErrorSerializationFailures">Total serialization failures (snapshot isolation conflicts).</param>
/// <param name="ErrorConstraintViolations">Total constraint violation errors (unique, FK, not-null, check).</param>
/// <param name="SessionInitCount">Number of physical connections on which session settings were applied.</param>
/// <param name="AvgSessionInitMs">Exponential weighted moving average of session settings application time in milliseconds.
/// This is the time spent executing dialect-specific SET statements (e.g. SET SESSION sql_mode, SET SEARCH_PATH).
/// Combined with <see cref="AvgConnectionOpenMs"/> this allows isolating TCP/auth cost from session-settings RTT cost.</param>
/// <param name="AvgFailedCommandMs">Exponential weighted moving average of failed command duration in milliseconds.
/// Tracks cancelled, timed-out, and error-failed commands independently from <see cref="AvgCommandMs"/>
/// so that the success-path latency distribution (Avg / P95 / P99) remains internally consistent.</param>
public sealed record DatabaseMetrics(
    DatabaseRoleMetrics Read,
    DatabaseRoleMetrics Write,
    int ConnectionsCurrent,
    int PeakOpenConnections,
    long ConnectionsOpened,
    long ConnectionsClosed,
    double AvgConnectionHoldMs,
    double AvgConnectionOpenMs,
    double AvgConnectionCloseMs,
    long LongLivedConnections,
    long CommandsExecuted,
    long CommandsFailed,
    long CommandsTimedOut,
    long CommandsCancelled,
    double AvgCommandMs,
    double P95CommandMs,
    double P99CommandMs,
    int MaxParametersObserved,
    long RowsReadTotal,
    long RowsAffectedTotal,
    long PreparedStatements,
    long StatementsCached,
    long StatementsEvicted,
    int TransactionsActive,
    int TransactionsMax,
    double AvgTransactionMs,
    long TransactionsCommitted,
    long TransactionsRolledBack,
    long SlowCommandsTotal,
    double P95TransactionMs,
    double P99TransactionMs,
    long ErrorDeadlocks,
    long ErrorSerializationFailures,
    long ErrorConstraintViolations,
    long SessionInitCount,
    double AvgSessionInitMs,
    double AvgFailedCommandMs = 0d)
{
    /// <summary>Gets whether the command P95/P99 values contain percentile data.</summary>
    public bool CommandPercentilesAvailable { get; init; }

    /// <summary>Gets whether the transaction P95/P99 values contain percentile data.</summary>
    public bool TransactionPercentilesAvailable { get; init; }

    /// <summary>Gets the exponential weighted moving average from reader acquisition until its first row, in milliseconds.</summary>
    public double AvgReaderTimeToFirstRowMs { get; init; }

    /// <summary>Gets the exponential weighted moving average from the first row until reader disposal, in milliseconds.</summary>
    public double AvgReaderConsumptionMs { get; init; }

    /// <summary>Gets the exponential weighted moving average of the complete reader lease lifetime, in milliseconds.</summary>
    public double AvgReaderLeaseMs { get; init; }

    /// <summary>Gets cumulative read/write requests admitted by the context.</summary>
    public long ReadRequests { get; init; }
    public long WriteRequests { get; init; }

    /// <summary>Gets cumulative requests that waited for a pool slot.</summary>
    public long ReadPoolWaits { get; init; }
    public long WritePoolWaits { get; init; }

    /// <summary>Gets cumulative pool acquisition timeouts.</summary>
    public long ReadPoolTimeouts { get; init; }
    public long WritePoolTimeouts { get; init; }

    /// <summary>Gets cumulative mode-lock waits and timeouts.</summary>
    public long ModeWaits { get; init; }
    public long ModeTimeouts { get; init; }
}
