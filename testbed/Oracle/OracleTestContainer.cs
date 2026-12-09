#region

using DotNet.Testcontainers.Builders;
using Oracle.ManagedDataAccess.Client;
using pengdows.crud;
using IContainer = DotNet.Testcontainers.Containers.IContainer;

#endregion

namespace testbed.Oracle;

public class OracleTestContainer : TestContainer
{
    private const string _password = "mysecurepassword";
    private const string _username = "system";
    private const int _port = 1521;
    private readonly IContainer _container;
    private string? _connectionString;
    private readonly string _sid;

    public OracleTestContainer(string? requestedImage = null)
    {
        var image = requestedImage ?? Environment.GetEnvironmentVariable("ORACLE_IMAGE") ?? TestbedImageMatrix.Latest("Oracle");
        var isXe = image.Contains("xe", StringComparison.OrdinalIgnoreCase);
        // Oracle's registry images (database/enterprise, e.g. 12.2.0.1 for the 12.2 floor) take DB_PASSWD
        // and serve the PDB as ORCLPDB1.localdomain.
        var isOracleRegistry = image.StartsWith("container-registry.oracle.com/database/enterprise", StringComparison.OrdinalIgnoreCase);
        // Images built by Oracle's docker-images scripts (EE/SE2, e.g. a local 12.2 with AL32UTF8) serve ORCLPDB1.
        var isOracleBuilt = image.StartsWith("oracle/database:", StringComparison.OrdinalIgnoreCase) && !isXe;
        _sid = isOracleRegistry ? "ORCLPDB1.localdomain" : isOracleBuilt ? "ORCLPDB1" : isXe ? "XEPDB1" : "FREEPDB1";
        var passwordEnvVar = isOracleRegistry ? "DB_PASSWD"
            : image.StartsWith("oracle/database:", StringComparison.OrdinalIgnoreCase) ? "ORACLE_PWD" : "ORACLE_PASSWORD";

        Console.WriteLine($"[Oracle] Using image: {image} (SID: {_sid})");

        _container = new ContainerBuilder()
            .WithImage(image)
            .WithEnvironment(passwordEnvVar, _password)
            .WithEnvironment("ORACLE_CHARACTERSET", "AL32UTF8")
            .WithExposedPort(_port)
            .WithPortBinding(_port, true) // dynamic host binding
            .WithWaitStrategy(Wait.ForUnixContainer().UntilPortIsAvailable(_port))
            .Build();
    }

    public override async Task StartAsync()
    {
        await _container.StartAsync();

        var hostPort = _container.GetMappedPublicPort(_port);

        // Use TNS format for Oracle pluggable database
        _connectionString =
            $@"User Id={_username};Password={_password};Data Source=(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=localhost)(PORT={hostPort}))(CONNECT_DATA=(SERVICE_NAME={_sid})));";

        // Wait for Oracle to be truly ready for connections
        await WaitForDbToStart(OracleClientFactory.Instance, _connectionString, _container,
            300); // 300s safety margin; the full-faststart image typically starts in about a minute
    }

    public override Task<IExecutionContext> GetDatabaseContextAsync(IServiceProvider services)
    {
        if (_connectionString is null)
        {
            throw new InvalidOperationException("Container not started yet.");
        }

        return Task.FromResult<IExecutionContext>(
            new DatabaseContext(_connectionString, OracleClientFactory.Instance));
    }

    protected override ValueTask DisposeAsyncCore()
    {
        return _container.DisposeAsync();
    }
}