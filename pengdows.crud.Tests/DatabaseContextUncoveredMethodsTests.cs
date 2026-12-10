#region

using System.Data.Common;
using pengdows.crud.configuration;
using pengdows.crud.dialects;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using Xunit;
using pengdows.crud.wrappers;

#endregion

namespace pengdows.crud.Tests;

public class DatabaseContextUncoveredMethodsTests
{

    [Fact]
    public void GetStandardConnection_ReturnsTrackedConnection()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite.ToString());
        var config = new DatabaseContextConfiguration
        {
            DbMode = DbMode.Standard,
            ProviderName = SupportedDatabase.Sqlite.ToString(),
            ConnectionString = "Data Source=:memory:"
        };
        var context = new DatabaseContext(config, factory);

        var method = typeof(DatabaseContext).GetMethod("GetStandardConnection",
            BindingFlags.NonPublic | BindingFlags.Instance);

        var connection = method!.Invoke(context, new object[] { ExecutionType.Read, false });

        Assert.IsType<TrackedConnection>(connection);
    }

    [Fact]
    public void GetStandardConnection_WithSharedParameter_ReturnsTrackedConnection()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite.ToString());
        var config = new DatabaseContextConfiguration
        {
            DbMode = DbMode.Standard,
            ProviderName = SupportedDatabase.Sqlite.ToString(),
            ConnectionString = "Data Source=:memory:"
        };
        var context = new DatabaseContext(config, factory);

        var method = typeof(DatabaseContext).GetMethod("GetStandardConnection",
            BindingFlags.NonPublic | BindingFlags.Instance);

        var connection = method!.Invoke(context, new object[] { ExecutionType.Read, true });

        Assert.IsType<TrackedConnection>(connection);
    }

    [Fact]
    public void SessionSettingsPreamble_NonEmptyForSomeDialects()
    {
        var factory = new fakeDbFactory(SupportedDatabase.SqlServer.ToString());
        var config = new DatabaseContextConfiguration
        {
            DbMode = DbMode.Standard,
            ProviderName = SupportedDatabase.SqlServer.ToString(),
            ConnectionString = "Data Source=test;EmulatedProduct=SqlServer"
        };
        var context = new DatabaseContext(config, factory);

        var preamble = context.GetBaseSessionSettings();

        Assert.NotNull(preamble);
        Assert.False(string.IsNullOrWhiteSpace(preamble));  // verify SqlServer base settings are non-empty at the default level; else switch to a dialect that emits a preamble
    }

    [Fact]
    public void DatabaseContext_StringConstructor_CreatesValidContext()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite.ToString());

        // Constructor now has optional third parameter: (string, DbProviderFactory, string?)
        var method = typeof(DatabaseContext).GetConstructor(
            new[] { typeof(string), typeof(DbProviderFactory), typeof(string) });
        var context = (DatabaseContext)method!.Invoke(new object?[] { "Data Source=:memory:", factory, null });

        Assert.NotNull(context);
        Assert.Equal(SupportedDatabase.Sqlite, context.Product);

        context.Dispose();
    }

    // -------------------------------------------------------------------------
    // ISqlDialectProvider.Dialect — explicit interface (DatabaseContext.cs line 597)
    // -------------------------------------------------------------------------

    [Fact]
    public void ISqlDialectProvider_Dialect_ReturnsDialect()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite.ToString());
        using var context = new DatabaseContext(
            $"Data Source=test;EmulatedProduct={SupportedDatabase.Sqlite}", factory);

        var dialectProvider = (ISqlDialectProvider)context;
        Assert.NotNull(dialectProvider.Dialect);
        Assert.Same(context.Dialect, dialectProvider.Dialect);
    }

    [Fact]
    public void DatabaseContext_StringConstructorWithTypeMap_CreatesValidContext()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite.ToString());
        var typeMap = new TypeMapRegistry();

        // Constructor now has optional fourth parameter: (string, DbProviderFactory, ITypeMapRegistry, string?)
        var method = typeof(DatabaseContext).GetConstructor(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new[] { typeof(string), typeof(DbProviderFactory), typeof(ITypeMapRegistry), typeof(string) },
            null);
        var context = (DatabaseContext)method!.Invoke(new object?[] { "Data Source=:memory:", factory, typeMap, null });

        Assert.NotNull(context);
        Assert.Same(typeMap, context.TypeMapRegistry);

        context.Dispose();
    }
}