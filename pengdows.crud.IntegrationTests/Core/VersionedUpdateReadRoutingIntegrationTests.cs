using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using Npgsql;
using pengdows.crud.attributes;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using pengdows.crud.IntegrationTests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace pengdows.crud.IntegrationTests.Core;

/// <summary>Versioned row used by the routing test. Its table is created on both databases the test uses.</summary>
[Table("routing_versioned")]
public sealed class RoutingVersionedRow
{
    [Id(true)] [Column("id", DbType.Int64)] public long Id { get; set; }
    [Version] [Column("version", DbType.Int32)] public int Version { get; set; }
    [Column("name", DbType.String)] public string Name { get; set; } = "";
}

/// <summary>
/// A versioned UpdateAsync must read its original row from the writer. With a read-only (replica) connection
/// configured, a pre-read from a lagging replica compares the new values against stale data: an unchanged name is
/// left out of the SET clause, so the update silently keeps the newer value. This test makes the replica copy stale
/// on a real PostgreSQL server (a second database, standing in for lagging replica) and checks what is stored.
/// </summary>
[Collection("IntegrationTests")]
public class VersionedUpdateReadRoutingIntegrationTests : DatabaseTestBase
{
    public VersionedUpdateReadRoutingIntegrationTests(ITestOutputHelper output, IntegrationTestFixture fixture)
        : base(output, fixture)
    {
    }

    protected override IEnumerable<SupportedDatabase> GetSupportedProviders() => new[] { SupportedDatabase.PostgreSql };

    protected override async Task SetupDatabaseAsync(SupportedDatabase provider, IExecutionContext context)
    {
        await ExecuteDdlWithTransientRetryAsync(context, "DROP TABLE IF EXISTS routing_versioned");
        await ExecuteDdlWithTransientRetryAsync(context,
            "CREATE TABLE routing_versioned (id BIGINT PRIMARY KEY, version INTEGER NOT NULL, name VARCHAR(100) NOT NULL)");
    }

    [SkippableFact]
    public async Task VersionedUpdate_WithAStaleReadReplica_StoresTheNewNameAndBumpsTheVersion()
    {
        await RunTestAgainstProviderAsync(SupportedDatabase.PostgreSql, async writer =>
        {
            var writerCs = Fixture.GetRawConnectionString(SupportedDatabase.PostgreSql);
            var replicaDb = "routing_replica_" + Guid.NewGuid().ToString("N");
            var replicaCs = WithDatabase(writerCs, replicaDb);

            await ExecuteDdlWithTransientRetryAsync(writer, $"CREATE DATABASE \"{replicaDb}\"");
            try
            {
                await using var replica = new DatabaseContext(replicaCs, NpgsqlFactory.Instance);
                await ExecuteDdlWithTransientRetryAsync(replica,
                    "CREATE TABLE routing_versioned (id BIGINT PRIMARY KEY, version INTEGER NOT NULL, name VARCHAR(100) NOT NULL)");

                // Writer: the row is at version 2 with name "second". Replica: still the old copy, version 1, name "first".
                await ExecuteDdlWithTransientRetryAsync(writer, "INSERT INTO routing_versioned (id, version, name) VALUES (1, 2, 'second')");
                await ExecuteDdlWithTransientRetryAsync(replica, "INSERT INTO routing_versioned (id, version, name) VALUES (1, 1, 'first')");

                // The entity is the writer's current row (version 2, name "second").
                var current = await new TableGateway<RoutingVersionedRow, long>(writer)
                    .RetrieveOneAsync(1L, writer);
                Assert.NotNull(current);
                Assert.Equal(2, current!.Version);

                // Routing context: writes to the writer, reads to the replica.
                await using var routing = new DatabaseContext(writerCs, NpgsqlFactory.Instance, replicaCs);
                var gateway = new TableGateway<RoutingVersionedRow, long>(routing);

                // Set the name to "first", the value the replica holds. Against stale data the name looks unchanged.
                current.Name = "first";
                var rows = await gateway.UpdateAsync(current);

                Assert.Equal(1, rows);
                await using var nameQuery = writer.CreateSqlContainer("SELECT name FROM routing_versioned WHERE id = 1");
                var storedName = await nameQuery.ExecuteScalarRequiredAsync<string>();
                await using var versionQuery = writer.CreateSqlContainer("SELECT version FROM routing_versioned WHERE id = 1");
                var storedVersion = await versionQuery.ExecuteScalarRequiredAsync<int>();
                Assert.Equal("first", storedName);
                Assert.Equal(3, storedVersion);
            }
            finally
            {
                await ExecuteDdlWithTransientRetryAsync(writer,
                    $"DROP DATABASE IF EXISTS \"{replicaDb}\" WITH (FORCE)");
            }
        });
    }

    private static string WithDatabase(string connectionString, string database)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Database = database };
        return builder.ConnectionString;
    }
}
