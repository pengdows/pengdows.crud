using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using pengdows.crud.enums;
using pengdows.crud.metrics;

namespace pengdows.crud.opentelemetry;

/// <summary>
/// Observes <see cref="IExecutionContext"/> instances and exports their metrics via System.Diagnostics.Metrics (OpenTelemetry).
/// Wire up with: <c>meterProviderBuilder.AddMeter(PengdowsMetricsObserver.MeterName)</c>
/// </summary>
public sealed class PengdowsMetricsObserver : IPengdowsMetricsObserver
{
    /// <summary>The meter name to pass to <c>MeterProviderBuilder.AddMeter()</c>.</summary>
    public const string MeterName = "pengdows.crud";

    private readonly Meter _meter;
    private readonly bool _ownsMeter;
    private readonly ConcurrentDictionary<Guid, DatabaseMetrics> _lastSnapshots = new();
    private readonly object _snapshotGate = new();
    private readonly ConcurrentDictionary<Guid, IExecutionContext> _contexts = new();

    // ── Aggregate delta counters ──────────────────────────────────────────
    private readonly Counter<long> _commandsExecuted;
    private readonly Counter<long> _commandsFailed;
    private readonly Counter<long> _commandsTimedOut;
    private readonly Counter<long> _commandsCancelled;
    private readonly Counter<long> _commandsSlow;
    private readonly Counter<long> _rowsRead;
    private readonly Counter<long> _rowsAffected;
    private readonly Counter<long> _connectionsOpened;
    private readonly Counter<long> _connectionsClosed;
    private readonly Counter<long> _connectionsLongLived;
    private readonly Counter<long> _transactionsCommitted;
    private readonly Counter<long> _transactionsRolledBack;
    private readonly Counter<long> _errorsDeadlocks;
    private readonly Counter<long> _errorsSerializationFailures;
    private readonly Counter<long> _errorsConstraintViolations;
    private readonly Counter<long> _statementsPrepared;
    private readonly Counter<long> _statementsEvicted;
    private readonly Counter<long> _sessionInits;

    // ── Observable gauges — connection ────────────────────────────────────
    private readonly ObservableGauge<int> _connectionsCurrent;
    private readonly ObservableGauge<int> _connectionsPeak;
    private readonly ObservableGauge<double> _connectionsHoldDurationAvg;
    private readonly ObservableGauge<double> _connectionsOpenDurationAvg;
    private readonly ObservableGauge<double> _connectionsCloseDurationAvg;

    // ── Observable gauges — command latency ──────────────────────────────
    private readonly ObservableGauge<double> _commandDurationP95;
    private readonly ObservableGauge<double> _commandDurationP99;
    private readonly ObservableGauge<double> _commandDurationAvg;
    private readonly ObservableGauge<double> _commandFailedDurationAvg;

    // ── Observable gauges — reader lifecycle ─────────────────────────────
    private readonly ObservableGauge<double> _readerTimeToFirstRowAvg;
    private readonly ObservableGauge<double> _readerConsumptionDurationAvg;
    private readonly ObservableGauge<double> _readerLeaseDurationAvg;

    // ── Observable gauges — transactions ─────────────────────────────────
    private readonly ObservableGauge<int> _transactionsActive;
    private readonly ObservableGauge<int> _transactionsPeak;
    private readonly ObservableGauge<double> _transactionsDurationAvg;
    private readonly ObservableGauge<double> _transactionsDurationP95;
    private readonly ObservableGauge<double> _transactionsDurationP99;

    // ── Observable gauges — prepared statements ───────────────────────────
    private readonly ObservableGauge<long> _statementsCached;

    // ── Observable gauges — session ───────────────────────────────────────
    private readonly ObservableGauge<double> _sessionInitDurationAvg;

    // ── Pool gauges (per context, per role) ───────────────────────────────
    private readonly ObservableGauge<int> _poolSlotsInUse;
    private readonly ObservableGauge<int> _poolSlotsPeak;
    private readonly ObservableGauge<int> _poolSlotsQueued;
    private readonly ObservableGauge<int> _poolSlotsMax;
    private readonly ObservableGauge<int> _poolTurnstileQueued;
    private readonly ObservableGauge<double> _poolAvgWaitMs;
    private readonly ObservableGauge<double> _poolHoldDurationAvg;

