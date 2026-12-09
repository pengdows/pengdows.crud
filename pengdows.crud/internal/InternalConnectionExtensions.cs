// =============================================================================
// FILE: InternalConnectionExtensions.cs
// PURPOSE: Extension method bridging IExecutionContext to internal connection provider.
//
// AI SUMMARY:
// - Extension method for IExecutionContext to access connection internals.
// - GetConnection(), GetLock(), CloseAndDisposeConnection(Async)(): cast context to
//   IInternalConnectionProvider and forward the call.
// - Throws InvalidOperationException if context doesn't implement provider.
// - Allows internal components to get connections via IExecutionContext interface.
// - Keeps implementation details hidden from public API consumers.
// - Used by SqlContainer for connection acquisition.
// =============================================================================

using System.Threading.Tasks;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using pengdows.crud.@internal;
using pengdows.crud.threading;
using pengdows.crud.wrappers;

namespace pengdows.crud;

internal static class InternalConnectionExtensions
{
    internal static ITrackedConnection GetConnection(this IExecutionContext context, ExecutionType executionType,
        bool isShared = false)
    {
        if (context is not IInternalConnectionProvider provider)
        {
            throw new InvalidOperationException("IExecutionContext must provide internal connection access.");
        }

        return provider.GetConnection(executionType, isShared);
    }

    internal static ILockerAsync GetLock(this IExecutionContext context)
    {
        if (context is not IInternalConnectionProvider provider)
        {
            throw new InvalidOperationException("IExecutionContext must provide internal connection access.");
        }

        return provider.GetLock();
    }

    internal static void CloseAndDisposeConnection(this IExecutionContext context, ITrackedConnection? connection)
    {
        if (context is not IInternalConnectionProvider provider)
        {
            throw new InvalidOperationException("IExecutionContext must provide internal connection access.");
        }

        provider.CloseAndDisposeConnection(connection);
    }

    internal static ValueTask CloseAndDisposeConnectionAsync(this IExecutionContext context,
        ITrackedConnection? connection)
    {
        if (context is not IInternalConnectionProvider provider)
        {
            throw new InvalidOperationException("IExecutionContext must provide internal connection access.");
        }

        return provider.CloseAndDisposeConnectionAsync(connection);
    }
}
