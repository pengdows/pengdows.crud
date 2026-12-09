#region

using System.Data;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using pengdows.crud;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using testbed.Snowflake;

#endregion

namespace testbed;

public sealed record CheckResult
{
    public required string Name { get; init; }
    public required string Outcome { get; init; } // "passed", "skipped", "failed"
    public string? Reason { get; init; }
}

/// <summary>
/// Base class for one database's testbed lifecycle check. As of the testbed/IntegrationTests
/// consolidation, this class is deliberately narrow: it owns only what genuinely needs a
/// container-provisioned connection at this layer rather than a pooled connection string —
/// table creation (<see cref="CreateTable"/>), the scalar-UDF smoke check, and the
/// <c>DbMode</c>/<c>PreventDatabaseUnload</c> idle-unload probe cluster (which measures real
/// cold-vs-warm reconnect cost against a live container and therefore cannot be expressed as an
/// ordinary pooled-connection xUnit test). CRUD round-trips, parameter binding, transactions/
/// isolation, stored procedures, upsert/error-mapping/identifier-quoting capability probes, pool
/// isolation, and kill-connection rollback behavior all now live in
/// <c>pengdows.crud.IntegrationTests</c> instead (see that project's <c>Core/</c>,
/// <c>ErrorHandling/</c>, and <c>DatabaseSpecific/</c> folders) — this class used to duplicate a
/// large fraction of that suite independently. A subclass should only override
/// <see cref="RunAdditionalTestsAsync"/> for a check that still genuinely needs the live
/// container itself (not just a connection string to it).
/// </summary>
public class TestProvider : IAsyncTestProvider
{
    protected readonly IExecutionContext _context;
    protected readonly TableGateway<TestTable, long> _helper;

    private readonly List<CheckResult> _checks = new();
    public IReadOnlyList<CheckResult> Checks => _checks;

    public int ChecksPassed => _checks.Count(c => c.Outcome == "passed");
    public int ChecksSkipped => _checks.Count(c => c.Outcome == "skipped");
    public int ChecksFailed => _checks.Count(c => c.Outcome == "failed");

    protected void CheckOk(string name, string? message = null)
    {
        if (message != null)
        {
            Console.WriteLine(message);
        }
        else
        {
            Console.WriteLine($"  [{name}] OK");
        }
        _checks.Add(new CheckResult { Name = name, Outcome = "passed" });
    }

    protected void CheckSkip(string name, string reason)
    {
        Console.WriteLine($"  [{name}] (skipped: {reason})");
        _checks.Add(new CheckResult { Name = name, Outcome = "skipped", Reason = reason });
    }

    protected void CheckFail(string name, string error)
    {
        Console.WriteLine($"  [{name}] ❌ Failed: {error}");
        _checks.Add(new CheckResult { Name = name, Outcome = "failed", Reason = error });
    }

    public TestProvider(IExecutionContext databaseContext, IServiceProvider serviceProvider)
    {
        _context = databaseContext;
        var resolver = serviceProvider.GetService<IAuditValueResolver>() ??
                       new TestAuditValueResolver("system");
        _helper = new TableGateway<TestTable, long>(databaseContext, resolver);
    }


    public async Task RunTest()
    {
        var totalSw = Stopwatch.StartNew();
        var stepSw = new Stopwatch();
        Console.WriteLine($"[{_context.Product}] Starting test run");
        try
        {
            stepSw.Restart();
            Console.WriteLine("Running Create table");
            SnowflakeStep("Create table: start");
            await CreateTable();
            Console.WriteLine($"  Create table: {stepSw.ElapsedMilliseconds}ms");
            SnowflakeStep($"Create table: done in {stepSw.ElapsedMilliseconds}ms");
            CheckOk("Lifecycle.CreateTable", "  [Lifecycle] Create table: OK");

            stepSw.Restart();
            Console.WriteLine("Running scalar UDF test");
            SnowflakeStep("Scalar UDF: start");
            await TestScalarUdf();
            Console.WriteLine($"  Scalar UDF: {stepSw.ElapsedMilliseconds}ms");
            SnowflakeStep($"Scalar UDF: done in {stepSw.ElapsedMilliseconds}ms");

            stepSw.Restart();
            Console.WriteLine("Running DbMode idle-unload probe");
            SnowflakeStep("DbMode idle-unload probe: start");
            await TestIdleUnloadProbe();
            Console.WriteLine($"  DbMode idle-unload probe: {stepSw.ElapsedMilliseconds}ms");
            SnowflakeStep($"DbMode idle-unload probe: done in {stepSw.ElapsedMilliseconds}ms");

            await RunAdditionalTestsAsync();
        }
        catch (Exception ex)
        {
            Console.WriteLine("Failed to complete tests successfully: " + ex.Message + "\n" + ex.StackTrace);
            throw;
        }
        finally
        {
            Console.WriteLine($"[{_context.Product}] Test run completed in {totalSw.ElapsedMilliseconds}ms");
        }
    }

