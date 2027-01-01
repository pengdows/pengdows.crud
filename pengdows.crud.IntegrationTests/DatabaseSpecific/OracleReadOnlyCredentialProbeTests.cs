using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Oracle.ManagedDataAccess.Client;
using pengdows.crud;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using pengdows.crud.exceptions;
using pengdows.crud.infrastructure;
using pengdows.crud.IntegrationTests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace pengdows.crud.IntegrationTests.DatabaseSpecific;

/// <summary>
/// Probes the two database-side read-only layers on a live Oracle:
/// a SELECT-only user is refused by the server (ORA-01031), and a read-only transaction is refused
/// by the server (ORA-01456) and surfaces as the library's read-only violation.
/// </summary>
[Collection("IntegrationTests")]
public class OracleReadOnlyCredentialProbeTests : DatabaseTestBase
{
    private const string RoUser = "PROBE_RO";
    private const string RoPassword = "ProbeRo_1234";
    private const string ProbeTable = "PROBE_RO_TAB";

    public OracleReadOnlyCredentialProbeTests(ITestOutputHelper output, IntegrationTestFixture fixture)
        : base(output, fixture)
    {
    }

    protected override IEnumerable<SupportedDatabase> GetSupportedProviders() =>
        base.GetSupportedProviders().Where(p => p == SupportedDatabase.Oracle);

    [SkippableFact]
    public async Task SelectOnlyUser_WriteIsRefusedByTheDatabase_WithORA01031()
    {
        await RunTestAgainstProviderAsync(SupportedDatabase.Oracle, async adminCtx =>
        {
            await DropProbeObjectsAsync(adminCtx);
            try
            {
                await ExecAsync(adminCtx, $"CREATE USER {RoUser} IDENTIFIED BY {RoPassword}");
                await ExecAsync(adminCtx, $"GRANT CREATE SESSION TO {RoUser}");
                await ExecAsync(adminCtx, $"CREATE TABLE {ProbeTable} (ID NUMBER)");
                await ExecAsync(adminCtx, $"GRANT SELECT ON {ProbeTable} TO {RoUser}");

                await using var roCtx = ContextAs(adminCtx, RoUser, RoPassword);
                // Qualified with the owner: an unqualified name would resolve to the SELECT-only user's own schema.
                await using var sc = roCtx.CreateSqlContainer($"INSERT INTO SYSTEM.{ProbeTable} (ID) VALUES (1)");
                var ex = await Assert.ThrowsAnyAsync<Exception>(async () => await sc.ExecuteNonQueryAsync());

                Output.WriteLine($"select-only write: {ex.GetType().FullName}: {ex.Message}");
                // Oracle 23 reports a missing object privilege as ORA-41900; older releases report ORA-01031.
                Assert.True(ex.ToString().Contains("ORA-41900") || ex.ToString().Contains("ORA-01031"), ex.ToString());
            }
            finally
            {
                await DropProbeObjectsAsync(adminCtx);
            }
        });
    }

    [SkippableFact]
    public async Task ReadOnlyTransaction_WriteIsRefusedByTheDatabase_WithORA01456()
    {
        await RunTestAgainstProviderAsync(SupportedDatabase.Oracle, async adminCtx =>
        {
            await DropProbeObjectsAsync(adminCtx);
            try
            {
                await ExecAsync(adminCtx, $"CREATE TABLE {ProbeTable} (ID NUMBER)");

                // Raw ODP.NET on purpose: the library refuses a write inside a read transaction before the
                // statement reaches the server, so only a raw connection shows the server's own refusal.
                var rawCs = ((DatabaseContext)adminCtx).RawConnectionString;
                using var conn = new OracleConnection(rawCs);
                await conn.OpenAsync();
                // SET TRANSACTION READ ONLY only takes effect inside a transaction: outside one, ODP.NET runs it as a
                // no-op and the insert succeeds (measured 2026-12-20). The library sends it the same way, when a read-only
                // transaction begins (SqlDialect.TryEnterReadOnlyTransaction).
                await using var tx = (OracleTransaction)await conn.BeginTransactionAsync();
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "SET TRANSACTION READ ONLY";
                await cmd.ExecuteNonQueryAsync();
                cmd.CommandText = $"INSERT INTO {ProbeTable} (ID) VALUES (1)";
                var ex = await Assert.ThrowsAsync<OracleException>(async () => await cmd.ExecuteNonQueryAsync());

                Output.WriteLine($"server read-only refusal: ORA-{ex.Number:00000}: {ex.Message}");
                Assert.Equal(1456, ex.Number);
            }
            finally
            {
                await DropProbeObjectsAsync(adminCtx);
            }
        });
    }

    [SkippableFact]
    public async Task ReadOnlyTransaction_LibraryRefusesTheWriteBeforeTheServerSeesIt()
    {
        await RunTestAgainstProviderAsync(SupportedDatabase.Oracle, async adminCtx =>
        {
            await DropProbeObjectsAsync(adminCtx);
            try
            {
                await ExecAsync(adminCtx, $"CREATE TABLE {ProbeTable} (ID NUMBER)");

                await using var tx = await adminCtx.BeginTransactionAsync(IsolationProfile.SafeNonBlockingReads,
                    ExecutionType.Read);
                await using var sc = tx.CreateSqlContainer($"INSERT INTO {ProbeTable} (ID) VALUES (1)");
                var ex = await Assert.ThrowsAnyAsync<Exception>(async () => await sc.ExecuteNonQueryAsync());

                Output.WriteLine($"library read-only refusal: {ex.GetType().FullName}: {ex.Message}");
                Assert.IsAssignableFrom<IReadOnlyViolation>(ex);
                Assert.DoesNotContain("ORA-", ex.Message);
            }
            finally
            {
                await DropProbeObjectsAsync(adminCtx);
            }
        });
    }

    private static async Task ExecAsync(IDatabaseContext ctx, string sql)
    {
        await using var sc = ctx.CreateSqlContainer(sql);
        await sc.ExecuteNonQueryAsync();
    }

    // Idempotent cleanup: a missing user or table is not an error.
    private static async Task DropProbeObjectsAsync(IDatabaseContext ctx)
    {
        await ExecAsync(ctx, $"BEGIN EXECUTE IMMEDIATE 'DROP USER {RoUser} CASCADE'; EXCEPTION WHEN OTHERS THEN NULL; END;");
        await ExecAsync(ctx, $"BEGIN EXECUTE IMMEDIATE 'DROP TABLE {ProbeTable}'; EXCEPTION WHEN OTHERS THEN NULL; END;");
    }

    private static DatabaseContext ContextAs(IDatabaseContext adminCtx, string user, string password)
    {
        var builder = new DbConnectionStringBuilder
        {
            ConnectionString = ((DatabaseContext)adminCtx).RawConnectionString
        };
        builder["User Id"] = user;
        builder["Password"] = password;
        return new DatabaseContext(new DatabaseContextConfiguration
        {
            ConnectionString = builder.ConnectionString,
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        }, OracleClientFactory.Instance);
    }
}
