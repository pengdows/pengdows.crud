# Multi-Tenancy (`AddMultiTenancy`)

pengdows.crud's multi-tenancy model is **context-per-tenant**, not row-level filtering. There is
no `WHERE tenant_id = X` injected into your queries, and there is no separate "tenant ID"
concept threaded through the library's APIs. Each tenant is given its own, independently governed
`IExecutionContext` — its own connection pool, admission control, dialect, and metrics — and that
`IExecutionContext` instance *is* the tenant's identity from the library's point of view. Database-
per-tenant (a physically separate database per tenant) is the deployment/provisioning shape this
is designed around, but the library only enforces context isolation — it does not provision
databases or authenticate tenant identity for you. Trusting the `tenant` string passed to
`GetContext` is the caller's responsibility.

This doc is the getting-started guide. For the deeper architectural contract — precisely what
isolation is library-enforced vs. deployment-assumed, tenant-ID case/normalization rules, and the
exact concurrency semantics of rotation and in-flight requests — see
[`multitenancy-architecture.md`](./multitenancy-architecture.md).

This doc covers the standard, configuration-driven path: `AddMultiTenancy`, `MultiTenantOptions`,
`TenantConfiguration`, `ITenantConnectionResolver`, and `ITenantContextRegistry`.

**If you're building a new application and there's any realistic chance it will ever need more
than one tenant, adopt context-per-tenant from the start** — even if you launch with exactly one
tenant. Retrofitting it later is a low-effort change (wrap your existing single connection string
in a one-entry `MultiTenant:Tenants` list and resolve through `ITenantContextRegistry` instead of
a single `IExecutionContext`), but the earlier you adopt the pattern, the less application code ever
has to be rewritten to stop assuming a single, ambient database connection.

## Why this matters for SaaS

For a multi-tenant SaaS, a connection leak is not merely a request bug. It can consume a governed
pool, increase queueing for unrelated requests, and become a noisy-neighbor or tenant-availability
incident. Context-per-tenant makes the reliability boundary explicit: each tenant's context carries
its own connection string, provider/dialect selection, pool governors, mode strategy, transaction
behavior, and metrics. The registry then gives the application one controlled place to resolve,
rotate, evict, and lease those contexts.

This is the main operational reason to choose the pattern over threading a `tenant_id` through
ordinary queries. There is no library-injected tenant predicate to forget, bypass, or accidentally
apply to the wrong table. A gateway executes against the tenant context supplied by the request, and
the context's database boundary supplies the isolation. The application still must authenticate the
request, authorize the tenant, provision the correct database, and protect the resolver from an
untrusted tenant string; the library does not establish tenant identity or provision databases.

### SaaS operating checklist

- Register `ITenantContextRegistry`, `IDatabaseContextFactory`, gateways, and provider factories as
  singletons. Do not create a context or gateway per request.
- Resolve the tenant from authenticated, authorized request state. Never trust a raw route, header,
  or form value as the tenant identity without authorization and normalization.
- Use `AcquireLease`/`AcquireLeaseAsync` when a request holds a tenant context across `await` or
  while a context rotation may occur. A bare `GetContext` reference is not protected from concurrent
  `Invalidate`/`InvalidateAll` disposal.
- Size tenant pools and `MaxTenantCount` against the actual tenant cardinality and database/server
  connection limits. A context-per-tenant design isolates policy, but it does not create unlimited
  database capacity; many active tenants can still multiply physical pool demand.
- Treat tenant configuration and credentials as control-plane data. Rotate them with
  `Register`/`Invalidate`, and use the lease contract so in-flight requests finish on the old
  context before it is disposed.
- Monitor per-context metrics, pool waits/timeouts, mode contention, command duration, and errors.
  These signals help distinguish one tenant's database outage or workload spike from a global SaaS
  problem.
- Plan schema migrations per tenant. The registry resolves runtime contexts; it does not coordinate
  rollout ordering, migration locking, backup policy, or recovery across tenant databases.

The guarantee is deliberately bounded: pengdows.crud prevents ordinary completed and governed
execution paths from relying on call-site cleanup, but it cannot safely close a connection underneath
a command that is still running. Command timeouts, cancellation, database provisioning, tenant
identity, migration orchestration, and capacity planning remain deployment responsibilities.

## Configuration shape

