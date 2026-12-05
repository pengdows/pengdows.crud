using pengdows.crud.enums;
using pengdows.crud.infrastructure;

namespace pengdows.crud.IntegrationTests.Infrastructure;

public class IntegrationTestConfigurationTests
{
    [Fact]
    public void GetEnabledProviders_IncludesSnowflake_WhenRequested()
    {
        var providers = IntegrationTestConfiguration.GetEnabledProviders(includeSnowflake: true);

        Assert.Contains(SupportedDatabase.Snowflake, providers);
    }

    [Fact]
    public void GetEnabledProviders_ExcludesSnowflake_WhenNotRequested()
    {
        var providers = IntegrationTestConfiguration.GetEnabledProviders(includeSnowflake: false);

        Assert.DoesNotContain(SupportedDatabase.Snowflake, providers);
    }

    // SAP HANA (16-32 GB RAM) and InterBase (node-locked license, externally managed container) are
    // opt-in like Snowflake, via INCLUDE_SAPHANA / INCLUDE_INTERBASE, matching the testbed.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void GetEnabledProviders_IncludesSapHanaAndInterBase_OnlyWhenRequested(bool includeSapHana, bool includeInterBase)
    {
        var providers = IntegrationTestConfiguration.GetEnabledProviders(
            includeSnowflake: false, includeSapHana: includeSapHana, includeInterBase: includeInterBase);

        Assert.Equal(includeSapHana, providers.Contains(SupportedDatabase.SapHana));
        Assert.Equal(includeInterBase, providers.Contains(SupportedDatabase.InterBase));
    }

    // Access (Windows-only, no Docker image) is added only when the caller asks (ShouldIncludeAccess supplies OperatingSystem.IsWindows()).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetEnabledProviders_IncludesAccess_OnlyWhenRequested(bool includeAccess)
    {
        var providers = IntegrationTestConfiguration.GetEnabledProviders(
            includeSnowflake: false, includeAccess: includeAccess);

        Assert.Equal(includeAccess, providers.Contains(SupportedDatabase.Access));
    }

    // Aurora is a managed AWS service with no Docker image: both engines are added together, only when the caller asks
    // (INCLUDE_AURORA, with the AURORA_* connection variables).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetEnabledProviders_IncludesBothAuroraEngines_OnlyWhenRequested(bool includeAurora)
    {
        var providers = IntegrationTestConfiguration.GetEnabledProviders(
            includeSnowflake: false, includeAurora: includeAurora);

        Assert.Equal(includeAurora, providers.Contains(SupportedDatabase.AuroraPostgreSql));
        Assert.Equal(includeAurora, providers.Contains(SupportedDatabase.AuroraMySql));
    }

    // Oracle, Db2, Sybase ASE and Spanner have Docker images that CI cannot depend on (licensing,
    // a deprecated registry, a beta image, or start-up that times out on a shared runner), so each
    // runs only when its own INCLUDE_* variable asks for it.
    [Theory]
    [InlineData(SupportedDatabase.Oracle)]
    [InlineData(SupportedDatabase.Db2)]
    [InlineData(SupportedDatabase.SybaseASE)]
    [InlineData(SupportedDatabase.Spanner)]
    public void GetEnabledProviders_IncludesOptInContainer_OnlyWhenRequested(SupportedDatabase database)
    {
        var without = IntegrationTestConfiguration.GetEnabledProviders(includeSnowflake: false);
        var with = IntegrationTestConfiguration.GetEnabledProviders(
            includeSnowflake: false, optInContainers: new[] { database });

        Assert.DoesNotContain(database, IntegrationTestConfiguration.BaseProviders);
        Assert.DoesNotContain(database, without);
        Assert.Contains(database, with);
    }

    [Theory]
    [InlineData(SupportedDatabase.Oracle, "INCLUDE_ORACLE")]
    [InlineData(SupportedDatabase.Db2, "INCLUDE_DB2")]
    [InlineData(SupportedDatabase.SybaseASE, "INCLUDE_SYBASE")]
    [InlineData(SupportedDatabase.Spanner, "INCLUDE_SPANNER")]
    public void OptInContainers_FollowTheirIncludeVariable(SupportedDatabase database, string variable)
    {
        var original = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, null);
            Assert.DoesNotContain(database, IntegrationTestConfiguration.IncludedOptInContainers);

