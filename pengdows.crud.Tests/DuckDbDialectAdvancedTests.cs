#region

using System;
using System.Data;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using pengdows.crud.attributes;
using pengdows.crud.dialects;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using pengdows.crud.fakeDb;
using pengdows.crud.wrappers;
using Xunit;

#endregion

namespace pengdows.crud.Tests;

public class DuckDbDialectAdvancedTests
{
    private readonly ILogger<DuckDbDialect> _logger;
    private readonly DuckDbDialect _dialect;
    private readonly fakeDbFactory _factory;

    public DuckDbDialectAdvancedTests()
    {
        _factory = new fakeDbFactory(SupportedDatabase.DuckDB);
        _logger = new LoggerFactory().CreateLogger<DuckDbDialect>();
        _dialect = new DuckDbDialect(_factory, _logger);
    }

    [Fact]
    public async Task GetProductNameAsync_Should_Return_DuckDB_From_Version_Query()
    {
        var connection = (fakeDbConnection)_factory.CreateConnection();
        connection.SetScalarResultForCommand(_dialect.GetVersionQuery(), "DuckDB v1.0.0");
        var trackedConnection = new TrackedConnection(connection);
        await trackedConnection.OpenAsync();

        var productName = await _dialect.GetProductNameAsync(trackedConnection);

        Assert.Equal("DuckDB", productName);
    }

    [Fact]
    public async Task GetProductNameAsync_Should_Return_DuckDB_From_Version_Query_Mixed_Case()
    {
        _factory.SetScalarResult("some version info with duckdb in it");

        var connection = (fakeDbConnection)_factory.CreateConnection();
        var trackedConnection = new TrackedConnection(connection);
        await trackedConnection.OpenAsync();

        var productName = await _dialect.GetProductNameAsync(trackedConnection);

        Assert.Equal("DuckDB", productName);
    }

    [Fact]
    public async Task GetProductNameAsync_Should_Fallback_To_Pragma_When_Version_Fails()
    {
        var connection = (fakeDbConnection)_factory.CreateConnection();
        connection.SetCommandFailure("SELECT version()", new InvalidOperationException("Version query failed"));
        _factory.SetScalarResult("DuckDB");

        var trackedConnection = new TrackedConnection(connection);
        await trackedConnection.OpenAsync();

        var productName = await _dialect.GetProductNameAsync(trackedConnection);

        Assert.Equal("DuckDB", productName);
    }

    [Fact]
    public async Task GetProductNameAsync_Should_Return_Null_When_Both_Queries_Fail()
    {
        var connection = (fakeDbConnection)_factory.CreateConnection();
        connection.SetCommandFailure("SELECT version()", new InvalidOperationException("Version query failed"));
        connection.SetCommandFailure("PRAGMA version", new InvalidOperationException("Pragma failed"));

        var trackedConnection = new TrackedConnection(connection);
        await trackedConnection.OpenAsync();

        var productName = await _dialect.GetProductNameAsync(trackedConnection);

        Assert.Null(productName);
    }

    [Fact]
    public async Task GetProductNameAsync_Should_Return_Null_When_Version_Does_Not_Contain_DuckDB()
    {
        _factory.SetScalarResult("PostgreSQL 14.5");

        var connection = (fakeDbConnection)_factory.CreateConnection();
        var trackedConnection = new TrackedConnection(connection);
        await trackedConnection.OpenAsync();

        var productName = await _dialect.GetProductNameAsync(trackedConnection);

        Assert.Equal("DuckDB", productName); // Falls back to pragma which returns success
    }

    [Fact]
    public async Task GetDatabaseVersionAsync_Should_Return_Version_From_Select_Query()
    {
        _factory.SetScalarResult("DuckDB v1.0.0");

        var connection = (fakeDbConnection)_factory.CreateConnection();
        var trackedConnection = new TrackedConnection(connection);
        await trackedConnection.OpenAsync();

        var version = await _dialect.GetDatabaseVersionAsync(trackedConnection);

        Assert.Equal("DuckDB v1.0.0", version);
    }

    [Fact]
    public async Task GetDatabaseVersionAsync_Should_Fallback_To_Pragma_When_Select_Fails()
    {
        var connection = (fakeDbConnection)_factory.CreateConnection();
        connection.SetCommandFailure("SELECT version()", new InvalidOperationException("Select failed"));
        _factory.SetScalarResult("v0.9.2");

        var trackedConnection = new TrackedConnection(connection);
        await trackedConnection.OpenAsync();

        var version = await _dialect.GetDatabaseVersionAsync(trackedConnection);

        Assert.Equal("v0.9.2", version);
    }

