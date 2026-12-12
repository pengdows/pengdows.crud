// =============================================================================
// FILE: MetricsCollector.cs
// PURPOSE: Collects performance metrics for database operations.
//
// AI SUMMARY:
// - Central metrics collection for connections, commands, and transactions.
// - Thread-safe: uses Interlocked/Volatile for all counters.
// - Connection metrics:
//   * ConnectionOpened/Closed, current/max counts
//   * Connection hold duration (EWMA), open/close duration
//   * Long-lived connection tracking (threshold-based)
// - Command metrics:
//   * Commands executed/failed/timed out/cancelled
//   * Average command duration (EWMA), P95/P99 percentiles
//   * Max parameters observed, rows read/affected
//   * Prepared statements, statement cache hits/evictions
// - Transaction metrics:
//   * Active/max transactions, average duration
// - EWMA (Exponentially Weighted Moving Average): smoothed averages.
// - PercentileRing: circular buffer for approximate P95/P99 calculation.
// - MetricsSnapshot: immutable point-in-time metrics capture.
// - MetricsChanged event: notifies subscribers of metric updates.
// - ToMilliseconds(): Converts Stopwatch ticks to milliseconds.
// =============================================================================

using System.Diagnostics;
using pengdows.crud.enums;
using pengdows.crud.metrics;

namespace pengdows.crud.@internal;

internal sealed class MetricsCollector
{
    private readonly IMetricsOptions _options;
    private readonly MetricsCollector? _parent;
    private readonly Ewma _commandDuration = new(64);
    private readonly Ewma _failedCommandDuration = new(64);
    private readonly Ewma _connectionHold = new(64);
    private readonly Ewma _connectionOpenDuration = new(64);
    private readonly Ewma _connectionCloseDuration = new(64);
    private readonly Ewma _transactionDuration = new(32);
    private readonly Ewma _readerTimeToFirstRow = new(64);
    private readonly Ewma _readerConsumption = new(64);
    private readonly Ewma _readerLease = new(64);
    private readonly PercentileRing? _percentileRing;
    private readonly PercentileRing? _transactionPercentileRing;
    private Action? _metricsChanged;

    private int _connectionsCurrent;
    private int _connectionsMax;
    private long _connectionsOpened;
    private long _connectionsClosed;
    private long _longLivedConnections;

    // Held leases. A root collector and its children share one table; each lease is tracked once, under its owner.
    private readonly LiveLeaseTable _liveLeases;
    private readonly int _ownerId = Interlocked.Increment(ref s_nextOwnerId);
    private static int s_nextOwnerId;

    /// <summary>Returned by <see cref="ConnectionOpened(object, long)"/> when the lease has no acquire stamp to age it by.</summary>
    internal const int UntrackedLeaseSlot = -2;

    private long _commandsExecuted;
    private long _commandsFailed;
    private long _commandsTimedOut;
    private long _commandsCancelled;
    private int _maxParametersObserved;
    private long _rowsReadTotal;
    private long _rowsAffectedTotal;
    private long _preparedStatements;
    private long _statementsCached;
    private long _statementsEvicted;

    private long _slowCommandsTotal;
    private long _errorDeadlocks;
    private long _errorSerializationFailures;
    private long _errorConstraintViolations;

    private long _sessionInitCount;
    private readonly Ewma _sessionInitDuration = new(16);

    private int _transactionsActive;
    private int _transactionsMax;
    private long _transactionsCommitted;
    private long _transactionsRolledBack;

    internal MetricsCollector(IMetricsOptions options, MetricsCollector? parent = null)
    {
        _options = options ?? MetricsOptions.Default;
        _parent = parent;
        _liveLeases = parent?._liveLeases ?? new LiveLeaseTable();
        if (_options.EnableApproxPercentiles)
        {
            _percentileRing = new PercentileRing(_options.PercentileWindowSize);
            _transactionPercentileRing = new PercentileRing(_options.PercentileWindowSize);
        }
    }

