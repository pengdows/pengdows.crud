using System.Threading;
using pengdows.crud;
using testbed;
using Xunit;

namespace pengdows.crud.IntegrationTests.Infrastructure;

/// <summary>
/// Verifies dispatch ordering for <see cref="ParallelTestOrchestrator"/>'s fixed
/// <see cref="SemaphoreSlim"/>(2) container-startup gate. The gate itself is unchanged — it still
/// runs exactly 2 configurations at a time and backfills whichever slot frees first with the next
/// item in list order. The only lever is which order the list is in: sorting by descending
/// <see cref="TestConfiguration.StartupWeightSeconds"/> means the two heaviest/slowest-starting
/// containers (e.g. Db2, Oracle) occupy both slots from the very start, while fast ones stream
/// through the slot that frees first — instead of Db2 being queued near the end of a fixed list
/// and not even starting its slow image pull until 9 other configurations have already cycled
/// through, which is what caused a single Db2 run to dominate total wall-clock time.
/// </summary>
public sealed class ParallelTestOrchestratorDispatchOrderTests
{
    private static TestConfiguration Fake(string name, int startupWeightSeconds)
    {
        return new TestConfiguration
        {
            ContainerName = name,
            DatabaseProvider = name,
            Container = new NeverStartedTestContainer(),
            TestProviderFactory = (_, _) => throw new NotSupportedException("Not used by this test."),
            StartupWeightSeconds = startupWeightSeconds
        };
    }

    [Fact]
    public void OrderByStartupWeightDescending_SortsHeaviestFirst()
    {
        var configs = new[]
        {
            Fake("Fast", 1),
            Fake("Heaviest", 60),
            Fake("Medium", 20)
        };

        var ordered = ParallelTestOrchestrator.OrderByStartupWeightDescending(configs);

        Assert.Equal(new[] { "Heaviest", "Medium", "Fast" }, ordered.Select(c => c.ContainerName));
    }

    [Fact]
    public void OrderByStartupWeightDescending_PreservesRelativeOrderForEqualWeights()
    {
        var configs = new[]
        {
            Fake("First", 5),
            Fake("Second", 5),
            Fake("Third", 5)
        };

        var ordered = ParallelTestOrchestrator.OrderByStartupWeightDescending(configs);

        Assert.Equal(new[] { "First", "Second", "Third" }, ordered.Select(c => c.ContainerName));
    }

    [Fact]
    public void GetTestConfigurations_Db2HasTheHighestStartupWeight()
    {
        // Db2's own container startup has been directly observed in this project's live testbed
        // runs to take 45-70s — by far the slowest of any always-on database — so it must sort
        // first, occupying a dispatch slot from t=0 rather than waiting behind the fixed list's
        // 9 other entries under the unordered SemaphoreSlim(2) FIFO dispatch. Db2 is opt-in
        // (INCLUDE_DB2), so every opt-in container is included here.
        var orchestrator = new ParallelTestOrchestrator(NullServiceProvider.Instance,
            includeContainers: OptInContainers.Variables.Keys.ToHashSet());
        var configs = orchestrator.GetTestConfigurations();

        var ordered = ParallelTestOrchestrator.OrderByStartupWeightDescending(configs);

        Assert.StartsWith("Db2 [", ordered[0].ContainerName, StringComparison.Ordinal);
    }

    // Listing the configurations (names, weights, images) must not build any container: the
    // Testcontainers builders need a Docker endpoint just to be constructed, so building them up front
    // made every test that only inspects the list fail wherever Docker is not running - including an
    // Access-only run, which needs no Docker at all.
    [Fact]
    public void GetTestConfigurations_BuildsNoContainerUntilOneIsUsed()
    {
        var orchestrator = new ParallelTestOrchestrator(NullServiceProvider.Instance);

        var configs = orchestrator.GetTestConfigurations();

        Assert.NotEmpty(configs);
        Assert.All(configs, c => Assert.False(c.IsContainerCreated, $"{c.ContainerName} built its container eagerly"));
    }

    [Fact]
    public void GetTestConfigurations_HasTwoVersionsForDockerEngines()
    {
        var orchestrator = new ParallelTestOrchestrator(NullServiceProvider.Instance,
            includeContainers: OptInContainers.Variables.Keys.ToHashSet());

        var configs = orchestrator.GetTestConfigurations();

        // PostgreSQL's matrix has grown to 6 entries (16.4/15.0/9.5-alpine plus the Citus/
        // TimescaleDB/Fujitsu Enterprise Postgres wire-compatible forks — see
        // ParallelTestOrchestrator.cs's TestbedImageMatrix.PostgreSQL entry) since this assertion
        // was first written for 3 — stale, not a real regression.
        // 7 with every opt-in included: PostgreSQL 16.15, 16.4, 15.0, 9.5, Citus, TimescaleDB, Fujitsu.
        Assert.Equal(7, configs.Count(c => c.DatabaseProvider == "PostgreSQL"));
        Assert.Equal(2, configs.Count(c => c.DatabaseProvider == "Db2"));
        Assert.All(configs.Where(c => c.DatabaseProvider == "PostgreSQL"), c =>
        {
            Assert.False(string.IsNullOrWhiteSpace(c.DatabaseVersion));
            Assert.False(string.IsNullOrWhiteSpace(c.Image));
        });
    }

    [Fact]
    public void ImageMatrix_UsesPerEngineExactImageOverride()
    {
        const string variable = "TESTBED_POSTGRESQL_IMAGES";
        var original = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, "postgres:9.5,postgres:16.4");

            var versions = TestbedImageMatrix.Get("PostgreSQL");

            Assert.Equal(new[] { "postgres:9.5", "postgres:16.4" }, versions.Select(v => v.Image));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, original);
        }
    }

    [Fact]
    public void FilterConfigurations_ByProviderKeepsBothVersions()
    {
        var orchestrator = new ParallelTestOrchestrator(NullServiceProvider.Instance);

        var configs = orchestrator.GetTestConfigurations(new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "PostgreSQL"
        });

        // 6: the Fujitsu Enterprise Postgres image is opt-in (INCLUDE_FUJITSU) and not included here.
        Assert.Equal(6, configs.Count);
        Assert.All(configs, c => Assert.Equal("PostgreSQL", c.DatabaseProvider));
    }

    private sealed class NeverStartedTestContainer : ITestContainer
    {
        public Task StartAsync() => throw new NotSupportedException("Not used by this test.");

        public Task<IExecutionContext> GetDatabaseContextAsync(IServiceProvider services) =>
            throw new NotSupportedException("Not used by this test.");

        public Task RunTestWithContainerAsync<TTestProvider>(
            IServiceProvider services,
            Func<IExecutionContext, IServiceProvider, TTestProvider> testProviderFactory)
            where TTestProvider : TestProvider =>
            throw new NotSupportedException("Not used by this test.");

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class NullServiceProvider : IServiceProvider
    {
        public static readonly NullServiceProvider Instance = new();

        public object? GetService(Type serviceType) => null;
    }
}
