using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using pengdows.crud.fakeDb;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// An unnamed parameter (AddParameterWithValue(DbType, value)) must get a name the provider accepts.
/// SQL Server rejects a 128-character parameter name, so a generated name must be strictly shorter than 128.
/// </summary>
public sealed class UnnamedParameterNameLengthTests
{
    private static DatabaseContext CreateContext(SupportedDatabase db)
    {
        var factory = new fakeDbFactory(db);
        return new DatabaseContext(new DatabaseContextConfiguration
        {
            ConnectionString = $"Data Source=test;EmulatedProduct={db}",
            DbMode = DbMode.SingleConnection
        }, factory);
    }

    [Fact]
    public async Task UnnamedParameter_OnSqlServer_GetsANameWithinTheProviderLimit()
    {
        await using var context = CreateContext(SupportedDatabase.SqlServer);
        await using var container = context.CreateSqlContainer("SELECT @p");

        var parameter = container.AddParameterWithValue(DbType.String, "%widget%");

        // SQL Server rejects a 128-character name (SqlParameter.ParameterName: "exceeds the limit of 128"),
        // so the generated name must be strictly shorter than 128.
        Assert.True(parameter.ParameterName.Length < 128,
            $"generated parameter name is {parameter.ParameterName.Length} characters; SQL Server rejects 128 and above");
    }
}