    internal event Action MetricsChanged
    {
        add => AddHandler(ref _metricsChanged, value);
        remove => RemoveHandler(ref _metricsChanged, value);
    }

    internal static double ToMilliseconds(long ticks)
    {
        if (ticks <= 0)
        {
            return 0d;
        }

        return ticks * 1000d / Stopwatch.Frequency;
    }

    internal void ConnectionOpened()
    {
        _parent?.ConnectionOpened();
        CountOpened();
    }

    /// <summary>
    /// Counts a lease and records it as live, so <see cref="LongLivedConnections"/> can classify it while it is still held.
    /// Returns the slot the lease was recorded in; pass it back to <see cref="ConnectionClosed(object, int, double)"/>.
    /// </summary>
    internal int ConnectionOpened(object lease, long acquiredAt)
    {
        _parent?.ConnectionOpened();
        CountOpened();
        if (acquiredAt <= 0)
        {
            return UntrackedLeaseSlot;
        }

        // Stamped on Stopwatch, the clock CountLiveLongLived reads. acquiredAt comes from the governor's injected clock,
        // whose origin need not match Stopwatch's, so it cannot be used to age the lease here.
        return _liveLeases.Track(lease, Stopwatch.GetTimestamp(), _ownerId);
    }

    private void CountOpened()
    {
        var current = Interlocked.Increment(ref _connectionsCurrent);
        UpdateMax(ref _connectionsMax, current);
        Interlocked.Increment(ref _connectionsOpened);
        NotifyUpdated();
    }

    internal void ConnectionClosed(double holdDurationMs)
    {
        _parent?.ConnectionClosed(holdDurationMs);
        CountClosed(holdDurationMs);
    }

    /// <summary>
    /// Counts a released lease and removes it from the live set. The lease is counted once as released, never as live too.
    /// </summary>
    internal void ConnectionClosed(object lease, int slot, double holdDurationMs)
    {
        // Dropped from the live set first, then counted as released. A snapshot in between can miss the lease for a moment,
        // but never counts it twice: counting first would let a snapshot see it as both released and live.
        _liveLeases.Untrack(lease, slot);
#if PENGDOWS_CRUD_TEST_HOOKS
        TestOnlyBetweenLiveRemovalAndReleasedCount?.Invoke();
#endif
        _parent?.ConnectionClosed(holdDurationMs);
        CountClosed(holdDurationMs);
    }

#if PENGDOWS_CRUD_TEST_HOOKS
    /// <summary>
    /// Test-only seam between the live-set removal and the released count, where a snapshot can miss a lease for a moment.
    /// </summary>
    internal Action? TestOnlyBetweenLiveRemovalAndReleasedCount { get; set; }
#endif

    private void CountClosed(double holdDurationMs)
    {
        Decrement(ref _connectionsCurrent);
        Interlocked.Increment(ref _connectionsClosed);
        if (holdDurationMs > 0d)
        {
            _connectionHold.AddSample(holdDurationMs);
            if (holdDurationMs >= _options.LongConnectionThreshold.TotalMilliseconds)
            {
                Interlocked.Increment(ref _longLivedConnections);
            }
        }

        NotifyUpdated();
    }

    internal void RecordConnectionOpenDuration(double durationMs)
    {
        _parent?.RecordConnectionOpenDuration(durationMs);
        if (durationMs <= 0d)
        {
            return;
        }

        _connectionOpenDuration.AddSample(durationMs);
        NotifyUpdated();
    }

    internal void RecordConnectionCloseDuration(double durationMs)
    {
        _parent?.RecordConnectionCloseDuration(durationMs);
        if (durationMs <= 0d)
        {
            return;
        }

        _connectionCloseDuration.AddSample(durationMs);
        NotifyUpdated();
    }

    internal long CommandStarted(int parameterCount)
    {
        _parent?.CommandStarted(parameterCount);
        if (parameterCount > 0)
        {
            var previous = Volatile.Read(ref _maxParametersObserved);
            UpdateMax(ref _maxParametersObserved, parameterCount);
            if (parameterCount > previous)
            {
                NotifyUpdated();
            }
        }

        return Stopwatch.GetTimestamp();
    }

