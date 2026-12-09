using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using testbed;

namespace pengdows.crud.IntegrationTests.Infrastructure;

internal static class IntegrationTestConfiguration
{
    public static IReadOnlyList<SupportedDatabase> BaseProviders { get; } = new[]
    {
        SupportedDatabase.Sqlite,
        SupportedDatabase.PostgreSql,
        SupportedDatabase.SqlServer,
        SupportedDatabase.MySql,
        SupportedDatabase.MariaDb,
        SupportedDatabase.Firebird,
        SupportedDatabase.CockroachDb,
        SupportedDatabase.DuckDB,
        SupportedDatabase.YugabyteDb,
        SupportedDatabase.TiDb,
        // In-process; the provider comes from the pengdows.flatfile NuGet package (see
        // testbed.csproj).
        SupportedDatabase.FlatFile,
        // Informix's native client needs LD_LIBRARY_PATH, INFORMIXDIR and INFORMIXSQLHOSTS exported
        // before the test host starts; see
        // NativeClientEnvironment and run-integration-tests.sh.
        SupportedDatabase.Informix,
        SupportedDatabase.SingleStore
    };

    // Containers that have a Docker image but that CI cannot depend on, each run only under its own
    // INCLUDE_* variable (the testbed reads the same ones; see testbed/OptInContainers.cs for why).
    // run-integration-tests.sh queues each under the same variable
    // (IntegrationTestConfigurationTests.RunScript_QueuesEachOptInContainer_UnderItsIncludeVariable).
    internal static readonly IReadOnlyDictionary<SupportedDatabase, string> OptInContainers =
        new Dictionary<SupportedDatabase, string>
        {
            [SupportedDatabase.Oracle] = global::testbed.OptInContainers.Variables[global::testbed.OptInContainers.Oracle],
            [SupportedDatabase.Db2] = global::testbed.OptInContainers.Variables[global::testbed.OptInContainers.Db2],
            [SupportedDatabase.SybaseASE] = global::testbed.OptInContainers.Variables[global::testbed.OptInContainers.Sybase],
            [SupportedDatabase.Spanner] = global::testbed.OptInContainers.Variables[global::testbed.OptInContainers.Spanner]
        };

