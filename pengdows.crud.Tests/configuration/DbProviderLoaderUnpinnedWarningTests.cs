using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using pengdows.crud.configuration;
using Xunit;

namespace pengdows.crud.Tests.configuration;

/// <summary>
/// A provider loaded from <c>AssemblyPath</c> without an <c>AssemblySha256</c> pin is allowed (air-gapped
/// deployments), but the loader must say so at startup, once per provider, and must stay quiet when a pin is set.
/// </summary>
public class DbProviderLoaderUnpinnedWarningTests
{
    private const string ProviderFile = "pengdows.crud.fakeDb.dll";

    private static (DbProviderLoader Loader, RecordingLogger<DbProviderLoader> Logger) LoaderFor(string? sha256)
    {
        var values = new Dictionary<string, string?>
        {
            ["DatabaseProviders:unpinned:ProviderName"] = "unpinned.fakedb",
            ["DatabaseProviders:unpinned:AssemblyPath"] = ProviderFile,
            ["DatabaseProviders:unpinned:FactoryType"] = "pengdows.crud.fakeDb.fakeDbFactory",
        };
        if (sha256 != null)
        {
            values["DatabaseProviders:unpinned:AssemblySha256"] = sha256;
        }

        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var logger = new RecordingLogger<DbProviderLoader>();
        return (new DbProviderLoader(config, logger), logger);
    }

    private static string Sha256Of(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    [Fact]
    public void UnpinnedAssemblyPath_LoadsButWarnsOnce()
    {
        var (loader, logger) = LoaderFor(sha256: null);

        loader.LoadAndRegisterProviders(new ServiceCollection());

        var warnings = logger.Entries
            .Where(e => e.Level == LogLevel.Warning && e.Message.Contains("without an AssemblySha256 pin", StringComparison.Ordinal))
            .ToList();
        Assert.Single(warnings);
    }

    [Fact]
    public void PinnedAssemblyPath_DoesNotWarnAboutMissingPin()
    {
        var (loader, logger) = LoaderFor(Sha256Of(Path.Combine(AppContext.BaseDirectory, ProviderFile)));

        loader.LoadAndRegisterProviders(new ServiceCollection());

        Assert.DoesNotContain(logger.Entries,
            e => e.Message.Contains("without an AssemblySha256 pin", StringComparison.Ordinal));
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
