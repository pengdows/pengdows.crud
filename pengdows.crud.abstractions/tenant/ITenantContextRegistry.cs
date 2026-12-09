namespace pengdows.crud.tenant;

/// <summary>
/// Provides access to <see cref="IExecutionContext"/> instances for tenants.
/// </summary>
public interface ITenantContextRegistry
{
    /// <summary>
    /// Retrieves a database context for the specified tenant.
    /// </summary>
    /// <remarks>
    /// Returns a bare reference with no protection against a concurrent <see cref="Invalidate"/>/
    /// <see cref="InvalidateAll"/> disposing this exact context immediately after it's returned.
    /// Fine for the common case — resolve, then immediately pass the result into one gateway call
    /// in the same synchronous flow. If you hold the context across any later point where a
    /// concurrent invalidation could race your usage, use <see cref="AcquireLease"/> instead.
    /// </remarks>
    /// <param name="tenant">Tenant identifier.</param>
    /// <returns>The associated database context.</returns>
    /// <exception cref="ObjectDisposedException">Thrown if the registry has been disposed.</exception>
    public IExecutionContext GetContext(string tenant);

    /// <summary>
    /// Acquires a reference-counted lease on the tenant's context, protecting it from being
    /// disposed by a concurrent <see cref="Invalidate"/>/<see cref="InvalidateAll"/> until the
    /// lease itself is disposed. Prefer this over <see cref="GetContext"/> whenever you need a
    /// guarantee stronger than "nothing concurrent will rotate this tenant while I'm using it."
    /// </summary>
    /// <param name="tenant">Tenant identifier.</param>
    /// <returns>A lease wrapping the tenant's context. Dispose it when done.</returns>
    /// <exception cref="ObjectDisposedException">Thrown if the registry has been disposed.</exception>
    // Default implementation keeps implementations compiled against 2.0.5 binary compatible.
    // It provides no protection against concurrent invalidation; TenantContextRegistry overrides it
    // with a real reference-counted lease.
    public ITenantContextLease AcquireLease(string tenant) => new UnprotectedTenantContextLease(GetContext(tenant));

    /// <summary>
    /// Asynchronously retrieves a database context for the specified tenant, sharing the same
    /// cache as <see cref="GetContext"/>: a tenant resolved through either method is created at
    /// most once and observed identically by both.
    /// </summary>
    /// <remarks>
    /// <c>TenantContextRegistry</c> creates a not-yet-cached tenant's context through
    /// <see cref="IDatabaseContextFactory.CreateAsync"/>, so the calling thread is not held for
    /// connection opening and dialect detection; concurrent callers for the same new tenant share
    /// one construction. Same bare-reference caveat as <see cref="GetContext"/>; see
    /// <see cref="AcquireLeaseAsync"/>. The default implementation (for registries written against
    /// 2.0.5) calls <see cref="GetContext"/>.
    /// </remarks>
    /// <param name="tenant">Tenant identifier.</param>
    /// <param name="cancellationToken">
    /// Observed while a not-yet-cached tenant's context is being created. Cancelling stops only this
    /// caller's wait, not a construction other callers share.
    /// </param>
    /// <returns>The associated database context.</returns>
    public Task<IExecutionContext> GetContextAsync(string tenant, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(GetContext(tenant));
    }

    /// <summary>
    /// Asynchronous <see cref="AcquireLease"/>: creates a not-yet-cached tenant's context the way
    /// <see cref="GetContextAsync"/> does, then leases it.
    /// </summary>
    /// <param name="tenant">Tenant identifier.</param>
    /// <param name="cancellationToken">Same semantics as <see cref="GetContextAsync"/>'s.</param>
    /// <returns>A lease; dispose it to release the context.</returns>
    public Task<ITenantContextLease> AcquireLeaseAsync(string tenant, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(AcquireLease(tenant));
    }

    /// <summary>
    /// Removes the cached context for the specified tenant and disposes it — on a background
    /// thread, and only once every outstanding <see cref="AcquireLease"/> lease has been released.
    /// The next call to <see cref="GetContext"/> for this tenant will create a fresh context
    /// using the configuration currently registered in the tenant connection resolver.
    /// </summary>
    /// <remarks>
    /// Use this to pick up configuration changes for a single tenant:
    /// <list type="number">
    ///   <item>Re-register the updated configuration via <c>ITenantConnectionResolver.Register</c>.</item>
    ///   <item>Call <see cref="Invalidate"/> to evict the stale cached context.</item>
    ///   <item>The next <see cref="GetContext"/> call creates a fresh context with the new config.</item>
    /// </list>
    /// </remarks>
    /// <param name="tenant">Tenant identifier.</param>
    void Invalidate(string tenant);

    /// <summary>
    /// Removes and disposes all cached contexts, with the same deferred-disposal semantics as
    /// <see cref="Invalidate"/>.
    /// Subsequent calls to <see cref="GetContext"/> will create fresh contexts for each tenant.
    /// </summary>
    void InvalidateAll();

    /// <summary>
    /// Raised after a new <see cref="IExecutionContext"/> is created for a tenant.
    /// Subscribers can use this to register the context with instrumentation or caches.
    /// If a subscriber throws, the context is disposed and the exception propagates from
    /// <see cref="GetContext"/>/<c>GetContextAsync</c>; nothing is cached.
    /// </summary>
    event Action<IExecutionContext>? ContextCreated;

    /// <summary>
    /// Raised after a tenant context has been disposed and removed from the registry
    /// (via <see cref="Invalidate"/> or <see cref="InvalidateAll"/>).
    /// Subscribers must clean up any references they hold to the context.
    /// Raised even when disposing the context failed. A subscriber that throws is logged, never
    /// rethrown (the event can run on a thread-pool work item).
    /// </summary>
    event Action<IExecutionContext>? ContextRemoved;
}