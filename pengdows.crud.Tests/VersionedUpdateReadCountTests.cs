using System.Data;
using System.Threading.Tasks;
using pengdows.crud.attributes;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using pengdows.crud.fakeDb;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// CLAUDE.md states: a versioned UpdateAsync on TableGateway first reads the row by its [Id] (one extra SELECT),
/// so the load-to-write window contains that read. This test counts what the gateway sends.
/// </summary>
public sealed class VersionedUpdateReadCountTests
{
    [Table("versioned_rows")]
    public sealed class Row
    {
        [Id(true)] [Column("id", DbType.Int64)] public long Id { get; set; }
        [Version] [Column("version", DbType.Int32)] public int Version { get; set; }
        [Column("name", DbType.String)] public string Name { get; set; } = "";
    }

    [Fact]
    public async Task VersionedUpdate_ReadsTheRowOnce_BeforeWriting()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite) { EnableDataPersistence = true };
        var exec = new fakeDbConnection { EmulatedProduct = SupportedDatabase.Sqlite };
        factory.Connections.Add(exec);
        var context = new DatabaseContext(new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=test;EmulatedProduct=Sqlite",
            DbMode = DbMode.SingleConnection
        }, factory);
        await using var _ = context;

        var gateway = new TableGateway<Row, long>(context);
        await gateway.CreateAsync(new Row { Id = 1, Name = "first" });
        var row = await gateway.RetrieveOneAsync(1L);
        Assert.NotNull(row);

        exec.ExecutedReaderCommands.Clear();
        exec.ExecutedNonQueryCommands.Clear();
        row!.Name = "second";
        var affected = await gateway.UpdateAsync(row);

        var readsDuringUpdate = exec.ExecutedReaderCommands.Count;
        var writesDuringUpdate = exec.ExecutedNonQueryCommands.Count;
        Assert.Equal(1, affected);
        Assert.Equal(1, writesDuringUpdate);
        Assert.Equal(1, readsDuringUpdate);
    }
}