```json
{
  "MultiTenant": {
    "ApplicationName": "MyApp",
    "Tenants": [
      {
        "Name": "acme",
        "DatabaseContextConfiguration": {
          "ConnectionString": "Server=acme-db;Database=acme;...",
          "ProviderName": "sqlserver",
          "DbMode": "Standard"
        }
      },
      {
        "Name": "globex",
        "DatabaseContextConfiguration": {
          "ConnectionString": "Host=globex-db;Database=globex;...",
          "ProviderName": "postgres",
          "DbMode": "Standard"
        }
      }
    ]
  }
}
```

Each `TenantConfiguration.Name` is the tenant identifier you'll pass to `GetContext`. Each
tenant's `DatabaseContextConfiguration` is a full, ordinary `IDatabaseContextConfiguration` —
tenants can use different providers, different connection strings, different `DbMode`s, and
different server versions; nothing requires them to share an engine. `ProviderName` here is the
**DI key of a keyed `DbProviderFactory` registration**, not necessarily an ADO.NET invariant
name: `TenantContextRegistry` resolves each tenant's factory with
`GetKeyedService<DbProviderFactory>(config.ProviderName)`, so every `ProviderName` your tenants use
needs a matching `services.AddKeyedSingleton<DbProviderFactory>("sqlserver", SqlClientFactory.Instance)`
(etc.) registration, or a `services.AddDbProviderLoading(configuration)` call that registers them from
a `DatabaseProviders` section — `AddMultiTenancy` does not register provider factories for you. See
[`dynamic-provider-loading.md`](./dynamic-provider-loading.md#di-registration-key-vs-providername--the-gotcha)
for the same contract as it applies to `DbProviderLoader`.

## DI registration

```csharp
services.AddMultiTenancy(configuration);
```

This single call, reading the `MultiTenant` configuration section, registers:

- `IOptions<MultiTenantOptions>` (via `Configure<T>`)
- `ITenantConnectionResolver` as a singleton (`TenantConnectionResolver`), pre-populated with every
  tenant listed in configuration
- `IDatabaseContextFactory` as a singleton (`TryAddSingleton<IDatabaseContextFactory,
  DefaultDatabaseContextFactory>()` — see "Replacing the context factory" below)
- `ITenantContextRegistry` as a singleton (`TenantContextRegistry`), wired to the resolver and
  factory above. Its optional `maxTenantCount` argument is taken from
  `MultiTenantOptions.MaxTenantCount` (the `MultiTenant:MaxTenantCount` key; `null`, unbounded, by
  default) — see "Tenant cardinality" below

## Custom resolver (no `AddMultiTenancy`)

`AddMultiTenancy` covers the common case — a static tenant list expressible as configuration. If
your tenant list is dynamic (loaded from a control-plane database, provisioned by a separate
onboarding system, too large for `appsettings.json`), implement `ITenantConnectionResolver`
yourself and wire the pieces `AddMultiTenancy` would otherwise assemble for you by hand:

```csharp
public interface ITenantConnectionResolver
{
    IDatabaseContextConfiguration GetDatabaseContextConfiguration(string tenant);
}
```

```csharp
// 1. A keyed DbProviderFactory for every ADO.NET provider your tenants use — the same
//    requirement as the configuration-driven path.
services.AddKeyedSingleton<DbProviderFactory>("postgres", NpgsqlFactory.Instance);
services.AddKeyedSingleton<DbProviderFactory>("sqlserver", SqlClientFactory.Instance);

// 2. Your resolver, as a singleton.
services.AddSingleton<ITenantConnectionResolver, MyCustomTenantResolver>();

// 3. AddMultiTenancy registers both of these for you; a custom setup registers them directly.
//    TenantContextRegistry's constructor also takes IServiceProvider and ILoggerFactory. The
//    container supplies IServiceProvider itself; ILoggerFactory comes from AddLogging() (already
//    called for you by the ASP.NET Core / Generic Host builders).
services.AddSingleton<IDatabaseContextFactory, DefaultDatabaseContextFactory>();
services.AddSingleton<ITenantContextRegistry, TenantContextRegistry>();
```

From here, request-time usage (`ITenantContextRegistry.GetContext(tenantId)`, singleton-gateway
calls) is identical to the `AddMultiTenancy` path — the registry doesn't know or care which kind of
resolver it's backed by. See
[`docs/examples/CustomTenantResolver-example.cs`](../examples/CustomTenantResolver-example.cs) for
a complete, worked example: a resolver that loads tenant rows from a control-plane database via
plain ADO.NET, plus the two-step `Register`-then-`Invalidate` pattern for picking up a single
tenant's changed configuration.

## Context creation: synchronous or asynchronous, always single-flight

`GetContext` is synchronous — for a not-yet-cached tenant, the calling thread blocks for the
duration of connection/dialect-detection work. `GetContextAsync(tenant, cancellationToken)` does the
same lookup-or-create without blocking the calling thread: a not-yet-cached tenant's context is
built through `IDatabaseContextFactory.CreateAsync`, which the built-in factory implements with
`DatabaseContext.CreateAsync` (connection opening, product detection and session setup all
asynchronous).

```csharp
var tenantContext = await registry.GetContextAsync(tenantId, cancellationToken);
```

Concurrent callers racing to construct the *same* not-yet-cached tenant (any mix of `GetContext`,
`GetContextAsync`, `AcquireLease` and `AcquireLeaseAsync`) single-flight: each tenant's cache entry
holds one `Lazy<Task<IExecutionContext>>` under `LazyThreadSafetyMode.ExecutionAndPublication`, so
the factory runs exactly once and every caller converges on the same context — never duplicate
construction, never an orphaned duplicate. This matters in a multi-tenant webservice because a
burst of concurrent first requests for a brand-new tenant is a real, common pattern.

- The caller that admits the tenant decides how it is built: a synchronous caller builds it
  synchronously (it never blocks on asynchronous work it started itself), an asynchronous caller
  through `CreateAsync`. Later callers wait on that one construction — synchronous callers by
  blocking, asynchronous callers by awaiting.
- `cancellationToken` stops only *this caller's* wait. The shared construction itself runs without
  any caller's token, so one caller cancelling never fails the construction others are waiting on;
  the tenant is then cached for the next call.
- A construction that fails is evicted, so the next call starts a fresh attempt.
- A custom `ITenantContextRegistry` written against 2.0.5 gets `GetContextAsync`/`AcquireLeaseAsync`
  from default interface implementations that call `GetContext`/`AcquireLease`.

If first-touch latency still matters, warm the tenants you expect to serve (call
`GetContextAsync` for them at startup or from a background service).

## Protecting against concurrent rotation (`AcquireLease`)

`GetContext` returns a bare `IExecutionContext` reference with no protection
against a concurrent `Invalidate`/`InvalidateAll` disposing that exact context immediately after —
fine for the common case (resolve, then immediately use it in the same synchronous/async flow), but
not if you hold the reference across an `await` boundary or otherwise can't guarantee your usage
completes atomically with respect to a concurrent rotation. `AcquireLease` closes that gap:

```csharp
using var lease = registry.AcquireLease(tenantId);
// ITenantContextLease is both IDisposable and IAsyncDisposable, so `await using` works too.
// AcquireLease blocks on a not-yet-cached tenant's construction exactly like GetContext does;
// `await using var lease = await registry.AcquireLeaseAsync(tenantId, ct);` doesn't.

await gateway.RetrieveOneAsync(orderId, lease.Context);
// lease.Context is guaranteed not to be disposed by a concurrent Invalidate/InvalidateAll until
// this lease itself is disposed, however many awaits happen in between.
```

The lease is a reference count on the tenant's context: `Invalidate` on an actively-leased tenant
still removes it from the registry's lookup immediately (so the *next* `GetContext`/`AcquireLease`
call gets a fresh context right away), but defers actually disposing the superseded context until
every outstanding lease on it has been released. Multiple concurrent leases on the same tenant are
independent — the context is only disposed once the *last* one releases. Dispose the lease as soon
as you're done; holding it longer than necessary delays a concurrent rotation's actual cleanup. The guarantee comes from `TenantContextRegistry`: a custom `ITenantContextRegistry` that doesn't implement `AcquireLease` itself (e.g. one written against 2.0.5) gets the default implementation, which only wraps `GetContext` and protects nothing.

