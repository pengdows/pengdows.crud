# Observability Guide: Diagnosing Operational Questions

`docs/metrics.md`, `docs/tracing.md`, and `docs/opentelemetry-metrics.md` document *what fields
exist*. This doc maps *operational questions* to *which of those fields actually answers them* —
a decision tree, not another field list.

## "My app feels slow — is it the database, the pool, or a lock?"

Compare three independent numbers before assuming it's the database:

| Symptom | Look at | What it means |
|---|---|---|
| Command itself is slow | `DatabaseMetrics.AvgCommandMs` / `P95CommandMs` / `P99CommandMs` (percentiles only when enabled — see below) | The database is actually slow to execute this query — an index/query-plan problem, not a pengdows problem. |
| Request queued before it could even run | `PoolStatisticsSnapshot.AverageWaitMs`, `Queued`/`PeakQueued`, and `TotalSlotTimeouts`/`TotalTurnstileTimeouts` (via `context.GetPoolStatisticsSnapshot(PoolLabel.Reader/Writer)`) | The context's own admission control (`PoolGovernor`) is the bottleneck — you're asking for more concurrent connections than `MaxConcurrentReads`/`MaxConcurrentWrites` allows. Raise the limit or reduce concurrent demand; this is not a database-side slowdown. |
| Request queued behind a serialization lock | A caught `ModeContentionException.Snapshot` (`ModeContentionSnapshot`: `CurrentWaiters`, `PeakWaiters`, `TotalWaits`, `TotalTimeouts`, `TotalWaitTimeTicks`, `AverageWaitTimeTicks`) | Only relevant under `DbMode.SingleWriter`/`SingleConnection` — the mode lock, not the pool or the database, is serializing work. **`ModeContentionException` extends `TimeoutException` directly, not `DatabaseException`** — a `catch (DatabaseException)` block will silently miss it; catch it explicitly if you need to detect this case. |
| Connection open/close itself is slow | `AvgConnectionOpenMs`/`AvgConnectionCloseMs` vs. `AvgSessionInitMs` | Separates raw TCP/auth cost from the cost of the dialect's own post-open `SET`/session-settings statements — a slow `AvgSessionInitMs` with fast `AvgConnectionOpenMs` points at the dialect's session-settings SQL, not network/auth. |

`AvgCommandMs` and `AvgFailedCommandMs` are tracked **separately** — a spike in failed-command
latency (timeouts, cancellations, errors) never contaminates the success-path
`Avg`/`P95`/`P99` you'd use for an SLO.

## "Should I raise the pool limit, add app instances, or fix the database?"

Use governor queue depth together with command latency. They distinguish two overload cases
that look the same from an application's outside:

- **Governor queues rise while command times stay normal.** The application's admission limit
  is the bottleneck. Raise the relevant reader/writer pool limit or add application capacity,
  then verify that the database command latency remains healthy.
- **Governor queues rise and command times rise.** The database is saturated. Adding app
  instances would add more competing connections and can make the problem worse; scale or
  tune the database instead.

This is also why the governor makes retries less necessary under load. It queues requests
before they reach the database, keeping concurrency within the configured capacity instead
of sending an overload of competing commands to the server and waiting for timeouts. Retries
remain an application policy for genuine transient failures, but queue depth and command
latency show whether the underlying problem is application-side admission or database-side
saturation.

The OpenTelemetry adapter exports the relevant signals as part of its shipped 53-instrument
surface: pool slots and queue depth, slot/turnstile timeouts and canceled waits, command
latency, connection and reader lifetimes, transactions, sessions, and categorized errors.
These metrics tell you when to scale and what to scale. They do not currently implement an
autoscaler; KEDA integration is future work.

## "Why is this specific reader slow — the database, or my own consumption loop?"

Three EWMA fields on `DatabaseMetrics`/`DatabaseRoleMetrics` decompose a reader's total lease
into segments that would otherwise look like one number. A reader's command metric
(`AvgCommandMs`) ends when the provider returns the cursor; these start there:

- `AvgReaderTimeToFirstRowMs` — reader handed back until the first row is read. This is the
  database producing the first row plus any delay before your code first calls `Read`/`ReadAsync`;
  slow here with a prompt first `Read` means the database is slow to start streaming results.
- `AvgReaderConsumptionMs` — first row until the reader is disposed. Slow here means **your own
  code** is slow to iterate/process rows (network round-trips for large result sets, slow
  per-row processing, or simply not disposing the reader promptly).
- `AvgReaderLeaseMs` — the complete lease, through disposal. The reader pins its connection for
  this whole time, so a large value usually means readers are lingering rather than being
  disposed promptly.

`pengdows.crud.opentelemetry` exports them as `pengdows.db.client.reader.time_to_first_row.avg`,
`pengdows.db.client.reader.consumption_duration.avg` and `pengdows.db.client.reader.lease_duration.avg`.

