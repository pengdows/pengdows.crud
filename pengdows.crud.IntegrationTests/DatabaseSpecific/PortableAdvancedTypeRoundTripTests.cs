using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using pengdows.crud.attributes;
using pengdows.crud.enums;
using pengdows.crud.IntegrationTests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace pengdows.crud.IntegrationTests.DatabaseSpecific;

[Collection("IntegrationTests")]
public sealed class PortableAdvancedTypeRoundTripTests : DatabaseTestBase
{
    public PortableAdvancedTypeRoundTripTests(ITestOutputHelper output, IntegrationTestFixture fixture)
        : base(output, fixture) { }

    protected override IEnumerable<SupportedDatabase> GetSupportedProviders() =>
        // TYPE-004: every database. Both families come whole (Aurora included); SAP HANA, InterBase, Snowflake and
        // Aurora are opt-in (see IntegrationTestConfiguration) and run only when enabled.
        DatabaseFamilies.PostgreSql.Concat(DatabaseFamilies.MySql).Concat(new[]
        {
            SupportedDatabase.SqlServer, SupportedDatabase.Sqlite, SupportedDatabase.DuckDB,
            SupportedDatabase.Firebird, SupportedDatabase.Db2, SupportedDatabase.Oracle,
            SupportedDatabase.Spanner, SupportedDatabase.SybaseASE, SupportedDatabase.Informix,
            SupportedDatabase.FlatFile, SupportedDatabase.SapHana, SupportedDatabase.InterBase,
            SupportedDatabase.Snowflake, SupportedDatabase.Access
        });

