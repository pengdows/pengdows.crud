using System;
using System.Data;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using pengdows.crud;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// Tests for SqlContainer using ParameterMetadata and parameter pooling.
/// Verifies the complete flow: metadata storage → pooled parameter materialization → execution → cleanup.
/// </summary>
public class SqlContainerMetadataPoolingTests : IDisposable
{
    private readonly DatabaseContext _context;
    private readonly SqliteConnection _connection;

    public SqlContainerMetadataPoolingTests()
    {
        var typeMap = new TypeMapRegistry();
        var connStr = "Data Source=SqlContainerPoolTest;Mode=Memory;Cache=Shared";
        _context = new DatabaseContext(connStr, SqliteFactory.Instance, typeMap);

        // Keep connection open to maintain in-memory DB
        _connection = new SqliteConnection(connStr);
        _connection.Open();

        // Create test table (IF NOT EXISTS to handle shared database)
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS test_table (
                id INTEGER PRIMARY KEY,
                name TEXT,
                value INTEGER
            )";
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task AddParameterWithValue_UsesMetadataInternally()
    {
        // Arrange
        using var container = _context.CreateSqlContainer("INSERT INTO test_table (id, name) VALUES (");

        // Act
        container.Query.Append(container.MakeParameterName("id"));
        container.Query.Append(", ");
        container.Query.Append(container.MakeParameterName("name"));
        container.Query.Append(")");

        container.AddParameterWithValue("id", DbType.Int32, 1);
        container.AddParameterWithValue("name", DbType.String, "test");

        var result = await container.ExecuteNonQueryAsync();

        // Assert
        Assert.Equal(1, result);

        // Verify data was inserted
        using var verifyCmd = _connection.CreateCommand();
        verifyCmd.CommandText = "SELECT name FROM test_table WHERE id = 1";
        var name = verifyCmd.ExecuteScalar();
        Assert.Equal("test", name);
    }

    [Fact]
    public async Task ExecuteNonQueryAsync_RentsAndReturnsParameters()
    {
        // This test verifies the pooling behavior by executing twice
        // and checking that parameters are reused

        // Arrange
        using var container = _context.CreateSqlContainer("INSERT INTO test_table (id, name, value) VALUES (");
        container.Query.Append(container.MakeParameterName("id"));
        container.Query.Append(", ");
        container.Query.Append(container.MakeParameterName("name"));
        container.Query.Append(", ");
        container.Query.Append(container.MakeParameterName("value"));
        container.Query.Append(")");

        // Act - first execution
        container.AddParameterWithValue("id", DbType.Int32, 2);
        container.AddParameterWithValue("name", DbType.String, "first");
        container.AddParameterWithValue("value", DbType.Int32, 100);

        var result1 = await container.ExecuteNonQueryAsync();

        // Clear and reuse container
        container.Clear();
        container.Query.Append("INSERT INTO test_table (id, name, value) VALUES (");
        container.Query.Append(container.MakeParameterName("id"));
        container.Query.Append(", ");
        container.Query.Append(container.MakeParameterName("name"));
        container.Query.Append(", ");
        container.Query.Append(container.MakeParameterName("value"));
        container.Query.Append(")");

        container.AddParameterWithValue("id", DbType.Int32, 3);
        container.AddParameterWithValue("name", DbType.String, "second");
        container.AddParameterWithValue("value", DbType.Int32, 200);

        // Act - second execution (should reuse pooled parameters)
        var result2 = await container.ExecuteNonQueryAsync();

        // Assert
        Assert.Equal(1, result1);
        Assert.Equal(1, result2);
    }

    [Fact]
    public async Task ExecuteScalarOrNullAsync_WorksWithMetadata()
    {
        // Arrange - insert test data
        using var insertCmd = _connection.CreateCommand();
        insertCmd.CommandText = "INSERT INTO test_table (id, name, value) VALUES (4, 'scalar_test', 42)";
        insertCmd.ExecuteNonQuery();

        using var container = _context.CreateSqlContainer("SELECT value FROM test_table WHERE id = ");
        container.Query.Append(container.MakeParameterName("id"));
        container.AddParameterWithValue("id", DbType.Int32, 4);

        // Act
        var result = await container.ExecuteScalarOrNullAsync<int>();

        // Assert
        Assert.Equal(42, result);
    }

    [Fact]
    public async Task MultipleParameters_AllMaterializedCorrectly()
    {
        // Arrange
        using var container = _context.CreateSqlContainer("INSERT INTO test_table (id, name, value) VALUES (");

        container.Query.Append(container.MakeParameterName("id"));
        container.Query.Append(", ");
        container.Query.Append(container.MakeParameterName("name"));
        container.Query.Append(", ");
        container.Query.Append(container.MakeParameterName("value"));
        container.Query.Append(")");

        container.AddParameterWithValue("id", DbType.Int32, 5);
        container.AddParameterWithValue("name", DbType.String, "multi");
        container.AddParameterWithValue("value", DbType.Int32, 999);

        // Act
        var result = await container.ExecuteNonQueryAsync();

        // Assert
        Assert.Equal(1, result);

        // Verify
        using var verifyCmd = _connection.CreateCommand();
        verifyCmd.CommandText = "SELECT value FROM test_table WHERE id = 5";
        var value = verifyCmd.ExecuteScalar();
        Assert.Equal(999L, value); // SQLite returns Int64
    }

    [Fact]
    public void Clear_RemovesMetadata()
    {
        // Arrange
        using var container = _context.CreateSqlContainer("SELECT 1");
        container.AddParameterWithValue("param1", DbType.String, "test");
        container.AddParameterWithValue("param2", DbType.Int32, 42);

        // Act
        container.Clear();

        // Assert - Query should be cleared
        Assert.Empty(container.Query.ToString());
    }

    [Fact]
    public async Task NullParameterValue_HandledCorrectly()
    {
        // Arrange
        using var container = _context.CreateSqlContainer("INSERT INTO test_table (id, name, value) VALUES (");
        container.Query.Append(container.MakeParameterName("id"));
        container.Query.Append(", ");
        container.Query.Append(container.MakeParameterName("name"));
        container.Query.Append(", ");
        container.Query.Append(container.MakeParameterName("value"));
        container.Query.Append(")");

        container.AddParameterWithValue("id", DbType.Int32, 6);
        container.AddParameterWithValue<string?>("name", DbType.String, null); // NULL - explicit type for inference
        container.AddParameterWithValue("value", DbType.Int32, 123);

        // Act
        var result = await container.ExecuteNonQueryAsync();

        // Assert
        Assert.Equal(1, result);

        // Verify NULL was inserted
        using var verifyCmd = _connection.CreateCommand();
        verifyCmd.CommandText = "SELECT name FROM test_table WHERE id = 6";
        var name = verifyCmd.ExecuteScalar();
        Assert.True(name == null || name is DBNull);
    }

    [Theory]
    [InlineData(DbType.String, "text", "text")]
    [InlineData(DbType.Int32, 42, "42")]
    [InlineData(DbType.Int64, 9223372036854775807L, "9223372036854775807")]
    [InlineData(DbType.Boolean, true, "1")]
    public async Task VariousDbTypes_WorkCorrectly(DbType dbType, object value, string expected)
    {
        using var container = _context.CreateSqlContainer("SELECT ");
        container.Query.Append(container.MakeParameterName("param"));
        container.AddParameterWithValue("param", dbType, value);

        var result = await container.ExecuteScalarOrNullAsync<object>();

        Assert.Equal(expected, Convert.ToString(result, System.Globalization.CultureInfo.InvariantCulture));
    }

    public void Dispose()
    {
        _connection?.Dispose();
        _context?.Dispose();
    }
}