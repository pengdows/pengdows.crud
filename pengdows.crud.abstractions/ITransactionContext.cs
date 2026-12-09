using System.Data;
using System.Threading;

namespace pengdows.crud;

/// <summary>
/// Represents an active database transaction. Nested transactions are not supported;
/// calling <see cref="IExecutionContext.BeginTransaction"/> on an existing transaction will throw.
/// </summary>
public interface ITransactionContext : IExecutionContext
{
    /// <summary>
    /// Identifier for the current transaction.
    /// </summary>
    Guid TransactionId { get; }

    /// <summary>
    /// Indicates whether the transaction has been committed.
    /// </summary>
    bool WasCommitted { get; }

    /// <summary>
    /// Indicates whether the transaction has been rolled back.
    /// </summary>
    bool WasRolledBack { get; }

    /// <summary>
    /// True once the transaction has completed, either through commit or rollback.
    /// </summary>
    bool IsCompleted { get; }

    /// <summary>
    /// Isolation level of the active transaction.
    /// </summary>
    IsolationLevel IsolationLevel { get; }

    /// <summary>
    /// Commits the transaction.
    /// </summary>
    void Commit();

    /// <summary>
    /// Commits the transaction asynchronously.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    ValueTask CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Rolls back the transaction.
    /// </summary>
    void Rollback();

    /// <summary>
    /// Rolls back the transaction asynchronously.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    ValueTask RollbackAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a named savepoint within the transaction scope. Throws
    /// <see cref="NotSupportedException"/> if the dialect does not support savepoints.
    /// </summary>
    /// <param name="name">Savepoint identifier.</param>
    ValueTask SavepointAsync(string name);

    /// <summary>
    /// Creates a named savepoint within the transaction scope.
    /// </summary>
    /// <param name="name">Savepoint identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    ValueTask SavepointAsync(string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return SavepointAsync(name);
    }

    /// <summary>
    /// Rolls back the transaction to the specified savepoint. Throws
    /// <see cref="NotSupportedException"/> if the dialect does not support savepoints.
    /// </summary>
    /// <param name="name">Savepoint identifier.</param>
    ValueTask RollbackToSavepointAsync(string name);

    /// <summary>
    /// Rolls back the transaction to the specified savepoint.
    /// </summary>
    /// <param name="name">Savepoint identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    ValueTask RollbackToSavepointAsync(string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return RollbackToSavepointAsync(name);
    }

    /// <summary>
    /// Explicitly releases a savepoint, discarding it before the transaction ends. Throws
    /// <see cref="NotSupportedException"/> if the dialect's <see cref="pengdows.crud.dialects.ISqlDialect.SavepointCapabilities"/>
    /// does not include <see cref="pengdows.crud.enums.SavepointCapabilities.Release"/> (SQL Server,
    /// Sybase, Oracle — none of which have an explicit release statement).
    /// </summary>
    /// <param name="name">Savepoint identifier.</param>
    // Default implementation keeps implementations compiled against 2.0.5 binary compatible.
    ValueTask ReleaseSavepointAsync(string name) =>
        ValueTask.FromException(new NotSupportedException(
            $"{GetType().Name} does not implement {nameof(ReleaseSavepointAsync)}."));

    /// <summary>
    /// Explicitly releases a savepoint, discarding it before the transaction ends.
    /// </summary>
    /// <param name="name">Savepoint identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    ValueTask ReleaseSavepointAsync(string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ReleaseSavepointAsync(name);
    }
}