    public static IReadOnlySet<SupportedDatabase> IncludedOptInContainers =>
        OptInContainers
            .Where(c => string.Equals(Environment.GetEnvironmentVariable(c.Value), "true", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Key)
            .ToHashSet();

    public static IReadOnlyList<SupportedDatabase> EnabledProviders =>
        FilterIntegrationOnly(
            GetEnabledProviders(ShouldIncludeSnowflake, ShouldIncludeSapHana, ShouldIncludeInterBase,
                ShouldIncludeAccess, ShouldIncludeAurora, IncludedOptInContainers),
            Environment.GetEnvironmentVariable("INTEGRATION_ONLY"));

    /// <summary>
    /// True when <paramref name="database"/> is in this run's enabled providers (INTEGRATION_ONLY and the
    /// opt-ins applied). A test that starts its own engine - an embedded database or a Docker container -
    /// skips on this so a filtered run touches nothing else.
    /// </summary>
    public static bool IsEnabled(SupportedDatabase database) => EnabledProviders.Contains(database);

    public static bool ShouldIncludeSnowflake =>
        string.Equals(Environment.GetEnvironmentVariable("INCLUDE_SNOWFLAKE"), "true",
            StringComparison.OrdinalIgnoreCase);

    // Opt-in like Snowflake and the testbed: SAP HANA needs 16-32 GB RAM; InterBase needs its
    // node-locked, externally managed container (see testbed/InterBase/InterBaseTestContainer.cs).
    public static bool ShouldIncludeSapHana =>
        string.Equals(Environment.GetEnvironmentVariable("INCLUDE_SAPHANA"), "true",
            StringComparison.OrdinalIgnoreCase);

    public static bool ShouldIncludeInterBase =>
        string.Equals(Environment.GetEnvironmentVariable("INCLUDE_INTERBASE"), "true",
            StringComparison.OrdinalIgnoreCase);

    // Aurora is a managed AWS service with no Docker image: INCLUDE_AURORA plus the engine-specific
    // AURORA_POSTGRES_* / AURORA_MYSQL_* connection variables (see testbed/Aurora/AuroraTestConfiguration.cs).
    public static bool ShouldIncludeAurora =>
        string.Equals(Environment.GetEnvironmentVariable("INCLUDE_AURORA"), "true",
            StringComparison.OrdinalIgnoreCase);

    // Access has no Docker image and is Windows-only (ACE OLE DB + ADOX COM interop), so it is
    // on exactly when the OS is Windows - no environment variable.
    public static bool ShouldIncludeAccess => OperatingSystem.IsWindows();

    internal static IReadOnlyList<SupportedDatabase> GetEnabledProviders(bool includeSnowflake,
        bool includeSapHana = false, bool includeInterBase = false, bool includeAccess = false,
        bool includeAurora = false, IEnumerable<SupportedDatabase>? optInContainers = null)
    {
        var providers = BaseProviders.ToList();

        // In OptInContainers order, so a run with every opt-in lists them the same way each time.
        var requested = optInContainers?.ToHashSet() ?? new HashSet<SupportedDatabase>();
        providers.AddRange(OptInContainers.Keys.Where(requested.Contains));

        if (includeAccess)
        {
            providers.Add(SupportedDatabase.Access);
        }

        if (includeSnowflake)
        {
            providers.Add(SupportedDatabase.Snowflake);
        }

        if (includeSapHana)
        {
            providers.Add(SupportedDatabase.SapHana);
        }

        if (includeInterBase)
        {
            providers.Add(SupportedDatabase.InterBase);
        }

        if (includeAurora)
        {
            providers.Add(SupportedDatabase.AuroraPostgreSql);
            providers.Add(SupportedDatabase.AuroraMySql);
        }

        return providers;
    }

    private static bool IsAurora(SupportedDatabase database) =>
        database is SupportedDatabase.AuroraPostgreSql or SupportedDatabase.AuroraMySql;

    internal static IReadOnlyList<SupportedDatabase> FilterIntegrationOnly(
        IReadOnlyList<SupportedDatabase> providers,
        string? only)
    {
        var matched = SelectIntegrationOnly(providers, only);
        if (matched.Count == 0 && !string.IsNullOrWhiteSpace(only))
        {
            var optIn = ParseOnly(only).FirstOrDefault(OptInContainers.ContainsKey);
            if (OptInContainers.TryGetValue(optIn, out var variable))
            {
                throw new InvalidOperationException(
                    $"INTEGRATION_ONLY names {optIn} ('{only}'), which is opt-in: set {variable}=true.");
            }

            // An Aurora database is a real SupportedDatabase value; it is absent from the run because it is opt-in.
            if (ParseOnly(only).Any(IsAurora))
            {
                throw new InvalidOperationException(
                    $"INTEGRATION_ONLY names an Aurora database ('{only}'), which this run does not enable: set INCLUDE_AURORA=true " +
                    "(and sign in with aws login).");
            }

            throw new InvalidOperationException(
                $"INTEGRATION_ONLY did not match any database this run enables: '{only}'.");
        }

        return matched;
    }

    // The providers a suite runs for: the ones INTEGRATION_ONLY names, or all of them when it is unset. A suite that does not
    // include the named database gets nothing and is not an error.
    internal static IReadOnlyList<SupportedDatabase> SelectIntegrationOnly(
        IReadOnlyList<SupportedDatabase> providers,
        string? only)
    {
        if (string.IsNullOrWhiteSpace(only))
        {
            return providers;
        }

        var named = ParseOnly(only);
        if (named.Count == 0)
        {
            throw new InvalidOperationException(
                $"INTEGRATION_ONLY did not match any SupportedDatabase values: '{only}'.");
        }

        return providers.Where(named.Contains).ToArray();
    }

    private static List<SupportedDatabase> ParseOnly(string only) =>
        only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => Enum.TryParse<SupportedDatabase>(token, true, out var parsed)
                ? parsed
                : (SupportedDatabase?)null)
            .Where(parsed => parsed.HasValue)
            .Select(parsed => parsed!.Value)
            .ToList();
}

public class IntegrationTestFixture : IAsyncLifetime
{
    private readonly IHost _host;
    private readonly Dictionary<SupportedDatabase, ITestContainer> _containers = new();
    private readonly Dictionary<SupportedDatabase, IExecutionContext> _contexts = new();
    private readonly Dictionary<SupportedDatabase, string> _startupFailures = new();
    private readonly object _contextLock = new();

