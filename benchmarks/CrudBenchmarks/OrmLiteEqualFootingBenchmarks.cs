using System.Data;
using BenchmarkDotNet.Attributes;
using Dapper;
using Microsoft.Data.Sqlite;
using pengdows.crud;
using pengdows.crud.attributes;
using ServiceStack.OrmLite;
using ServiceStack.OrmLite.Sqlite;

namespace CrudBenchmarks;

/// <summary>
/// Speed comparison of pengdows.crud, ServiceStack OrmLite and Dapper on identical SQLite work.
///
/// All three share one SQLite shared-cache in-memory database with the same schema and seed rows. Each operation
/// opens and closes its own connection (open late, close early), so no arm gets a pre-opened connection. The
/// pengdows arms use the TableGateway convenience methods, and the OrmLite arms use its typed API. The Dapper arms
/// send the same SQL the other two generate, which makes them the baseline.
///
/// Operations: Create, ReadSingle, ReadList (the first RecordCount rows by id) and Update (all columns, by id).
/// Delete is not measured here.
/// </summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 3, iterationCount: 10)]
public class OrmLiteEqualFootingBenchmarks : IDisposable
{
    private const int SeedRows = 1000;

    // Two file-backed databases with the same schema and seed rows. pengdows.crud and Dapper share one (Microsoft.Data.Sqlite).
    // OrmLite gets its own, created and read only by OrmLite. OrmLite's SQLite package wraps System.Data.SQLite, and in this
    // setup its writes are not visible to Microsoft.Data.Sqlite on the same file (and the reverse), so the arms cannot share
    // one file. The engines therefore differ between the two groups; that is a caveat on every OrmLite number.
    // One new database per library per setup (per run, per RecordCount). Nothing is shared between libraries.
    private string _penPath = null!, _dapperPath = null!, _ormPath = null!;
    private string _penConnStr = null!, _dapperConnStr = null!, _ormConnStr = null!;
    private DatabaseContext _pengdowsContext = null!;
    private TableGateway<OlBenchEntity, int> _gateway = null!;
    private OrmLiteConnectionFactory _ormlite = null!;

    // Breakdown state (see the Build_, ExecuteOnOpen_ and Hold_ methods). Connections below are opened once in
    // GlobalSetup and disposed in GlobalCleanup; the statements are built once so they can be executed repeatedly.
    private IDbConnection _buildDb = null!;
    private IDbConnection _openOrm = null!;
    private SqliteConnection _openDapper = null!;
    private string _ormSql = null!;
    private string _plainSql = null!;
    private ISqlContainer _pengSc = null!;

    [Params(1, 100, 1000)] public int RecordCount { get; set; }