    internal void CommandSucceeded(long startTimestamp, long rowsAffected)
    {
        _parent?.CommandSucceeded(startTimestamp, rowsAffected);
        RecordCommandDuration(startTimestamp, true);
        if (rowsAffected > 0)
        {
            Interlocked.Add(ref _rowsAffectedTotal, rowsAffected);
        }

        Interlocked.Increment(ref _commandsExecuted);
        NotifyUpdated();
    }

    internal void CommandCancelled(long startTimestamp)
    {
        _parent?.CommandCancelled(startTimestamp);
        RecordCommandDuration(startTimestamp, false);
        Interlocked.Increment(ref _commandsCancelled);
        Interlocked.Increment(ref _commandsFailed);
        NotifyUpdated();
    }

    internal void CommandTimedOut(long startTimestamp)
    {
        _parent?.CommandTimedOut(startTimestamp);
        RecordCommandDuration(startTimestamp, false);
        Interlocked.Increment(ref _commandsTimedOut);
        Interlocked.Increment(ref _commandsFailed);
        NotifyUpdated();
    }

    internal void CommandFailed(long startTimestamp)
    {
        _parent?.CommandFailed(startTimestamp);
        RecordCommandDuration(startTimestamp, false);
        Interlocked.Increment(ref _commandsFailed);
        NotifyUpdated();
    }

    internal void RecordDbError(DbErrorCategory category)
    {
        _parent?.RecordDbError(category);
        switch (category)
        {
            case DbErrorCategory.Deadlock:
                Interlocked.Increment(ref _errorDeadlocks);
                NotifyUpdated();
                break;
            case DbErrorCategory.SerializationFailure:
                Interlocked.Increment(ref _errorSerializationFailures);
                NotifyUpdated();
                break;
            case DbErrorCategory.ConstraintViolation:
                Interlocked.Increment(ref _errorConstraintViolations);
                NotifyUpdated();
                break;
        }
    }

    internal void RecordRowsRead(long count)
    {
        _parent?.RecordRowsRead(count);
        if (count <= 0)
        {
            return;
        }

        Interlocked.Add(ref _rowsReadTotal, count);
        NotifyUpdated();
    }

    // All three timestamps must come from one clock; the reader supplies the moment the lease ended so that they do.
    internal void RecordReaderDurations(long leaseStartTimestamp, long firstRowTimestamp, long completedTimestamp)
    {
        _parent?.RecordReaderDurations(leaseStartTimestamp, firstRowTimestamp, completedTimestamp);
        var leaseMs = ToMilliseconds(completedTimestamp - leaseStartTimestamp);
        if (leaseMs <= 0d)
        {
            return;
        }

        _readerLease.AddSample(leaseMs);
        if (firstRowTimestamp > leaseStartTimestamp)
        {
            var firstRowMs = ToMilliseconds(firstRowTimestamp - leaseStartTimestamp);
            if (firstRowMs > 0d)
            {
                _readerTimeToFirstRow.AddSample(firstRowMs);
            }

            var consumptionMs = ToMilliseconds(completedTimestamp - firstRowTimestamp);
            if (consumptionMs > 0d)
            {
                _readerConsumption.AddSample(consumptionMs);
            }
        }

        NotifyUpdated();
    }

    internal void RecordRowsAffected(long count)
    {
        _parent?.RecordRowsAffected(count);
        if (count <= 0)
        {
            return;
        }

        Interlocked.Add(ref _rowsAffectedTotal, count);
        NotifyUpdated();
    }

    internal void RecordPreparedStatement()
    {
        _parent?.RecordPreparedStatement();
        Interlocked.Increment(ref _preparedStatements);
        NotifyUpdated();
    }

    internal void RecordStatementCached()
    {
        _parent?.RecordStatementCached();
        Interlocked.Increment(ref _statementsCached);
        NotifyUpdated();
    }