    // ── Pool observable counters (cumulative) ─────────────────────────────
    private readonly ObservableCounter<long> _poolAcquiredTotal;
    private readonly ObservableCounter<long> _poolSlotTimeoutsTotal;
    private readonly ObservableCounter<long> _poolTurnstileTimeoutsTotal;
    private readonly ObservableCounter<long> _poolCanceledWaitsTotal;

    // ── OTel semantic-convention instruments (additive — alongside the pengdows.* names above) ─
    private readonly Histogram<double> _operationDuration;
    private readonly ObservableUpDownCounter<int> _semconvConnectionCount;
    private readonly ObservableUpDownCounter<int> _semconvConnectionMax;
    private readonly ObservableUpDownCounter<int> _semconvConnectionPendingRequests;
    private readonly ObservableCounter<long> _semconvConnectionTimeouts;
    private readonly ActivityListener _activityListener;

    public PengdowsMetricsObserver()
        : this(new Meter(MeterName,
                   typeof(PengdowsMetricsObserver).Assembly.GetName().Version?.ToString(3)), true)
    {
    }

    internal PengdowsMetricsObserver(Meter meter) : this(meter, false)
    {
    }

    private PengdowsMetricsObserver(Meter meter, bool ownsMeter)
    {
        _meter = meter;
        _ownsMeter = ownsMeter;

        // Delta counters
        _commandsExecuted = _meter.CreateCounter<long>("pengdows.db.client.commands.executed", "{command}", "Total commands executed successfully");
        _commandsFailed = _meter.CreateCounter<long>("pengdows.db.client.commands.failed", "{command}", "Total commands failed");
        _commandsTimedOut = _meter.CreateCounter<long>("pengdows.db.client.commands.timed_out", "{command}", "Total commands that timed out");
        _commandsCancelled = _meter.CreateCounter<long>("pengdows.db.client.commands.cancelled", "{command}", "Total commands cancelled by caller");
        _commandsSlow = _meter.CreateCounter<long>("pengdows.db.client.commands.slow", "{command}", "Total commands exceeding slow-command threshold");
        _rowsRead = _meter.CreateCounter<long>("pengdows.db.client.rows.read", "{row}", "Total rows read");
        _rowsAffected = _meter.CreateCounter<long>("pengdows.db.client.rows.affected", "{row}", "Total rows affected");
        _connectionsOpened = _meter.CreateCounter<long>("pengdows.db.client.connections.opened", "{connection}", "Total connections opened");
        _connectionsClosed = _meter.CreateCounter<long>("pengdows.db.client.connections.closed", "{connection}", "Total connections closed");
        _connectionsLongLived = _meter.CreateCounter<long>("pengdows.db.client.connections.long_lived", "{connection}", "Total connections held longer than configured threshold");
        _transactionsCommitted = _meter.CreateCounter<long>("pengdows.db.client.transactions.committed", "{transaction}", "Total transactions successfully committed");
        _transactionsRolledBack = _meter.CreateCounter<long>("pengdows.db.client.transactions.rolled_back", "{transaction}", "Total transactions rolled back");
        _errorsDeadlocks = _meter.CreateCounter<long>("pengdows.db.client.errors.deadlocks", "{error}", "Total deadlock errors detected");
        _errorsSerializationFailures = _meter.CreateCounter<long>("pengdows.db.client.errors.serialization_failures", "{error}", "Total serialization conflict errors");
        _errorsConstraintViolations = _meter.CreateCounter<long>("pengdows.db.client.errors.constraint_violations", "{error}", "Total constraint violation errors");
        _statementsPrepared = _meter.CreateCounter<long>("pengdows.db.client.statements.prepared", "{statement}", "Total commands successfully prepared");
        _statementsEvicted = _meter.CreateCounter<long>("pengdows.db.client.statements.evicted", "{statement}", "Total prepared statement shapes evicted from cache");
        _sessionInits = _meter.CreateCounter<long>("pengdows.db.client.session.inits", "{connection}", "Total physical connections on which session settings were applied");

        // Connection gauges
        _connectionsCurrent = _meter.CreateObservableGauge("pengdows.db.client.connections.current",
            () => GetGauges(m => m.ConnectionsCurrent), "{connection}", "Current open connections");
        _connectionsPeak = _meter.CreateObservableGauge("pengdows.db.client.connections.peak",
            () => GetGauges(m => m.PeakOpenConnections), "{connection}", "Peak open connections observed");
        _connectionsHoldDurationAvg = _meter.CreateObservableGauge("pengdows.db.client.connections.hold_duration.avg",
            () => GetGauges(m => m.AvgConnectionHoldMs), "ms", "EMA of connection hold duration");
        _connectionsOpenDurationAvg = _meter.CreateObservableGauge("pengdows.db.client.connections.open_duration.avg",
            () => GetGauges(m => m.AvgConnectionOpenMs), "ms", "EMA of time to open a connection");
        _connectionsCloseDurationAvg = _meter.CreateObservableGauge("pengdows.db.client.connections.close_duration.avg",
            () => GetGauges(m => m.AvgConnectionCloseMs), "ms", "EMA of time to close a connection");

        // Command latency gauges
        _commandDurationP95 = _meter.CreateObservableGauge("pengdows.db.client.command.duration.p95",
            () => GetGauges(m => (double)m.P95CommandMs), "ms", "Approximate P95 command duration");
        _commandDurationP99 = _meter.CreateObservableGauge("pengdows.db.client.command.duration.p99",
            () => GetGauges(m => m.P99CommandMs), "ms", "Approximate P99 command duration");
        _commandDurationAvg = _meter.CreateObservableGauge("pengdows.db.client.command.duration.avg",
            () => GetGauges(m => m.AvgCommandMs), "ms", "EMA of command duration");
        _commandFailedDurationAvg = _meter.CreateObservableGauge("pengdows.db.client.command.failed_duration.avg",
            () => GetGauges(m => m.AvgFailedCommandMs), "ms", "EMA of failed command duration");

        // Reader command execution ends when the provider returns the cursor. These gauges expose
        // the caller-visible lifetime separately: acquisition to first row, consumption, and lease.
        _readerTimeToFirstRowAvg = _meter.CreateObservableGauge("pengdows.db.client.reader.time_to_first_row.avg",
            () => GetGauges(m => m.AvgReaderTimeToFirstRowMs), "ms", "EMA from reader acquisition to first row");
        _readerConsumptionDurationAvg = _meter.CreateObservableGauge("pengdows.db.client.reader.consumption_duration.avg",
            () => GetGauges(m => m.AvgReaderConsumptionMs), "ms", "EMA from first row to reader disposal");
        _readerLeaseDurationAvg = _meter.CreateObservableGauge("pengdows.db.client.reader.lease_duration.avg",
            () => GetGauges(m => m.AvgReaderLeaseMs), "ms", "EMA of total reader lease duration");

        // Transaction gauges
        _transactionsActive = _meter.CreateObservableGauge("pengdows.db.client.transactions.active",
            () => GetGauges(m => m.TransactionsActive), "{transaction}", "Currently active transactions");
        _transactionsPeak = _meter.CreateObservableGauge("pengdows.db.client.transactions.peak",
            () => GetGauges(m => m.TransactionsMax), "{transaction}", "Peak concurrent transactions observed");
        _transactionsDurationAvg = _meter.CreateObservableGauge("pengdows.db.client.transactions.duration.avg",
            () => GetGauges(m => m.AvgTransactionMs), "ms", "EMA of transaction duration");
        _transactionsDurationP95 = _meter.CreateObservableGauge("pengdows.db.client.transactions.duration.p95",
            () => GetGauges(m => m.P95TransactionMs), "ms", "Approximate P95 transaction duration");
        _transactionsDurationP99 = _meter.CreateObservableGauge("pengdows.db.client.transactions.duration.p99",
            () => GetGauges(m => m.P99TransactionMs), "ms", "Approximate P99 transaction duration");

        // Statement / session gauges
        _statementsCached = _meter.CreateObservableGauge("pengdows.db.client.statements.cached",
            () => GetGauges(m => m.StatementsCached), "{statement}", "Cached prepared statement shapes");
        _sessionInitDurationAvg = _meter.CreateObservableGauge("pengdows.db.client.session.init_duration.avg",
            () => GetGauges(m => m.AvgSessionInitMs), "ms", "EMA of session settings application time");

        // Pool gauges
        _poolSlotsInUse = _meter.CreateObservableGauge("pengdows.db.client.pool.slots.in_use",
            () => GetPoolGauges(s => s.InUse), "{slot}", "Pool slots currently in use");
        _poolSlotsPeak = _meter.CreateObservableGauge("pengdows.db.client.pool.slots.peak",
            () => GetPoolGauges(s => s.PeakInUse), "{slot}", "Peak pool slots in use");
        _poolSlotsQueued = _meter.CreateObservableGauge("pengdows.db.client.pool.slots.queued",
            () => GetPoolGauges(s => s.Queued), "{slot}", "Pool slots currently queued");
        _poolSlotsMax = _meter.CreateObservableGauge("pengdows.db.client.pool.slots.max",
            () => GetPoolGauges(s => s.MaxSlots), "{slot}", "Configured maximum pool slots");
        _poolTurnstileQueued = _meter.CreateObservableGauge("pengdows.db.client.pool.turnstile.queued",
            () => GetPoolGauges(s => s.TurnstileQueued), "{slot}", "Operations waiting for fairness turnstile");
        _poolAvgWaitMs = _meter.CreateObservableGauge("pengdows.db.client.pool.wait_duration_avg",
            () => GetPoolGaugesDouble(s => s.AverageWaitMs), "ms", "Average time waiting to acquire a pool slot");
        _poolHoldDurationAvg = _meter.CreateObservableGauge("pengdows.db.client.pool.hold_duration.avg",
            () => GetPoolGaugesDouble(s => s.AverageHoldMs), "ms", "Average time a pool slot was held");

        // Pool observable counters (cumulative — backends compute rate via rate())
        _poolAcquiredTotal = _meter.CreateObservableCounter("pengdows.db.client.pool.acquired_total",
            () => GetPoolCounters(s => s.TotalAcquired), "{acquisition}", "Total pool slot acquisitions");
        _poolSlotTimeoutsTotal = _meter.CreateObservableCounter("pengdows.db.client.pool.slot_timeouts_total",
            () => GetPoolCounters(s => s.TotalSlotTimeouts), "{timeout}", "Total slot acquisition timeouts");
        _poolTurnstileTimeoutsTotal = _meter.CreateObservableCounter("pengdows.db.client.pool.turnstile_timeouts_total",
            () => GetPoolCounters(s => s.TotalTurnstileTimeouts), "{timeout}", "Total turnstile acquisition timeouts");
        _poolCanceledWaitsTotal = _meter.CreateObservableCounter("pengdows.db.client.pool.canceled_waits_total",
            () => GetPoolCounters(s => s.TotalCanceledWaits), "{cancellation}", "Total canceled pool wait operations");

        // ── OTel semantic-convention instruments ──────────────────────────
        // https://opentelemetry.io/docs/specs/semconv/db/database-metrics/
        _operationDuration = _meter.CreateHistogram("db.client.operation.duration", "s",
            "Duration of database client operations",
            advice: new InstrumentAdvice<double>
            {
                HistogramBucketBoundaries = new[] { 0.001, 0.005, 0.01, 0.05, 0.1, 0.5, 1, 5, 10 }
            });
        _semconvConnectionCount = _meter.CreateObservableUpDownCounter("db.client.connection.count",
            GetSemconvConnectionCount, "{connection}",
            "The number of connections currently in state described by the state attribute");
        _semconvConnectionMax = _meter.CreateObservableUpDownCounter("db.client.connection.max",
            () => GetSemconvPoolGauges(s => s.MaxSlots), "{connection}",
            "The maximum number of open connections allowed");
        _semconvConnectionPendingRequests = _meter.CreateObservableUpDownCounter("db.client.connection.pending_requests",
            () => GetSemconvPoolGauges(s => s.Queued), "{request}",
            "The number of current pending requests for an open connection");
        _semconvConnectionTimeouts = _meter.CreateObservableCounter("db.client.connection.timeouts",
            () => GetSemconvPoolCounters(s => s.TotalSlotTimeouts + s.TotalTurnstileTimeouts), "{timeout}",
            "The number of connection timeouts that have occurred trying to obtain a connection from the pool");

        // Derives db.client.operation.duration from the same ActivitySource("pengdows.crud")
        // spans SqlContainer already emits for tracing — no new per-call plumbing in core.
        // Filtered to Track()ed contexts via the pengdows.context_id tag so that unrelated,
        // concurrently-running activity (e.g. other tests) is never recorded here.
        _activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "pengdows.crud",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = OnActivityStopped
        };
        ActivitySource.AddActivityListener(_activityListener);
    }

    private IEnumerable<Measurement<int>> GetSemconvConnectionCount()
    {
        foreach (var kv in _contexts)
        {
            var context = kv.Value;
            if (context.IsDisposed)
            {
                Untrack(context);
                continue;
            }

            foreach (var label in new[] { PoolLabel.Reader, PoolLabel.Writer })
            {
                var snapshot = context.GetPoolStatisticsSnapshot(label);
                var tags = new TagList
                {
                    { "db.client.connection.pool.name", $"{context.Name}.{label.ToString().ToLowerInvariant()}" },
                    { "db.client.connection.state", "used" }
                };
                yield return new Measurement<int>(snapshot.InUse, tags);
            }
        }
    }

    private IEnumerable<Measurement<int>> GetSemconvPoolGauges(Func<PoolStatisticsSnapshot, int> selector)
    {
        foreach (var kv in _contexts)
        {
            var context = kv.Value;
            if (context.IsDisposed)
            {
                Untrack(context);
                continue;
            }

            foreach (var label in new[] { PoolLabel.Reader, PoolLabel.Writer })
            {
                var snapshot = context.GetPoolStatisticsSnapshot(label);
                var tags = new TagList
                {
                    { "db.client.connection.pool.name", $"{context.Name}.{label.ToString().ToLowerInvariant()}" }
                };
                yield return new Measurement<int>(selector(snapshot), tags);
            }
        }
    }

    private IEnumerable<Measurement<long>> GetSemconvPoolCounters(Func<PoolStatisticsSnapshot, long> selector)
    {
        foreach (var kv in _contexts)
        {
            var context = kv.Value;
            if (context.IsDisposed)
            {
                Untrack(context);
                continue;
            }

            foreach (var label in new[] { PoolLabel.Reader, PoolLabel.Writer })
            {
                var snapshot = context.GetPoolStatisticsSnapshot(label);
                var tags = new TagList
                {
                    { "db.client.connection.pool.name", $"{context.Name}.{label.ToString().ToLowerInvariant()}" }
                };
                yield return new Measurement<long>(selector(snapshot), tags);
            }
        }
    }

    private void OnActivityStopped(Activity activity)
    {
        if (activity.Source.Name != "pengdows.crud")
        {
            return;
        }

        var contextIdTag = activity.GetTagItem("pengdows.context_id") as string;
        if (contextIdTag == null || !Guid.TryParse(contextIdTag, out var rootId) || !_contexts.ContainsKey(rootId))
        {
            return; // not a Track()ed context — do not record (see the ActivityListener note in the constructor)
        }

        var dbSystemTag = activity.GetTagItem("db.system") as string;
        var dbNameTag = activity.GetTagItem("db.name") as string;
        var dbOperationTag = activity.GetTagItem("db.operation") as string;

        var tags = new TagList
        {
            { "db.system.name", MapDbSystemNameTag(dbSystemTag) },
            { "db.namespace", dbNameTag },
            { "db.operation.name", dbOperationTag }
        };

        if (activity.Status == ActivityStatusCode.Error)
        {
            tags.Add("error.type", FindExceptionTypeTag(activity) ?? "unknown");
        }

        _operationDuration.Record(activity.Duration.TotalSeconds, tags);
    }

    private static string MapDbSystemNameTag(string? dbSystemTag)
    {
        if (dbSystemTag == null)
        {
            return "other_sql";
        }

        foreach (var product in Enum.GetValues<SupportedDatabase>())
        {
            if (product != SupportedDatabase.Unknown &&
                string.Equals(product.ToString(), dbSystemTag, StringComparison.OrdinalIgnoreCase))
            {
                return DbSystemNameMapper.Map(product);
            }
        }

        return dbSystemTag;
    }

    private static string? FindExceptionTypeTag(Activity activity)
    {
        foreach (var evt in activity.Events)
        {
            if (evt.Name != "exception")
            {
                continue;
            }

            foreach (var tag in evt.Tags)
            {
                if (tag.Key == "exception.type")
                {
                    return tag.Value as string;
                }
            }
        }

        return null;
    }

    public void Track(IExecutionContext context)
    {
        if (!_contexts.TryAdd(context.RootId, context))
        {
            return;
        }

        _lastSnapshots[context.RootId] = context.Metrics;
        context.MetricsUpdated += HandleMetricsUpdated;
    }

    public void Untrack(IExecutionContext context)
    {
        if (!_contexts.TryRemove(context.RootId, out _))
        {
            return;
        }

        _lastSnapshots.TryRemove(context.RootId, out _);
        context.MetricsUpdated -= HandleMetricsUpdated;
    }

    internal bool IsTracking(IExecutionContext context) =>
        _contexts.ContainsKey(context.RootId);

    private void HandleMetricsUpdated(object? sender, DatabaseMetrics e)
    {
        if (sender is not IExecutionContext context)
        {
            return;
        }

        var tags = new TagList
        {
            { "db.name", context.Name },
            { "db.system", context.Product.ToString().ToLowerInvariant() }
        };

        // Read the baseline, emit the deltas, and write the new baseline as one step. Handlers for one
        // context can run on several threads; without this lock two of them could emit the same delta.
        lock (_snapshotGate)
        {
            if (!_lastSnapshots.TryGetValue(context.RootId, out var last))
            {
                return;
            }

            // A snapshot older than the baseline arrived late. Moving the baseline back would make the
            // next event re-emit the gap, so it is dropped.
            if (IsOlderThan(e, last))
            {
                return;
            }

            // Commands
            EmitDelta(_commandsExecuted, e.CommandsExecuted, last.CommandsExecuted, tags);
            EmitDelta(_commandsFailed, e.CommandsFailed, last.CommandsFailed, tags);
            EmitDelta(_commandsTimedOut, e.CommandsTimedOut, last.CommandsTimedOut, tags);
            EmitDelta(_commandsCancelled, e.CommandsCancelled, last.CommandsCancelled, tags);
            EmitDelta(_commandsSlow, e.SlowCommandsTotal, last.SlowCommandsTotal, tags);

            // Rows
            EmitDelta(_rowsRead, e.RowsReadTotal, last.RowsReadTotal, tags);
            EmitDelta(_rowsAffected, e.RowsAffectedTotal, last.RowsAffectedTotal, tags);

            // Connections
            EmitDelta(_connectionsOpened, e.ConnectionsOpened, last.ConnectionsOpened, tags);
            EmitDelta(_connectionsClosed, e.ConnectionsClosed, last.ConnectionsClosed, tags);
            EmitDelta(_connectionsLongLived, e.LongLivedConnections, last.LongLivedConnections, tags);

            // Transactions
            EmitDelta(_transactionsCommitted, e.TransactionsCommitted, last.TransactionsCommitted, tags);
            EmitDelta(_transactionsRolledBack, e.TransactionsRolledBack, last.TransactionsRolledBack, tags);

            // Errors
            EmitDelta(_errorsDeadlocks, e.ErrorDeadlocks, last.ErrorDeadlocks, tags);
            EmitDelta(_errorsSerializationFailures, e.ErrorSerializationFailures, last.ErrorSerializationFailures, tags);
            EmitDelta(_errorsConstraintViolations, e.ErrorConstraintViolations, last.ErrorConstraintViolations, tags);

            // Statements / session
            EmitDelta(_statementsPrepared, e.PreparedStatements, last.PreparedStatements, tags);
            EmitDelta(_statementsEvicted, e.StatementsEvicted, last.StatementsEvicted, tags);
            EmitDelta(_sessionInits, e.SessionInitCount, last.SessionInitCount, tags);

            _lastSnapshots[context.RootId] = e;
        }
    }

    private static bool IsOlderThan(DatabaseMetrics e, DatabaseMetrics last) =>
        e.CommandsExecuted < last.CommandsExecuted ||
        e.RowsReadTotal < last.RowsReadTotal ||
        e.ConnectionsOpened < last.ConnectionsOpened ||
        e.TransactionsCommitted < last.TransactionsCommitted;

    private static void EmitDelta(Counter<long> counter, long current, long last, TagList tags)
    {
        var delta = current - last;
        if (delta > 0)
        {
            counter.Add(delta, tags);
        }
    }

    private IEnumerable<Measurement<T>> GetGauges<T>(Func<DatabaseMetrics, T> selector) where T : struct
    {
        foreach (var kv in _lastSnapshots)
        {
            if (!_contexts.TryGetValue(kv.Key, out var context))
            {
                continue;
            }

            if (context.IsDisposed)
            {
                Untrack(context);
                continue;
            }

            var tags = new TagList
            {
                { "db.name", context.Name },
                { "db.system", context.Product.ToString().ToLowerInvariant() }
            };
            yield return new Measurement<T>(selector(kv.Value), tags);
        }
    }

    private IEnumerable<Measurement<int>> GetPoolGauges(Func<PoolStatisticsSnapshot, int> selector)
    {
        foreach (var kv in _contexts)
        {
            var context = kv.Value;
            if (context.IsDisposed)
            {
                Untrack(context);
                continue;
            }

            foreach (var label in new[] { PoolLabel.Reader, PoolLabel.Writer })
            {
                var snapshot = context.GetPoolStatisticsSnapshot(label);
                var tags = new TagList
                {
                    { "db.name", context.Name },
                    { "db.system", context.Product.ToString().ToLowerInvariant() },
                    { "pool.label", label.ToString().ToLowerInvariant() }
                };
                yield return new Measurement<int>(selector(snapshot), tags);
            }
        }
    }

    private IEnumerable<Measurement<double>> GetPoolGaugesDouble(Func<PoolStatisticsSnapshot, double> selector)
    {
        foreach (var kv in _contexts)
        {
            var context = kv.Value;
            if (context.IsDisposed)
            {
                Untrack(context);
                continue;
            }

            foreach (var label in new[] { PoolLabel.Reader, PoolLabel.Writer })
            {
                var snapshot = context.GetPoolStatisticsSnapshot(label);
                var tags = new TagList
                {
                    { "db.name", context.Name },
                    { "db.system", context.Product.ToString().ToLowerInvariant() },
                    { "pool.label", label.ToString().ToLowerInvariant() }
                };
                yield return new Measurement<double>(selector(snapshot), tags);
            }
        }
    }

    private IEnumerable<Measurement<long>> GetPoolCounters(Func<PoolStatisticsSnapshot, long> selector)
    {
        foreach (var kv in _contexts)
        {
            var context = kv.Value;
            if (context.IsDisposed)
            {
                Untrack(context);
                continue;
            }

            foreach (var label in new[] { PoolLabel.Reader, PoolLabel.Writer })
            {
                var snapshot = context.GetPoolStatisticsSnapshot(label);
                var tags = new TagList
                {
                    { "db.name", context.Name },
                    { "db.system", context.Product.ToString().ToLowerInvariant() },
                    { "pool.label", label.ToString().ToLowerInvariant() }
                };
                yield return new Measurement<long>(selector(snapshot), tags);
            }
        }
    }

    public void Dispose()
    {
        foreach (var context in _contexts.Values)
        {
            context.MetricsUpdated -= HandleMetricsUpdated;
        }

        _activityListener.Dispose();

        if (_ownsMeter)
        {
            _meter.Dispose();
        }
    }
}
