using Microsoft.Extensions.DependencyInjection;
using testbed;
using Xunit;

namespace pengdows.crud.IntegrationTests.Infrastructure;

/// <summary>
/// Oracle, Db2, Sybase ASE, Spanner and the Fujitsu Enterprise Postgres image are opt-in in the
/// testbed matrix, each under its own INCLUDE_* variable (see <see cref="OptInContainers"/>): their
/// images carry licensing terms or start-up behavior that CI cannot depend on.
/// </summary>
public sealed class ParallelTestOrchestratorOptInContainerTests
{
    private static IReadOnlyList<TestConfiguration> Configurations(IReadOnlySet<string>? include) =>
        new ParallelTestOrchestrator(new ServiceCollection().BuildServiceProvider(), includeContainers: include)
            .GetTestConfigurations();

    [Theory]
    [InlineData(OptInContainers.Oracle)]
    [InlineData(OptInContainers.Db2)]
    [InlineData(OptInContainers.Sybase)]
    [InlineData(OptInContainers.Spanner)]
    public void OptInProvider_IsConfigured_OnlyWhenIncluded(string provider)
    {
        Assert.DoesNotContain(Configurations(null), c => c.DatabaseProvider == provider);
        Assert.Contains(Configurations(new HashSet<string> { provider }), c => c.DatabaseProvider == provider);
    }

    [Fact]
    public void FujitsuImage_IsConfigured_OnlyWhenIncluded()
    {
        static bool IsFujitsu(TestConfiguration c) =>
            c.Image?.Contains("fujitsu", StringComparison.OrdinalIgnoreCase) == true;

        var without = Configurations(null);
        Assert.DoesNotContain(without, IsFujitsu);
        Assert.Contains(without, c => c.DatabaseProvider == "PostgreSQL");

        Assert.Contains(Configurations(new HashSet<string> { OptInContainers.Fujitsu }), IsFujitsu);
    }

    [Theory]
    [InlineData(OptInContainers.Oracle, "INCLUDE_ORACLE")]
    [InlineData(OptInContainers.Db2, "INCLUDE_DB2")]
    [InlineData(OptInContainers.Sybase, "INCLUDE_SYBASE")]
    [InlineData(OptInContainers.Spanner, "INCLUDE_SPANNER")]
    [InlineData(OptInContainers.Fujitsu, "INCLUDE_FUJITSU")]
    public void FromEnvironment_FollowsTheIncludeVariable(string name, string variable)
    {
        var original = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, null);
            Assert.DoesNotContain(name, OptInContainers.FromEnvironment());

            Environment.SetEnvironmentVariable(variable, "TRUE");
            Assert.Contains(name, OptInContainers.FromEnvironment());
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, original);
        }
    }
}
