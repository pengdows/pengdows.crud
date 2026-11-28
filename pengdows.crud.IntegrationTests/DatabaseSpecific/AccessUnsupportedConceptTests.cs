using pengdows.crud.enums;
using pengdows.crud.IntegrationTests.Infrastructure;
using Xunit.Abstractions;

namespace pengdows.crud.IntegrationTests.DatabaseSpecific;

/// <summary>
/// The workbook marks fifteen Access concepts "?" (unverified). Access has no column type for any of them, and this test pins that on
/// the live ACE provider: every spelling a database that has the concept uses is refused by CREATE TABLE, so a column of that concept
/// cannot be declared. Where a column of the same shape is wanted, the text or binary column that holds it is round-tripped instead
/// (IP address and CIDR as TEXT).
/// </summary>
[Collection("IntegrationTests")]
public sealed class AccessUnsupportedConceptTests : DatabaseTestBase
{
    public AccessUnsupportedConceptTests(ITestOutputHelper output, IntegrationTestFixture fixture) : base(output, fixture)
    {
    }

    protected override IEnumerable<SupportedDatabase> GetSupportedProviders() =>
        base.GetSupportedProviders().Where(p => p == SupportedDatabase.Access).ToArray();

    /// <summary>Worklist id, concept, and the spellings other databases use for it.</summary>
    public static IEnumerable<object[]> Concepts() => new[]
    {
        new object[] { "A26", "set-valued enum", "ENUM('a','b')|SET('a','b')" },
        new object[] { "A42", "generic interval", "INTERVAL|INTERVAL YEAR TO MONTH|INTERVAL DAY TO SECOND" },
        new object[] { "A45", "object identifier / OID", "OID|REGCLASS|ROWID" },
        new object[] { "A46", "transaction ID", "XID|XID8|TXID_SNAPSHOT" },
        new object[] { "A47", "WAL / log position", "PG_LSN|LSN" },
        new object[] { "A53", "IP address", "INET|IPADDRESS|IPV4|IPV6" },
        new object[] { "A54", "IP network / CIDR", "CIDR|INET" },
        new object[] { "A56", "point geometry", "POINT|GEOMETRY|ST_POINT" },
        new object[] { "A57", "line / linestring geometry", "LINESTRING|LINE|ST_LINESTRING" },
        new object[] { "A58", "polygon geometry", "POLYGON|ST_POLYGON" },
        new object[] { "A62", "fixed-length array", "INTEGER ARRAY[3]|ARRAY|INT[3]" },
        new object[] { "A63", "list / multiset / set collection", "MULTISET|LIST|SET" },
        new object[] { "A74", "opaque / special database type", "SQL_VARIANT|ANYDATA|VARIANT|XML" },
        new object[] { "A76", "spatial raster / other extensions", "RASTER|GEOGRAPHY|TSVECTOR" },
        new object[] { "A77", "cursor / table variable", "CURSOR|TABLE|REFCURSOR" },
    };

    [SkippableTheory]
    [MemberData(nameof(Concepts))]
    public async Task NoSpellingOfTheConcept_CanBeDeclaredAsAColumn(string id, string concept, string spellings)
    {
        await RunTestAgainstProviderAsync(SupportedDatabase.Access, async context =>
        {
            var accepted = new List<string>();
            var n = 0;
            foreach (var spelling in spellings.Split('|'))
            {
                n++;
                var table = IntegrationObjectNameHelper.Table(context, $"unsupported_{id}_{n}");
                try
                {
                    await using var create = context.CreateSqlContainer($"CREATE TABLE {table} (v {spelling})");
                    await create.ExecuteNonQueryAsync();
                    accepted.Add(spelling);
                    await using var drop = context.CreateSqlContainer($"DROP TABLE {table}");
                    await drop.ExecuteNonQueryAsync();
                }
                catch (Exception)
                {
                    // refused: what is expected
                }
            }

            Assert.True(accepted.Count == 0,
                $"{id} {concept}: ACE accepted {string.Join(", ", accepted)} as a column type; the concept is supported after all.");
        });
    }

    [SkippableFact]
    public async Task IpAddressAndCidr_AreHeldInATextColumn()
    {
        await RunTestAgainstProviderAsync(SupportedDatabase.Access, async context =>
        {
            var table = IntegrationObjectNameHelper.Table(context, "access_ip_text");
            try
            {
                await using (var drop = context.CreateSqlContainer($"DROP TABLE {table}"))
                {
                    await drop.ExecuteNonQueryAsync();
                }
            }
            catch (Exception)
            {
                // not there
            }

            await using (var create = context.CreateSqlContainer($"CREATE TABLE {table} (id INTEGER PRIMARY KEY, ip TEXT(45), net TEXT(49))"))
            {
                await create.ExecuteNonQueryAsync();
            }

            await using (var insert = context.CreateSqlContainer($"INSERT INTO {table} VALUES (1, '192.168.1.10', '10.0.0.0/8')"))
            {
                await insert.ExecuteNonQueryAsync();
            }

            await using var ip = context.CreateSqlContainer($"SELECT ip FROM {table} WHERE id = 1");
            await using var net = context.CreateSqlContainer($"SELECT net FROM {table} WHERE id = 1");
            Assert.Equal("192.168.1.10", await ip.ExecuteScalarOrNullAsync<string>());
            Assert.Equal("10.0.0.0/8", await net.ExecuteScalarOrNullAsync<string>());

            await using var cleanup = context.CreateSqlContainer($"DROP TABLE {table}");
            await cleanup.ExecuteNonQueryAsync();
        });
    }
}