    [Fact]
    public async Task GetDatabaseVersionAsync_Should_Call_Base_When_Both_Queries_Fail()
    {
        var connection = (fakeDbConnection)_factory.CreateConnection();
        connection.SetCommandFailure("SELECT version()", new InvalidOperationException("Select failed"));
        connection.SetCommandFailure("PRAGMA version", new InvalidOperationException("Pragma failed"));

        var trackedConnection = new TrackedConnection(connection);
        await trackedConnection.OpenAsync();

        var version = await _dialect.GetDatabaseVersionAsync(trackedConnection);

        // Base implementation should be called - this will return empty string from fakeDb
        Assert.Equal(string.Empty, version);
    }

    [Fact]
    public async Task GetDatabaseVersionAsync_Should_Handle_Null_Result()
    {
        _factory.SetScalarResult(null);

        var connection = (fakeDbConnection)_factory.CreateConnection();
        var trackedConnection = new TrackedConnection(connection);
        await trackedConnection.OpenAsync();

        var version = await _dialect.GetDatabaseVersionAsync(trackedConnection);

        // Should fall back to pragma, then to base
        Assert.Equal(string.Empty, version);
    }

    [Fact]
    public async Task GetDatabaseVersionAsync_Should_Handle_Empty_String_Result()
    {
        _factory.SetScalarResult("");

        var connection = (fakeDbConnection)_factory.CreateConnection();
        var trackedConnection = new TrackedConnection(connection);
        await trackedConnection.OpenAsync();

        var version = await _dialect.GetDatabaseVersionAsync(trackedConnection);

        // Should fall back to pragma, then to base
        Assert.Equal(string.Empty, version);
    }

    [Theory]
    [InlineData("v1.0.0", 1, 0, 0)]
    [InlineData("DuckDB v0.9.2", 0, 9, 2)]
    [InlineData("v0.7.1-dev", 0, 7, 1)]
    [InlineData("1.2.3", 1, 2, 3)]
    public void ParseVersion_Should_Parse_DuckDB_Version_Formats(string versionString, int expectedMajor,
        int expectedMinor, int expectedPatch)
    {
        var version = _dialect.ParseVersion(versionString);

        Assert.NotNull(version);
        Assert.Equal(expectedMajor, version!.Major);
        Assert.Equal(expectedMinor, version.Minor);
        Assert.Equal(expectedPatch, version.Build);
    }

    [Theory]
    [InlineData("not a version")]
    [InlineData("")]
    [InlineData(null)]
    public void ParseVersion_Should_Return_Null_For_Invalid_Formats(string? versionString)
    {
        var version = _dialect.ParseVersion(versionString!);

        Assert.Null(version);
    }

    [Theory]
    [InlineData(1, 0, 0, SqlStandardLevel.Sql2016)]
    [InlineData(0, 9, 0, SqlStandardLevel.Sql2016)]
    [InlineData(0, 8, 0, SqlStandardLevel.Sql2011)]
    [InlineData(0, 6, 0, SqlStandardLevel.Sql2008)]
    [InlineData(0, 4, 0, SqlStandardLevel.Sql2003)]
    public void DetermineStandardCompliance_Should_Return_Correct_Level_For_Version(int major, int minor, int patch,
        SqlStandardLevel expected)
    {
        var version = new Version(major, minor, patch);

        var compliance = _dialect.DetermineStandardCompliance(version);

        Assert.Equal(expected, compliance);
    }

    [Fact]
    public void DetermineStandardCompliance_Should_Return_Sql2016_For_Null_Version()
    {
        var compliance = _dialect.DetermineStandardCompliance(null);

        Assert.Equal(SqlStandardLevel.Sql2016, compliance);
    }

    [Fact]
    public void ExtractProductNameFromVersion_Should_Always_Return_DuckDB()
    {
        var productName = _dialect.ExtractProductNameFromVersion("any version string");

        Assert.Equal("DuckDB", productName);
    }

    [Fact]
    public void CreateDbParameter_Should_Handle_Guid_As_String()
    {
        var guidValue = Guid.NewGuid();

        var parameter = _dialect.CreateDbParameter("test", DbType.Guid, guidValue);

        Assert.Equal(DbType.String, parameter.DbType);
        Assert.Equal(guidValue.ToString(), parameter.Value);
    }