            Environment.SetEnvironmentVariable(variable, "true");
            Assert.Contains(database, IntegrationTestConfiguration.IncludedOptInContainers);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, original);
        }
    }

    // A test that starts its own engine (an embedded database, a Docker container) asks this before it
    // does, so INTEGRATION_ONLY keeps every other database from being touched.
    [Fact]
    public void IsEnabled_FollowsIntegrationOnly()
    {
        var original = Environment.GetEnvironmentVariable("INTEGRATION_ONLY");
        try
        {
            Environment.SetEnvironmentVariable("INTEGRATION_ONLY", "Sqlite");
            Assert.True(IntegrationTestConfiguration.IsEnabled(SupportedDatabase.Sqlite));
            Assert.False(IntegrationTestConfiguration.IsEnabled(SupportedDatabase.DuckDB));
            Assert.False(IntegrationTestConfiguration.IsEnabled(SupportedDatabase.Firebird));

            Environment.SetEnvironmentVariable("INTEGRATION_ONLY", null);
            Assert.True(IntegrationTestConfiguration.IsEnabled(SupportedDatabase.DuckDB));
            Assert.True(IntegrationTestConfiguration.IsEnabled(SupportedDatabase.Firebird));
        }
        finally
        {
            Environment.SetEnvironmentVariable("INTEGRATION_ONLY", original);
        }
    }

    // Access is on exactly when the OS is Windows (ACE OLE DB + ADOX); no env var involved.
    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("true")]
    public void ShouldIncludeAccess_FollowsTheOperatingSystem_IgnoringIncludeAccess(string? envValue)
    {
        var original = Environment.GetEnvironmentVariable("INCLUDE_ACCESS");
        try
        {
            Environment.SetEnvironmentVariable("INCLUDE_ACCESS", envValue);

            Assert.Equal(OperatingSystem.IsWindows(), IntegrationTestConfiguration.ShouldIncludeAccess);
        }
        finally
        {
            Environment.SetEnvironmentVariable("INCLUDE_ACCESS", original);
        }
    }

    [Fact]
    public void GetEnabledProviders_IncludesFlatFile_ByDefault()
    {
        var providers = IntegrationTestConfiguration.GetEnabledProviders(includeSnowflake: false);

        Assert.Contains(SupportedDatabase.FlatFile, providers);
    }

    [Fact]
    public void FilterIntegrationOnly_MatchesFlatFile()
    {
        var providers = new[] { SupportedDatabase.Sqlite, SupportedDatabase.FlatFile };

        var filtered = IntegrationTestConfiguration.FilterIntegrationOnly(providers, "FlatFile");

        Assert.Single(filtered);
        Assert.Contains(SupportedDatabase.FlatFile, filtered);
    }

    [Fact]
    public void FilterIntegrationOnly_ReturnsMatchingProviders()
    {
        var providers = new[] { SupportedDatabase.Sqlite, SupportedDatabase.Snowflake };

        var filtered = IntegrationTestConfiguration.FilterIntegrationOnly(providers, "Snowflake");

        Assert.Single(filtered);
        Assert.Contains(SupportedDatabase.Snowflake, filtered);
    }

    [Fact]
    public void FilterIntegrationOnly_ThrowsWhenNoMatches()
    {
        var providers = new[] { SupportedDatabase.Sqlite };

        var ex = Assert.Throws<InvalidOperationException>(() =>
            IntegrationTestConfiguration.FilterIntegrationOnly(providers, "Snowflake"));

        Assert.Contains("INTEGRATION_ONLY did not match", ex.Message);
    }

    // REV-061: BaseProviders listed FlatFile and Spanner twice. The fixture starts one container per
    // entry and keys them by database, so the second Spanner container replaced the first, which was
    // never disposed.
    [Fact]
    public void BaseProviders_ListEachDatabaseOnce()
    {
        var providers = IntegrationTestConfiguration.BaseProviders;

        Assert.Equal(providers.Count, providers.Distinct().Count());
    }

    [Fact]
    public void EnabledProviders_WithEveryOptIn_ListEachDatabaseOnce()
    {
        var providers = IntegrationTestConfiguration.GetEnabledProviders(true, true, true, true, true,
            IntegrationTestConfiguration.OptInContainers.Keys);

        Assert.Equal(providers.Count, providers.Distinct().Count());
        Assert.Contains(SupportedDatabase.Spanner, providers);
        Assert.Contains(SupportedDatabase.FlatFile, providers);
    }

    // run-integration-tests.sh runs the suite two databases at a time (one test process per batch,
    // so at most two databases' containers are up at once, as the testbed's dispatcher does); its
    // list of always-on databases must be BaseProviders, in order.
    [Fact]
    public void RunScriptBatches_AreTheAlwaysOnProviders()
    {
        var script = File.ReadAllText(Path.Combine(RepoRoot(), "run-integration-tests.sh"));
        var match = System.Text.RegularExpressions.Regex.Match(script, @"always_on_databases=\(([^)]*)\)");
        Assert.True(match.Success, "run-integration-tests.sh declares no always_on_databases=(...) list");

        var listed = match.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(IntegrationTestConfiguration.BaseProviders.Select(p => p.ToString()), listed);

        // Every database it can schedule has a weight (expected seconds), longest first.
        var optIns = IntegrationTestConfiguration.OptInContainers.Keys.Select(p => p.ToString());
        foreach (var database in listed.Concat(new[] { "Snowflake", "SapHana", "InterBase", "Access", "AuroraPostgreSql", "AuroraMySql" }).Concat(optIns))
        {
            Assert.Matches(@"\[" + database + @"\]=\d+", script);
        }
    }

    // Each opt-in container is queued by the run script only under the same INCLUDE_* variable the
    // fixture reads, so a full run and the fixture agree on what runs.
    [Fact]
    public void RunScript_QueuesEachOptInContainer_UnderItsIncludeVariable()
    {
        var script = File.ReadAllText(Path.Combine(RepoRoot(), "run-integration-tests.sh"));

        foreach (var (database, variable) in IntegrationTestConfiguration.OptInContainers)
        {
            Assert.Contains($"[[ \"${{{variable}:-}}\" == \"true\" ]] && requested+=({database})", script);
        }
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "pengdows.crud.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("pengdows.crud.sln not found above the test directory.");
    }
}
