// =============================================================================
// FILE: LiveLeaseTable.cs
// PURPOSE: Records the leases still held, so LongLivedConnections can count the ones that have outlived the threshold.
//
// AI SUMMARY:
// - A fixed array of Stopwatch stamps, one slot per held lease. Track claims a free slot with a compare-exchange and
//   Untrack frees it with a volatile write, so the acquire and release paths take no lock and allocate nothing.
// - Every slot taken: the lease goes to a small overflow dictionary. No lease is dropped from the count.
// - Each lease carries an owner id. A root collector (no parent) counts every held lease; a child collector counts
//   only its own. The root and its children share one table, so a lease is tracked once.
// - CountLongLived reads the array without a lock. Like the other snapshot reads, it is best-effort: a lease that
//   opens or closes during the scan may be seen once or not at all, and is never counted twice.
// =============================================================================

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace pengdows.crud.@internal;

internal sealed class LiveLeaseTable
{
    /// <summary>Slots in the fixed table. A power of two. Leases beyond it use the overflow dictionary.</summary>
    internal const int SlotCount = 64;

    /// <summary>Returned by Track when the lease went to the overflow dictionary.</summary>
    internal const int OverflowSlot = -1;

    // Stopwatch timestamps are never these values, so they can mark a free slot and a slot being claimed.
    private const long Free = long.MinValue;
    private const long Claiming = long.MinValue + 1;

    private readonly long[] _stamps = new long[SlotCount];
    private readonly int[] _owners = new int[SlotCount];
    private readonly ConcurrentDictionary<object, OverflowEntry> _overflow = new(ReferenceEqualityComparer.Instance);
    private int _overflowCount;

    internal LiveLeaseTable()
    {
        Array.Fill(_stamps, Free);
    }

    /// <summary>Records a held lease and returns the slot it was given, or <see cref="OverflowSlot"/>.</summary>
    internal int Track(object lease, long stamp, int owner)
    {
        var start = RuntimeHelpers.GetHashCode(lease) & (SlotCount - 1);
        for (var i = 0; i < SlotCount; i++)
        {
            var index = (start + i) & (SlotCount - 1);
            if (Volatile.Read(ref _stamps[index]) == Free
                && Interlocked.CompareExchange(ref _stamps[index], Claiming, Free) == Free)
            {
                _owners[index] = owner;
                // Published last: a reader that sees the stamp also sees the owner.
                Volatile.Write(ref _stamps[index], stamp);
                return index;
            }
        }

        _overflow[lease] = new OverflowEntry(stamp, owner);
        Interlocked.Increment(ref _overflowCount);
        return OverflowSlot;
    }

    /// <summary>Forgets a released lease. A slot of -1 or less (untracked, or not in the table) is ignored.</summary>
    internal void Untrack(object lease, int slot)
    {
        if (slot >= 0)
        {
            Volatile.Write(ref _stamps[slot], Free);
        }
        else if (slot == OverflowSlot && _overflow.TryRemove(lease, out _))
        {
            Interlocked.Decrement(ref _overflowCount);
        }
    }

    /// <summary>
    /// Counts held leases that have been held at least <paramref name="thresholdMs"/> at <paramref name="now"/>,
    /// limited to one owner when <paramref name="owner"/> is given.
    /// </summary>
    internal long CountLongLived(int? owner, double thresholdMs, long now)
    {
        long count = 0;
        for (var i = 0; i < SlotCount; i++)
        {
            var stamp = Volatile.Read(ref _stamps[i]);
            if (stamp == Free || stamp == Claiming || (owner is { } wanted && _owners[i] != wanted))
            {
                continue;
            }

            if (MetricsCollector.ToMilliseconds(now - stamp) >= thresholdMs)
            {
                count++;
            }
        }

        if (Volatile.Read(ref _overflowCount) > 0)
        {
            foreach (var entry in _overflow.Values)
            {
                if (owner is { } wanted && entry.Owner != wanted)
                {
                    continue;
                }

                if (MetricsCollector.ToMilliseconds(now - entry.Stamp) >= thresholdMs)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private readonly record struct OverflowEntry(long Stamp, int Owner);
}
