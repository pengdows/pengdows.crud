using System;
using pengdows.crud.@internal;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using pengdows.crud.metrics;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// A lease whose release fails after its permit is returned must still leave the live metrics. Otherwise the
/// lease stays counted as open, and as long-lived once it outlives the threshold, for the life of the collector.
/// </summary>
public class PoolGovernorLeaseReleaseFailureTests
{
    [Fact]
    public void ReleaseThatFailsAfterThePermitIsReturned_StillRecordsTheLeaseAsClosed()
    {
        var collector = new MetricsCollector(new MetricsOptions { LongConnectionThreshold = TimeSpan.FromTicks(1) });
        using var governor = new PoolGovernor(
            PoolLabel.Reader,
            "release-failure",
            1,
            TimeSpan.FromSeconds(5),
            leaseMetrics: collector);

        var slot = governor.Acquire();
        governor.TestOnlyBeforeInUseDecrement = () => throw new InvalidOperationException("simulated release failure");

        Assert.Throws<InvalidOperationException>(() => slot.Dispose());

        var snapshot = collector.CreateSnapshot();
        Assert.Equal(0, snapshot.ConnectionsCurrent);
        Assert.Equal(1, snapshot.ConnectionsClosed);
    }
}
