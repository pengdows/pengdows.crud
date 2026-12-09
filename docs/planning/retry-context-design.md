# RetryContext

`RetryContext` coordinates a FIFO queue of SQL containers and owns the transactions used for each
execution attempt. It wraps a plain `IExecutionContext`; it must not be constructed from an active
`ITransactionContext`. It never disposes the wrapped context.

## Queue and lifetime

Create commands through `CreateSqlContainer` or a gateway's build methods. Building a command only
queues it; nothing executes until `StartAsync`. The plan becomes immutable when `StartAsync` is
called, which is allowed once. The context owns queued templates and disposes them. Attempt
transactions and per-attempt clones are disposed before the next attempt can start. Disposal while
`StartAsync` is active is rejected before the context is marked disposed. `StopAsync` cancels the
run; it does not dispose the parent context.

## Execution modes

- **Sequential** runs the queue head in its own transaction. A successful command commits and is
  removed before the next command runs. A retryable failure leaves that command at the head, and
  previously committed commands are never replayed.
- **Transactional** runs the whole queue in one transaction. It clears the queue only after a
  successful commit. A retryable execution failure rolls back the attempt and retries the complete
  queue in a fresh transaction.

Attempts are serialized. Backoff starts only after transaction disposal completes. Cancellation
does not let `StartAsync` finish before that cleanup barrier.

## Retry and outcome rules

By default, only transient `DatabaseException` failures are retried. `IsTransientOverride` can
customize that classification, but pool saturation, mode contention and forbidden-pool failures
are never retried. `MaxAttempts` includes the first attempt. `MaxElapsedTime`, when set, bounds the
overall retry window and each attempt. Backoff uses decorrelated exponential jitter bounded by
`BaseDelay` and `MaxDelay`.

A retry happens only after rollback completes. If rollback fails, `RetryOutcomeUnknownException`
preserves the original and rollback failures and stops execution. Once commit starts, an exception
or cancellation after the transaction has completed is treated as outcome unknown; the command is
never replayed blindly. A `RowCountPolicyViolationException` is a non-transient integrity failure.

## Affected-row policy

`SetRowCountPolicy` attaches a policy to a container already in the queue, before execution:

- `Ignore` accepts any affected-row count.
- `AtLeastOne` requires one or more rows.
- `ExactlyOne` requires exactly one row.

The policy is checked immediately after each command executes and before commit.