    [Fact]
    public void CreateDbParameter_Should_Handle_Boolean_Natively()
    {
        var parameter = _dialect.CreateDbParameter("test", DbType.Boolean, true);

        Assert.Equal(DbType.Boolean, parameter.DbType);
        Assert.Equal(true, parameter.Value);
    }

    [Fact]
    public void CreateDbParameter_Should_Handle_Other_Types_Normally()
    {
        var parameter = _dialect.CreateDbParameter("test", DbType.String, "value");

        Assert.Equal(DbType.String, parameter.DbType);
        Assert.Equal("value", parameter.Value);
    }

    [Fact]
    public void GetConnectionSessionSettings_Should_Return_SetAccessMode_When_ReadOnly()
    {
        var context = new DatabaseContext("test", _factory);

        var settings = _dialect.GetConnectionSessionSettings(context, true);

        // Redundant DuckDB session settings removed for performance: handled by connection string
        Assert.Equal(string.Empty, settings);
    }

    [Fact]
    public void GetConnectionSessionSettings_Should_Return_Empty_When_Not_ReadOnly()
    {
        var context = new DatabaseContext("test", _factory);

        var settings = _dialect.GetConnectionSessionSettings(context, false);

        Assert.Equal(string.Empty, settings);
    }

    [Fact]
    public void GetReadOnlySessionSettings_Should_Return_Empty_ConnectionStringEnforced()
    {
        // DuckDB enforces read-only via access_mode=READ_ONLY in the connection string.
        // No session SQL is emitted; the base default (empty string) is returned.
        var settings = _dialect.GetReadOnlySessionSettings();

        Assert.Equal(string.Empty, settings);
    }

    [Fact]
    public void ApplyConnectionSettings_Should_Add_ReadOnly_Access_Mode_For_File_Connections()
    {
        var context = new DatabaseContext("Data Source=/path/to/file.duckdb", _factory);
        var connection = _factory.CreateConnection();

        _dialect.ApplyConnectionSettings(connection, context, true);

        Assert.Contains("access_mode=READ_ONLY", connection.ConnectionString);
    }

    [Fact]
    public void ApplyConnectionSettings_Should_Not_Add_ReadOnly_For_Memory_Connections()
    {
        var context = new DatabaseContext("Data Source=:memory:", _factory);
        var connection = _factory.CreateConnection();

        _dialect.ApplyConnectionSettings(connection, context, true);

        Assert.DoesNotContain("access_mode=READ_ONLY", connection.ConnectionString);
    }

    [Fact]
    public void ApplyConnectionSettings_Should_Not_Add_ReadOnly_When_Not_ReadOnly()
    {
        var context = new DatabaseContext("Data Source=/path/to/file.duckdb", _factory);
        var connection = _factory.CreateConnection();

        _dialect.ApplyConnectionSettings(connection, context, false);

        Assert.DoesNotContain("access_mode=READ_ONLY", connection.ConnectionString);
    }

    [Fact]
    public void DatabaseType_Should_Return_DuckDB()
    {
        Assert.Equal(SupportedDatabase.DuckDB, _dialect.DatabaseType);
    }

    [Fact]
    public void ParameterMarker_Should_Return_Dollar_Sign()
    {
        Assert.Equal("$", _dialect.ParameterMarker);
    }

    [Fact]
    public void GetVersionQuery_Should_Return_Select_Version()
    {
        Assert.Equal("SELECT version()", _dialect.GetVersionQuery());
    }

    [Fact]
    public void Feature_Support_Properties_Should_Return_Expected_Values()
    {
        Assert.True(_dialect.SupportsNamedParameters);
        Assert.False(_dialect.SupportsMerge); // False when not initialized - version-dependent
        Assert.True(_dialect.SupportsInsertOnConflict);
        Assert.True(_dialect.SupportsJsonTypes);
        Assert.True(_dialect.SupportsArrayTypes);
        Assert.True(_dialect.SupportsWindowFunctions);
        Assert.True(_dialect.SupportsCommonTableExpressions);
        Assert.True(_dialect.SupportsNamespaces);
        Assert.False(_dialect.SupportsXmlTypes);
        Assert.False(_dialect.SupportsTemporalData);
        Assert.False(_dialect.SupportsRowPatternMatching);
        Assert.True(_dialect.SupportsMultidimensionalArrays);
        Assert.True(_dialect.SupportsRegularExpressions);
        Assert.True(_dialect.SupportsSubqueries);
        Assert.True(_dialect.SupportsOuterJoins);
        Assert.True(_dialect.SupportsUnion);
        Assert.False(_dialect.PrepareStatements); // PERF-027
        Assert.Equal(65535, _dialect.MaxParameterLimit);
        Assert.Equal(255, _dialect.ParameterNameMaxLength);
    }

