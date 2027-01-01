using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Oracle.ManagedDataAccess.Client;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using pengdows.crud.IntegrationTests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace pengdows.crud.IntegrationTests.DatabaseSpecific;

/// <summary>
/// Checks against a live Oracle server what V$SESSION.MODULE actually reports for read-pool and
/// write-pool sessions. The -ro / -rw suffix is the only thing that tells the two pools apart there.
/// </summary>
[Collection("IntegrationTests")]
public class OracleSessionModuleTests : DatabaseTestBase
{
    private const string ModuleSql =
        "SELECT MODULE FROM V$SESSION WHERE SID = SYS_CONTEXT('USERENV', 'SID')";

    public OracleSessionModuleTests(ITestOutputHelper output, IntegrationTestFixture fixture)
        : base(output, fixture)
    {
    }

    protected override IEnumerable<SupportedDatabase> GetSupportedProviders() =>
        base.GetSupportedProviders().Where(p => p == SupportedDatabase.Oracle);

    [SkippableFact]
    public async Task ReadAndWritePools_ReportDistinctModule_ForLongApplicationName()
    {
        await RunTestAgainstProviderAsync(SupportedDatabase.Oracle, async context =>
        {
            var rawCs = ((DatabaseContext)context).RawConnectionString;
            var cfg = new DatabaseContextConfiguration
            {
                ConnectionString = rawCs,
                ApplicationName = new string('A', 46),
                DbMode = DbMode.Standard,
                ReadWriteMode = ReadWriteMode.ReadWrite
            };

            await using var ctx = new DatabaseContext(cfg, OracleClientFactory.Instance);

            await using var readSc = ctx.CreateSqlContainer(ModuleSql);
            var readModule = await readSc.ExecuteScalarRequiredAsync<string>(ExecutionType.Read);

            await using var writeSc = ctx.CreateSqlContainer(ModuleSql);
            var writeModule = await writeSc.ExecuteScalarRequiredAsync<string>(ExecutionType.Write);

            Output.WriteLine($"read MODULE='{readModule}' write MODULE='{writeModule}'");
            Assert.EndsWith("-ro", readModule);
            Assert.EndsWith("-rw", writeModule);
            Assert.NotEqual(readModule, writeModule);
        });
    }
}