    internal void RecordSessionInitDuration(double durationMs)
    {
        _parent?.RecordSessionInitDuration(durationMs);
        Interlocked.Increment(ref _sessionInitCount);
        if (durationMs > 0d)
        {
            _sessionInitDuration.AddSample(durationMs);
        }

        NotifyUpdated();
    }

    internal void RecordStatementEvicted(int count)
    {
        _parent?.RecordStatementEvicted(count);
        if (count <= 0)
        {
            return;
        }

        Interlocked.Add(ref _statementsEvicted, count);
        NotifyUpdated();
    }

    internal long TransactionStarted()
    {
        _parent?.TransactionStarted();
        var active = Interlocked.Increment(ref _transactionsActive);
        UpdateMax(ref _transactionsMax, active);
        NotifyUpdated();
        return Stopwatch.GetTimestamp();
    }

    internal void TransactionCommitted(long startTimestamp)
    {
        _parent?.TransactionCommitted(startTimestamp);
        Interlocked.Increment(ref _transactionsCommitted);
        CompleteTransactionInternal(startTimestamp);
    }

    internal void TransactionRolledBack(long startTimestamp)
    {
        _parent?.TransactionRolledBack(startTimestamp);
        Interlocked.Increment(ref _transactionsRolledBack);
        CompleteTransactionInternal(startTimestamp);
    }

    // A transaction that ended neither committed nor rolled back (a failed commit or rollback) is
    // no longer active, but is counted in neither outcome bucket (REV-025).
    internal void TransactionAbandoned()
    {
        _parent?.TransactionAbandoned();
        Decrement(ref _transactionsActive);
        NotifyUpdated();
    }

    private void CompleteTransactionInternal(long startTimestamp)
    {
        Decrement(ref _transactionsActive);
        var duration = ToMilliseconds(Stopwatch.GetTimestamp() - startTimestamp);
        if (duration > 0d)
        {
            _transactionDuration.AddSample(duration);
            _transactionPercentileRing?.Add(duration);
        }

        NotifyUpdated();
    }

    /// <summary>
    /// Leases still held that have already exceeded the long-connection threshold. Best-effort: the released and live
    /// counts are read without a lock, so a lease closing during a snapshot can be seen once or briefly not at all.
    /// </summary>
    private long CountLiveLongLived()
    {
        var thresholdMs = _options.LongConnectionThreshold.TotalMilliseconds;
        var now = Stopwatch.GetTimestamp();
        // The root counts every held lease in the shared table; a child counts only the leases it owns.
        return _liveLeases.CountLongLived(_parent == null ? null : _ownerId, thresholdMs, now);
    }

    internal MetricsSnapshot CreateSnapshot()
    {
        var percentiles = _percentileRing?.CreateSnapshot() ?? PercentileSnapshot.Empty;
        var txnPercentiles = _transactionPercentileRing?.CreateSnapshot() ?? PercentileSnapshot.Empty;
        return new MetricsSnapshot(
            Volatile.Read(ref _connectionsCurrent),
            Volatile.Read(ref _connectionsMax),
            Interlocked.Read(ref _connectionsOpened),
            Interlocked.Read(ref _connectionsClosed),
            _connectionHold.GetValue(),
            _connectionOpenDuration.GetValue(),
            _connectionCloseDuration.GetValue(),
            Interlocked.Read(ref _longLivedConnections) + CountLiveLongLived(),
            Interlocked.Read(ref _commandsExecuted),
            Interlocked.Read(ref _commandsFailed),
            Interlocked.Read(ref _commandsTimedOut),
            Interlocked.Read(ref _commandsCancelled),
            _commandDuration.GetValue(),
            percentiles.P95,
            percentiles.P99,
            percentiles.Available,
            _failedCommandDuration.GetValue(),
            Volatile.Read(ref _maxParametersObserved),
            Interlocked.Read(ref _rowsReadTotal),
            Interlocked.Read(ref _rowsAffectedTotal),
            Interlocked.Read(ref _preparedStatements),
            Interlocked.Read(ref _statementsCached),
            Interlocked.Read(ref _statementsEvicted),
            Volatile.Read(ref _transactionsActive),
            Volatile.Read(ref _transactionsMax),
            _transactionDuration.GetValue(),
            Interlocked.Read(ref _transactionsCommitted),
            Interlocked.Read(ref _transactionsRolledBack),
            Interlocked.Read(ref _slowCommandsTotal),
            txnPercentiles.P95,
            txnPercentiles.P99,
            txnPercentiles.Available,
            Interlocked.Read(ref _errorDeadlocks),
            Interlocked.Read(ref _errorSerializationFailures),
            Interlocked.Read(ref _errorConstraintViolations),
            Interlocked.Read(ref _sessionInitCount),
            _sessionInitDuration.GetValue(),
            _readerTimeToFirstRow.GetValue(),
            _readerConsumption.GetValue(),
            _readerLease.GetValue());
    }