    protected override async Task SetupDatabaseAsync(SupportedDatabase provider, IExecutionContext context)
    {
        // A database kept between runs (InterBase's externally managed container) still has the
        // table from the last run (HARN-011).
        await DropTableIfExistsAsync(context, "portable_advanced_types");

        var sql = provider switch
        {
            SupportedDatabase.SqlServer => "CREATE TABLE [dbo].[portable_advanced_types] ([id] INT NOT NULL PRIMARY KEY, [payload] NVARCHAR(MAX) NOT NULL, [bytes] VARBINARY(MAX) NOT NULL, [content] VARBINARY(MAX) NOT NULL, [notes] NVARCHAR(MAX) NOT NULL)",
            SupportedDatabase.Spanner => "CREATE TABLE portable_advanced_types (id BIGINT PRIMARY KEY, payload JSONB NOT NULL, bytes BYTEA NOT NULL, content BYTEA NOT NULL, notes TEXT NOT NULL)",
            SupportedDatabase.PostgreSql or SupportedDatabase.AuroraPostgreSql or SupportedDatabase.CockroachDb or SupportedDatabase.YugabyteDb => "CREATE TABLE portable_advanced_types (id INT PRIMARY KEY, payload JSONB NOT NULL, bytes BYTEA NOT NULL, content BYTEA NOT NULL, notes TEXT NOT NULL)",
            SupportedDatabase.MySql or SupportedDatabase.AuroraMySql or SupportedDatabase.MariaDb or SupportedDatabase.SingleStore => "CREATE TABLE portable_advanced_types (id INT NOT NULL PRIMARY KEY, payload JSON NOT NULL, bytes LONGBLOB NOT NULL, content LONGBLOB NOT NULL, notes LONGTEXT NOT NULL)",
            SupportedDatabase.TiDb => "CREATE TABLE portable_advanced_types (id INT NOT NULL PRIMARY KEY, payload LONGTEXT NOT NULL, bytes LONGBLOB NOT NULL, content LONGBLOB NOT NULL, notes LONGTEXT NOT NULL)",
            SupportedDatabase.DuckDB => "CREATE TABLE portable_advanced_types (id INTEGER PRIMARY KEY, payload JSON NOT NULL, bytes BLOB NOT NULL, content BLOB NOT NULL, notes VARCHAR NOT NULL)",
            SupportedDatabase.Firebird => "CREATE TABLE \"portable_advanced_types\" (\"id\" INTEGER PRIMARY KEY, \"payload\" BLOB SUB_TYPE TEXT NOT NULL, \"bytes\" BLOB SUB_TYPE BINARY NOT NULL, \"content\" BLOB SUB_TYPE BINARY NOT NULL, \"notes\" BLOB SUB_TYPE TEXT NOT NULL)",
            SupportedDatabase.Db2 => "CREATE TABLE \"portable_advanced_types\" (\"id\" INTEGER NOT NULL PRIMARY KEY, \"payload\" CLOB NOT NULL, \"bytes\" BLOB(1M) NOT NULL, \"content\" BLOB(1M) NOT NULL, \"notes\" CLOB NOT NULL)",
            SupportedDatabase.Oracle => "CREATE TABLE \"portable_advanced_types\" (\"id\" NUMBER(10) PRIMARY KEY, \"payload\" CLOB NOT NULL, \"bytes\" BLOB NOT NULL, \"content\" BLOB NOT NULL, \"notes\" CLOB NOT NULL)",
            SupportedDatabase.SybaseASE => "CREATE TABLE portable_advanced_types (id INT NOT NULL PRIMARY KEY, payload TEXT NOT NULL, bytes VARBINARY(255) NOT NULL, content VARBINARY(255) NOT NULL, notes TEXT NOT NULL)",
            // BYTE, not BLOB: an Informix BLOB (smart large object) rejects a plain binary parameter
            // and needs an sbspace the developer image lacks (see testbed TestProvider.GetBinaryType).
            SupportedDatabase.Informix => "CREATE TABLE portable_advanced_types (id INTEGER NOT NULL PRIMARY KEY, payload LVARCHAR(4000) NOT NULL, bytes BYTE NOT NULL, content BYTE NOT NULL, notes LVARCHAR(4000) NOT NULL)",
            SupportedDatabase.FlatFile => "CREATE TABLE portable_advanced_types (id INTEGER NOT NULL PRIMARY KEY, payload VARCHAR(4000) NOT NULL, bytes BLOB NOT NULL, content BLOB NOT NULL, notes VARCHAR(4000) NOT NULL)",
            SupportedDatabase.SapHana => "CREATE COLUMN TABLE \"portable_advanced_types\" (\"id\" INTEGER PRIMARY KEY, \"payload\" NCLOB NOT NULL, \"bytes\" BLOB NOT NULL, \"content\" BLOB NOT NULL, \"notes\" NCLOB NOT NULL)",
            // InterBase names BLOB subtypes by number only (0 binary, 1 text) (HARN-011).
            SupportedDatabase.InterBase => "CREATE TABLE \"portable_advanced_types\" (\"id\" INTEGER NOT NULL PRIMARY KEY, \"payload\" BLOB SUB_TYPE 1 NOT NULL, \"bytes\" BLOB SUB_TYPE 0 NOT NULL, \"content\" BLOB SUB_TYPE 0 NOT NULL, \"notes\" BLOB SUB_TYPE 1 NOT NULL)",
            SupportedDatabase.Snowflake => "CREATE TABLE \"portable_advanced_types\" (\"id\" INTEGER PRIMARY KEY, \"payload\" VARCHAR NOT NULL, \"bytes\" BINARY NOT NULL, \"content\" BINARY NOT NULL, \"notes\" VARCHAR NOT NULL)",
            // Access has no BLOB or TEXT-for-long-text keyword: MEMO holds the text and LONGBINARY the bytes.
            SupportedDatabase.Access => "CREATE TABLE portable_advanced_types (id INTEGER PRIMARY KEY, payload MEMO NOT NULL, bytes LONGBINARY NOT NULL, content LONGBINARY NOT NULL, notes MEMO NOT NULL)",
            _ => "CREATE TABLE portable_advanced_types (id INTEGER PRIMARY KEY, payload TEXT NOT NULL, bytes BLOB NOT NULL, content BLOB NOT NULL, notes TEXT NOT NULL)"
        };
        await using var table = context.CreateSqlContainer(sql);
        await table.ExecuteNonQueryAsync();
    }

    [SkippableFact]
    public async Task JsonDocumentAndBinary_RoundTripThroughCrudMapper()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            if (provider == SupportedDatabase.TiDb)
            {
                await RoundTripTiDbThroughPortableJsonColumn(context);
                return;
            }

            using var document = JsonDocument.Parse("{\"provider\":\"" + provider + "\",\"enabled\":true}");
            byte[] expectedContent = [9, 8, 7, 6];
            var expected = new PortableAdvancedTypeEntity
            {
                Id = 1,
                Payload = document,
                Bytes = [0, 1, 2, 127, 255],
                Content = new MemoryStream(expectedContent),
                Notes = new StringReader($"streamed notes for {provider}")
            };

