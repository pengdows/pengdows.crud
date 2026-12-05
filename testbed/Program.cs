// See https://aka.ms/new-console-template for more information
//
// Entry point for the testbed's container-provisioning battery (see TestProvider.cs's own class
// remarks for what "testbed" now covers post-consolidation with pengdows.crud.IntegrationTests):
// per database, this spins up a real Testcontainers instance, creates the shared test table,
// runs a scalar-UDF smoke check and the DbMode idle-unload probe, then disposes the container.
// It is NOT the place to add CRUD/transaction/isolation/error-mapping coverage for a new
// database — that belongs in pengdows.crud.IntegrationTests. run-integration-tests.sh runs both
// this program and that xUnit suite as the two halves of "run the integration tests."

#region

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using pengdows.crud;
using testbed;
using testbed.Db2;
using testbed.Informix;

#endregion

// Must run before ANY access to DB2Factory — including the reflection-based discovery in
// DbProviderFactoryFinder.FindAllFactories() below, which triggers the driver's native
// initialization merely by reading DB2Factory.Instance.
Db2NativeLibraryBootstrap.Register();

// Must run before ANY access to InformixClientFactory — including the reflection-based
// discovery in DbProviderFactoryFinder.FindAllFactories() below, which triggers the driver's
// native initialization merely by reading InformixClientFactory.Instance. See
// InformixNativeLibraryBootstrap.cs's class remarks for why this can't be done mid-process.
InformixNativeLibraryBootstrap.Register();

// Enable Npgsql legacy timestamp behaviour so that "timestamp without time zone" columns
// can be read as DateTime. Npgsql 6+ made this strict by default; the switch restores the pre-v6 behaviour.
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

foreach (var (assembly, type, factory) in DbProviderFactoryFinder.FindAllFactories())
{
    Console.WriteLine($"Found: {type} in {assembly}");
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton<IAuditValueResolver, StringAuditContextProvider>();

var host = builder.Build();

// Run StormGate integration tests first
await StormGateIntegrationTests.RunAsync();

Console.WriteLine($"Starting parallel database testing at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
Console.WriteLine();

// Use the new parallel orchestrator (Snowflake is opt-in via INCLUDE_SNOWFLAKE=true — cloud-only,
// no Docker image; SAP HANA is opt-in via INCLUDE_SAPHANA=true — real Docker image, but needs
// 16-32GB RAM; InterBase is opt-in via INCLUDE_INTERBASE=true — a personal, non-shareable,
// node-locked Developer Edition license plus a native libgds.so required on this host, see
// InterBaseTestContainer.cs; Access runs whenever the OS is Windows — no Docker image at all,
// Windows-only and COM-interop-dependent (ADOX), see AccessTestContainer.cs; Oracle, Db2,
// Sybase ASE, Spanner and the Fujitsu PostgreSQL image are opt-in via INCLUDE_ORACLE,
// INCLUDE_DB2, INCLUDE_SYBASE, INCLUDE_SPANNER and INCLUDE_FUJITSU, see OptInContainers.cs;
// every other database, Informix included, runs unconditionally)
var includeSnowflake = Environment.GetEnvironmentVariable("INCLUDE_SNOWFLAKE")?.ToLower() == "true";
var includeSapHana = Environment.GetEnvironmentVariable("INCLUDE_SAPHANA")?.ToLower() == "true";
var includeInterBase = Environment.GetEnvironmentVariable("INCLUDE_INTERBASE")?.ToLower() == "true";
var includeAccess = OperatingSystem.IsWindows();
var includeAurora = Environment.GetEnvironmentVariable("INCLUDE_AURORA")?.ToLower() == "true";
var orchestrator = new ParallelTestOrchestrator(host.Services, includeSnowflake, includeSapHana, includeInterBase, includeAccess, includeAurora,
    OptInContainers.FromEnvironment());

// Optional filtering: --only A,B or --exclude X,Y or env TESTBED_ONLY/TESTBED_EXCLUDE
static ISet<string> ParseList(string? csv)
{
    return string.IsNullOrWhiteSpace(csv)
        ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
}

string? GetArg(string name)
{
    // poor-man's arg parsing: --name value or --name=value
    foreach (var a in args)
    {
        if (a.StartsWith($"--{name}=", StringComparison.OrdinalIgnoreCase))
        {
            return a[(name.Length + 3)..];
        }
    }

    for (var i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], $"--{name}", StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }

    return null;
}

var only = ParseList(GetArg("only") ?? Environment.GetEnvironmentVariable("TESTBED_ONLY"));
var exclude = ParseList(GetArg("exclude") ?? Environment.GetEnvironmentVariable("TESTBED_EXCLUDE"));
var versions = ParseList(GetArg("versions") ?? Environment.GetEnvironmentVariable("TESTBED_VERSIONS"));

if (only.Count > 0)
{
    Console.WriteLine($"Filter: only => {string.Join(",", only)}");
}

if (exclude.Count > 0)
{
    Console.WriteLine($"Filter: exclude => {string.Join(",", exclude)}");
}

if (versions.Count > 0)
{
    Console.WriteLine($"Filter: versions => {string.Join(",", versions)}");
}

var results = await orchestrator.RunAllTestsAsync(only, exclude, versions);

// Optional: Export results for CI/CD
var timeoutCount  = results.Count(r => r.ContainerStartTimeout);
var failCount     = results.Count(r => !r.Success && !r.ContainerStartTimeout);
var totalCount    = results.Count;
var totalChecks   = results.Sum(r => r.ChecksPassed);
var totalSkipped  = results.Sum(r => r.ChecksSkipped);

var exitCode = ParallelTestOrchestrator.ExitCode(results);
if (exitCode == 0)
{
    Console.WriteLine($"🎉 All {totalCount} databases passed ({totalChecks} checks, {totalSkipped} skipped)!");
}
else
{
    Console.WriteLine(
        $"❌ {failCount}/{totalCount} databases failed and {timeoutCount} unavailable (container startup timed out) " +
        $"({totalChecks} checks passed, {totalSkipped} skipped)");
}

// Use _exit() instead of Environment.Exit() to avoid SIGSEGV in native library
// atexit/destructor cleanup (DuckDB, Firebird, Db2, Informix). All results are
// already written and outputs flushed before this call.
NativeTermination.Exit(exitCode);
