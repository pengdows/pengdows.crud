using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using pengdows.crud;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using pengdows.crud.tenant;
using Xunit;

namespace pengdows.crud.Tests;

public class TenantTests
{
    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }
    }

    private sealed class StubResolver : ITenantConnectionResolver
    {
        private readonly IDatabaseContextConfiguration _cfg;

        public StubResolver(IDatabaseContextConfiguration cfg)
        {
            _cfg = cfg;
        }

        public IDatabaseContextConfiguration GetDatabaseContextConfiguration(string tenant)
        {
            return _cfg;
        }
    }

    private sealed class StubContextFactory : IDatabaseContextFactory
    {
        public IExecutionContext Create(IDatabaseContextConfiguration configuration, DbProviderFactory factory,
            ILoggerFactory loggerFactory)
        {
            return new DatabaseContext(configuration, factory, loggerFactory);
        }
    }

    // Throws on the first Create call; succeeds on all subsequent calls.
    private sealed class ThrowOnFirstCallFactory : IDatabaseContextFactory
    {
        private readonly IDatabaseContextConfiguration _cfg;
        private int _callCount;

        public ThrowOnFirstCallFactory(IDatabaseContextConfiguration cfg)
        {
            _cfg = cfg;
        }

        public IExecutionContext Create(IDatabaseContextConfiguration configuration, DbProviderFactory factory,
            ILoggerFactory loggerFactory)
        {
            if (Interlocked.Increment(ref _callCount) == 1)
            {
                throw new InvalidOperationException("transient factory failure");
            }
            return new DatabaseContext(_cfg, new fakeDbFactory(SupportedDatabase.Sqlite), loggerFactory);
        }
    }

    // Always throws, simulating a permanently unavailable provider.
    private sealed class AlwaysThrowsFactory : IDatabaseContextFactory
    {
        public IExecutionContext Create(IDatabaseContextConfiguration configuration, DbProviderFactory factory,
            ILoggerFactory loggerFactory)
        {
            throw new InvalidOperationException("factory always fails");
        }
    }

    // Deterministically pauses inside Create() so a test can inject a race (Invalidate,
    // registry Dispose) between the moment GetContext installs the Lazy and the moment its
    // factory delegate actually completes.
    private sealed class BlockingContextFactory : IDatabaseContextFactory
    {
        private readonly SemaphoreSlim _creationStarted;
        private readonly SemaphoreSlim _proceedWithCreation;
        private int _callCount;

        public BlockingContextFactory(SemaphoreSlim creationStarted, SemaphoreSlim proceedWithCreation)
        {
            _creationStarted = creationStarted;
            _proceedWithCreation = proceedWithCreation;
        }

        public IExecutionContext Create(IDatabaseContextConfiguration configuration, DbProviderFactory factory,
            ILoggerFactory loggerFactory)
        {
            // Only the first call blocks — a fixed implementation may retry and call this
            // factory again after disposing an orphan, and a naive test double that blocks on
            // every call would deadlock that (correct) retry forever on an already-consumed
            // semaphore instead of exercising it.
            if (Interlocked.Increment(ref _callCount) == 1)
            {
                _creationStarted.Release();
                _proceedWithCreation.Wait();
            }

            return new DatabaseContext(configuration, factory, loggerFactory);
        }
    }

    // TEST-008: like BlockingContextFactory, but blocks on a caller-chosen call number (not
    // always the first) and exposes the observed call count — needed to force a genuine race
    // specifically on a RECREATION after an initial, uneventful creation, rather than on the
    // very first call ever made to the factory.
    private sealed class BlockingOnNthCallContextFactory : IDatabaseContextFactory
    {
        private readonly int _blockOnCall;
        private readonly SemaphoreSlim _creationStarted;
        private readonly SemaphoreSlim _proceedWithCreation;
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        public BlockingOnNthCallContextFactory(int blockOnCall, SemaphoreSlim creationStarted,
            SemaphoreSlim proceedWithCreation)
        {
            _blockOnCall = blockOnCall;
            _creationStarted = creationStarted;
            _proceedWithCreation = proceedWithCreation;
        }

        public IExecutionContext Create(IDatabaseContextConfiguration configuration, DbProviderFactory factory,
            ILoggerFactory loggerFactory)
        {
            if (Interlocked.Increment(ref _callCount) == _blockOnCall)
            {
                _creationStarted.Release();
                _proceedWithCreation.Wait();
            }

            return new DatabaseContext(configuration, factory, loggerFactory);
        }
    }

    [Fact]
    public async Task TenantContextRegistry_ResolvesContextFromKeyedFactory()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        var cfg = new DatabaseContextConfiguration
        {
            ProviderName = "fake-sqlite",
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite"
        };

        using var provider = services.BuildServiceProvider();
        using var registry = new TenantContextRegistry(provider, new StubResolver(cfg),
            new StubContextFactory(), provider.GetRequiredService<ILoggerFactory>());

        using var ctx = registry.GetContext("tenant1");
        using var sc = ctx.CreateSqlContainer("SELECT 1");
        var affected = await sc.ExecuteNonQueryAsync();
        Assert.Equal(-1, affected); // a SELECT changes no rows: ExecuteNonQuery returns -1 (DbCommand.ExecuteNonQuery)
    }

    [Fact]
    public async Task TenantServiceCollectionExtensions_RegistersResolverAndRegistry()
    {
        var dict = new Dictionary<string, string?>
        {
            ["MultiTenant:Tenants:0:Name"] = "tenant-di-a",
            ["MultiTenant:Tenants:0:DatabaseContextConfiguration:ProviderName"] = "fake-sqlite",
            ["MultiTenant:Tenants:0:DatabaseContextConfiguration:ConnectionString"] =
                "Data Source=test;EmulatedProduct=Sqlite"
        };

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(dict)
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        services.AddMultiTenancy(configuration);
        using var sp = services.BuildServiceProvider();

        var registry = sp.GetRequiredService<ITenantContextRegistry>();
        using var ctx = registry.GetContext("tenant-di-a");
        using var sc = ctx.CreateSqlContainer("SELECT 1");
        var affected = await sc.ExecuteNonQueryAsync();
        Assert.Equal(-1, affected); // a SELECT changes no rows: ExecuteNonQuery returns -1 (DbCommand.ExecuteNonQuery)
    }

    [Fact]
    public async Task GetContext_WhenFactoryThrowsOnFirstCall_SubsequentCallRetriesAndSucceeds()
    {
        var cfg = new DatabaseContextConfiguration
        {
            ProviderName = "fake-sqlite",
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite"
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        using var provider = services.BuildServiceProvider();
        using var registry = new TenantContextRegistry(
            provider,
            new StubResolver(cfg),
            new ThrowOnFirstCallFactory(cfg),
            provider.GetRequiredService<ILoggerFactory>());

        // First call: factory faults — must propagate the exception to the caller.
        Assert.Throws<InvalidOperationException>(() => registry.GetContext("tenant-retry"));

        // Second call: no Invalidate required — the faulted entry should have been removed
        // automatically, so the factory is invoked fresh and succeeds.
        using var ctx = registry.GetContext("tenant-retry");
        using var sc = ctx.CreateSqlContainer("SELECT 1");
        var affected = await sc.ExecuteNonQueryAsync();
        Assert.Equal(-1, affected); // a SELECT changes no rows: ExecuteNonQuery returns -1 (DbCommand.ExecuteNonQuery)
    }

    [Fact]
    public void GetContext_WhenFactoryAlwaysFails_InvalidateIsIdempotentAndContextRemovedNotFired()
    {
        var cfg = new DatabaseContextConfiguration
        {
            ProviderName = "fake-sqlite",
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite"
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        using var provider = services.BuildServiceProvider();
        using var registry = new TenantContextRegistry(
            provider,
            new StubResolver(cfg),
            new AlwaysThrowsFactory(),
            provider.GetRequiredService<ILoggerFactory>());

        var removedCount = 0;
        registry.ContextRemoved += _ => removedCount++;

        Assert.Throws<InvalidOperationException>(() => registry.GetContext("bad-tenant"));

        // Invalidate must not throw even though no context was ever created.
        registry.Invalidate("bad-tenant");

        Assert.Equal(0, removedCount);
    }

    // BP-105 (3.0 bbb2ef8): deterministically reproduces a race between Invalidate(tenant) and
    // the registry's own Dispose() shutdown path. DisposeManaged's _contexts.Values.ToArray()
    // snapshot can observe an entry that a concurrent Invalidate has already committed to
    // disposing (ConcurrentDictionary gives no snapshot isolation). Simulated by calling
    // entry.MarkRemoved directly (Invalidate's side effect) without removing the entry from
    // _contexts, so shutdown still sees it. Before the fix, ContextRemoved fired twice and the
    // context was disposed twice.
    [Fact]
    public async Task Invalidate_RacingWithRegistryDispose_FiresContextRemovedOnlyOnce()
    {
        var cfg = new DatabaseContextConfiguration
        {
            ProviderName = "fake-sqlite",
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite"
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        using var provider = services.BuildServiceProvider();
        var registry = new TenantContextRegistry(
            provider,
            new StubResolver(cfg),
            new StubContextFactory(),
            provider.GetRequiredService<ILoggerFactory>());

        var context = (DatabaseContext)registry.GetContext("race-tenant");

        var removedCount = 0;
        registry.ContextRemoved += _ => Interlocked.Increment(ref removedCount);

        var contextsField = typeof(TenantContextRegistry).GetField("_contexts",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var contexts =
            (ConcurrentDictionary<string, TenantContextRegistry.TenantContextEntry>)contextsField
                .GetValue(registry)!;
        var entry = contexts["race-tenant"];

        entry.MarkRemoved(registry, "race-tenant");

        await WaitUntilAsync(() => Volatile.Read(ref removedCount) >= 1);
        Assert.Equal(1, Volatile.Read(ref removedCount));
        Assert.True(context.IsDisposed);

        registry.Dispose();

        Assert.Equal(1, Volatile.Read(ref removedCount));
    }

    // Verifies that ContextCreated fires when GetContext successfully creates a new context.
    // PengdowsTelemetryService depends on this to begin tracking the context in OTel.
    [Fact]
    public void GetContext_OnFirstSuccessfulCall_RaisesContextCreated()
    {
        var cfg = new DatabaseContextConfiguration
        {
            ProviderName = "fake-sqlite",
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite"
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        using var provider = services.BuildServiceProvider();
        using var registry = new TenantContextRegistry(
            provider,
            new StubResolver(cfg),
            new StubContextFactory(),
            provider.GetRequiredService<ILoggerFactory>());

        var createdContexts = new List<IExecutionContext>();
        registry.ContextCreated += ctx => createdContexts.Add(ctx);

        using var returned = registry.GetContext("new-tenant");

        Assert.Single(createdContexts);
        Assert.Same(returned, createdContexts[0]);
    }

    // Verifies that ContextCreated fires exactly once even when the same tenant key
    // is requested multiple times — the second call returns the cached context.
    [Fact]
    public void GetContext_OnSubsequentCalls_DoesNotRaiseContextCreatedAgain()
    {
        var cfg = new DatabaseContextConfiguration
        {
            ProviderName = "fake-sqlite",
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite"
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        using var provider = services.BuildServiceProvider();
        using var registry = new TenantContextRegistry(
            provider,
            new StubResolver(cfg),
            new StubContextFactory(),
            provider.GetRequiredService<ILoggerFactory>());

        var fireCount = 0;
        registry.ContextCreated += _ => fireCount++;

        registry.GetContext("cached-tenant");
        registry.GetContext("cached-tenant");
        registry.GetContext("cached-tenant");

        Assert.Equal(1, fireCount);
    }

    // Verifies that ContextCreated is NOT raised when the factory faults — a context
    // that was never successfully constructed must not appear in OTel tracking.
    [Fact]
    public void GetContext_WhenFactoryFaults_DoesNotRaiseContextCreated()
    {
        var cfg = new DatabaseContextConfiguration
        {
            ProviderName = "fake-sqlite",
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite"
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        using var provider = services.BuildServiceProvider();
        using var registry = new TenantContextRegistry(
            provider,
            new StubResolver(cfg),
            new AlwaysThrowsFactory(),
            provider.GetRequiredService<ILoggerFactory>());

        var fireCount = 0;
        registry.ContextCreated += _ => fireCount++;

        Assert.Throws<InvalidOperationException>(() => registry.GetContext("bad-tenant"));

        Assert.Equal(0, fireCount);
    }

    // Proves the concurrent-remove invariant: many threads faulting on the same
    // tenant key all receive the original exception. TryRemove(KeyValuePair) in
    // GetContext guarantees idempotency — the first remover succeeds, the rest
    // are no-ops. No caller should observe NullReferenceException,
    // ObjectDisposedException, or any type other than InvalidOperationException.
    [Fact]
    public async Task GetContext_WhenManyConcurrentFaultingCallers_AllGetExceptionWithoutCorruption()
    {
        var cfg = new DatabaseContextConfiguration
        {
            ProviderName = "fake-sqlite",
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite"
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        using var provider = services.BuildServiceProvider();
        using var registry = new TenantContextRegistry(
            provider,
            new StubResolver(cfg),
            new AlwaysThrowsFactory(),
            provider.GetRequiredService<ILoggerFactory>());

        var caught = new ConcurrentBag<Exception>();
        var tasks = Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() =>
            {
                try
                {
                    registry.GetContext("shared-tenant");
                }
                catch (Exception ex)
                {
                    caught.Add(ex);
                }
            }))
            .ToArray();

        await Task.WhenAll(tasks);

        Assert.Equal(20, caught.Count);
        Assert.All(caught, ex => Assert.IsType<InvalidOperationException>(ex));
    }

    // TenantConnectionResolver's own tenant-key lookup is case-insensitive
    // (StringComparer.OrdinalIgnoreCase). The registry's cache must match that, or "acme"/"ACME"
    // become two independently governed DatabaseContext instances instead of one.
    [Fact]
    public void GetContext_TenantIdDiffersOnlyByCase_ResolvesSameCachedContext()
    {
        var cfg = new DatabaseContextConfiguration
        {
            ProviderName = "fake-sqlite",
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite"
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        using var provider = services.BuildServiceProvider();
        using var registry = new TenantContextRegistry(
            provider,
            new StubResolver(cfg),
            new StubContextFactory(),
            provider.GetRequiredService<ILoggerFactory>());

        var lower = registry.GetContext("acme");
        var upper = registry.GetContext("ACME");
        var mixed = registry.GetContext("AcMe");

        Assert.Same(lower, upper);
        Assert.Same(lower, mixed);
    }

    private sealed class RecordingBlockingContextFactory : IDatabaseContextFactory
    {
        private readonly SemaphoreSlim _creationStarted;
        private readonly SemaphoreSlim _proceedWithCreation;
        private int _callCount;

        public IExecutionContext? CreatedContext { get; private set; }

        public RecordingBlockingContextFactory(SemaphoreSlim creationStarted, SemaphoreSlim proceedWithCreation)
        {
            _creationStarted = creationStarted;
            _proceedWithCreation = proceedWithCreation;
        }

        public IExecutionContext Create(IDatabaseContextConfiguration configuration, DbProviderFactory factory,
            ILoggerFactory loggerFactory)
        {
            if (Interlocked.Increment(ref _callCount) == 1)
            {
                _creationStarted.Release();
                _proceedWithCreation.Wait();
            }

            var context = new DatabaseContext(configuration, factory, loggerFactory);
            CreatedContext = context;
            return context;
        }
    }

    // Regression: DisposeManaged()/DisposeManagedAsync() previously skipped any entry whose
    // construction hadn't already completed (IsValueCreated == false) and attached no
    // continuation for it before clearing _contexts. If GetContext's construction was still in
    // flight when the registry itself was disposed, the resulting IExecutionContext became
    // completely unreachable once construction later succeeded — never disposed, a genuine leak
    // — even though the racing GetContext caller correctly failed closed with
    // ObjectDisposedException. This test captures the context a recording factory actually built
    // and proves it is eventually disposed, not merely that the racing caller was turned away.
    [Fact]
    public async Task Dispose_RacingWithInFlightCreate_DisposesTheOrphanedContextOnceConstructionCompletes()
    {
        var cfg = new DatabaseContextConfiguration
        {
            ProviderName = "fake-sqlite",
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite"
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        using var provider = services.BuildServiceProvider();

        var creationStarted = new SemaphoreSlim(0);
        var proceedWithCreation = new SemaphoreSlim(0);
        var factory = new RecordingBlockingContextFactory(creationStarted, proceedWithCreation);

        var registry = new TenantContextRegistry(
            provider,
            new StubResolver(cfg),
            factory,
            provider.GetRequiredService<ILoggerFactory>());

        var getContextTask = Task.Run(() => registry.GetContext("dispose-race-tenant-orphan"));

        await creationStarted.WaitAsync();

        // Race: dispose the registry before the in-flight creation finishes.
        registry.Dispose();

        proceedWithCreation.Release();

        try
        {
            await getContextTask;
        }
        catch (ObjectDisposedException)
        {
            // Expected — GetContext must fail closed for the racing caller. This test is about
            // what happens to the context that was actually constructed, not the caller's outcome.
        }

        var created = factory.CreatedContext;
        Assert.NotNull(created);

        var isUsable = true;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                await using var sc = created!.CreateSqlContainer("SELECT 1");
                await sc.ExecuteNonQueryAsync();
            }
            catch (ObjectDisposedException)
            {
                isUsable = false;
                break;
            }

            await Task.Delay(10);
        }

        Assert.False(isUsable,
            "A context constructed while racing registry disposal must eventually be disposed, not leaked untracked.");
    }

    // Async counterpart of the sibling test above, with a stricter contract: DisposeManagedAsync is
    // already asynchronous, so unlike the sync path (which cannot block its caller on someone
    // else's in-flight construction and hands it to a background work item) it must await the
    // in-flight construction and dispose inline. Previously it used the same fire-and-forget
    // background hand-off, so `await registry.DisposeAsync()` could return before the orphaned
    // context was disposed — weakening IAsyncDisposable's "released by the time DisposeAsync
    // returns" contract.
    //
    // Deterministic, independent of thread-pool timing: construction runs on a dedicated thread
    // (not the pool) and is held by a semaphore, so a correct DisposeAsync cannot possibly have
    // completed before the semaphore is released — checked immediately, with no delay. The
    // pre-fix implementation returns synchronously, so it is observably complete at that point.
    [Fact]
    public async Task DisposeAsync_RacingWithInFlightCreate_DisposesTheOrphanedContextBeforeReturning()
    {
        var cfg = new DatabaseContextConfiguration
        {
            ProviderName = "fake-sqlite",
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite"
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddKeyedSingleton<DbProviderFactory>("fake-sqlite",
            (sp, key) => new fakeDbFactory(SupportedDatabase.Sqlite));

        using var provider = services.BuildServiceProvider();

        var creationStarted = new SemaphoreSlim(0);
        var proceedWithCreation = new SemaphoreSlim(0);
        var factory = new RecordingBlockingContextFactory(creationStarted, proceedWithCreation);

        var registry = new TenantContextRegistry(
            provider,
            new StubResolver(cfg),
            factory,
            provider.GetRequiredService<ILoggerFactory>());

        var getContextDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var constructingThread = new Thread(() =>
        {
            try
            {
                registry.GetContext("dispose-async-race-tenant-orphan");
            }
            catch (ObjectDisposedException)
            {
                // Acceptable — already covered by the sync sibling test; not this test's concern.
            }
            finally
            {
                getContextDone.TrySetResult();
            }
        }) { IsBackground = true };
        constructingThread.Start();

        await creationStarted.WaitAsync();

        var disposeTask = registry.DisposeAsync().AsTask();
        Assert.False(disposeTask.IsCompleted,
            "DisposeAsync must wait for in-flight tenant construction to finish before returning, " +
            "not fire-and-forget it to a background thread.");

        proceedWithCreation.Release();
        await disposeTask.WaitAsync(TimeSpan.FromSeconds(10));

        var created = factory.CreatedContext;
        Assert.NotNull(created);
        Assert.True(created!.IsDisposed,
            "A context constructed while racing async registry disposal must already be disposed " +
            "by the time DisposeAsync returns.");

        await getContextDone.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
