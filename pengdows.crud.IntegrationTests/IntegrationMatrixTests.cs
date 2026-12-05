using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using testbed;
using Xunit.Abstractions;

namespace pengdows.crud.IntegrationTests;

[Collection(pengdows.crud.IntegrationTests.Infrastructure.StandaloneContainerCollection.Name)]
public sealed class IntegrationMatrixTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly IHost _host;
    private ParallelTestOrchestrator? _orchestrator;

    public IntegrationMatrixTests(ITestOutputHelper output)
    {
        _output = output;

        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton<IAuditValueResolver, StringAuditContextProvider>();
        _host = builder.Build();
    }

    [SkippableFact]
    public async Task All_supported_providers_complete_successfully()
    {
        var orchestrator = _orchestrator ?? throw new InvalidOperationException("Test host not initialized");

        // INTEGRATION_ONLY applies here too (as on 3.0): without it this test started every
        // provider, including an excluded Db2 whose native client can't load on some hosts, which
        // crashed the whole test run.
        var only = ParseList(Environment.GetEnvironmentVariable("TESTBED_ONLY") ??
            Environment.GetEnvironmentVariable("INTEGRATION_ONLY"));
        var exclude = ParseList(Environment.GetEnvironmentVariable("TESTBED_EXCLUDE"));

        // Informix's native driver (libthcli15a.so) requires LD_LIBRARY_PATH to be set BEFORE the
        // process starts, and this test already runs inside vstest's testhost, which can't be
        // re-exec'd with a corrected environment. Informix is covered by `dotnet run --project
        // testbed` instead, which sets LD_LIBRARY_PATH itself before any P/Invoke.
        exclude.Add("Informix");

        // run-integration-tests.sh runs one database per process (HARN-014): a run of Informix
        // alone leaves this matrix nothing to run, which the testbed covers.
        Skip.If(orchestrator.GetTestConfigurations(only, exclude).Count == 0,
            "Nothing for the matrix in this run: Informix is run by the testbed (dotnet run --project testbed).");

        var results = await orchestrator.RunAllTestsAsync(only, exclude);
        Assert.NotEmpty(results);

        var failures = results.Where(r => !r.Success).ToList();
        if (failures.Count > 0)
        {
            foreach (var failure in failures)
            {
                _output.WriteLine(
                    $"Provider {failure.DatabaseProvider} ({failure.ContainerName}) failed: {failure.Error}");
            }

            Assert.Fail("One or more integration providers failed. See test output for details.");
        }
    }

    public async Task InitializeAsync()
    {
        await _host.StartAsync();
        // The opt-in databases follow the same switches as the rest of the suite: without them,
        // INTEGRATION_ONLY=InterBase (or SapHana) ran nothing and failed on an empty result (HARN-011).
        // Oracle, Db2, Sybase ASE, Spanner and the Fujitsu image follow their INCLUDE_* variables.
        _orchestrator = new ParallelTestOrchestrator(
            _host.Services,
            ShouldIncludeSnowflake(),
            includeSapHana: Infrastructure.IntegrationTestConfiguration.ShouldIncludeSapHana,
            includeInterBase: Infrastructure.IntegrationTestConfiguration.ShouldIncludeInterBase,
            includeContainers: OptInContainers.FromEnvironment());
    }

    public async Task DisposeAsync()
    {
        await _host.StopAsync();
        _host.Dispose();
    }

    internal static bool ShouldIncludeSnowflake()
    {
        return string.Equals(
            Environment.GetEnvironmentVariable("INCLUDE_SNOWFLAKE"),
            "true",
            StringComparison.OrdinalIgnoreCase);
    }

    private static ISet<string> ParseList(string? csv)
    {
        return string.IsNullOrWhiteSpace(csv)
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
