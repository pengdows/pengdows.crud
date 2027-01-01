#region

using System;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using pengdows.crud.dialects;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using pengdows.crud.fakeDb;
using Xunit;

#endregion

namespace pengdows.crud.Tests.dialects;

public class OracleDialectAdditionalTests
{
    private sealed class FakeOracleConnection : IDbConnection
    {
        public int StatementCacheSize { get; set; } = 0; // property discovered via reflection
        private string _connectionString = string.Empty;

        [AllowNull]
        public string ConnectionString
        {
            get => _connectionString;
            set => _connectionString = value ?? string.Empty;
        }

        public int ConnectionTimeout => 0;
        public string Database => string.Empty;
        public ConnectionState State => ConnectionState.Closed;
        public string DataSource => string.Empty;

        public void ChangeDatabase(string databaseName)
        {
        }

        public void Close()
        {
        }

        public IDbTransaction BeginTransaction()
        {
            return null!;
        }

        public IDbTransaction BeginTransaction(IsolationLevel il)
        {
            return null!;
        }

        public void Open()
        {
        }

        public void Dispose()
        {
        }

        public IDbCommand CreateCommand()
        {
            return new fakeDbCommand();
        }
    }

    private static OracleDialect CreateDialect()
    {
        return new OracleDialect(new fakeDbFactory(SupportedDatabase.Oracle), NullLogger<OracleDialect>.Instance);
    }

    [Theory]
    [InlineData(21, SqlStandardLevel.Sql2016)]
    [InlineData(19, SqlStandardLevel.Sql2016)]
    [InlineData(12, SqlStandardLevel.Sql2008)]
    [InlineData(11, SqlStandardLevel.Sql2003)]
    [InlineData(10, SqlStandardLevel.Sql99)]
    public void DetermineStandardCompliance_ByMajor(int major, SqlStandardLevel expected)
    {
        var d = CreateDialect();
        Assert.Equal(expected, d.DetermineStandardCompliance(new Version(major, 0)));
    }

    [Fact]
    public void GetConnectionSessionSettings_DoesNotAppendReadOnly_ForOracle()
    {
        var d = CreateDialect();
        var ctx = new DatabaseContext("Data Source=test;EmulatedProduct=Oracle",
            new fakeDbFactory(SupportedDatabase.Oracle));

        var ro = d.GetConnectionSessionSettings(ctx, true);
        // Oracle has no session-level read-only mode
        Assert.DoesNotContain("READ ONLY", ro);
        Assert.Contains("NLS_TIMESTAMP_FORMAT", ro);

        var rw = d.GetConnectionSessionSettings(ctx, false);
        Assert.DoesNotContain("READ ONLY", rw);
        Assert.Contains("NLS_TIMESTAMP_FORMAT", rw);
    }

    [Fact]
    public void ApplyConnectionSettings_ConfiguresStatementCache()
    {
        var d = CreateDialect();
        var ctx = new DatabaseContext("Data Source=test;EmulatedProduct=Oracle",
            new fakeDbFactory(SupportedDatabase.Oracle));
        var conn = new FakeOracleConnection();

        d.ApplyConnectionSettings(conn, ctx, false);
        Assert.True(conn.StatementCacheSize >= 64);
    }

    [Fact]
    public void CreateDbParameter_Bool_True_IsRemappedToNumeric()
    {
        var d = CreateDialect();
        var param = d.CreateDbParameter("p", DbType.Boolean, true);
        // Oracle maps bool → NUMBER via AdvancedTypeRegistry: DbType.Int16 and integer value 1
        Assert.Equal(DbType.Int16, param.DbType);
        Assert.Equal(1, Convert.ToInt32(param.Value));
    }

    [Fact]
    public void CreateDbParameter_Bool_False_IsRemappedToNumeric()
    {
        var d = CreateDialect();
        var param = d.CreateDbParameter("p", DbType.Boolean, false);
        Assert.Equal(DbType.Int16, param.DbType);
        Assert.Equal(0, Convert.ToInt32(param.Value));
    }

    [Fact]
    public void GetBaseSessionSettings_IncludesNlsTimestampFormat()
    {
        var d = CreateDialect();
        // Use the string? overload — OracleDialect only overrides GetBaseSessionSettings(string?)
        var settings = d.GetBaseSessionSettings(null);
        Assert.Contains("NLS_TIMESTAMP_FORMAT", settings);
        Assert.Contains("YYYY-MM-DD HH24:MI:SS.FF", settings);
        Assert.Contains("BEGIN", settings);
        Assert.Contains("END;", settings);
    }

    // ── GetBaseSessionSettings(string?) new behaviour ─────────────────────────

    [Fact]
    public void GetBaseSessionSettings_NullApplicationName_DoesNotIncludeModuleCall()
    {
        var d = CreateDialect();
        var settings = d.GetBaseSessionSettings(null);
        Assert.DoesNotContain("DBMS_APPLICATION_INFO", settings);
    }

    [Fact]
    public void GetBaseSessionSettings_WhitespaceApplicationName_DoesNotIncludeModuleCall()
    {
        var d = CreateDialect();
        var settings = d.GetBaseSessionSettings("   ");
        Assert.DoesNotContain("DBMS_APPLICATION_INFO", settings);
    }

    [Fact]
    public void GetBaseSessionSettings_WithApplicationName_IncludesModuleCall()
    {
        var d = CreateDialect();
        var settings = d.GetBaseSessionSettings("MyApp");
        Assert.Contains("DBMS_APPLICATION_INFO.SET_MODULE", settings);
        Assert.Contains("module_name => 'MyApp'", settings);
    }

    [Fact]
    public void GetBaseSessionSettings_IncludesUtcTimezone()
    {
        var d = CreateDialect();
        var settings = d.GetBaseSessionSettings(null);
        Assert.Contains("TIME_ZONE = ''UTC''", settings);
    }

