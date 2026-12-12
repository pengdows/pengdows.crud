using System;
using System.Diagnostics;
using System.Threading.Tasks;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using pengdows.crud.fakeDb;
using pengdows.crud.@internal;
using pengdows.crud.metrics;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// LongLivedConnections must classify a lease by how long it has been held, including while it is still held.
/// </summary>
public class LiveLeaseLongLivedMetricsTests
{
    private static DatabaseContextConfiguration OneTickThreshold(string connectionString, DbMode mode) => new()
    {
        ConnectionString = connectionString,
        DbMode = mode,
        EnableMetrics = true,
        MetricsOptions = new MetricsOptions { LongConnectionThreshold = TimeSpan.FromTicks(1) },
    };

    [Fact]
    public async Task LongLived_CountsALeaseStillHeldAboveThreshold()
    {
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql);
        await using var ctx = new DatabaseContext(OneTickThreshold("Host=localhost;Database=test", DbMode.Standard), factory);
        var before = ctx.Metrics.LongLivedConnections;

        var conn = ctx.GetConnection(ExecutionType.Write);
        await conn.OpenAsync();

        Assert.True(ctx.Metrics.LongLivedConnections > before);
        ctx.CloseAndDisposeConnection(conn);
    }

    [Fact]
    public async Task LongLived_PersistentMemoryConnection_CountedWhileStillLive()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        await using var ctx = new DatabaseContext(OneTickThreshold("Data Source=:memory:", DbMode.Best), factory);

        await using (var sc = ctx.CreateSqlContainer("SELECT 1"))
        {
            await sc.ExecuteNonQueryAsync();
        }

        // The context still holds its persistent connection; it has outlived the threshold.
        Assert.True(ctx.Metrics.LongLivedConnections >= 1);
    }

    [Fact]
    public async Task LongLived_ReleasedLease_IsCountedOnceNotTwice()
    {
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql);
        await using var ctx = new DatabaseContext(OneTickThreshold("Host=localhost;Database=test", DbMode.Standard), factory);

        var conn = ctx.GetConnection(ExecutionType.Write);
        await conn.OpenAsync();
        var whileHeld = ctx.Metrics.LongLivedConnections;

        ctx.CloseAndDisposeConnection(conn);
        var afterRelease = ctx.Metrics.LongLivedConnections;

        // Moving the lease from live to released must not add a second count for it.
        Assert.Equal(whileHeld, afterRelease);
    }

    [Fact]
    public void SnapshotBetweenLiveRemovalAndReleasedCount_DoesNotCountTheLeaseTwice()
    {
        var collector = new MetricsCollector(new MetricsOptions { LongConnectionThreshold = TimeSpan.FromTicks(1) });
        var lease = new object();
        var slot = collector.ConnectionOpened(lease, Stopwatch.GetTimestamp() - Stopwatch.Frequency);

        long? seenInWindow = null;
        collector.TestOnlyBetweenLiveRemovalAndReleasedCount =
            () => seenInWindow = collector.CreateSnapshot().LongLivedConnections;

        collector.ConnectionClosed(lease, slot, 1000d);

        // Inside the window the lease is at most one of live or released (briefly neither). Counting it as both gives 2.
        Assert.True(seenInWindow <= 1, $"snapshot inside the release window counted one lease as {seenInWindow}");
        Assert.Equal(1, collector.CreateSnapshot().LongLivedConnections);
    }

    [Fact]
    public void LeaseOpenedJustNow_IsNotLongLived_EvenWhenItsAcquireStampComesFromAnotherClockOrigin()
    {
        var collector = new MetricsCollector(new MetricsOptions { LongConnectionThreshold = TimeSpan.FromMinutes(1) });

        // A governor with an injected clock stamps acquires on that clock's origin, which need not match Stopwatch's.
        // A stamp of 1 is such an origin: measured against Stopwatch it reads as the machine's uptime, far past a minute.
        // The lease has only just opened, so it must not be classified as long-lived.
        collector.ConnectionOpened(new object(), 1L);

        Assert.Equal(0, collector.CreateSnapshot().LongLivedConnections);
    }
}
