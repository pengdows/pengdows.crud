#region

using System.Data.Common;
using AdoNetCore.AseClient;
using DotNet.Testcontainers.Containers;
using FirebirdSql.Data.FirebirdClient;
using Informix.Net.Core;
using Oracle.ManagedDataAccess.Client;
using pengdows.crud;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;

#endregion

namespace testbed;

public abstract class TestContainer : SafeAsyncDisposableBase, ITestContainer
{
    public async Task RunTestWithContainerAsync<TTestProvider>(
        IServiceProvider services,
        Func<IExecutionContext, IServiceProvider, TTestProvider> testProviderFactory)
        where TTestProvider : TestProvider
    {
        await StartAsync();
        var dbContext = await GetDatabaseContextAsync(services);
        var testProvider = testProviderFactory(dbContext, services);

        Console.WriteLine($"Running test with container: {GetType().Name}");
        await testProvider.RunTest();
        Console.WriteLine(
            $"Test finished: PeakOpenConnections={dbContext.PeakOpenConnections} CurrentOpenConnection={dbContext.NumberOfOpenConnections}");
    }

    public abstract Task StartAsync();
    public abstract Task<IExecutionContext> GetDatabaseContextAsync(IServiceProvider services);

    protected async Task WaitForDbToStart(DbProviderFactory instance, string connectionString, IContainer container,
        int numberOfSecondsToWait = 60)
    {
        var overrideTimeout = Environment.GetEnvironmentVariable("TESTBED_STARTUP_TIMEOUT_SECONDS");
        if (!string.IsNullOrWhiteSpace(overrideTimeout)
            && int.TryParse(overrideTimeout, out var overrideSeconds)
            && overrideSeconds > 0)
        {
            numberOfSecondsToWait = overrideSeconds;
        }

        var csb = instance.CreateConnectionStringBuilder() ?? new DbConnectionStringBuilder();
        csb.ConnectionString = connectionString;

        var timeout = TimeSpan.FromSeconds(numberOfSecondsToWait);
        var startTime = DateTime.UtcNow;

        var lastError = string.Empty;
        while (DateTime.UtcNow - startTime < timeout)
        {
            var created = instance.CreateConnection();
            if (created is null)
            {
                throw new InvalidOperationException("DbProviderFactory.CreateConnection() returned null.");
            }

            await using var connection = created;
            try
            {
                connection.ConnectionString = csb.ConnectionString;

                await connection.OpenAsync();
                await connection.CloseAsync();
                return;
            }
            catch (OracleException ex)
            {
                var currentError = ex.Message;
                if (currentError != lastError)
                {
                    Console.WriteLine($"  [waiting] Oracle not ready yet: {currentError}");
                }
                lastError = currentError;
                await Task.Delay(1000);
            }
            catch (FbException ex) when (ex.Message.Contains("I/O error"))
            {
                try
                {
                    if (csb is not FbConnectionStringBuilder orig)
                    {
                        throw new InvalidOperationException("Connection string builder is not valid.");
                    }

                    var db = orig.Database;
                    if (string.IsNullOrWhiteSpace(db))
                    {
                        throw new InvalidOperationException("Database path is not specified.");
                    }

                    var csbTemp = new FbConnectionStringBuilder
                    {
                        DataSource = orig.DataSource,
                        Port = orig.Port,
                        UserID = orig.UserID,
                        Password = orig.Password,
                        Charset = orig.Charset,
                        Pooling = false
                    };

                    await using var createConn = instance.CreateConnection();
                    if (createConn is null)
                    {
                        throw new InvalidOperationException("DbProviderFactory.CreateConnection() returned null.");
                    }

                    createConn.ConnectionString = csbTemp.ConnectionString;

                    await using var createCmd = createConn.CreateCommand();
                    if (createCmd is null)
                    {
                        throw new InvalidOperationException("CreateCommand() returned null.");
                    }

                    createCmd.CommandText = $"CREATE DATABASE '{db}';";

                    await createConn.OpenAsync();
                    await createCmd.ExecuteNonQueryAsync();
                }
                catch (Exception ex1)
                {
                    var currentError = ex1.Message;
                    if (currentError != lastError)
                    {
                        Console.WriteLine($"  [waiting] Firebird create database failed: {currentError}");
                    }
                    lastError = currentError;
                }
            }
            catch (AseException aseException)
            {
                var currentError = aseException.Message;
                if (currentError != lastError)
                {
                    Console.WriteLine($"  [waiting] Sybase ASE not ready yet: {currentError}");
                }
                lastError = currentError;
                await Task.Delay(1000);
            }
            catch (IfxException ifxException) when (ifxException.Message.Contains("Database not found"))
            {
                // CONFIRMED live: this image only provisions sysmaster/sysutils/sysuser/sysadmin
                // at startup — no application-level demo database exists, and there is no
                // documented env var to request one. Create it ourselves on a bootstrap
                // connection with no Database= (which the server accepts once On-Line), then let
                // the outer loop retry the real connection string against the now-real database.
                try
                {
                    if (csb is not IfxConnectionStringBuilder orig)
                    {
                        throw new InvalidOperationException("Connection string builder is not an IfxConnectionStringBuilder.");
                    }

                    var db = orig.Database;
                    if (string.IsNullOrWhiteSpace(db))
                    {
                        throw new InvalidOperationException("Database name is not specified.");
                    }

                    var csbTemp = new IfxConnectionStringBuilder(orig.ConnectionString) { Database = "" };

                    await using var createConn = instance.CreateConnection();
                    if (createConn is null)
                    {
                        throw new InvalidOperationException("DbProviderFactory.CreateConnection() returned null.");
                    }

                    createConn.ConnectionString = csbTemp.ConnectionString;

                    await using var createCmd = createConn.CreateCommand();
                    if (createCmd is null)
                    {
                        throw new InvalidOperationException("CreateCommand() returned null.");
                    }

                    createCmd.CommandText = $"CREATE DATABASE {db} WITH LOG;";

                    await createConn.OpenAsync();
                    await createCmd.ExecuteNonQueryAsync();
                }
                catch (Exception ex1)
                {
                    var currentError = ex1.Message;
                    if (currentError != lastError)
                    {
                        Console.WriteLine($"  [waiting] Informix create database failed: {currentError}");
                    }
                    lastError = currentError;
                    await Task.Delay(1000);
                }
            }
            catch (IfxException ifxException)
            {
                var currentError = ifxException.Message;
                if (currentError != lastError)
                {
                    Console.WriteLine($"  [waiting] Informix not ready yet: {currentError}");
                }
                lastError = currentError;
                await Task.Delay(1000);
            }
            catch (Exception ex)
            {
                var currentError = ex.Message;
                if (currentError != lastError)
                {
                    Console.WriteLine($"  [waiting] {currentError}");
                }

                lastError = currentError;
                await Task.Delay(1000);
            }
        }

        throw new TimeoutException($"Could not connect after {numberOfSecondsToWait}s. Last error: {lastError}");
    }

    protected virtual ValueTask DisposeAsyncCore()
    {
        // Override this in derived test container classes if they hold disposable resources
        return ValueTask.CompletedTask;
    }

    protected override ValueTask DisposeManagedAsync()
    {
        // Delegate to derived classes' async core
        return DisposeAsyncCore();
    }
}