## "Which tenant/request does this trace/log line belong to?"

`IExecutionContext.RootId` (a `Guid`, stable for the context's lifetime) is the correlation key
used everywhere:

- Every `ActivitySource("pengdows.crud")` span carries it as the `pengdows.context_id` tag (see
  `docs/tracing.md`) — filter or group traces by this tag to isolate one context's (e.g. one
  tenant's) activity in a multi-context application.
- `pengdows.crud.opentelemetry`'s `PengdowsMetricsObserver` keys its per-context snapshot cache
  by the same `RootId` (see `docs/opentelemetry-metrics.md`'s Architecture section) — multiple
  concurrently-tracked contexts never interfere with each other's counters/gauges.
- For multi-tenant deployments specifically: `ITenantContextRegistry.ContextCreated`/
  `ContextRemoved` fire with the `IExecutionContext` instance itself (no separate tenant-ID field
  — see `docs/connection/multitenancy.md`'s Lifecycle Events section). Log `ctx.RootId` and
  `ctx.Name` from these handlers at the point you already know which tenant string produced that
  context, to build your own tenant↔`RootId` correlation table for later log/trace lookups — the
  library does not persist that mapping for you.

## "Is my P95/P99 SLO actually regressing, or do I just have no data?"

Percentile tracking is **opt-in** (`MetricsOptions.EnableApproxPercentiles`, default `false`,
set via `DatabaseContextConfiguration.MetricsOptions`) — a `P95CommandMs`/`P99CommandMs` of `0` is
ambiguous between "genuinely fast" and "tracking is off, or no samples yet." Resolve the ambiguity
with the availability flags that `DatabaseMetrics` (and each `DatabaseRoleMetrics`) carries:
`CommandPercentilesAvailable` / `TransactionPercentilesAvailable` are true only when the matching
P95/P99 values hold real samples.

```csharp
if (metrics.CommandPercentilesAvailable)
{
    // metrics.P95CommandMs / P99CommandMs reflect real samples
}
```

Same for `P95TransactionMs`/`P99TransactionMs` with `TransactionPercentilesAvailable`. If the flag is consistently
false in production, first confirm percentile tracking is enabled — that's a configuration gap, not
evidence the database is fast.

## "Are connections piling up, or leaking?"

- `ConnectionsCurrent` vs. `PeakOpenConnections` — both count pengdows connection leases (a connection
  handed out until it is disposed), not the provider's physical connections. A `ConnectionsCurrent` that never
  returns to baseline between bursts, while `PeakOpenConnections` keeps climbing, suggests something isn't
  disposing connections/readers/transactions promptly rather than a load spike.
- `LongLivedConnections` — count of connection leases held longer than the configured threshold
  (`MetricsOptions.LongConnectionThreshold`) — a nonzero, growing count is a more direct signal
  than watching `ConnectionsCurrent` drift, since it's specifically counting outliers, not the
  aggregate.
- `SlowCommandsTotal` — similarly, count of commands that exceeded `MetricsOptions.SlowCommandThreshold`
  — use this to spot a growing tail of slow outliers even while `AvgCommandMs` still looks fine.

## "How do I wire this into Grafana/Datadog/Prometheus/etc.?"

Two independent, separately-installed pieces — you don't need both:

- **Traces**: zero extra package. `services.AddOpenTelemetry().WithTracing(b => b.AddSource("pengdows.crud"))`
  is the entire setup (`docs/tracing.md`). Layer `AddSqlClientInstrumentation()`/
  `AddNpgsqlInstrumentation()`/etc. alongside it for provider-level connection detail pengdows.crud
  itself doesn't expose.
- **Metrics**: install `pengdows.crud.opentelemetry`, call `services.AddPengdowsTelemetry()`, and
  add `.AddMeter("pengdows.crud")` to your `WithMetrics(...)` builder (`docs/opentelemetry-metrics.md`).
  It auto-discovers DI-registered and per-tenant (`ITenantContextRegistry`) contexts; call
  `IExecutionContext.TrackPengdowsMetrics(serviceProvider)` explicitly for a context you construct
  outside DI. Known current gap: command/connection/transaction counters aren't yet split by
  read/write role in the OTel bridge (pool-governor instruments are); don't expect a `pool.label`
  tag on those three families yet.

## "A command failed — is it worth retrying?"

Not a metrics question, but adjacent enough to belong here: `ISqlDialect.AnalyzeException(ex)`
returns a provider-neutral `DbExceptionInfo` (`Category`, `ConstraintKind`, `IsTransient`,
`IsRetryable`, `ProviderErrorCode`, `SqlState`) from any caught exception — check `IsRetryable`
instead of pattern-matching provider-specific error codes/messages yourself. See
[`exception-analysis.md`](./exception-analysis.md) for the full taxonomy, per-provider-family
error-code/SQLSTATE table, and retry-policy boundary.