    protected virtual Task RunAdditionalTestsAsync() => Task.CompletedTask;

    private void SnowflakeStep(string message)
    {
        if (_context.Product != SupportedDatabase.Snowflake)
        {
            return;
        }

        SnowflakeDebugLog.Log($"[Snowflake][Step] {message}");
    }

    public virtual async Task CreateTable()
    {
        var databaseContext = _context;
        var sqlContainer = databaseContext.CreateSqlContainer();
        var tableName = databaseContext.WrapObjectName("test_table");
        var idColumn = databaseContext.WrapObjectName("id");
        var nameColumn = databaseContext.WrapObjectName("name");
        var descriptionColumn = databaseContext.WrapObjectName("description");
        var valueColumn = databaseContext.WrapObjectName("value");
        var isActiveColumn = databaseContext.WrapObjectName("is_active");
        var createdAtColumn = databaseContext.WrapObjectName("created_at");
        var createdByColumn = databaseContext.WrapObjectName("created_by");
        var updatedAtColumn = databaseContext.WrapObjectName("updated_at");
        var updatedByColumn = databaseContext.WrapObjectName("updated_by");
        sqlContainer.Query.AppendFormat("DROP TABLE IF EXISTS {0}", tableName);
        try
        {
            await sqlContainer.ExecuteNonQueryAsync();
        }
        catch
        {
            // Table did not exist, ignore
        }

        sqlContainer.Clear();
        var dateType = GetDateTimeType(databaseContext.Product);
        var intType = GetIntType(databaseContext.Product);
        var longType = GetLongType(databaseContext.Product);
        var boolType = GetBooleanType(databaseContext.Product);
        var shortTextType = GetTextType(databaseContext.Product, 100);
        var descriptionType = GetTextType(databaseContext.Product, 1000);
        sqlContainer.Query.Append($@"
CREATE TABLE {tableName} (
    {idColumn} {longType} NOT NULL,
    {nameColumn} {shortTextType} NOT NULL,
    {descriptionColumn} {descriptionType} NOT NULL,
    {valueColumn} {intType} NOT NULL,
    {isActiveColumn} {boolType} NOT NULL,
    {createdAtColumn} {dateType} NOT NULL,
    {createdByColumn} {shortTextType} NOT NULL,
    {updatedAtColumn} {dateType} NOT NULL,
    {updatedByColumn} {shortTextType} NOT NULL,
    PRIMARY KEY ({idColumn})
);");
        await sqlContainer.ExecuteNonQueryAsync();
    }

    private static string GetDateTimeType(SupportedDatabase product)
    {
        return product switch
        {
            SupportedDatabase.PostgreSql or SupportedDatabase.Spanner => "TIMESTAMP WITH TIME ZONE",
            // Db2 has no DATETIME type — TIMESTAMP is the equivalent.
            SupportedDatabase.Db2 => "TIMESTAMP",
            // pengdows.flatfile parses ISO SQL only: DATETIME is rejected as a vendor type;
            // TIMESTAMP is the standard spelling.
            SupportedDatabase.FlatFile => "TIMESTAMP",
            // Informix's DATETIME type requires an explicit precision qualifier - a bare
            // "DATETIME" is not valid syntax (IBM docs, DATETIME data type reference).
            SupportedDatabase.Informix => "DATETIME YEAR TO FRACTION(5)",
            // CONFIRMED live: InterBase has no DATETIME type at all — "DATETIME" is parsed as an
            // (unresolvable) domain/column reference, not a type keyword, and fails with SQLCODE
            // -607 "Specified domain or source column ... does not exist". TIMESTAMP is the
            // correct type, same as Firebird/Db2.
            SupportedDatabase.InterBase => "TIMESTAMP",
            // CONFIRMED live: Access accepts DATETIME as a real column type keyword.
            SupportedDatabase.Access => "DATETIME",
            _ => "DATETIME"
        };
    }

    private static string GetIntType(SupportedDatabase product)
    {
        return product switch
        {
            SupportedDatabase.Sqlite => "INTEGER",
            SupportedDatabase.Oracle => "NUMBER(10)",
            SupportedDatabase.Firebird => "INTEGER",
            // Access's LONG is its 32-bit integer type — confirmed live via a real CREATE TABLE
            // round trip.
            SupportedDatabase.Access => "LONG",
            _ => "INT"
        };
    }

    private static string GetLongType(SupportedDatabase product)
    {
        return product switch
        {
            SupportedDatabase.Sqlite => "INTEGER",
            SupportedDatabase.Oracle => "NUMBER(19)",
            SupportedDatabase.Firebird => "BIGINT",
            // CONFIRMED live: InterBase has no BIGINT/INT64/LARGEINT keyword — "BIGINT" fails with
            // SQLCODE -607 as an unresolvable domain reference. NUMERIC(18,0) is its 64-bit integer
            // (RDB$FIELD_TYPE=16, the internal INT64 storage code).
            SupportedDatabase.InterBase => "NUMERIC(18,0)",
            // Access has no 64-bit integer type — LONG (32-bit) is the largest; sufficient for
            // this testbed's id column. Confirmed live.
            SupportedDatabase.Access => "LONG",
            _ => "BIGINT"
        };
    }

    private static string GetBooleanType(SupportedDatabase product)
    {
        return product switch
        {
            SupportedDatabase.PostgreSql or SupportedDatabase.Spanner => "BOOLEAN",
            SupportedDatabase.CockroachDb => "BOOLEAN",
            SupportedDatabase.YugabyteDb => "BOOLEAN",
            SupportedDatabase.Sqlite => "INTEGER",
            SupportedDatabase.DuckDB => "BOOLEAN",
            SupportedDatabase.Firebird => "SMALLINT",
            SupportedDatabase.Oracle => "NUMBER(1)",
            SupportedDatabase.MySql => "BOOLEAN",
            SupportedDatabase.MariaDb => "BOOLEAN",
            SupportedDatabase.TiDb => "BOOLEAN",
            SupportedDatabase.SqlServer => "BIT",
            SupportedDatabase.SybaseASE => "BIT",
            // CONFIRMED live: InformixDialect is positional (SupportsNamedParameters == false),
            // so SqlDialect's default NeedsCommonConversions (!SupportsNamedParameters) applies
            // and every bool parameter is sent as Int16 (0/1), not a raw bool. Declaring the
            // column as Informix's native BOOLEAN then breaks comparison — "Routine (equal) can
            // not be resolved", since IDS has no "=" operator between BOOLEAN and SMALLINT.
            SupportedDatabase.Informix => "SMALLINT",
            // CONFIRMED live: InterBase has no native BOOLEAN type (same lineage as Firebird,
            // which uses the identical SMALLINT fallback).
            SupportedDatabase.InterBase => "SMALLINT",
            // YESNO is Access's native boolean type — confirmed live via a real CREATE TABLE +
            // INSERT + SELECT round trip (round-trips as a .NET bool).
            SupportedDatabase.Access => "YESNO",
            _ => "BOOLEAN"
        };
    }

    private static string GetTextType(SupportedDatabase product, int length)
    {
        return product switch
        {
            SupportedDatabase.SqlServer => $"NVARCHAR({length})",
            SupportedDatabase.Oracle => $"NVARCHAR2({length})",
            SupportedDatabase.Sqlite => "TEXT",
            // CONFIRMED live: Informix's traditional VARCHAR is capped at 255 bytes
            // ("Maximum varchar size has been exceeded" for anything longer) — LVARCHAR
            // supports up to 32739 bytes and is the correct type for longer text columns.
            SupportedDatabase.Informix when length > 255 => $"LVARCHAR({length})",
            // CONFIRMED live: Access's TEXT(n) is capped at 255 characters ("Size of field ...
            // is too long" for anything longer) — MEMO is the correct, unlimited-length type for
            // longer text columns.
            SupportedDatabase.Access when length > 255 => "MEMO",
            SupportedDatabase.Access => $"TEXT({length})",
            _ => $"VARCHAR({length})"
        };
    }

    /// <summary>
    /// Tests scalar UDF invocation inline in a SELECT statement.
    /// Default implementation is a no-op; override in database-specific providers
    /// where UDF creation and inline invocation is meaningful to exercise.
    /// </summary>
    protected virtual Task TestScalarUdf() => Task.CompletedTask;

    // -------------------------------------------------------------------------
    // § 10  DbMode.Best empirical capability probes
    // -------------------------------------------------------------------------
    //
    // Rather than trusting documentation/general-knowledge claims about a database's idle-unload
    // lifecycle (a real Firebird SuperServer default RDB$LINGER=0 behavior confirmed live; a
    // since-reverted, never-actually-verified Db2 claim taken uncritically from a chat message),
    // this probe empirically measures whether a real cold-reconnect cost exists, for any database
    // that exposes a FAST, settable knob to force its normal (often minutes-long, CI-impractical)
    // idle-unload timeout down to a few seconds. Databases without such a knob print an honest
    // "not measured" line (no check recorded) rather than guessing — see TryEnableFastIdleUnloadAsync.

    /// <summary>
    /// Override to set a short, deterministic idle-unload timeout for this database if it exposes
    /// one natively (e.g. Firebird's <c>ALTER DATABASE SET LINGER TO n</c>). Return false (the
    /// default) when no such fast knob exists — <see cref="TestIdleUnloadProbe"/> then reports
    /// "not empirically tested" instead of guessing or waiting out an unknown, likely
    /// CI-impractical default timeout.
    /// </summary>
    protected virtual Task<bool> TryEnableFastIdleUnloadAsync() => Task.FromResult(false);

    /// <summary>
    /// Override to force the ADO.NET provider's connection pool to release its physical
    /// connections for this exact connection string (e.g. <c>FbConnection.ClearAllPools()</c>),
    /// so the probe's post-drain query measures a genuine cold reconnect rather than a warm
    /// pooled one that never actually left the process.
    /// </summary>
    protected virtual void ClearProviderPoolForIdleUnloadProbe()
    {
    }

    /// <summary>
    /// Override to undo whatever database-level setting <see cref="TryEnableFastIdleUnloadAsync"/>
    /// mutated (e.g. restore Firebird's <c>LINGER</c> or SQL Server's <c>AUTO_CLOSE</c>), so the
    /// probe doesn't leave a persistent, contaminating setting behind for every later test that
    /// runs against the same container in this testbed session. Default no-op — correct for any
    /// override (e.g. Db2's) that doesn't actually mutate persistent database state.
    /// </summary>
    protected virtual Task RestoreIdleUnloadKnobAsync() => Task.CompletedTask;

    protected virtual async Task TestIdleUnloadProbe()
    {
        var knobEnabled = await TryEnableFastIdleUnloadAsync();
        if (!knobEnabled)
        {
            // Not a library capability gap — the probe has no fast, deterministic knob to force
            // this engine's idle unload in CI, so nothing is measured or recorded.
            Console.WriteLine(
                $"  [DbMode] Idle-unload probe: no known fast idle-unload knob for {_context.Product} — not measured");
            return;
        }

        try
        {
            // A trivial "SELECT 1" with no FROM clause isn't universally portable (Firebird and
            // Oracle both reject it) — count against the already-created test_table instead, which
            // every dialect supports identically.
            var probeSql = $"SELECT COUNT(*) FROM {_helper.WrappedTableName}";
            await TestSentinelPreventsUnloadCostAsync(probeSql);
        }
        finally
        {
            // Undo the fast-timeout knob regardless of outcome, so this probe never leaves a
            // mutated database-level setting behind for the rest of this testbed run.
            await RestoreIdleUnloadKnobAsync();
            ClearProviderPoolForIdleUnloadProbe();
        }
    }

    /// <summary>
    /// Measures the idle-unload cost and whether a real <see cref="DbMode.PreventDatabaseUnload"/>
    /// context's sentinel prevents it.
    ///
    /// Methodology (corrected from 3.0's version of this probe, which compared a pinned cold
    /// sample against a WARM pooled round trip): every sample here starts by clearing the provider
    /// pool and waiting past the fast idle-unload timeout, so every sample pays for a new physical
    /// connection (login + session settings) — a cost no sentinel can remove. Comparing against a
    /// warm round trip therefore always reported "cost still present" (live: SQL Server's pinned
    /// samples recovered ~40ms of a ~109ms gap; the remaining ~67ms was reconnect cost). Here,
    /// unpinned and pinned cold samples are interleaved and compared with each other, so the
    /// difference isolates the unload/reactivation cost.
    ///
    /// The pin is a genuine PreventDatabaseUnload DatabaseContext on the same connection string,
    /// not a stand-in held reader, and its sentinels are checked deterministically: after each
    /// pool-clear-and-wait cycle every sentinel must still be registered and Open.
    /// </summary>
    private async Task TestSentinelPreventsUnloadCostAsync(string probeSql)
    {
        if (_context is not DatabaseContext concrete)
        {
            throw new InvalidOperationException(
                $"Idle-unload probe needs a concrete DatabaseContext, got {_context.GetType().Name}.");
        }

        const int rounds = 5;
        var unpinned = new List<double>(rounds);
        var pinned = new List<double>(rounds);

        for (var i = 0; i < rounds; i++)
        {
            unpinned.Add(await MeasureColdRoundTripAsync(probeSql));

            await using var preventUnload = new DatabaseContext(new DatabaseContextConfiguration
            {
                ConnectionString = concrete.RawConnectionString,
                DbMode = DbMode.PreventDatabaseUnload
            }, concrete.Factory);

            if (preventUnload.ConnectionMode != DbMode.PreventDatabaseUnload)
            {
                throw new InvalidOperationException(
                    $"DbMode.SentinelPreventsUnload: requested PreventDatabaseUnload resolved to {preventUnload.ConnectionMode}.");
            }

            pinned.Add(await MeasureColdRoundTripAsync(probeSql));

            var sentinels = preventUnload.GetSentinelSnapshot();
            if (sentinels.Count == 0 || sentinels.Any(sentinel => sentinel.Connection.State != ConnectionState.Open))
            {
                throw new InvalidOperationException(
                    "DbMode.SentinelPreventsUnload: expected every sentinel Open after the idle window, got [" +
                    string.Join(", ", sentinels.Select(sentinel => $"{sentinel.ExecutionType}:{sentinel.Connection.State}")) +
                    "].");
            }
        }

        var unpinnedMedian = Median(unpinned);
        var pinnedMedian = Median(pinned);
        var saved = unpinnedMedian - pinnedMedian;
        var pairsFaster = unpinned.Zip(pinned).Count(pair => pair.Second < pair.First);
        var detected = saved > Math.Max(3.0, unpinnedMedian * 0.15) && pairsFaster * 2 > rounds;

        // Detecting a real cost does NOT mean DbMode.Best should auto-select
        // PreventDatabaseUnload — that's a separate, deliberate policy call (see CLAUDE.md and
        // docs/connection/connection-modes.md). This probe only confirms the cost is real and that
        // PreventDatabaseUnload genuinely mitigates it.
        var message =
            $"  [DbMode] Idle-unload probe for {_context.Product}: cold median without sentinel={unpinnedMedian:F2}ms, " +
            $"with PreventDatabaseUnload sentinel={pinnedMedian:F2}ms (saved {saved:F2}ms; sentinel faster in " +
            $"{pairsFaster}/{rounds} interleaved pairs; samples: " +
            string.Join("/", unpinned.Select(v => v.ToString("F1"))) + " vs " +
            string.Join("/", pinned.Select(v => v.ToString("F1"))) + ") — ";

        CheckOk("DbMode.SentinelPreventsUnload", message + (detected
            ? "unload cost PREVENTED by the sentinel"
            : "no unload cost distinguishable from reconnect cost; sentinels verified Open"));
    }

    private async Task<double> MeasureColdRoundTripAsync(string probeSql)
    {
        ClearProviderPoolForIdleUnloadProbe();
        await Task.Delay(TimeSpan.FromSeconds(3));

        var sw = Stopwatch.StartNew();
        await using (var container = _context.CreateSqlContainer(probeSql))
        {
            await container.ExecuteScalarOrNullAsync<int>();
        }

        sw.Stop();
        return sw.Elapsed.TotalMilliseconds;
    }

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }
}