    private static void AddHandler(ref Action? field, Action handler)
    {
        if (handler == null)
        {
            return;
        }

        Action? current;
        Action? updated;
        do
        {
            current = Volatile.Read(ref field);
            updated = (Action?)Delegate.Combine(current, handler);
        } while (Interlocked.CompareExchange(ref field, updated, current) != current);
    }

    private static void RemoveHandler(ref Action? field, Action handler)
    {
        if (handler == null)
        {
            return;
        }

        Action? current;
        Action? updated;
        do
        {
            current = Volatile.Read(ref field);
            updated = (Action?)Delegate.Remove(current, handler);
        } while (Interlocked.CompareExchange(ref field, updated, current) != current);
    }

    private void NotifyUpdated()
    {
        var handler = Volatile.Read(ref _metricsChanged);

        try
        {
            handler?.Invoke();
        }
        catch
        {
            // Metrics notification is instrumentation, not execution — it must never be able to
            // turn an already-successful database command into an apparent failure by throwing
            // back into the caller (see DatabaseContext.OnMetricsCollectorUpdated for the
            // per-subscriber isolation on the public MetricsUpdated event this ultimately feeds).
        }
    }

    private void RecordCommandDuration(long startTimestamp, bool success)
    {
        if (startTimestamp == 0)
        {
            return;
        }

        var elapsed = ToMilliseconds(Stopwatch.GetTimestamp() - startTimestamp);
        if (elapsed <= 0d)
        {
            return;
        }

        // Success and failure paths feed separate EWMAs so AvgCommandMs, P95, and P99
        // all describe the same population (successful commands only). Mixing failures
        // into the success EWMA causes Avg to diverge from percentiles when failures
        // are disproportionately slow (e.g. a few slow constraint violations push Avg
        // above P99, which is mathematically impossible for a consistent population).
        if (success)
        {
            _commandDuration.AddSample(elapsed);
            _percentileRing?.Add(elapsed);
        }
        else
        {
            _failedCommandDuration.AddSample(elapsed);
        }

        if (elapsed >= _options.SlowCommandThreshold.TotalMilliseconds)
        {
            Interlocked.Increment(ref _slowCommandsTotal);
        }
    }

    private static void UpdateMax(ref int target, int candidate)
    {
        int current;
        while (candidate > (current = Volatile.Read(ref target)))
        {
            if (Interlocked.CompareExchange(ref target, candidate, current) == current)
            {
                break;
            }
        }
    }

    private static void Decrement(ref int field)
    {
        int current;
        do
        {
            current = Volatile.Read(ref field);
            if (current == 0)
            {
                return;
            }
        } while (Interlocked.CompareExchange(ref field, current - 1, current) != current);
    }

