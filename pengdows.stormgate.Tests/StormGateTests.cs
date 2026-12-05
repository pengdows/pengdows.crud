namespace pengdows.stormgate.Tests;

public class StormGateTests
{
    private readonly fakeDbFactory _factory = new(pengdows.crud.enums.SupportedDatabase.Sqlite);
    private readonly FakeDbDataSource _dataSource;
    private readonly TimeSpan _timeout = TimeSpan.FromMilliseconds(50);

    public StormGateTests()
    {
        _dataSource = new FakeDbDataSource("Data Source=test", _factory);
    }

    // The next open hands out this connection / fails with this exception; once staged ones are spent, a new fakeDb connection.
    private void NextOpenReturns(fakeDbConnection connection) => _factory.Connections.Add(connection);

    private void NextOpenThrows(Exception failure)
    {
        var connection = new fakeDbConnection();
        connection.SetCustomFailureException(failure);
        connection.SetFailOnOpen();
        _factory.Connections.Add(connection);
    }

    private int OpenCount => _factory.CreatedConnections.Count;

    [Fact]
    public void Constructor_ValidatesArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new StormGate(null!, 1, _timeout));
        Assert.Throws<ArgumentOutOfRangeException>(() => new StormGate(_dataSource, 0, _timeout));
        Assert.Throws<ArgumentOutOfRangeException>(() => new StormGate(_dataSource, 1, TimeSpan.FromTicks(-1)));
    }

    [Fact]
    public async Task OpenAsync_LogsOnTimeout()
    {
        // Arrange
        var logger = new RecordingLogger();
        using var gate = new StormGate(_dataSource, 1, _timeout, logger);

        // Take the only permit
        NextOpenReturns(new fakeDbConnection());
        // Held for the whole test: a dropped gated connection can be finalized, which releases its permit.
        using var heldConnection = await gate.OpenAsync();

        // Act & Assert
        await Assert.ThrowsAsync<TimeoutException>(() => gate.OpenAsync());

        Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("saturation"));
    }

    [Fact]
    public async Task OpenAsync_UsesSemaphore()
    {
        // Arrange
        NextOpenReturns(new fakeDbConnection());

        using var gate = new StormGate(_dataSource, 1, _timeout);

        // Act
        using var conn1 = await gate.OpenAsync();

        // Assert
        Assert.NotNull(conn1);
        Assert.Equal(1, OpenCount);

        // Try to open another one, it should timeout
        await Assert.ThrowsAsync<TimeoutException>(() => gate.OpenAsync());
    }

    [Fact]
    public async Task OpenAsync_ReleasesSemaphoreOnCatch()
    {
        // Arrange
        NextOpenThrows(new InvalidOperationException("BOOM"));

        using var gate = new StormGate(_dataSource, 1, _timeout);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.OpenAsync());

        // Should be able to try again (not timed out)
        NextOpenReturns(new fakeDbConnection());

        using var conn1 = await gate.OpenAsync();
        Assert.NotNull(conn1);
    }

    [Fact]
    public async Task OpenAsync_ReleasesOnConnectionDispose()
    {
        // Arrange
        NextOpenReturns(new fakeDbConnection());

        using var gate = new StormGate(_dataSource, 1, _timeout);

        // Act
        var conn1 = await gate.OpenAsync();
        conn1.Dispose();

        // Assert - should be able to open again
        var conn2 = await gate.OpenAsync();
        Assert.NotNull(conn2);
    }

    [Fact]
    public async Task OpenAsync_ReleasesOnConnectionClose()
    {
        // Arrange
        NextOpenReturns(new fakeDbConnection());

        using var gate = new StormGate(_dataSource, 1, _timeout);

        // Act
        var conn1 = await gate.OpenAsync();
        conn1.Close();

        // Assert - should be able to open again
        var conn2 = await gate.OpenAsync();
        Assert.NotNull(conn2);
    }

    [Fact]
    public void Dispose_DisposesDataSourceAndSemaphore()
    {
        // Arrange
        var ds = new TestDataSource();
        var gate = new StormGate(ds, 1, _timeout);

        // Act
        gate.Dispose();

        // Assert
        Assert.True(ds.Disposed);
    }

    [Fact]
    public async Task DisposeAsync_DisposesDataSourceAndSemaphore()
    {
        // Arrange
        var ds = new TestDataSource();
        var gate = new StormGate(ds, 1, _timeout);

        // Act
        await gate.DisposeAsync();

        // Assert
        Assert.True(ds.DisposedAsync);
    }

    [Fact]
    public async Task DisposeAsync_IsIdempotent()
    {
        // Arrange
        var ds = new TestDataSource();
        var gate = new StormGate(ds, 1, _timeout);

        // Act
        await gate.DisposeAsync();
        await gate.DisposeAsync();

        // Assert - no exception
    }

    [Fact]
    public void Create_ReturnsStormGate()
    {
        // Arrange
        var factory = new TestDataSourceResolverFactory();
        var cs = "key=Value";

        // Act
        using var gate = StormGate.Create(factory, cs, 5, _timeout);

        // Assert
        Assert.NotNull(gate);
    }

    [Fact]
    public async Task OpenAsync_ThrowsIfDisposed()
    {
        // Arrange
        var gate = new StormGate(_dataSource, 1, _timeout);
        gate.Dispose();

        // Act & Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => gate.OpenAsync());
    }

    // Regression: Dispose()/DisposeAsync() disposed the DbDataSource and (once drained) the
    // semaphore based solely on already-registered leases, ignoring an acquire attempt that had
    // already committed to taking a slot (or was still waiting for one) but hadn't finished
    // registering itself as an active lease yet. A concurrent Dispose() could see "zero active
    // leases" and tear down shared state while another AcquirePermitAsync/AcquirePermit call was
    // still in flight — corrupting or crashing that call's use of the now-disposed
    // DbDataSource/SemaphoreSlim, and potentially masking the caller's real exception with an
    // unrelated ObjectDisposedException from the cleanup path.
    //
    // Deterministic without any Task.Delay/Thread.Sleep: calling (not awaiting) AcquirePermitAsync
    // runs its body synchronously on the calling thread up to its first genuine await. Since the
    // semaphore has no available slot here, that first await (on _semaphore.WaitAsync) suspends —
    // meaning by the time this line returns a (still-pending) Task, every synchronous statement
    // preceding that await, including the fix's reservation bookkeeping, has already run.
    [Fact]
    public async Task Dispose_WhileAnotherAcquireAttemptIsStillOutstanding_DefersDisposalUntilThatAttemptAlsoCompletes()
    {
        var ds = new TestDataSource();
        var gate = new StormGate(ds, 1, _timeout);

        var heldPermit = await gate.AcquirePermitAsync();

        var waitingAcquireTask = gate.AcquirePermitAsync();
        Assert.False(waitingAcquireTask.IsCompleted);

        gate.Dispose();
        Assert.False(ds.Disposed);

        heldPermit.Dispose();

        // The critical assertion: releasing the held permit must NOT trigger disposal while the
        // waiting acquire's own reservation is still outstanding.
        Assert.False(ds.Disposed);

        var wonPermit = await waitingAcquireTask;
        Assert.False(ds.Disposed);

        // Only once every outstanding acquire attempt/lease is done does the fully-drained gate
        // actually dispose.
        wonPermit.Dispose();
        Assert.True(ds.Disposed);
    }

    [Fact]
    public async Task DisposeAsync_WhileAnotherAcquireAttemptIsStillOutstanding_DefersDisposalUntilThatAttemptAlsoCompletes()
    {
        var ds = new TestDataSource();
        var gate = new StormGate(ds, 1, _timeout);

        var heldPermit = await gate.AcquirePermitAsync();
        var waitingAcquireTask = gate.AcquirePermitAsync();
        Assert.False(waitingAcquireTask.IsCompleted);

        await gate.DisposeAsync();
        Assert.False(ds.DisposedAsync);
        Assert.False(ds.Disposed);

        heldPermit.Dispose();
        Assert.False(ds.DisposedAsync);
        Assert.False(ds.Disposed);

        var wonPermit = await waitingAcquireTask;
        Assert.False(ds.DisposedAsync);
        Assert.False(ds.Disposed);

        // The deferred drain, whenever it finally happens, always disposes synchronously —
        // matching the pre-existing precedent for the semaphore's own deferred disposal — because
        // the release that finally drains _outstandingAttempts to zero can come from either a sync or
        // async permit release (StormGatePermit.DisposeAsync() itself calls the same sync
        // ReleaseLease()), so there is no single "was the original Dispose call async" thread to
        // honor by the time the drain actually happens.
        wonPermit.Dispose();
        Assert.True(ds.Disposed);
    }

    [Fact]
    public async Task Dispose_WithActiveLease_DoesNotBreakLeaseDisposal()
    {
        NextOpenReturns(new fakeDbConnection());

        var gate = new StormGate(_dataSource, 1, _timeout);
        var conn = await gate.OpenAsync();

        gate.Dispose();

        var ex = Record.Exception(conn.Dispose);

        Assert.Null(ex);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => gate.OpenAsync());
    }

    // Regression: StormGatePermit.Dispose() called _owner?.ReleaseLease() unconditionally, with
    // no idempotence guard. A second Dispose() call on the same permit released the underlying
    // semaphore slot a second time, which either throws SemaphoreFullException (when the gate is
    // otherwise fully available, as here) or — with other permits outstanding — silently hands
    // out an extra slot beyond the configured concurrency limit.
    [Fact]
    public async Task StormGatePermit_Dispose_CalledTwice_ReleasesOnlyOneSlot()
    {
        var ds = new TestDataSource();
        using var gate = new StormGate(ds, 1, _timeout);

        var permit = await gate.AcquirePermitAsync();
        permit.Dispose();

        var ex = Record.Exception(() => permit.Dispose());
        Assert.Null(ex);

        // Only one slot was ever genuinely released — a concurrent second acquire must still
        // time out, proving the redundant Dispose() didn't hand out an extra slot.
        var held = await gate.AcquirePermitAsync();
        await Assert.ThrowsAsync<TimeoutException>(() => gate.AcquirePermitAsync());
        held.Dispose();
    }

    // Regression: StormGatePermit is a struct. Copying it (assignment, passing by value) yields a
    // second independent value sharing the same owner reference, so disposing both copies is
    // indistinguishable from calling Dispose() twice on the original — same corruption as above.
    [Fact]
    public async Task StormGatePermit_CopiedStruct_DisposingBothCopies_ReleasesOnlyOnce()
    {
        var ds = new TestDataSource();
        using var gate = new StormGate(ds, 1, _timeout);

        var permit = await gate.AcquirePermitAsync();
        var copy = permit;

        permit.Dispose();
        var ex = Record.Exception(() => copy.Dispose());
        Assert.Null(ex);

        var held = await gate.AcquirePermitAsync();
        await Assert.ThrowsAsync<TimeoutException>(() => gate.AcquirePermitAsync());
        held.Dispose();
    }

    [Fact]
    public async Task OpenAsync_WhenProviderOpenIsCanceled_DoesNotLogError()
    {
        var logger = new RecordingLogger();
        NextOpenThrows(new OperationCanceledException("canceled by provider"));

        using var gate = new StormGate(_dataSource, 1, _timeout, logger);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gate.OpenAsync());

        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Error && e.Exception is OperationCanceledException);
    }

    private class TestDataSource : DbDataSource
    {
        public bool Disposed { get; private set; }
        public bool DisposedAsync { get; private set; }

        public override string ConnectionString => "cs";

        protected override DbConnection CreateDbConnection() => throw new NotImplementedException();

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }

        protected override ValueTask DisposeAsyncCore()
        {
            DisposedAsync = true;
            return base.DisposeAsyncCore();
        }
    }

    private class TestDataSourceResolverFactory : DbProviderFactory
    {
        public override DbConnection CreateConnection() => new fakeDbConnection();
        public override DbConnectionStringBuilder CreateConnectionStringBuilder() => new DbConnectionStringBuilder();
    }

    // ── PermitTransaction savepoint delegation ──────────────────────────────

    [Fact]
    public async Task PermitTransaction_Savepoints_DelegateToInnerTransaction()
    {
        // Regression: PermitTransaction only overrode Commit/Rollback/IsolationLevel/Dispose —
        // Save(string)/Rollback(string)/Release(string)/SupportsSavepoints were never forwarded to
        // Inner, so callers using a StormGate-gated connection's transaction got DbTransaction's
        // base (unsupported) behavior instead of the wrapped provider transaction's real savepoint
        // support.
        // Staged closed: the data source sets its connection string and opens it, as a real DbDataSource does.
        var innerConnection = new SavepointCapableFakeConnection();
        NextOpenReturns(innerConnection);

        using var gate = new StormGate(_dataSource, 1, _timeout);
        using var permitConnection = await gate.OpenAsync();
        using var tx = permitConnection.BeginTransaction();

        Assert.True(tx.SupportsSavepoints);

        tx.Save("sp1");
        tx.Rollback("sp2");
        tx.Release("sp3");
        await tx.SaveAsync("sp4");
        await tx.RollbackAsync("sp5");
        await tx.ReleaseAsync("sp6");

        var innerTx = innerConnection.LastTransaction;
        Assert.NotNull(innerTx);
        Assert.Equal("sp1", innerTx!.SavedSavepointName);
        Assert.Equal("sp2", innerTx.RolledBackSavepointName);
        Assert.Equal("sp3", innerTx.ReleasedSavepointName);
        Assert.Equal("sp4", innerTx.SavedSavepointNameAsync);
        Assert.Equal("sp5", innerTx.RolledBackSavepointNameAsync);
        Assert.Equal("sp6", innerTx.ReleasedSavepointNameAsync);
    }

    // ── AcquirePermit (synchronous) ────────────────────────────────────────────

    [Fact]
    public void AcquirePermit_Sync_ReturnsPermitAndOccupiesASlot()
    {
        var ds = new TestDataSource();
        using var gate = new StormGate(ds, 1, _timeout);

        using var permit = gate.AcquirePermit();

        // Slot is now occupied — a concurrent sync acquire must time out.
        Assert.Throws<TimeoutException>(() => gate.AcquirePermit());

        permit.Dispose();

        // Slot released — next acquire succeeds.
        using var permit2 = gate.AcquirePermit();
    }

    [Fact]
    public void AcquirePermit_Sync_ThrowsTimeoutException_WhenSaturated()
    {
        var ds = new TestDataSource();
        using var gate = new StormGate(ds, 1, _timeout);

        using var held = gate.AcquirePermit();

        Assert.Throws<TimeoutException>(() => gate.AcquirePermit());
    }

    [Fact]
    public void AcquirePermit_Sync_ThrowsObjectDisposedException_WhenGateIsDisposed()
    {
        var ds = new TestDataSource();
        var gate = new StormGate(ds, 1, _timeout);
        gate.Dispose();

        Assert.Throws<ObjectDisposedException>(() => gate.AcquirePermit());
    }

    [Fact]
    public void AcquirePermit_Sync_LogsWarning_OnTimeout()
    {
        var logger = new RecordingLogger();
        var ds = new TestDataSource();
        using var gate = new StormGate(ds, 1, _timeout, logger);

        using var held = gate.AcquirePermit();
        Assert.Throws<TimeoutException>(() => gate.AcquirePermit());

        Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("saturation"));
    }

    // ── CancellationToken propagation ─────────────────────────────────────────

    // A pre-canceled token must abort the acquire immediately — even when a permit slot IS
    // available — without touching the semaphore or logging a saturation warning.
    [Fact]
    public async Task AcquirePermitAsync_WithPreCanceledToken_ThrowsOperationCanceledException_EvenWhenSlotIsAvailable()
    {
        var ds = new TestDataSource();
        using var gate = new StormGate(ds, 1, _timeout);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => gate.AcquirePermitAsync(cts.Token));
    }

    [Fact]
    public void AcquirePermit_Sync_WithPreCanceledToken_ThrowsOperationCanceledException_EvenWhenSlotIsAvailable()
    {
        var ds = new TestDataSource();
        using var gate = new StormGate(ds, 1, _timeout);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => gate.AcquirePermit(cts.Token));
    }

    // ── default(StormGatePermit) ──────────────────────────────────────────────

    // A default-initialized StormGatePermit (never returned by the public API) has null
    // internal state. Disposing it must be a safe no-op — not a NullReferenceException.
    [Fact]
    public void DefaultStormGatePermit_Dispose_IsASafeNoOp()
    {
        var permit = default(StormGate.StormGatePermit);
        var ex = Record.Exception(() => permit.Dispose());
        Assert.Null(ex);
    }

    [Fact]
    public async Task DefaultStormGatePermit_DisposeAsync_IsASafeNoOp()
    {
        var permit = default(StormGate.StormGatePermit);
        var ex = await Record.ExceptionAsync(() => permit.DisposeAsync().AsTask());
        Assert.Null(ex);
    }

    private sealed class SavepointCapableFakeConnection : fakeDbConnection
    {
        public new SavepointTrackingTransaction? LastTransaction { get; private set; }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
        {
            LastTransaction = new SavepointTrackingTransaction(this);
            return LastTransaction;
        }
    }

    private sealed class SavepointTrackingTransaction : DbTransaction
    {
        private readonly DbConnection _connection;

        public SavepointTrackingTransaction(DbConnection connection)
        {
            _connection = connection;
        }

        protected override DbConnection DbConnection => _connection;
        public override IsolationLevel IsolationLevel => IsolationLevel.Unspecified;
        public override bool SupportsSavepoints => true;
        public string? SavedSavepointName { get; private set; }
        public string? RolledBackSavepointName { get; private set; }
        public string? ReleasedSavepointName { get; private set; }
        public string? SavedSavepointNameAsync { get; private set; }
        public string? RolledBackSavepointNameAsync { get; private set; }
        public string? ReleasedSavepointNameAsync { get; private set; }

        public override void Commit()
        {
        }

        public override void Rollback()
        {
        }

        public override void Save(string savepointName) => SavedSavepointName = savepointName;
        public override void Rollback(string savepointName) => RolledBackSavepointName = savepointName;
        public override void Release(string savepointName) => ReleasedSavepointName = savepointName;

        public override Task SaveAsync(string savepointName, CancellationToken cancellationToken = default)
        {
            SavedSavepointNameAsync = savepointName;
            return Task.CompletedTask;
        }

        public override Task RollbackAsync(string savepointName, CancellationToken cancellationToken = default)
        {
            RolledBackSavepointNameAsync = savepointName;
            return Task.CompletedTask;
        }

        public override Task ReleaseAsync(string savepointName, CancellationToken cancellationToken = default)
        {
            ReleasedSavepointNameAsync = savepointName;
            return Task.CompletedTask;
        }
    }
}
