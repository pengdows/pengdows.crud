using System;
using System.Linq;
using pengdows.crud.enums;
using pengdows.crud.fakeDb;
using Xunit;

namespace pengdows.crud.Tests.FakeDbDatasets;

/// <summary>
/// A recorded result set (a dataset) must survive its JSON form and read back through fakeDb with the same
/// column metadata and the same typed values the database reported.
/// </summary>
public class FakeDbDatasetReplayTests
{
    private static readonly Guid SampleGuid = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    private static fakeDbDataset SampleDataset() => new(
        Product: "PostgreSql",
        ProductVersion: "16.4",
        Columns: new[]
        {
            new fakeDbColumn("id", typeof(int), "int4"),
            new fakeDbColumn("name", typeof(string), "text"),
            new fakeDbColumn("amount", typeof(decimal), "numeric") { NumericPrecision = 10, NumericScale = 2 },
            new fakeDbColumn("at", typeof(DateTimeOffset), "timestamptz"),
            new fakeDbColumn("ident", typeof(Guid), "uuid"),
            new fakeDbColumn("blob", typeof(byte[]), "bytea"),
            new fakeDbColumn("note", typeof(string), "text"),
        },
        Rows: new object?[][]
        {
            new object?[]
            {
                1, "a", 12.50m, new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)),
                SampleGuid, new byte[] { 1, 2, 3 }, null,
            },
        });

    [Fact]
    public void Dataset_Json_RoundTrip_PreservesColumnsAndTypedValues()
    {
        var original = SampleDataset();

        var restored = fakeDbDataset.FromJson(original.ToJson());

        Assert.Equal("PostgreSql", restored.Product);
        Assert.Equal("16.4", restored.ProductVersion);
        Assert.Equal(original.Columns, restored.Columns);
        Assert.Single(restored.Rows);

        var row = restored.Rows[0];
        Assert.Equal(1, row[0]);
        Assert.Equal("a", row[1]);
        Assert.Equal(12.50m, row[2]);
        Assert.Equal(12.50m.ToString(), ((decimal)row[2]!).ToString());   // scale survives: "12.50"
        Assert.Equal(new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)), row[3]);
        Assert.Equal(TimeSpan.FromHours(2), ((DateTimeOffset)row[3]!).Offset);  // offset survives
        Assert.Equal(SampleGuid, row[4]);
        Assert.Equal(new byte[] { 1, 2, 3 }, (byte[])row[5]!);
        Assert.Null(row[6]);
    }

    [Fact]
    public void Dataset_ReadsBackThroughFakeDbCommand_WithProviderMetadataAndTypedValues()
    {
        var restored = fakeDbDataset.FromJson(SampleDataset().ToJson());
        var factory = new fakeDbFactory(SupportedDatabase.PostgreSql);
        using var connection = (fakeDbConnection)factory.CreateConnection();
        connection.ConnectionString = "Data Source=dataset-replay";
        connection.EnqueueReaderResult(restored.CreateReader());
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "select * from sample";
        using var reader = command.ExecuteReader();

        Assert.Equal(7, reader.FieldCount);
        Assert.Equal("int4", reader.GetDataTypeName(0));
        Assert.Equal(typeof(decimal), reader.GetFieldType(2));
        Assert.Equal(typeof(DateTimeOffset), reader.GetFieldType(3));

        Assert.True(reader.Read());
        Assert.Equal(1, reader.GetValue(0));
        Assert.Equal(12.50m, reader.GetValue(2));
        Assert.Equal(new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)), reader.GetValue(3));
        Assert.Equal(SampleGuid, reader.GetValue(4));
        Assert.True(reader.IsDBNull(6));
        Assert.False(reader.Read());
    }

    [Fact]
    public void Dataset_FromJson_RejectsAValueWhoseTypeIsNotRecorded()
    {
        const string json = """
        {"product":"PostgreSql","productVersion":"16.4",
         "columns":[{"name":"x","fieldType":"System.Int32","dataTypeName":"int4"}],
         "rows":[[{"type":"System.Uri","value":"http://example.invalid"}]]}
        """;

        var ex = Assert.Throws<FormatException>(() => fakeDbDataset.FromJson(json));
        Assert.Contains("System.Uri", ex.Message);
    }
}
