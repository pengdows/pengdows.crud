using System.Data;
using System;
using System.Linq;
using System.Threading.Tasks;
using pengdows.crud.attributes;
using pengdows.crud.configuration;
using pengdows.crud.enums;
using pengdows.crud.fakeDb;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// Which connection serves each statement of a versioned update when a read-only (replica) connection string is
/// configured. The version pre-read must use the writer: a replica read can be stale under replication lag.
/// </summary>
public sealed class VersionedUpdateReadRoutingTests
{
    private const string WriterCs = "writer";
    private const string ReaderCs = "reader";

    [Table("routed_rows")]
    public sealed class Row
    {
        [Id(true)] [Column("id", DbType.Int64)] public long Id { get; set; }
        [Version] [Column("version", DbType.Int32)] public int Version { get; set; }
        [Column("name", DbType.String)] public string Name { get; set; } = "";
    }

    private static (fakeDbFactory Factory, DatabaseContext Context) Create()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite) { EnableDataPersistence = true };
        var context = new DatabaseContext(new DatabaseContextConfiguration
        {
            ConnectionString = "Data Source=writer;EmulatedProduct=Sqlite",
            ReadOnlyConnectionString = "Data Source=reader;EmulatedProduct=Sqlite",
            DbMode = DbMode.Standard
        }, factory);
        return (factory, context);
    }

    private static int Reads(fakeDbFactory f, string cs) =>
        f.CreatedConnections.Where(c => c.ConnectionString.Contains(cs, StringComparison.OrdinalIgnoreCase)).Sum(c => c.ExecutedReaderCommands.Count);

    private static int Writes(fakeDbFactory f, string cs) =>
        f.CreatedConnections.Where(c => c.ConnectionString.Contains(cs, StringComparison.OrdinalIgnoreCase)).Sum(c => c.ExecutedNonQueryCommands.Count);

    [Fact]
    public async Task VersionPreRead_OfAnUpdate_GoesToTheWriter_NotTheReplica()
    {
        var (factory, context) = Create();
        await using var _ = context;
        var gateway = new TableGateway<Row, long>(context);
        await gateway.CreateAsync(new Row { Id = 1, Name = "first" });
        var row = await gateway.RetrieveOneAsync(1L);
        Assert.NotNull(row);

        var readerBefore = Reads(factory, ReaderCs);
        var writerBefore = Reads(factory, WriterCs);
        row!.Name = "second";
        await gateway.UpdateAsync(row);

        var preReadsOnReplica = Reads(factory, ReaderCs) - readerBefore;
        var preReadsOnWriter = Reads(factory, WriterCs) - writerBefore;
        Assert.Equal(0, preReadsOnReplica);
        Assert.Equal(1, preReadsOnWriter);
    }
}