    [Fact]
    public void GetBaseSessionSettings_IncludesPLSqlWrapper()
    {
        var d = CreateDialect();
        var settings = d.GetBaseSessionSettings(null);
        Assert.Contains("BEGIN", settings);
        Assert.Contains("END;", settings);
    }

    [Fact]
    public void GetBaseSessionSettings_ApplicationNameTooLong_IsTruncatedTo48Chars()
    {
        var d = CreateDialect();
        var longName = new string('X', 60); // 60 chars, well over the 48-char Oracle MODULE limit
        var settings = d.GetBaseSessionSettings(longName);
        // The module_name value between the quotes should be exactly 48 chars
        var marker = "module_name => '";
        var start = settings.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var end = settings.IndexOf("'", start, StringComparison.Ordinal);
        var moduleName = settings[start..end];
        Assert.Equal(48, moduleName.Length);
    }

    // The "-ro" / "-rw" pool suffix is what tells read-pool and write-pool sessions apart in V$SESSION.MODULE, so a
    // name over Oracle's 48-character limit loses the end of its base name, never the suffix.
    [Theory]
    [InlineData(45, "-ro", 45)] // exactly 48: unchanged
    [InlineData(45, "-rw", 45)]
    [InlineData(46, "-ro", 45)] // 49: one character over
    [InlineData(46, "-rw", 45)]
    [InlineData(100, "-ro", 45)]
    [InlineData(100, "-rw", 45)]
    public void GetBaseSessionSettings_LongNameWithPoolSuffix_KeepsTheSuffixWithin48Chars(int baseLength, string suffix,
        int expectedBaseLength)
    {
        var settings = CreateDialect().GetBaseSessionSettings(new string('X', baseLength) + suffix);

        Assert.Contains("module_name => '" + new string('X', expectedBaseLength) + suffix + "'", settings);
    }

    [Fact]
    public void GetBaseSessionSettings_ApplicationNameWithSingleQuote_IsEscaped()
    {
        var d = CreateDialect();
        var settings = d.GetBaseSessionSettings("O'Brian");
        Assert.Contains("O''Brian", settings);
        // Ensure the raw unescaped form is not present (would break PL/SQL syntax)
        Assert.DoesNotContain("'O'Brian'", settings);
    }

    // ── Control-character sanitization ────────────────────────────────────────────

    [Fact]
    public void GetBaseSessionSettings_AppNameWithNewline_NewlineStrippedFromModuleName()
    {
        // A raw \n inside the module name would break the PL/SQL string literal structure.
        // After stripping control chars, "Before\nAfter" must become "BeforeAfter".
        var d = CreateDialect();
        var settings = d.GetBaseSessionSettings("Before\nAfter");
        Assert.Contains("module_name => 'BeforeAfter'", settings);
    }

    [Fact]
    public void GetBaseSessionSettings_AppNameWithCarriageReturn_Stripped()
    {
        var d = CreateDialect();
        var settings = d.GetBaseSessionSettings("App\rName");
        Assert.Contains("module_name => 'AppName'", settings);
    }

    [Fact]
    public void GetBaseSessionSettings_AppNameWithNullByte_Stripped()
    {
        var d = CreateDialect();
        var settings = d.GetBaseSessionSettings("App\0Name");
        Assert.Contains("module_name => 'AppName'", settings);
    }

    [Fact]
    public void GetBaseSessionSettings_AppNameWithQuoteAndControlChar_BothHandled()
    {
        // Verify control-char stripping and single-quote escaping work together.
        var d = CreateDialect();
        var settings = d.GetBaseSessionSettings("O'\nBrian");
        // \n stripped, ' doubled: result is "O''Brian"
        Assert.Contains("module_name => 'O''Brian'", settings);
    }

    [Fact]
    public void GetFinalSessionSettings_WithApplicationName_EmbedsNameInSessionSql()
    {
        var d = CreateDialect();
        var settings = d.GetFinalSessionSettings(false, "TestApp");
        Assert.Contains("TestApp", settings);
        Assert.Contains("NLS_TIMESTAMP_FORMAT", settings);
    }

    [Fact]
    public void CreateDbParameter_Guid_IsRemappedToString()
    {
        // Oracle ODP.NET throws for DbType.Guid; OracleDialect remaps to String.
        // ApplyGuidFormat then serializes to "D"-format VARCHAR2(36).
        var d = CreateDialect();
        var guid = Guid.Parse("12345678-1234-1234-1234-123456789abc");
        var param = d.CreateDbParameter("p", DbType.Guid, guid);
        Assert.Equal(DbType.String, param.DbType);
        Assert.Equal("12345678-1234-1234-1234-123456789abc", param.Value?.ToString());
    }

    [Fact]
    public void GetBaseSessionSettings_48CharNameWithTrailingQuote_EscapesBeforeTruncatingNotAfter()
    {
        var d = CreateDialect();
        // 47 X's + single quote = exactly 48 chars.
        // Bug (escape-then-truncate): escapes to "XXX...X''" (49 chars) then truncates to 48 → "XXX...X'"
        // leaving a lone single-quote that breaks PL/SQL string literal syntax.
        // Fix (truncate-then-escape): name is ≤48, no truncation, escape → "XXX...X''" (valid PL/SQL).
        var name = new string('X', 47) + "'";
        var settings = d.GetBaseSessionSettings(name);
        // The PL/SQL literal must contain the properly escaped form: 47 X's + '' (two quotes = one quote value).
        // 'XXX...X''' is: opening ', 47 X's, '' (escaped quote), closing ' — represents "XXX...X'" as MODULE value.
        Assert.Contains("module_name => '" + new string('X', 47) + "'''", settings);
    }
}