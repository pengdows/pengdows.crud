using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using pengdows.crud.enums;
using pengdows.crud.IntegrationTests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace pengdows.crud.IntegrationTests.Core;

/// <summary>
/// Runs the public SQL fragments on <c>ISqlDialect</c> against real servers. The unit tests pin their text; only a server
/// can show that it accepts them, that the time is UTC, and that skip-locked skips.
/// </summary>
[Collection("IntegrationTests")]
public class PortableSqlFragmentIntegrationTests : DatabaseTestBase
{
    private const string LockTable = "skip_locked_probe";
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);

    // The databases whose session (or, for FlatFile, whose process) time zone moves CURRENT_TIMESTAMP. Db2 and SAP HANA have
    // only the server's; their containers run in America/Denver, so CurrentUtcTimestamp_WithTheTableLessSuffix_RunsAndIsNow
    // covers them. SingleStore accepts SET time_zone and ignores it, so there this shows only that the expression runs.
    // Each list is written out in full: IntegrationTargetPinTests does not follow one list into another.
    private static readonly SupportedDatabase[] UtcExpressionProviders =
        DatabaseFamilies.PostgreSql
            .Concat(DatabaseFamilies.MySql)
            .Append(SupportedDatabase.Firebird)
            .Append(SupportedDatabase.DuckDB)
            .Append(SupportedDatabase.FlatFile)
            .ToArray();

    // CockroachDB and YugabyteDB report no skip-locked, so there is nothing of theirs to check here.
    private static readonly SupportedDatabase[] SkipLockedProviders =
        DatabaseFamilies.PostgreSql.Except(new[] { SupportedDatabase.CockroachDb, SupportedDatabase.YugabyteDb })
            .Append(SupportedDatabase.SqlServer)
            .ToArray();

    public PortableSqlFragmentIntegrationTests(ITestOutputHelper output, IntegrationTestFixture fixture)
        : base(output, fixture)
    {
    }

    [SkippableFact]
    public async Task CurrentUtcTimestamp_WithTheTableLessSuffix_RunsAndIsNow()
    {
        await RunTestAgainstAllProvidersAsync(async (_, context) => await AssertServerTimeIsUtcNowAsync(context));
    }

    // The containers run in UTC, where local time would pass for UTC. A session in another time zone tells them apart.
    [SkippableFact]
    public async Task CurrentUtcTimestamp_IsUtc_WhenTheSessionTimeZoneIsNot()
    {
        await RunTestAgainstProvidersAsync(
            UtcExpressionProviders,
            async (provider, context) =>
            {
                if (provider == SupportedDatabase.FlatFile)
                {
                    await AssertServerTimeIsUtcNowAsync(context);
                    return;
                }

                var (set, reset) = SessionTimeZoneSql(provider);
                await using var tx = await context.BeginTransactionAsync();
                await ExecuteAsync(tx, set);
                try
                {
                    await AssertServerTimeIsUtcNowAsync(tx);
                }
                finally
                {
                    // The connection goes back to the pool.
                    await ExecuteAsync(tx, reset);
                }

                await tx.CommitAsync();
            });
    }

    [SkippableFact]
    public async Task SkipLocked_ReturnsOnlyTheRowsAnotherSessionHasNotLocked()
    {
        await RunTestAgainstProvidersAsync(
            SkipLockedProviders,
            async (_, context) =>
            {
                await DropTableIfExistsAsync(context, LockTable);
                await ExecuteAsync(context, $"CREATE TABLE {LockTable} (id INT NOT NULL PRIMARY KEY)");
                try
                {
                    await ExecuteAsync(context, $"INSERT INTO {LockTable} (id) VALUES (1)");
                    await ExecuteAsync(context, $"INSERT INTO {LockTable} (id) VALUES (2)");

                    await using (var holder = await context.BeginTransactionAsync(IsolationLevel.ReadCommitted))
                    {
                        Assert.Equal(new[] { 1 }, await ClaimAsync(holder, " WHERE id = 1"));

                        await using var other = await context.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                        Assert.Equal(new[] { 2 }, await ClaimAsync(other, string.Empty));
                        await other.RollbackAsync();
                        await holder.RollbackAsync();
                    }

                    await using var after = await context.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    Assert.Equal(new[] { 1, 2 }, await ClaimAsync(after, string.Empty));
                    await after.RollbackAsync();
                }
                finally
                {
                    await DropTableIfExistsAsync(context, LockTable);
                }
            });
    }

    private static async Task<List<int>> ClaimAsync(IDatabaseContext context, string where)
    {
        var dialect = context.Dialect;
        Assert.True(dialect.SkipLockedTableHint is not null || dialect.SkipLockedClause is not null);

        await using var sc = context.CreateSqlContainer(
            $"SELECT id FROM {LockTable}{dialect.SkipLockedTableHint}{where} ORDER BY id{dialect.SkipLockedClause}");
        // Without skip-locked this waits on the other session's lock, so a regression fails here instead of hanging.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ids = new List<int>();
        await using var reader = await sc.ExecuteReaderAsync(ExecutionType.Write, CommandType.Text, timeout.Token);
        while (await reader.ReadAsync(timeout.Token))
        {
            ids.Add(reader.GetInt32(0));
        }

        return ids;
    }

    private async Task AssertServerTimeIsUtcNowAsync(IDatabaseContext context)
    {
        var dialect = context.Dialect;
        await using var sc = context.CreateSqlContainer(
            "SELECT " + AsStored(context.Product, dialect.CurrentUtcTimestampExpression) + dialect.SelectWithoutTableSuffix);

        var server = await sc.ExecuteScalarRequiredAsync<DateTime>();
        // Access has no UTC function: ISqlDialect documents its expression as local time.
        var now = context.Product == SupportedDatabase.Access ? DateTime.Now : DateTime.UtcNow;

        Output.WriteLine($"{context.Product}: {server:O} ({server.Kind}), expected {now:O}");
        Assert.InRange(server.Ticks, (now - ClockTolerance).Ticks, (now + ClockTolerance).Ticks);
    }

    // What a column without a time zone would hold. Read directly, a zoned value reaches the client as the right instant even
    // when the wall-clock time it would store is local, so the test would pass on the defect.
    private static string AsStored(SupportedDatabase provider, string expression) => provider switch
    {
        var p when DatabaseFamilies.PostgreSql.Contains(p) => $"CAST({expression} AS TIMESTAMP)",
        SupportedDatabase.DuckDB => $"CAST({expression} AS TIMESTAMP)",
        SupportedDatabase.FlatFile => $"CAST({expression} AS VARCHAR(40))",
        _ => expression
    };

    private static (string Set, string Reset) SessionTimeZoneSql(SupportedDatabase provider) => provider switch
    {
        var p when DatabaseFamilies.PostgreSql.Contains(p) =>
            ("SET LOCAL TIME ZONE 'America/Denver'", "SET LOCAL TIME ZONE DEFAULT"),
        SupportedDatabase.DuckDB => ("SET TimeZone = 'America/Denver'", "RESET TimeZone"),
        SupportedDatabase.Firebird => ("SET TIME ZONE '-03:30'", "SET TIME ZONE LOCAL"),
        _ => ("SET time_zone = '-07:00'", "SET time_zone = @@global.time_zone")
    };

    private static async Task ExecuteAsync(IDatabaseContext context, string sql)
    {
        await using var sc = context.CreateSqlContainer(sql);
        await sc.ExecuteNonQueryAsync();
    }
}
