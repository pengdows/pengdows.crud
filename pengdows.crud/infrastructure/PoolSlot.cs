// =============================================================================
// FILE: PoolSlot.cs
// PURPOSE: RAII struct representing an acquired pool slot.
//
// AI SUMMARY:
// - Readonly struct implementing IDisposable and IAsyncDisposable.
// - Returned by PoolGovernor.Acquire/AcquireAsync.
// - Dispose(): Releases permit back to governor (once only).
// - PoolSlotToken: Inner class ensuring single release via Interlocked.
// - Usage: using var slot = await governor.AcquireAsync();
// - Struct wrapper; each real acquisition allocates one PoolSlotToken.
// - Null token (default struct) is a no-op slot (no governor); disabled governors hand out tracking-only slots.
// =============================================================================

using System.Diagnostics;

namespace pengdows.crud.infrastructure;

internal readonly struct PoolSlot : IDisposable, IAsyncDisposable
{
    private readonly PoolSlotToken? _token;

    internal PoolSlot(PoolSlotToken token)
    {
        _token = token;
    }

    public void Dispose()
    {
        _token?.Release();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    internal sealed class PoolSlotToken
    {
        private readonly PoolGovernor _governor;
        private readonly long _waitStart;
        private readonly long _acquiredAt;
        private readonly bool _releaseWriterTurnstileInterest;
        private int _released;

        internal PoolSlotToken(PoolGovernor governor, long waitStart, long acquiredAt, bool releaseWriterTurnstileInterest)
        {
            _governor = governor;
            _waitStart = waitStart;
            _acquiredAt = acquiredAt;
            _releaseWriterTurnstileInterest = releaseWriterTurnstileInterest;
        }

        public void Release()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                _governor.ReleaseToken(this, _waitStart, _acquiredAt, _releaseWriterTurnstileInterest);
            }
        }
    }
}