            var gateway = new TableGateway<PortableAdvancedTypeEntity, int>(context);
            await gateway.CreateAsync(expected, context);

            var rawTable = provider is SupportedDatabase.Firebird or SupportedDatabase.Oracle or SupportedDatabase.Db2 or SupportedDatabase.SapHana or SupportedDatabase.InterBase or SupportedDatabase.Snowflake
                ? "\"portable_advanced_types\""
                : "portable_advanced_types";
            var rawId = provider is SupportedDatabase.Firebird or SupportedDatabase.Oracle or SupportedDatabase.Db2 or SupportedDatabase.SapHana or SupportedDatabase.InterBase or SupportedDatabase.Snowflake ? "\"id\"" : "id";
            var rawPayload = provider is SupportedDatabase.Firebird or SupportedDatabase.Oracle or SupportedDatabase.Db2 or SupportedDatabase.SapHana or SupportedDatabase.InterBase or SupportedDatabase.Snowflake ? "\"payload\"" : "payload";
            await using (var raw = context.CreateSqlContainer(
                             $"SELECT {rawPayload} FROM {rawTable} WHERE {rawId} = 1"))
            await using (var rawReader = await raw.ExecuteReaderAsync())
            {
                Assert.True(await rawReader.ReadAsync());
                Assert.False(rawReader.IsDBNull(0));
                Output.WriteLine($"{provider} stored payload: {rawReader.GetValue(0)} ({rawReader.GetFieldType(0)})");
            }

            var actual = await gateway.RetrieveOneAsync(expected.Id, context);

            Assert.NotNull(actual);
            Assert.NotNull(actual!.Payload);
            Assert.True(JsonNode.DeepEquals(
                JsonNode.Parse(expected.Payload.RootElement.GetRawText()),
                JsonNode.Parse(actual.Payload.RootElement.GetRawText())),
                $"Actual JSON: {actual.Payload.RootElement.GetRawText()}");
            Assert.Equal(expected.Bytes, actual.Bytes);
            Assert.NotNull(actual.Content);
            await using (actual.Content)
            {
                using var content = new MemoryStream();
                await actual.Content.CopyToAsync(content);
                Assert.Equal(expectedContent, content.ToArray());
            }

            Assert.NotNull(actual.Notes);
            using (actual.Notes)
            {
                Assert.Equal($"streamed notes for {provider}", await actual.Notes.ReadToEndAsync());
            }
        });
    }

    // DRY-022: a Stream declared DbType.Binary and a TextReader declared DbType.String (the natural
    // declarations) failed to build the gateway's templates; only DbType.Object worked. They now get
    // the dialect's LOB mapping and are sent as their bytes and text, on create and update alike.
    [SkippableFact]
    public async Task StreamAndReader_DeclaredBinaryAndString_RoundTripThroughCreateAndUpdate()
    {
        await RunTestAgainstAllProvidersAsync(async (provider, context) =>
        {
            async Task Write(bool update, byte[] content, string notes)
            {
                if (provider == SupportedDatabase.TiDb)
                {
                    var row = new TiDbDeclaredLobEntity
                    {
                        Id = 2, Payload = "{\"a\":1}", Bytes = [1], Content = new MemoryStream(content), Notes = new StringReader(notes)
                    };
                    var gateway = new TableGateway<TiDbDeclaredLobEntity, int>(context);
                    _ = update ? await gateway.UpdateAsync(row, context) : await gateway.CreateAsync(row, context) ? 1 : 0;
                    return;
                }

                using var document = JsonDocument.Parse("{\"a\":1}");
                var entity = new DeclaredLobEntity
                {
                    Id = 2, Payload = document, Bytes = [1], Content = new MemoryStream(content), Notes = new StringReader(notes)
                };
                var lobs = new TableGateway<DeclaredLobEntity, int>(context);
                _ = update ? await lobs.UpdateAsync(entity, context) : await lobs.CreateAsync(entity, context) ? 1 : 0;
            }

            async Task Expect(string step, byte[] content, string notes)
            {
                // Read back through the DbType.Object entity, whose reads are verified above.
                var (stream, reader) = provider == SupportedDatabase.TiDb
                    ? await new TableGateway<TiDbPortableTypeEntity, int>(context).RetrieveOneAsync(2, context) is { } t
                        ? (t.Content, t.Notes) : default
                    : await new TableGateway<PortableAdvancedTypeEntity, int>(context).RetrieveOneAsync(2, context) is { } e
                        ? (e.Content, e.Notes) : default;
                Assert.True(stream != null && reader != null, $"{step}: no row");
                await using (stream)
                using (reader)
                {
                    using var bytes = new MemoryStream();
                    await stream!.CopyToAsync(bytes);
                    Assert.Equal(content, bytes.ToArray());
                    Assert.Equal(notes, await reader!.ReadToEndAsync());
                }
            }

            await Write(update: false, [5, 4, 3], $"declared notes for {provider}");
            await Expect("create", [5, 4, 3], $"declared notes for {provider}");
            await Write(update: true, [7, 7], "updated");
            await Expect("update", [7, 7], "updated");
        });
    }

    private static async Task RoundTripTiDbThroughPortableJsonColumn(IExecutionContext context)
    {
        var expected = new TiDbPortableTypeEntity
        {
            Id = 1,
            Payload = "{\"provider\":\"TiDb\",\"enabled\":true}",
            Bytes = [0, 1, 2, 127, 255],
            Content = new MemoryStream([9, 8, 7, 6]),
            Notes = new StringReader("streamed notes for TiDb")
        };

        var gateway = new TableGateway<TiDbPortableTypeEntity, int>(context);
        await gateway.CreateAsync(expected, context);

        var actual = await gateway.RetrieveOneAsync(expected.Id, context);

        Assert.NotNull(actual);
        Assert.Equal(expected.Payload, actual!.Payload);
        Assert.Equal(expected.Bytes, actual.Bytes);
        await using (actual.Content)
        {
            using var content = new MemoryStream();
            await actual.Content.CopyToAsync(content);
            Assert.Equal(new byte[] { 9, 8, 7, 6 }, content.ToArray());
        }

        using (actual.Notes)
        {
            Assert.Equal("streamed notes for TiDb", await actual.Notes.ReadToEndAsync());
        }
    }
}