    [GlobalSetup]
    public void GlobalSetup()
    {
        // Foreign Keys=True makes every arm send PRAGMA foreign_keys on open, which is the work pengdows.crud does on each
        // checkout, so no arm skips it. Each library gets its own database, created and seeded here.
        _penPath = NewDatabasePath();
        _dapperPath = NewDatabasePath();
        _ormPath = NewDatabasePath();
        _penConnStr = ConnectionStringFor(_penPath);
        _dapperConnStr = ConnectionStringFor(_dapperPath);
        _ormConnStr = ConnectionStringFor(_ormPath);
        SeedDatabase(_penConnStr);
        SeedDatabase(_dapperConnStr);
        SeedDatabase(_ormConnStr);

        _ormlite = new OrmLiteConnectionFactory(_ormConnStr, new MicrosoftSqliteDialect());
        _pengdowsContext = new DatabaseContext(_penConnStr, Microsoft.Data.Sqlite.SqliteFactory.Instance);
        _gateway = new TableGateway<OlBenchEntity, int>(_pengdowsContext);

        _buildDb = _ormlite.OpenDbConnection();
        // OrmLite emits the row count as a @0 placeholder. Substitute the literal once here so the raw-SQL execute arms
        // run the same statement the other two arms do; the Build_OrmLite arm still generates the parameterised form.
        _ormSql = _buildDb.From<OlBenchEntity>().Where(x => x.Id <= RecordCount).ToSelectStatement()
            .Replace("@0", RecordCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _plainSql = "SELECT id AS Id, name AS Name, age AS Age, salary AS Salary, is_active AS IsActive, created_at AS CreatedAt FROM benchmark WHERE id <= @n";
        _openOrm = _ormlite.OpenDbConnection();
        _openDapper = new SqliteConnection(_dapperConnStr);
        _openDapper.Open();
        _pengSc = BuildPengdowsReadList();
    }

    private static string NewDatabasePath() =>
        Path.Combine(AppContext.BaseDirectory, $"ormlite-bench-{Guid.NewGuid():N}.db");

    private static string ConnectionStringFor(string path) =>
        $"Data Source={path};Pooling=True;Foreign Keys=True";

    // Same schema and the same SeedRows rows for every library's database.
    private static void SeedDatabase(string connStr)
    {
        using var setup = new SqliteConnection(connStr);
        setup.Open();

        // pengdows.crud sets WAL and synchronous=NORMAL on its own database. Set the same on all three, so no library
        // pays a different durability cost (SQLite's default is a full sync on every commit).
        using (var pragma = setup.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;";
            pragma.ExecuteNonQuery();
        }

        using (var cmd = setup.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE benchmark (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    age INTEGER NOT NULL,
                    salary REAL NOT NULL,
                    is_active INTEGER NOT NULL,
                    created_at TEXT NOT NULL
                )
                """;
            cmd.ExecuteNonQuery();
        }

        using var tx = setup.BeginTransaction();
        using var insert = setup.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText =
            "INSERT INTO benchmark (name, age, salary, is_active, created_at) VALUES (@name, @age, @salary, @active, @created)";
        for (var i = 1; i <= SeedRows; i++)
        {
            insert.Parameters.Clear();
            insert.Parameters.AddWithValue("@name", $"Person {i}");
            insert.Parameters.AddWithValue("@age", 20 + (i % 40));
            insert.Parameters.AddWithValue("@salary", 30_000 + i);
            insert.Parameters.AddWithValue("@active", i % 2);
            insert.Parameters.AddWithValue("@created", "2026-01-01T00:00:00Z");
            insert.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private ISqlContainer BuildPengdowsReadList()
    {
        var sc = _gateway.BuildBaseRetrieve("b");
        sc.Query.Append(" WHERE ");
        sc.Query.Append(sc.WrapObjectName("b.id"));
        sc.Query.Append(" <= ");
        var p = sc.AddParameterWithValue("n", DbType.Int32, RecordCount);
        sc.Query.Append(sc.MakeParameterName(p));
        return sc;
    }

    [GlobalCleanup]
    public void GlobalCleanup()
    {
        _pengSc?.Dispose();
        _buildDb?.Dispose();
        _openOrm?.Dispose();
        _openDapper?.Dispose();
        _pengdowsContext?.Dispose();
        _pengdowsContext = null!;

        // Remove the database and its side files so nothing is left behind.
        foreach (var basePath in new[] { _penPath, _dapperPath, _ormPath })
        foreach (var path in new[] { basePath, basePath + "-wal", basePath + "-shm", basePath + "-journal" })
        {
            if (path is not null && File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public void Dispose() => GlobalCleanup();

    private static OlBenchEntity NewEntity(int i) => new()
    {
        Name = $"New {i}",
        Age = 30,
        Salary = 50_000,
        IsActive = true,
        CreatedAt = "2026-01-01T00:00:00Z",
    };

    // ---------------------------------------------------------------- Create

    [Benchmark]
    public async Task Create_Pengdows()
    {
        for (var i = 0; i < RecordCount; i++)
        {
            await _gateway.CreateAsync(NewEntity(i));
        }
    }

    [Benchmark]
    public void Create_OrmLite()
    {
        for (var i = 0; i < RecordCount; i++)
        {
            using var db = _ormlite.OpenDbConnection();
            db.Insert(NewEntity(i), selectIdentity: true);
        }
    }

    [Benchmark]
    public async Task Create_Dapper()
    {
        for (var i = 0; i < RecordCount; i++)
        {
            await using var conn = new SqliteConnection(_dapperConnStr);
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                "INSERT INTO benchmark (name, age, salary, is_active, created_at) VALUES (@Name, @Age, @Salary, @IsActive, @CreatedAt)",
                NewEntity(i));
        }
    }

    // ------------------------------------------------------------ ReadSingle

    [Benchmark]
    public async Task<OlBenchEntity?> ReadSingle_Pengdows()
    {
        OlBenchEntity? result = null;
        for (var i = 0; i < RecordCount; i++)
        {
            result = await _gateway.RetrieveOneAsync((i % SeedRows) + 1);
        }

        return result;
    }

    [Benchmark]
    public OlBenchEntity? ReadSingle_OrmLite()
    {
        OlBenchEntity? result = null;
        for (var i = 0; i < RecordCount; i++)
        {
            using var db = _ormlite.OpenDbConnection();
            result = db.SingleById<OlBenchEntity>((i % SeedRows) + 1);
        }

        return result;
    }

    [Benchmark]
    public async Task<OlBenchEntity?> ReadSingle_Dapper()
    {
        OlBenchEntity? result = null;
        for (var i = 0; i < RecordCount; i++)
        {
            await using var conn = new SqliteConnection(_dapperConnStr);
            await conn.OpenAsync();
            result = await conn.QuerySingleOrDefaultAsync<OlBenchEntity>(
                "SELECT id AS Id, name AS Name, age AS Age, salary AS Salary, is_active AS IsActive, created_at AS CreatedAt FROM benchmark WHERE id = @id",
                new { id = (i % SeedRows) + 1 });
        }

        return result;
    }

    // -------------------------------------------------------------- ReadList

    // Diagnostic: the same single-row read as ReadSingle_Pengdows, but with the SQL built by hand per call (as ReadList does)
    // instead of the RetrieveOneAsync convenience path. Comparing the two shows whether the gap is in the gateway's read path.
    [Benchmark]
    public async Task<OlBenchEntity?> ReadSingle_PengdowsBuilt()
    {
        await using var sc = _gateway.BuildBaseRetrieve("b");
        sc.Query.Append(" WHERE ");
        sc.Query.Append(sc.WrapObjectName("b.id"));
        sc.Query.Append(" = ");
        var p = sc.AddParameterWithValue("id", DbType.Int32, 1);
        sc.Query.Append(sc.MakeParameterName(p));
        return await _gateway.LoadSingleAsync(sc);
    }

    [Benchmark]
    public async Task<List<OlBenchEntity>> ReadList_Pengdows()
    {
        await using var sc = _gateway.BuildBaseRetrieve("b");
        sc.Query.Append(" WHERE ");
        sc.Query.Append(sc.WrapObjectName("b.id"));
        sc.Query.Append(" <= ");
        var p = sc.AddParameterWithValue("n", DbType.Int32, RecordCount);
        sc.Query.Append(sc.MakeParameterName(p));
        return await _gateway.LoadListAsync(sc);
    }

    [Benchmark]
    public List<OlBenchEntity> ReadList_OrmLite()
    {
        using var db = _ormlite.OpenDbConnection();
        return db.Select<OlBenchEntity>(x => x.Id <= RecordCount);
    }

    [Benchmark]
    public async Task<List<OlBenchEntity>> ReadList_Dapper()
    {
        await using var conn = new SqliteConnection(_dapperConnStr);
        await conn.OpenAsync();
        var rows = await conn.QueryAsync<OlBenchEntity>(
            "SELECT id AS Id, name AS Name, age AS Age, salary AS Salary, is_active AS IsActive, created_at AS CreatedAt FROM benchmark WHERE id <= @n",
            new { n = RecordCount });
        return rows.ToList();
    }

    // ---------------------------------------------------------------- Update

    [Benchmark]
    public async Task Update_Pengdows()
    {
        for (var i = 0; i < RecordCount; i++)
        {
            var e = NewEntity(i);
            e.Id = (i % SeedRows) + 1;
            await _gateway.UpdateAsync(e);
        }
    }

    [Benchmark]
    public void Update_OrmLite()
    {
        for (var i = 0; i < RecordCount; i++)
        {
            var e = NewEntity(i);
            e.Id = (i % SeedRows) + 1;
            using var db = _ormlite.OpenDbConnection();
            db.Update(e);
        }
    }

    [Benchmark]
    public async Task Update_Dapper()
    {
        for (var i = 0; i < RecordCount; i++)
        {
            var e = NewEntity(i);
            e.Id = (i % SeedRows) + 1;
            await using var conn = new SqliteConnection(_dapperConnStr);
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                "UPDATE benchmark SET name = @Name, age = @Age, salary = @Salary, is_active = @IsActive, created_at = @CreatedAt WHERE id = @Id",
                e);
        }
    }

    // ---------------------------------------------------------------- Breakdown
    //
    // Three slices of the same ReadList (RecordCount rows, WHERE id <= n):
    //   Build_*          generate the SQL statement only. No database call.
    //   ExecuteOnOpen_*  run the prebuilt statement on a connection that is already open. No open/close in the loop.
    //   Hold_*           open a connection, run the prebuilt statement, release the connection. The whole per-operation cost.
    // Connection lifecycle = Hold minus ExecuteOnOpen. Build is timed separately, so it is not part of Hold.
    // Dapper has no build step (its SQL is a literal). pengdows' ExecuteOnOpen is not measured because the gateway does
    // not expose a pinned-connection read without a transaction, and a transaction would add its own begin/commit cost.

    [Benchmark]
    public string Build_OrmLite() => _buildDb.From<OlBenchEntity>().Where(x => x.Id <= RecordCount).ToSelectStatement();

    [Benchmark]
    public async Task Build_Pengdows()
    {
        await using var sc = BuildPengdowsReadList();
    }

    [Benchmark]
    public List<OlBenchEntity> ExecuteOnOpen_OrmLite() => _openOrm.SqlList<OlBenchEntity>(_ormSql);

    [Benchmark]
    public async Task<IEnumerable<OlBenchEntity>> ExecuteOnOpen_Dapper() =>
        await _openDapper.QueryAsync<OlBenchEntity>(_plainSql, new { n = RecordCount });

    [Benchmark]
    public List<OlBenchEntity> Hold_OrmLite()
    {
        using var db = _ormlite.OpenDbConnection();
        return db.SqlList<OlBenchEntity>(_ormSql);
    }

    [Benchmark]
    public async Task<List<OlBenchEntity>> Hold_Pengdows() => await _gateway.LoadListAsync(_pengSc);

    [Benchmark]
    public async Task<IEnumerable<OlBenchEntity>> Hold_Dapper()
    {
        await using var conn = new SqliteConnection(_dapperConnStr);
        await conn.OpenAsync();
        return await conn.QueryAsync<OlBenchEntity>(_plainSql, new { n = RecordCount });
    }
}

// One entity carries both mappings: pengdows.crud's attributes for the TableGateway arms and ServiceStack's
// (fully qualified here, since the names collide) for the OrmLite arms.
[Table("benchmark")]
[ServiceStack.DataAnnotations.Alias("benchmark")]
public class OlBenchEntity
{
    [Id(false)]
    [Column("id", DbType.Int32)]
    [ServiceStack.DataAnnotations.PrimaryKey]
    [ServiceStack.DataAnnotations.AutoIncrement]
    public int Id { get; set; }

    [Column("name", DbType.String)]
    public string Name { get; set; } = string.Empty;

    [Column("age", DbType.Int32)]
    public int Age { get; set; }

    [Column("salary", DbType.Double)]
    public double Salary { get; set; }

    [Column("is_active", DbType.Boolean)]
    [ServiceStack.DataAnnotations.Alias("is_active")]
    public bool IsActive { get; set; }

    [Column("created_at", DbType.String)]
    [ServiceStack.DataAnnotations.Alias("created_at")]
    public string CreatedAt { get; set; } = string.Empty;
}

// OrmLite's SQLite dialect creates System.Data.SQLite connections. This subclass keeps OrmLite's mapping and SQL generation
// but opens Microsoft.Data.Sqlite connections, so all three libraries in this class use the same driver.
public sealed class MicrosoftSqliteDialect : SqliteOrmLiteDialectProvider
{
    public override System.Data.IDbConnection CreateConnection(string connectionString, Dictionary<string, string>? options) =>
        new SqliteConnection(connectionString);
}