    internal readonly struct MetricsSnapshot(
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
        bool CommandPercentilesAvailable,
        double AvgFailedCommandMs,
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
        bool TransactionPercentilesAvailable,
        long ErrorDeadlocks,
        long ErrorSerializationFailures,
        long ErrorConstraintViolations,
        long SessionInitCount,
        double AvgSessionInitMs,
        double AvgReaderTimeToFirstRowMs,
        double AvgReaderConsumptionMs,
        double AvgReaderLeaseMs)
    {
        public int ConnectionsCurrent { get; } = ConnectionsCurrent;
        public int PeakOpenConnections { get; } = PeakOpenConnections;
        public long ConnectionsOpened { get; } = ConnectionsOpened;
        public long ConnectionsClosed { get; } = ConnectionsClosed;
        public double AvgConnectionHoldMs { get; } = AvgConnectionHoldMs;
        public double AvgConnectionOpenMs { get; } = AvgConnectionOpenMs;
        public double AvgConnectionCloseMs { get; } = AvgConnectionCloseMs;
        public long LongLivedConnections { get; } = LongLivedConnections;
        public long CommandsExecuted { get; } = CommandsExecuted;
        public long CommandsFailed { get; } = CommandsFailed;
        public long CommandsTimedOut { get; } = CommandsTimedOut;
        public long CommandsCancelled { get; } = CommandsCancelled;
        public double AvgCommandMs { get; } = AvgCommandMs;
        public double P95CommandMs { get; } = P95CommandMs;
        public double P99CommandMs { get; } = P99CommandMs;
        public bool CommandPercentilesAvailable { get; } = CommandPercentilesAvailable;
        public double AvgFailedCommandMs { get; } = AvgFailedCommandMs;
        public int MaxParametersObserved { get; } = MaxParametersObserved;
        public long RowsReadTotal { get; } = RowsReadTotal;
        public long RowsAffectedTotal { get; } = RowsAffectedTotal;
        public long PreparedStatements { get; } = PreparedStatements;
        public long StatementsCached { get; } = StatementsCached;
        public long StatementsEvicted { get; } = StatementsEvicted;
        public int TransactionsActive { get; } = TransactionsActive;
        public int TransactionsMax { get; } = TransactionsMax;
        public double AvgTransactionMs { get; } = AvgTransactionMs;
        public long TransactionsCommitted { get; } = TransactionsCommitted;
        public long TransactionsRolledBack { get; } = TransactionsRolledBack;
        public long SlowCommandsTotal { get; } = SlowCommandsTotal;
        public double P95TransactionMs { get; } = P95TransactionMs;
        public double P99TransactionMs { get; } = P99TransactionMs;
        public bool TransactionPercentilesAvailable { get; } = TransactionPercentilesAvailable;
        public long ErrorDeadlocks { get; } = ErrorDeadlocks;
        public long ErrorSerializationFailures { get; } = ErrorSerializationFailures;
        public long ErrorConstraintViolations { get; } = ErrorConstraintViolations;
        public long SessionInitCount { get; } = SessionInitCount;
        public double AvgSessionInitMs { get; } = AvgSessionInitMs;
        public double AvgReaderTimeToFirstRowMs { get; } = AvgReaderTimeToFirstRowMs;
        public double AvgReaderConsumptionMs { get; } = AvgReaderConsumptionMs;
        public double AvgReaderLeaseMs { get; } = AvgReaderLeaseMs;
    }

    private sealed class Ewma
    {
        private readonly double _alpha;
        private double _value;
        private int _initialized;

        internal Ewma(int halfLife)
        {
            if (halfLife <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(halfLife));
            }

            _alpha = 1d - Math.Pow(0.5d, 1d / halfLife);
        }

