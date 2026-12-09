using System.Linq;
using pengdows.crud.configuration;
using Xunit;

namespace pengdows.crud.Tests.Removals3_0;

/// <summary>
/// 3.0 removes three types that were shipped only for 2.x compatibility and are not supported application API:
/// the unused tenant marker, the ephemeral secure string (and its interface), and the provider loader, which
/// becomes internal behind <c>AddDbProviderLoading</c>. These pins fail while the types still ship publicly and
/// pass once they are removed or made internal.
/// </summary>
public class PlumbingRemovedIn3_0Tests
{
    [Theory]
    [InlineData("pengdows.crud.tenant.ITenantConfiguration")]
    [InlineData("pengdows.crud.EphemeralSecureString")]
    public void RemovedCoreType_IsNotShipped(string fullName)
    {
        var assembly = typeof(DatabaseContext).Assembly;

        Assert.Null(assembly.GetType(fullName));
    }

    [Fact]
    public void RemovedAbstractionsInterface_IsNotShipped()
    {
        var assembly = typeof(IExecutionContext).Assembly;

        Assert.Null(assembly.GetType("pengdows.crud.IEphemeralSecureString"));
    }

    [Fact]
    public void DbProviderLoader_IsNotPublic()
    {
        var type = typeof(DatabaseContext).Assembly.GetType("pengdows.crud.configuration.DbProviderLoader");

        Assert.False(type is { IsPublic: true }, "DbProviderLoader must be internal in 3.0");
    }
}
