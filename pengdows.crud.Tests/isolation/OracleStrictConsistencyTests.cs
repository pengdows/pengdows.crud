#region

using System.Threading.Tasks;
using pengdows.crud.enums;
using pengdows.crud.exceptions;
using pengdows.crud.fakeDb;
using pengdows.crud.isolation;
using Xunit;

#endregion

namespace pengdows.crud.Tests.isolation;

/// <summary>
/// Oracle's SERIALIZABLE is snapshot isolation and permits write skew, so it does not meet the
/// StrictConsistency guarantee. StrictConsistency must be reported as degraded on Oracle and must
/// fail explicitly when a transaction asks for it, rather than silently running as snapshot isolation.
/// </summary>
public class OracleStrictConsistencyTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Resolve_StrictConsistency_OnOracle_IsDegraded(bool rcsi, bool snapshot)
    {
        var resolver = new IsolationResolver(
            IsolationTestDialectFactory.Create(SupportedDatabase.Oracle), rcsi, snapshot);

        var resolution = resolver.ResolveWithDetail(IsolationProfile.StrictConsistency);

        Assert.True(resolution.Degraded);
    }

    [Fact]
    public async Task BeginTransaction_StrictConsistency_OnOracle_ThrowsInsteadOfRunningSnapshot()
    {
        await using var context = new DatabaseContext("Data Source=test;EmulatedProduct=Oracle",
            new fakeDbFactory(SupportedDatabase.Oracle.ToString()));

        Assert.Throws<TransactionModeNotSupportedException>(
            () => context.BeginTransaction(IsolationProfile.StrictConsistency));
    }
}