This is what makes live tenant ejection/rotation a genuinely supported pattern rather than an
accepted-risk primitive: any code path that holds a tenant context across an await (a long-running
operation, a stream, a background job) should acquire a lease for it; anywhere else, the simpler
`GetContext` remains the right default.

## Request-time resolution and singleton-gateway usage

`ITenantContextRegistry` is the entry point at request time. Resolve the tenant's context and pass
it explicitly into whatever singleton gateway you already have — gateways are stateless and
context-agnostic per call, so one gateway instance serves every tenant:

```csharp
public class OrderService
{
    private readonly ITenantContextRegistry _registry;
    private readonly ITableGateway<Order, long> _orders; // singleton, constructed once

    public OrderService(ITenantContextRegistry registry, ITableGateway<Order, long> orders)
    {
        _registry = registry;
        _orders = orders;
    }

    public async Task<Order?> GetOrderAsync(string tenantId, long orderId)
    {
        var tenantContext = _registry.GetContext(tenantId); // trusted tenant id -> that tenant's context
        return await _orders.RetrieveOneAsync(orderId, tenantContext);
    }
}
```

`tenantId` here must already be a **trusted** value — resolved from authentication/authorization
upstream, not taken directly from unvalidated user input. `GetContext` does not authenticate
anything; it looks up (or lazily creates) the `IExecutionContext` registered under that string.

