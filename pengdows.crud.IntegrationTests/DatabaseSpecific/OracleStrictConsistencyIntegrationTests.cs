using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using pengdows.crud.enums;
using pengdows.crud.exceptions;
using pengdows.crud.IntegrationTests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace pengdows.crud.IntegrationTests.DatabaseSpecific;

/// <summary>
/// Oracle's SERIALIZABLE is snapshot isolation and does not meet StrictConsistency's guarantee.
/// </summary>
[Collection("IntegrationTests")]
public sealed class OracleStrictConsistencyIntegrationTests : DatabaseTestBase
{
    public OracleStrictConsistencyIntegrationTests(ITestOutputHelper output, IntegrationTestFixture fixture)
        : base(output, fixture)
    {
    }

    protected override IEnumerable<SupportedDatabase> GetSupportedProviders() =>
        IntegrationTestConfiguration.EnabledProviders.Where(provider => provider == SupportedDatabase.Oracle);

    [SkippableFact]
    public async Task BeginTransaction_StrictConsistency_IsRefused()
    {
        await RunTestAgainstAllProvidersAsync(async (_, context) =>
        {
            await Assert.ThrowsAsync<TransactionModeNotSupportedException>(async () =>
            {
                await context.BeginTransactionAsync(IsolationProfile.StrictConsistency);
            });
        });
    }
}