    public IntegrationTestFixture()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton<IAuditValueResolver, StringAuditContextProvider>();
        _host = builder.Build();
    }

    public IServiceProvider Services => _host.Services;

    private IReadOnlyDictionary<SupportedDatabase, ITestContainer> Containers => _containers;

    public async Task InitializeAsync()
    {
        await _host.StartAsync();

        var orchestrator = new ParallelTestOrchestrator(
            _host.Services,
            IntegrationTestConfiguration.ShouldIncludeSnowflake,
            includeSapHana: IntegrationTestConfiguration.ShouldIncludeSapHana,
            includeInterBase: IntegrationTestConfiguration.ShouldIncludeInterBase,
            includeAccess: IntegrationTestConfiguration.ShouldIncludeAccess,
            includeAurora: IntegrationTestConfiguration.ShouldIncludeAurora);

        foreach (var provider in IntegrationTestConfiguration.EnabledProviders)
        {
            // An enabled provider whose native client cannot load in this process still fails every
            // test that needs it (no skip); the message names the directory to export.
            var environmentError = NativeClientEnvironment.GetMissingEnvironmentError(provider,
                AppContext.BaseDirectory, Environment.GetEnvironmentVariable);
            if (environmentError is not null)
            {
                _startupFailures[provider] = environmentError;
                Console.WriteLine($"Warning: {provider} not started: {environmentError}");
                IntegrationProgress.Shared.ContainerFailed(provider, environmentError);
                continue;
            }

            IntegrationProgress.Shared.ContainerStarting(provider);
            try
            {
                var container = await orchestrator.CreateContainerAsync(provider);

                if (container is not null)
                {
                    _containers[provider] = container;
                }

                IntegrationProgress.Shared.ContainerReady(provider);
            }
            catch (Exception ex)
            {
                _startupFailures[provider] = ex.ToString();
                Console.WriteLine($"Warning: Failed to initialize {provider} container: {ex.Message}");
                IntegrationProgress.Shared.ContainerFailed(provider, ex.Message);
            }
        }

        if (_containers.Count == 0)
        {
            Console.WriteLine(
                "Warning: No database providers could be initialized. All integration tests will be skipped.");
        }
    }

    public async Task DisposeAsync()
    {
        IntegrationProgress.Shared.TryWriteSummary();

        foreach (var context in _contexts.Values)
        {
            context.Dispose();
        }

        _contexts.Clear();

        foreach (var container in _containers.Values)
        {
            await container.DisposeAsync();
        }

        await _host.StopAsync();
        _host.Dispose();
    }

    public Task<IExecutionContext> CreateDatabaseContextAsync(SupportedDatabase provider)
    {
        if (!_containers.TryGetValue(provider, out var container))
        {
            if (_startupFailures.TryGetValue(provider, out var reason))
            {
                throw new InvalidOperationException(
                    $"Provider {provider} container failed to start during fixture initialization: {reason}");
            }

            throw new InvalidOperationException($"Provider {provider} is not available for testing.");
        }

        lock (_contextLock)
        {
            if (_contexts.TryGetValue(provider, out var existing))
            {
                return Task.FromResult(existing);
            }
        }

        return CreateAndCacheContextAsync(provider, container);
    }

    public Task<IExecutionContext> CreateAdditionalContextAsync(SupportedDatabase provider)
    {
        if (!_containers.TryGetValue(provider, out var container))
        {
            throw new InvalidOperationException($"Provider {provider} is not available for testing.");
        }

        return container.GetDatabaseContextAsync(_host.Services);
    }

    /// <summary>
    /// The real, usable connection string for the running container backing <paramref name="provider"/>
    /// -- unlike <c>IExecutionContext.ConnectionString</c> (deliberately redacted for safe
    /// logging/display), for test authors who need to build a second, differently-configured
    /// DatabaseContext (e.g. a custom pool size) against the same running container. Only
    /// implemented for containers that expose a real connection string.
    /// </summary>
    public string GetRawConnectionString(SupportedDatabase provider)
    {
        if (!_containers.TryGetValue(provider, out var container))
        {
            throw new InvalidOperationException($"Provider {provider} is not available for testing.");
        }

        return container switch
        {
            testbed.PostgreSQL.PostgreSqlTestContainer pg => pg.ConnectionString,
            testbed.Cockroach.CockroachDbTestContainer crdb => crdb.ConnectionString,
            testbed.Yugabyte.YugabyteTestContainer yb => yb.ConnectionString,
            testbed.Db2.Db2TestContainer db2 => db2.ConnectionString,
            testbed.Informix.InformixTestContainer ifx => ifx.ConnectionString,
            testbed.SingleStore.SingleStoreTestContainer s2 => s2.ConnectionString,
            testbed.MySQL.MySqlTestContainer mysql => mysql.ConnectionString,
            testbed.TiDB.TiDBTestContainer tidb => tidb.ConnectionString,
            testbed.Aurora.AuroraPostgreSqlTestContainer auroraPg => auroraPg.ConnectionString,
            testbed.Aurora.AuroraMySqlTestContainer auroraMy => auroraMy.ConnectionString,
            _ => throw new NotSupportedException(
                $"GetRawConnectionString is not implemented for provider {provider} ({container.GetType().Name}).")
        };
    }

    private async Task<IExecutionContext> CreateAndCacheContextAsync(SupportedDatabase provider,
        ITestContainer container)
    {
        var context = await container.GetDatabaseContextAsync(_host.Services);
        lock (_contextLock)
        {
            if (_contexts.TryGetValue(provider, out var existing))
            {
                context.Dispose();
                return existing;
            }

            _contexts[provider] = context;
        }

        return context;
    }
}