[Table("portable_advanced_types")]
internal sealed class PortableAdvancedTypeEntity
{
    [Id]
    [Column("id", DbType.Int32)]
    public int Id { get; set; }

    // String is the portable JSON transport type; providers with native JSON
    // support still receive their JSON metadata through the dialect.
    [Column("payload", DbType.String)]
    public JsonDocument Payload { get; set; } = null!;

    [Column("bytes", DbType.Binary)]
    public byte[] Bytes { get; set; } = [];

    [Column("content", DbType.Object)]
    public Stream Content { get; set; } = null!;

    [Column("notes", DbType.Object)]
    public TextReader Notes { get; set; } = null!;
}

[Table("portable_advanced_types")]
internal sealed class TiDbPortableTypeEntity
{
    [Id]
    [Column("id", DbType.Int32)]
    public int Id { get; set; }

    [Column("payload", DbType.String)]
    public string Payload { get; set; } = string.Empty;

    [Column("bytes", DbType.Binary)]
    public byte[] Bytes { get; set; } = [];

    [Column("content", DbType.Object)]
    public Stream Content { get; set; } = null!;

    [Column("notes", DbType.Object)]
    public TextReader Notes { get; set; } = null!;
}

[Table("portable_advanced_types")]
internal sealed class DeclaredLobEntity
{
    [Id]
    [Column("id", DbType.Int32)]
    public int Id { get; set; }

    [Column("payload", DbType.String)]
    public JsonDocument Payload { get; set; } = null!;

    [Column("bytes", DbType.Binary)]
    public byte[] Bytes { get; set; } = [];

    [Column("content", DbType.Binary)]
    public Stream Content { get; set; } = null!;

    [Column("notes", DbType.String)]
    public TextReader Notes { get; set; } = null!;
}

[Table("portable_advanced_types")]
internal sealed class TiDbDeclaredLobEntity
{
    [Id]
    [Column("id", DbType.Int32)]
    public int Id { get; set; }

    [Column("payload", DbType.String)]
    public string Payload { get; set; } = string.Empty;

    [Column("bytes", DbType.Binary)]
    public byte[] Bytes { get; set; } = [];

    [Column("content", DbType.Binary)]
    public Stream Content { get; set; } = null!;

    [Column("notes", DbType.String)]
    public TextReader Notes { get; set; } = null!;
}