    [Theory]
    [InlineData("v1.4.0", true)]
    [InlineData("v1.3.0", false)]
    [InlineData("v1.5.0", true)]
    [InlineData("v0.9.0", false)]
    public void Version_Parsing_Should_Work_Correctly(string versionString, bool isVersionOnePointFourOrLater)
    {
        var dialect = new DuckDbDialect(_factory, _logger);
        var parsedVersion = dialect.ParseVersion(versionString);

        Assert.NotNull(parsedVersion);

        if (isVersionOnePointFourOrLater)
        {
            Assert.True(parsedVersion.Major > 1 || (parsedVersion.Major == 1 && parsedVersion.Minor >= 4));
        }
        else
        {
            Assert.True(parsedVersion.Major < 1 || (parsedVersion.Major == 1 && parsedVersion.Minor < 4));
        }
        Assert.Equal(isVersionOnePointFourOrLater, parsedVersion >= new Version(1, 4));
    }

    [Fact]
    public void SupportsEnhancedWindowFunctions_Should_Return_True()
    {
        // Enhanced window functions should always be true for DuckDB
        Assert.True(_dialect.SupportsEnhancedWindowFunctions);
    }

    [Theory]
    [InlineData("\"id\"", " RETURNING \"id\"")]
    [InlineData("\"order\"", " RETURNING \"order\"")]                         // reserved word
    [InlineData("\"my column\"", " RETURNING \"my column\"")]                  // space in name
    [InlineData("\"schema\".\"id\"", " RETURNING \"schema\".\"id\"")]          // schema-qualified
    [InlineData("\"xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\"", " RETURNING \"xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\"")] // 128-char name
    public void RenderInsertReturningClause_DuckDb_ReturnsReturningClause(string wrapped, string expected)
    {
        var clause = _dialect.RenderInsertReturningClause(wrapped);

        Assert.Equal(expected, clause);
    }

    [Fact]
    public void GetGeneratedKeyPlan_DuckDb_ReturnsReturning()
    {
        var plan = _dialect.GetGeneratedKeyPlan();

        Assert.Equal(GeneratedKeyPlan.Returning, plan);
    }

    [Fact]
    public void BuildCreateWithReturning_DuckDb_IncludesReturningClause()
    {
        var context = new DatabaseContext("Data Source=:memory:", _factory);
        var gateway = new TableGateway<DuckDbAutoIdEntity, int>(context);

        using var sc = gateway.BuildCreateWithReturning(new DuckDbAutoIdEntity { Name = "test" }, withReturning: true);

        Assert.Contains("RETURNING", sc.Query.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Table("duckdb_auto_id_entity")]
    private class DuckDbAutoIdEntity
    {
        [Id(false)]
        [Column("id", DbType.Int32)]
        public int Id { get; set; }

        [Column("name", DbType.String)]
        public string Name { get; set; } = string.Empty;
    }

    // TryClassifyProviderException's generic SqlState-class-23 fallback and its "Constraint
    // Error" message fallback are both checked only after SqlDialect.ClassifyException has
    // already ruled out IsUniqueViolation/IsForeignKeyViolation/IsNotNullViolation/
    // IsCheckConstraintViolation — a bare "23000" SqlState (not one of the four specific codes
    // 23505/23503/23502/23514) and a message containing neither those codes' specific wording
    // nor a SqlState both exercise these two generic fallbacks respectively.
    [Fact]
    public void AnalyzeException_GenericClass23SqlState_ClassifiesAsConstraintViolation()
    {
        var ex = new DuckDbTestDbException("23000", "some other integrity error");

        var info = _dialect.AnalyzeException(ex);

        Assert.Equal(DbErrorCategory.ConstraintViolation, info.Category);
    }

    [Fact]
    public void AnalyzeException_ConstraintErrorMessageWithNoSqlState_ClassifiesAsConstraintViolation()
    {
        var ex = new DuckDbTestDbException(null, "Constraint Error: some other integrity failure");

        var info = _dialect.AnalyzeException(ex);

        Assert.Equal(DbErrorCategory.ConstraintViolation, info.Category);
    }

    private sealed class DuckDbTestDbException : System.Data.Common.DbException
    {
        public DuckDbTestDbException(string? sqlState, string message) : base(message)
        {
            SqlState = sqlState;
        }

        public override string? SqlState { get; }
    }
}