## Disposal: application shutdown, or live rotation via `Invalidate` + leases

Application shutdown remains the simplest way a tenant's `IExecutionContext` gets disposed —
disposing `ITenantContextRegistry` itself (directly, or via normal DI container teardown) disposes
every context it has created. But **live tenant ejection/rotation while the application keeps
running is now a genuinely supported pattern**, not just an accepted-risk primitive, provided any
code path that holds a tenant context across an `await` uses `AcquireLease` (see above) rather
than caching a bare `GetContext` reference.

## `Invalidate`/`InvalidateAll`: the live-rotation recipe

```csharp
((TenantConnectionResolver)resolver).Register("acme", newConfig); // Register is on the concrete
                                                                    // class, not the interface
registry.Invalidate("acme"); // evicts the cached context immediately; disposes it once idle
// The next GetContext("acme")/AcquireLease("acme") call constructs a fresh context from the
// newly registered config, right away — it does not wait for the superseded context to finish
// disposing.
```

`InvalidateAll()` does the same for every tenant at once. Eviction from the registry's lookup is
always synchronous and immediate — the very next `GetContext`/`AcquireLease` call for that tenant
never sees the superseded entry. **Actual disposal of the superseded context is asynchronous**:
`Invalidate` never blocks the calling thread waiting for it, and if the entry was leased when
`Invalidate` ran, disposal is deferred until every outstanding lease releases (see "Protecting
against concurrent rotation" above). Even for an idle (no-lease) tenant, the underlying
`DatabaseContext.Dispose()` call — which can itself block synchronously on its own pool-governor
drain wait — is dispatched onto the thread pool rather than run inline, so the invalidating or
lease-releasing thread never becomes a synchronous-blocking passenger on that drain. Don't assume a tenant's context is already disposed the instant `Invalidate`/lease-`Dispose`
returns — if you need to observe completion, subscribe to `ContextRemoved`.

**The one residual gap, by design, not oversight:** `GetContext`'s bare-reference callers still
have no protection against a concurrent `Invalidate` disposing the exact context they just
received — including one whose construction was still in flight when `Invalidate` ran (the
registry disposes it once construction completes, but the racing `GetContext` caller is still
handed that reference). That's precisely what `AcquireLease` exists to close. For the
common "resolve, then immediately use in the same flow" pattern, the plain bare-reference methods
remain simpler and are still the right default.

## Heterogeneous providers behind one shared gateway

Nothing about the context-per-tenant model requires tenants to share a database engine, a server
version, or even a deployment topology. This is proven against real servers, not just asserted:
`MultiTenantDialectVersionTests.SharedGateway_TwoRealMySqlVersions_GeneratesCorrectSqlPerTenant`
(`pengdows.crud.IntegrationTests/Core/`) runs two real MySQL containers straddling the 8.0.20
upsert-syntax threshold (`MySqlDialect.UpsertIncomingAlias`), constructs **one** `TableGateway<TenantEntity, long>`
instance, and calls `BuildUpsert`/`UpsertAsync` against each tenant's context — the legacy-version
tenant gets `VALUES(col)` syntax, the newer-version tenant gets the aliased `incoming.col` form, and
both execute successfully against their own real server:

```csharp
var gateway = new TableGateway<TenantEntity, long>(anyInitialContext); // one instance, any tenant

await gateway.UpsertAsync(entityForTenantA, tenantAContext); // MySQL 8.0.19 -> legacy VALUES(col)
await gateway.UpsertAsync(entityForTenantB, tenantBContext); // MySQL 8.0.33 -> incoming.col alias
```

The same pattern extends to entirely different engines: tenant A on PostgreSQL, tenant B on MySQL,
tenant C on SQL Server, all served by the same gateway instance — each call simply passes that
tenant's own `IExecutionContext`, and the gateway asks that context's dialect for the correct SQL
shape every time. Multi-engine and multi-version operation is something the architecture happens
to support as a consequence of context-per-tenant isolation — it is not what makes tenants isolated
from each other in the first place (that's the independent `PoolGovernor`/admission/metrics
separation covered in
[`multitenancy-architecture.md`](./multitenancy-architecture.md#the-model-a-tenant-selects-a-complete-execution-environment)).
A single-engine, single-version fleet gets exactly the same isolation guarantees.

### Dialect-capability cache isolation

A singleton `TableGateway<TEntity,TRowID>` caches several dialect-derived artifacts internally so
repeated calls across many tenants don't repeatedly rebuild the same SQL/parameter-binding logic.
Two tenants on different engines or different versions of the same engine never share a cache entry
that would produce wrong SQL for either:

- **Compiled parameter binders** (`_insertBinders`/`_upsertBinders`/`_updateBinders`) — keyed by
  **dialect instance** (`ConditionalWeakTable<ISqlDialect, ...>`), because the compiled binder
  closes over the actual dialect instance and its live `DbProviderFactory` (and, for Firebird, its
  `GuidStorageMode`) — properties a coarse version fingerprint can't fully capture. Reclaimed
  automatically once a tenant's `DatabaseContext`/dialect is no longer referenced.
- **Pure SQL-text templates** (`_templatesByDialect`) — also keyed by **dialect instance**
  (`ConditionalWeakTable<ISqlDialect, Lazy<CachedSqlTemplates>>`), so differently-versioned servers
  of the same product never share stale SQL. The trade-off: many tenants standardized on the
  identical engine+version each hold their own copy of the templates (one per live context), rather
  than sharing a single entry; each copy is reclaimed with its dialect.
- **Pre-built container templates** (`_containersByDialect`) — instance-keyed like the binder
  caches, for the same reason (bakes real `DbParameter` construction).

The comment block above these fields in `TableGateway.Core.cs` (search `_insertBinders`) states the actual bug
this design prevents: a cache keyed only by the coarse `SupportedDatabase` enum would let whichever
tenant's dialect built the entry first silently dictate SQL for every other same-enum tenant, even
when a dialect property is legitimately version-gated — exactly the MySQL 8.0.19-vs-8.0.33 scenario
the integration test above exercises.

### Cross-provider migration: what the mechanism looks like

It's worth being precise about what happens mechanically when an application uses `Register`+
`Invalidate` to migrate a live tenant to a different provider: nothing provider-specific breaks,
and no stale-cache cleanup step exists to forget.

```csharp
// Tenant "acme" is moving from SQL Server to PostgreSQL.
var newConfig = new DatabaseContextConfiguration
{
    ConnectionString = "Host=acme-pg;Database=acme;...",
    ProviderName = "postgres", // a different DatabaseProviders section key
    DbMode = DbMode.Standard
};

((TenantConnectionResolver)resolver).Register("acme", newConfig);
registry.Invalidate("acme"); // safe under concurrent use — see the live-rotation sections above

// The next GetContext("acme") call — from the very same shared gateway used by every other
// tenant — constructs a context against PostgreSQL and the gateway emits PostgreSQL SQL for it,
// with zero gateway-side code change and no separate "acme is now Postgres" branch anywhere.
var tenantContext = registry.GetContext("acme");
await gateway.UpsertAsync(order, tenantContext);
```

Because dialect-derived caches are keyed by dialect instance (not by tenant identity),
the old SQL Server-shaped cache entries for "acme" simply stop being referenced once its context is
disposed — there is no stale-cache cleanup step to remember, and no risk of PostgreSQL SQL landing
on the old SQL Server connection or vice versa. Any code path that might still be mid-flight against
the old context when this migration runs should hold an `AcquireLease` rather than a bare
`GetContext` reference, so it finishes safely against the old provider instead of racing disposal.

## Lifecycle events

```csharp
registry.ContextCreated += ctx => logger.LogInformation("Tenant context created: {Name}", ctx.Name);
registry.ContextRemoved += ctx => logger.LogInformation("Tenant context removed: {Name}", ctx.Name);
```

Both events pass the `IExecutionContext` itself — there is no separate tenant-ID parameter. Since
the context *is* the tenant's identity, a subscriber that needs to know "which tenant" already
knows, because it's the same code path that called `GetContext(tenantId)` in the first place.
`ContextRemoved` fires for `Invalidate`, `InvalidateAll`, a leased context's last `AcquireLease`
release finding its tenant already invalidated, **and** registry disposal (which disposes and
raises the event for every context the registry has created) — not just the first two. For
`Invalidate`/`InvalidateAll`/lease-release, the event fires asynchronously relative to the call
that triggered it (see "Disposal" above) — don't assume it has already fired by the time
`Invalidate` or a lease's `Dispose`/`DisposeAsync` returns. A `ContextRemoved` subscriber that
throws is logged at Error and never rethrown (it often runs on a thread-pool work item, where an
unhandled exception would end the process), and the event is raised even when disposing the
context itself failed.

## Application-name composition

`TenantConnectionResolver.Register(MultiTenantOptions)` composes each tenant's effective
`ApplicationName` as `"{MultiTenantOptions.ApplicationName}:{TenantName}"` before constructing that
tenant's `DatabaseContextConfiguration` — but only when that tenant's own
`DatabaseContextConfiguration.ApplicationName` wasn't already set explicitly; an
already-populated per-tenant `ApplicationName` is left untouched. With the example above, tenant
`acme` (which doesn't set its own `ApplicationName`) connects with application name `MyApp:acme`.
This is purely a connection-string/session-level `ApplicationName` attribute (visible to the
database server, e.g. in `pg_stat_activity` or SQL Server's `sys.dm_exec_sessions`) — it is not
re-exposed as a queryable property on the constructed `IExecutionContext` itself.

## Tenant cardinality (`maxTenantCount`)

`TenantContextRegistry` accepts an optional `maxTenantCount` constructor argument. Once that many
distinct tenants are cached, `GetContext`/`AcquireLease` for a *new* tenant throws
`InvalidOperationException` (call `Invalidate`/`InvalidateAll` to free capacity); already-cached
tenants keep resolving normally. Admission is atomic — the count check and the cache insert happen
under one lock, so concurrent first requests for different new tenants cannot overshoot the cap.

With `AddMultiTenancy`, set `MultiTenant:MaxTenantCount` (`MultiTenantOptions.MaxTenantCount`); it
is passed through to the registry, and left unset the registry is unbounded (the default). In a
fully custom setup, register the registry yourself with a factory delegate:

```csharp
services.AddSingleton<ITenantContextRegistry>(sp => new TenantContextRegistry(
    sp,
    sp.GetRequiredService<ITenantConnectionResolver>(),
    sp.GetRequiredService<IDatabaseContextFactory>(),
    sp.GetRequiredService<ILoggerFactory>(),
    maxTenantCount: 500));
```

Set a cap for any long-lived process serving many distinct, dynamically discovered tenants, to
bound worst-case connection-pool growth.

## Failure and retry behavior

If constructing a tenant's context throws (a bad connection string, an unreachable database, a
factory that isn't registered), `GetContext` propagates that exception to the caller and does
**not** cache a broken context — the failed attempt is evicted internally, so a later `GetContext`
call for the same tenant starts a fresh construction attempt rather than repeatedly returning (or
throwing from) a stale, half-created instance. There is no built-in retry/backoff inside
`GetContext` itself — a transient failure (e.g. the database was briefly unreachable) surfaces
immediately, and retrying is the caller's responsibility, exactly like an ordinary failed
`DatabaseContext` construction anywhere else in the library. If a `ContextCreated` subscriber
throws after a context was otherwise constructed successfully, the subscriber's exception
propagates from `GetContext` and the entry is evicted exactly like a construction failure — the
context never becomes visible to callers or gets cached, so a later `GetContext` call starts over.
The registry disposes that just-constructed context before rethrowing, so nothing leaks.

## Replacing the context factory

`IDatabaseContextFactory` is registered via `TryAddSingleton`, so an application can supply its own
implementation by registering it **before** calling `AddMultiTenancy` — `TenantContextRegistry`
will use it for every context it creates from then on, while tenant resolution and registry
lifecycle rules (caching, invalidation, events, `maxTenantCount`) stay exactly as documented above.
`GetContextAsync`/`AcquireLeaseAsync` build contexts through the factory's `CreateAsync`; a
factory written against 2.0.5 inherits a default `CreateAsync` that calls its `Create`, so it keeps
working (blocking) until it implements `CreateAsync` itself, e.g. with `DatabaseContext.CreateAsync`.
A custom factory must return a new, independently owned context on each call — `TenantContextRegistry`
already caches and disposes contexts per its own lifecycle; a factory that decorates or caches
contexts itself would double-cache and is not a supported pattern.