        internal void AddSample(double sample)
        {
            if (double.IsNaN(sample) || double.IsInfinity(sample))
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _initialized, 1, 0) == 0)
            {
                Volatile.Write(ref _value, sample);
                return;
            }

            while (true)
            {
                var current = Volatile.Read(ref _value);
                var updated = current + _alpha * (sample - current);
                if (Interlocked.CompareExchange(ref _value, updated, current) == current)
                {
                    break;
                }
            }
        }

        internal double GetValue()
        {
            if (Volatile.Read(ref _initialized) == 0)
            {
                return 0d;
            }

            return Volatile.Read(ref _value);
        }
    }

    private sealed class PercentileRing
    {
        // DatabaseContext.OnMetricsCollectorUpdated calls MetricsCollector.CreateSnapshot() (and
        // therefore this type's CreateSnapshot()) synchronously on every metrics-changing event
        // whenever a MetricsUpdated subscriber is attached (e.g. pengdows.crud.opentelemetry's
        // PengdowsMetricsObserver). Sorting the full window on every one of those calls meant a
        // sort per database operation. When samples have changed, the snapshot is recomputed if the
        // cached one is empty, if RecomputeInterval new samples have arrived (a polling consumer),
        // or after RecomputeInterval calls (a trickle of samples); with no new samples it is never
        // recomputed. Counting calls alone left a polling consumer "unavailable" or frozen for up
        // to 31 polls (REV-049).
        private const long RecomputeInterval = 32;

        private readonly double[] _buffer;
        private readonly int _mask;
        private readonly object _snapshotLock = new();
        private long _index;
        private long _count;
        private long _samplesAtLastCompute = -1;
        private long _callsSinceCompute;
        private PercentileSnapshot _cachedSnapshot = PercentileSnapshot.Empty;

        internal PercentileRing(int size)
        {
            _buffer = new double[size];
            _mask = size - 1;
        }

        internal void Add(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return;
            }

            var slot = Interlocked.Increment(ref _index) - 1;
            var position = (int)(slot & _mask);
            Volatile.Write(ref _buffer[position], value);

            long current;
            while ((current = Volatile.Read(ref _count)) < _buffer.Length)
            {
                if (Interlocked.CompareExchange(ref _count, current + 1, current) == current)
                {
                    break;
                }
            }
        }

        internal PercentileSnapshot CreateSnapshot()
        {
            var samples = Volatile.Read(ref _index);
            lock (_snapshotLock)
            {
                _callsSinceCompute++;
                var newSamples = samples - _samplesAtLastCompute;
                var stale = _samplesAtLastCompute < 0 ||
                            (newSamples > 0 &&
                             (!_cachedSnapshot.Available ||
                              newSamples >= RecomputeInterval ||
                              _callsSinceCompute >= RecomputeInterval));
                if (!stale)
                {
                    return _cachedSnapshot;
                }

                _cachedSnapshot = ComputeSnapshot();
                _samplesAtLastCompute = samples;
                _callsSinceCompute = 0;
                return _cachedSnapshot;
            }
        }

        private PercentileSnapshot ComputeSnapshot()
        {
            var count = (int)Math.Min(Volatile.Read(ref _count), _buffer.Length);
            if (count == 0)
            {
                return PercentileSnapshot.Empty;
            }

            var snapshot = new double[count];
            var start = Math.Max(0L, Volatile.Read(ref _index) - count);
            for (var i = 0; i < count; i++)
            {
                var idx = (int)((start + i) & _mask);
                snapshot[i] = Volatile.Read(ref _buffer[idx]);
            }

            Array.Sort(snapshot);
            var p95 = GetPercentile(snapshot, 0.95d);
            var p99 = GetPercentile(snapshot, 0.99d);
            return new PercentileSnapshot(p95, p99, true);
        }

        private static double GetPercentile(IReadOnlyList<double> data, double percentile)
        {
            if (data.Count == 0)
            {
                return 0d;
            }

            if (data.Count == 1)
            {
                return data[0];
            }

            var position = percentile * (data.Count - 1);
            var lowerIndex = (int)Math.Floor(position);
            var upperIndex = (int)Math.Ceiling(position);
            if (lowerIndex == upperIndex)
            {
                return data[lowerIndex];
            }

            var weight = position - lowerIndex;
            return data[lowerIndex] + (data[upperIndex] - data[lowerIndex]) * weight;
        }
    }

    internal readonly struct PercentileSnapshot(double p95, double p99, bool available)
    {
        public static readonly PercentileSnapshot Empty = new(0d, 0d, false);
        public double P95 { get; } = p95;
        public double P99 { get; } = p99;
        public bool Available { get; } = available;
    }
}