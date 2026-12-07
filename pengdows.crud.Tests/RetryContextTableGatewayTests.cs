using System.Data;
using System.Linq;
using System.Threading.Tasks;
using pengdows.crud.attributes;
using pengdows.crud.enums;
using pengdows.crud.fakeDb;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// Confirms that commands built through a gateway's normal database context can be cloned into a
/// separate RetryContext for execution, without requiring changes to TableGateway.
/// </summary>
public class RetryContextTableGatewayTests
{
    [Table("rc_gateway_test")]
    private sealed class GatewayTestEntity
    {
        [Id(false)]
        [Column("id", DbType.Int64)]
        public long Id { get; set; }

        [Column("name", DbType.String)]
        public string Name { get; set; } = string.Empty;
    }

    private static DatabaseContext CreateContext(fakeDbFactory factory)
    {
        return new DatabaseContext("Data Source=test;EmulatedProduct=Sqlite", factory);
    }

    [Fact]
    public async Task CloneBuiltCommand_QueuesExactlyOneCommand()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        await using var ctx = CreateContext(factory);
        var helper = new TableGateway<GatewayTestEntity, long>(ctx);
        await using var rc = new RetryContext(ctx, RetryContextType.Sequential);

        using var built = helper.BuildCreate(new GatewayTestEntity { Id = 1, Name = "a" });
        using var container = built.Clone(rc);

        Assert.Equal(1, rc.QueuedCommandCount);
    }

    [Fact]
    public async Task StartAsync_AfterCloningBuiltCommand_ExecutesTheInsert()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        await using var ctx = CreateContext(factory);
        var helper = new TableGateway<GatewayTestEntity, long>(ctx);
        await using var rc = new RetryContext(ctx, RetryContextType.Sequential);

        var conn = new fakeDbConnection();
        factory.Connections.Add(conn);

        using var built = helper.BuildCreate(new GatewayTestEntity { Id = 1, Name = "a" });
        using var container = built.Clone(rc);

        await rc.StartAsync();

        Assert.Equal(0, rc.QueuedCommandCount);
        Assert.Contains(conn.ExecutedNonQueryTexts, t => t.Contains("INSERT INTO", System.StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CloneBuiltCommands_QueuesExactlyTwoCommands()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        await using var ctx = CreateContext(factory);
        var helper = new TableGateway<GatewayTestEntity, long>(ctx);
        await using var rc = new RetryContext(ctx, RetryContextType.Sequential);

        using var built1 = helper.BuildCreate(new GatewayTestEntity { Id = 1, Name = "a" });
        using var built2 = helper.BuildCreate(new GatewayTestEntity { Id = 2, Name = "b" });
        using var c1 = built1.Clone(rc);
        using var c2 = built2.Clone(rc);

        Assert.Equal(2, rc.QueuedCommandCount);
    }

    [Fact]
    public async Task BuildCreate_AgainstRetryContext_QueuesExactlyOneCommandOnAColdDialectCache()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        await using var ctx = CreateContext(factory);
        // A brand-new TableGateway instance guarantees this entity/dialect pair has never been
        // used before, so GetContainerTemplatesForDialect is guaranteed to be a cache miss here.
        var helper = new TableGateway<GatewayTestEntity, long>(ctx);
        await using var rc = new RetryContext(ctx, RetryContextType.Sequential);

        using var container = helper.BuildCreate(new GatewayTestEntity { Id = 1, Name = "a" }, rc);

        Assert.Equal(1, rc.QueuedCommandCount);
    }

    [Fact]
    public async Task BuildCreate_AgainstRetryContext_TwoEntitiesQueueExactlyTwoCommands()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        await using var ctx = CreateContext(factory);
        var helper = new TableGateway<GatewayTestEntity, long>(ctx);
        await using var rc = new RetryContext(ctx, RetryContextType.Sequential);

        using var c1 = helper.BuildCreate(new GatewayTestEntity { Id = 1, Name = "a" }, rc);
        using var c2 = helper.BuildCreate(new GatewayTestEntity { Id = 2, Name = "b" }, rc);

        Assert.Equal(2, rc.QueuedCommandCount);
    }

    [Fact]
    public async Task StartAsync_AfterBuildCreateAgainstRetryContext_ActuallyExecutesTheInsert()
    {
        var factory = new fakeDbFactory(SupportedDatabase.Sqlite);
        await using var ctx = CreateContext(factory);
        var helper = new TableGateway<GatewayTestEntity, long>(ctx);
        await using var rc = new RetryContext(ctx, RetryContextType.Sequential);

        var conn = new fakeDbConnection();
        factory.Connections.Add(conn);

        using var container = helper.BuildCreate(new GatewayTestEntity { Id = 1, Name = "a" }, rc);

        await rc.StartAsync();

        Assert.Equal(0, rc.QueuedCommandCount);
        Assert.Contains(conn.ExecutedNonQueryTexts, t => t.Contains("INSERT INTO", System.StringComparison.OrdinalIgnoreCase));
    }
}
