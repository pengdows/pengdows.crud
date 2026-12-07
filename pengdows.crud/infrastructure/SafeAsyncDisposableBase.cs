// =============================================================================
// FILE: SafeAsyncDisposableBase.cs
// PURPOSE: Base class for implementing safe synchronous and async disposal.
//
// AI SUMMARY:
// - Abstract base implementing IDisposable and IAsyncDisposable patterns.
// - Thread-safe: uses Interlocked to ensure single disposal.
// - IsDisposed property: tracks disposal state.
// - Overridable cleanup methods:
//   * DisposeManaged(): Sync managed resource cleanup
//   * DisposeManagedAsync(): Async managed cleanup (defaults to sync)
//   * DisposeUnmanaged(): Sync unmanaged cleanup (prefer SafeHandle)
//   * DisposeUnmanagedAsync(): Async unmanaged cleanup (defaults to sync)
// - OnDisposeException(): Optional hook for logging swallowed exceptions.
// - ThrowIfDisposed(): Guard method throws ObjectDisposedException.
// - TrackDisposeState: Virtual property to opt-out (for singletons).
// - GC.SuppressFinalize called after cleanup completes.
// - Exception handling: Both sync and async paths call OnDisposeException for suppressed
//   secondary exceptions only.
// - Preserves the first exception, continues cleanup, then rethrows it after cleanup completes.
// =============================================================================

using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace pengdows.crud.infrastructure;

public abstract class SafeAsyncDisposableBase : ISafeAsyncDisposableBase, IDisposable, IAsyncDisposable
{
    // 0 = active, 1 = disposed (or disposing)
    private int _disposed;
    public bool IsDisposed => TrackDisposeState && Volatile.Read(ref _disposed) != 0;

    public void Dispose()
    {
        ValidateDispose();
        if (!TryBeginDispose())
        {
            return;
        }

        Exception? first = null;

        try
        {
            DisposeManaged();
        }
        catch (Exception ex)
        {
            first = ex;
        }

        try
        {
            DisposeUnmanaged();
        }
        catch (Exception ex)
        {
            if (first is null)
            {
                first = ex;
            }
            else
            {
                OnDisposeException(ex, nameof(DisposeUnmanaged));
            }
        }
        finally
        {
            GC.SuppressFinalize(this);
        }

        if (first is not null)
        {
            ExceptionDispatchInfo.Capture(first).Throw();
        }
    }

    public async ValueTask DisposeAsync()
    {
        ValidateDispose();
        if (!TryBeginDispose())
        {
            return;
        }

        Exception? first = null;

        try
        {
            await DisposeManagedAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            first = ex; // capture but continue to unmanaged cleanup
        }

        try
        {
            await DisposeUnmanagedAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (first is null)
            {
                first = ex; // propagate unmanaged failure if managed succeeded
            }
            else
            {
                OnDisposeException(ex, nameof(DisposeUnmanagedAsync)); // log only suppressed failures
            }
        }
        finally
        {
            GC.SuppressFinalize(this);
        }

        if (first is not null)
        {
            ExceptionDispatchInfo.Capture(first).Throw();
        }
    }

    // ---- Overridables (minimal surface area) ----
    /// <summary>Override for synchronous managed cleanup. Default no-op.</summary>
    protected virtual void DisposeManaged()
    {
    }

    /// <summary>Override for asynchronous managed cleanup. Defaults to sync bridge.</summary>
    protected virtual ValueTask DisposeManagedAsync()
    {
        DisposeManaged();
        return ValueTask.CompletedTask;
    }

    /// <summary>Override for synchronous unmanaged cleanup. Prefer SafeHandle.</summary>
    protected virtual void DisposeUnmanaged()
    {
    }

    /// <summary>Override for asynchronous unmanaged cleanup. Defaults to sync bridge.</summary>
    protected virtual ValueTask DisposeUnmanagedAsync()
    {
        DisposeUnmanaged();
        return ValueTask.CompletedTask;
    }

    /// <summary>Optional visibility hook for secondary cleanup exceptions that are suppressed. Default no-op.</summary>
    protected virtual void OnDisposeException(Exception ex, string phase)
    {
    }

    /// <summary>Validate that disposal is currently safe before marking the object disposed.</summary>
    protected virtual void ValidateDispose()
    {
    }

    /// <summary>Throw ObjectDisposedException if already disposed.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void ThrowIfDisposed()
    {
        if (IsDisposed)
        {
            ThrowObjectDisposed();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ThrowObjectDisposed()
    {
        throw new ObjectDisposedException(GetType().FullName);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryBeginDispose()
    {
        if (!TrackDisposeState)
        {
            return true;
        }

        return Interlocked.Exchange(ref _disposed, 1) == 0;
    }

    /// <summary>
    /// Allows derived types to opt out of disposal state tracking when they are stateless/singleton.
    /// </summary>
    protected virtual bool TrackDisposeState => true;
}
