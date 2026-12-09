#region

using FirebirdSql.Data.FirebirdClient;
using pengdows.crud;

#endregion

namespace testbed.Firebird;

public class FirebirdTestProvider : TestProvider
{
    private readonly IExecutionContext context;

    public FirebirdTestProvider(IExecutionContext context, IServiceProvider serviceProvider)
        : base(context, serviceProvider)
    {
        this.context = context;
    }

    public override async Task CreateTable()
    {
        var sqlContainer = context.CreateSqlContainer();
        var tableName = context.WrapObjectName("test_table");
        var idColumn = context.WrapObjectName("id");
        var nameColumn = context.WrapObjectName("name");
        var descriptionColumn = context.WrapObjectName("description");
        var valueColumn = context.WrapObjectName("value");
        var isActiveColumn = context.WrapObjectName("is_active");
        var createdAtColumn = context.WrapObjectName("created_at");
        var createdByColumn = context.WrapObjectName("created_by");
        var updatedAtColumn = context.WrapObjectName("updated_at");
        var updatedByColumn = context.WrapObjectName("updated_by");

        // Drop table if exists (Firebird 4.0+)
        sqlContainer.Query.AppendFormat(
            "DROP TABLE IF EXISTS {0}", tableName);

        try
        {
            await sqlContainer.ExecuteNonQueryAsync();
        }
        catch (Exception)
        {
            // Ignore drop errors (table may not exist, or IF EXISTS not supported)
        }

        sqlContainer.Clear();
        sqlContainer.Query.AppendFormat(@"
CREATE TABLE {0} (
    {1} BIGINT NOT NULL PRIMARY KEY,
    {2} VARCHAR(100) NOT NULL,
    {3} VARCHAR(1000) NOT NULL,
    {4} INTEGER NOT NULL,
    {5} BOOLEAN NOT NULL,
    {6} TIMESTAMP NOT NULL,
    {7} VARCHAR(100) NOT NULL,
    {8} TIMESTAMP NOT NULL,
    {9} VARCHAR(100) NOT NULL
	)", tableName, idColumn, nameColumn, descriptionColumn, valueColumn, isActiveColumn, createdAtColumn,
            createdByColumn, updatedAtColumn, updatedByColumn);

        await sqlContainer.ExecuteNonQueryAsync();
        Console.WriteLine("Table created successfully");
    }

    /// <summary>
    /// DateTimeOffset against both Firebird temporal column types, through a TableGateway. Firebird 4+
    /// sends the value as an FbZonedDateTime(UTC instant): a TIMESTAMP WITH TIME ZONE column must
    /// store the instant, and a plain TIMESTAMP column must still store the UTC wall time (what the
    /// UTC-DateTime coercion always stored), so existing TIMESTAMP columns are unaffected.
    /// </summary>
    /// <summary>
    /// Firebird SuperServer exposes a native, per-database, instantly-effective idle-unload knob:
    /// RDB$LINGER (default 0/NULL — closes and discards the database's cache immediately after
    /// the last attachment closes). Set to a short, deterministic value so the probe doesn't need
    /// to guess or wait out an unknown default.
    /// </summary>
    protected override async Task<bool> TryEnableFastIdleUnloadAsync()
    {
        await using var sc = context.CreateSqlContainer("ALTER DATABASE SET LINGER TO 1");
        await sc.ExecuteNonQueryAsync();
        return true;
    }

    /// <summary>
    /// Forces the actual physical connections out of the ADO.NET pool so the probe's post-drain
    /// query is a genuine cold reconnect, not a warm one served from a still-open pooled
    /// connection that never actually left the process.
    /// </summary>
    protected override void ClearProviderPoolForIdleUnloadProbe()
    {
        FbConnection.ClearAllPools();
    }

    /// <summary>
    /// Restores LINGER to Firebird's shipped default (60 seconds per firebird.conf's documented
    /// <c>DatabaseLinger</c> default) so the probe doesn't leave every later test in this testbed
    /// run against a 1-second-linger database.
    /// </summary>
    protected override async Task RestoreIdleUnloadKnobAsync()
    {
        await using var sc = context.CreateSqlContainer("ALTER DATABASE SET LINGER TO 60");
        await sc.ExecuteNonQueryAsync();
    }

    protected override async Task RunAdditionalTestsAsync()
    {
        // TIMESTAMP WITH TIME ZONE was introduced in Firebird 4; the matrix also runs 3.0.9.
        if (context.DataSourceInfo.ParsedVersion is { Major: < 4 })
        {
            CheckSkip("Firebird.DateTimeOffsetTimeZoneColumns",
                $"TIMESTAMP WITH TIME ZONE requires Firebird 4+ (server {context.DataSourceInfo.DatabaseProductVersion})");
            return;
        }

        var table = context.WrapObjectName("fb_tz_columns");
        await using var sc = context.CreateSqlContainer();
        sc.Query.Append($"RECREATE TABLE {table} ({context.WrapObjectName("id")} BIGINT NOT NULL PRIMARY KEY, " +
                        $"{context.WrapObjectName("plain_ts")} TIMESTAMP, " +
                        $"{context.WrapObjectName("zoned_ts")} TIMESTAMP WITH TIME ZONE)");
        await sc.ExecuteNonQueryAsync();

        try
        {
            var value = new DateTimeOffset(2026, 2, 21, 12, 34, 56, TimeSpan.FromHours(-5)); // 17:34:56Z
            var gateway = new TableGateway<FirebirdTimeZoneRow, long>(context);
            await gateway.CreateAsync(new FirebirdTimeZoneRow { Id = 1, PlainTs = value, ZonedTs = value }, context);

            var loaded = await gateway.RetrieveOneAsync(1L, context)
                         ?? throw new Exception("[Firebird TZ] row not found");
            if (loaded.PlainTs != value || loaded.ZonedTs != value)
            {
                throw new Exception(
                    $"[Firebird TZ] round trip: plain={loaded.PlainTs:O} zoned={loaded.ZonedTs:O}, expected instant {value:O}");
            }

            sc.Clear();
            sc.Query.Append($"SELECT CAST({context.WrapObjectName("plain_ts")} AS VARCHAR(40)) FROM {table}");
            var plainStored = await sc.ExecuteScalarOrNullAsync<string>();
            if (plainStored == null || !plainStored.StartsWith("2026-02-21 17:34:56", StringComparison.Ordinal))
            {
                throw new Exception($"[Firebird TZ] plain TIMESTAMP stored '{plainStored}', expected the UTC wall time 2026-02-21 17:34:56");
            }

            CheckOk("Firebird.DateTimeOffsetTimeZoneColumns", "  [Firebird] DateTimeOffset into TIMESTAMP and TIMESTAMP WITH TIME ZONE: OK");
        }
        finally
        {
            sc.Clear();
            sc.Query.Append($"DROP TABLE {table}");
            await sc.ExecuteNonQueryAsync();
        }
    }

    [pengdows.crud.attributes.Table("fb_tz_columns")]
    private class FirebirdTimeZoneRow
    {
        [pengdows.crud.attributes.Id(true)]
        [pengdows.crud.attributes.Column("id", System.Data.DbType.Int64)]
        public long Id { get; set; }

        [pengdows.crud.attributes.Column("plain_ts", System.Data.DbType.DateTimeOffset)]
        public DateTimeOffset PlainTs { get; set; }

        [pengdows.crud.attributes.Column("zoned_ts", System.Data.DbType.DateTimeOffset)]
        public DateTimeOffset ZonedTs { get; set; }
    }
}
