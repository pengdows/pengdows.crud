using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using pengdows.crud.@internal;
using pengdows.crud.metrics;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// Held leases are tracked in a fixed table of slots on the acquire path, with an overflow table once the slots are
/// full. Whichever table a lease lands in, LongLivedConnections counts each held lease once and drops it on release.
/// Closes pass a zero hold time so a released lease does not also bump the released long-lived counter, which these
/// tests are not about: they check the live count only.
/// </summary>
public sealed class LiveLeaseSlotTableTests
{
    private static MetricsCollector NewCollector() =>
        new(new MetricsOptions { LongConnectionThreshold = TimeSpan.FromTicks(1) });

    // Acquired one second ago on the Stopwatch clock: far past the one-tick threshold.
    private static long OldStamp() => Stopwatch.GetTimestamp() - Stopwatch.Frequency;

    [Fact]
    public void HeldLeasesBeyondTheSlotTable_AreAllCountedWhileHeld_AndDroppedOnRelease()
    {
        var collector = NewCollector();
        const int held = 200; // more than the fixed slot table holds, so the overflow table is exercised
        var leases = Enumerable.Range(0, held).Select(_ => new object()).ToArray();
        var slots = new int[held];
        for (var i = 0; i < held; i++)
        {
            slots[i] = collector.ConnectionOpened(leases[i], OldStamp());
        }

        Assert.Equal(held, collector.CreateSnapshot().LongLivedConnections);

        for (var i = 0; i < held; i++)
        {
            collector.ConnectionClosed(leases[i], slots[i], 0d);
        }

        Assert.Equal(0, collector.CreateSnapshot().LongLivedConnections);
    }

    [Fact]
    public void LeasesInTheOverflowTable_AreCountedOnlyForTheirOwner()
    {
        const int reader = 1;
        const int writer = 2;
        var table = new LiveLeaseTable();
        var stamp = OldStamp();
        for (var i = 0; i < LiveLeaseTable.SlotCount; i++)
        {
            Assert.NotEqual(LiveLeaseTable.OverflowSlot, table.Track(new object(), stamp, reader));
        }

        // The slots are full, so these three can only be in the overflow table.
        Assert.Equal(LiveLeaseTable.OverflowSlot, table.Track(new object(), stamp, reader));
        Assert.Equal(LiveLeaseTable.OverflowSlot, table.Track(new object(), stamp, writer));
        Assert.Equal(LiveLeaseTable.OverflowSlot, table.Track(new object(), stamp, writer));

        var now = Stopwatch.GetTimestamp();
        Assert.Equal(LiveLeaseTable.SlotCount + 1, table.CountLongLived(reader, 1d, now));
        Assert.Equal(2, table.CountLongLived(writer, 1d, now));
        Assert.Equal(LiveLeaseTable.SlotCount + 3, table.CountLongLived(null, 1d, now));
    }

    [Fact]
    public void LeaseWithoutAnAcquireStamp_IsNotTracked_AndClosesCleanly()
    {
        var collector = NewCollector();
        var lease = new object();

        var slot = collector.ConnectionOpened(lease, 0L);

        Assert.Equal(MetricsCollector.UntrackedLeaseSlot, slot);
        Assert.Equal(0, collector.CreateSnapshot().LongLivedConnections);
        collector.ConnectionClosed(lease, slot, 0d);
        Assert.Equal(0, collector.CreateSnapshot().LongLivedConnections);
    }

    [Fact]
    public async Task ConcurrentOpenAndClose_LeavesNoLeaseCountedAsLive()
    {
        var collector = NewCollector();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 10_000; i++)
            {
                var lease = new object();
                var slot = collector.ConnectionOpened(lease, OldStamp());
                collector.ConnectionClosed(lease, slot, 0d);
            }
        })));

        var snapshot = collector.CreateSnapshot();
        Assert.Equal(0, snapshot.LongLivedConnections);
        Assert.Equal(0, snapshot.ConnectionsCurrent);
        Assert.Equal(80_000, snapshot.ConnectionsClosed);
    }
}
