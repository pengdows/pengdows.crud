using System;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using Xunit;

namespace pengdows.crud.Tests.Removals3_0;

/// <summary>
/// 3.0 drops System.Data.SQLite support. Connecting through it must fail loudly at construction and name the
/// supported provider, never fall through silently to the Microsoft.Data.Sqlite behaviour.
/// </summary>
public class SystemDataSqliteRemovedIn3_0Tests
{
    [Fact]
    public void SystemDataSqliteProvider_IsRejectedAtConstruction_WithAMigrationMessage()
    {
        var factory = new System.Data.SQLite.LegacySystemDataSqliteFactory();
        var config = new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=test.db;EmulatedProduct=Sqlite",
            DbMode = DbMode.Standard,
            ReadWriteMode = ReadWriteMode.ReadWrite
        };

        var ex = Assert.Throws<NotSupportedException>(() => new DatabaseContext(config, factory));

        Assert.Contains("System.Data.SQLite", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Microsoft.Data.Sqlite", ex.Message, StringComparison.Ordinal);
    }
}
