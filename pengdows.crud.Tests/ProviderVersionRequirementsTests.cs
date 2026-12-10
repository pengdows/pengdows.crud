using System;
using System.Data.Common;
using System.Reflection;
using System.Reflection.Emit;
using pengdows.crud.@internal;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// MySqlConnector 2.3.0 through 2.6.0 fail a prepared INSERT ... RETURNING executed a second time on
/// MariaDB ("Expected result set to have 0 columns, but it contains 1 columns") and close the connection;
/// 2.6.1 fixed it (confirmed live on MariaDB 11.4.13, 2026-10-22). pengdows.crud refuses MySqlConnector older
/// than 2.6.1. Every 2.x release reports assembly version 2.0.0.0, so the file version is what is read.
/// </summary>
public sealed class ProviderVersionRequirementsTests
{
    [Theory]
    [InlineData("2.0.0.0")]
    [InlineData("2.3.0.0")]
    [InlineData("2.4.0.0")]
    [InlineData("2.6.0.0")]
    public void MySqlConnector_BelowMinimum_Throws(string fileVersion)
    {
        var ex = Assert.Throws<NotSupportedException>(() =>
            ProviderVersionRequirements.EnsureSupported("MySqlConnector", Version.Parse(fileVersion)));

        Assert.Contains("2.6.1", ex.Message);
        Assert.Contains(fileVersion, ex.Message);
    }

    [Theory]
    [InlineData("2.6.1.0")]
    [InlineData("2.6.2.0")]
    [InlineData("3.0.0.0")]
    public void MySqlConnector_AtOrAboveMinimum_IsAccepted(string fileVersion)
    {
        ProviderVersionRequirements.EnsureSupported("MySqlConnector", Version.Parse(fileVersion));
    }

    [Theory]
    [InlineData("Npgsql", "2.4.0.0")]
    [InlineData("Microsoft.Data.SqlClient", "5.2.0.0")]
    public void OtherProviders_AreNotAffected(string assemblyName, string fileVersion)
    {
        ProviderVersionRequirements.EnsureSupported(assemblyName, Version.Parse(fileVersion));
    }

    // MySql.Data is refused at every version: it fails parts of the ADO.NET contract pengdows.crud relies on
    // (StateChange reports Open -> Open, reader access before Read does not throw, parameter defaults, async command
    // timeouts), and it has data-fidelity problems. Support was reversed on 2026-12-09 by the maintainer.
    [Theory]
    [InlineData("8.4.0.0")]
    [InlineData("9.3.0.0")]
    [InlineData("9.7.0.0")]
    [InlineData("26.10.0.0")]
    public void MySqlData_IsRefusedAtEveryVersion(string fileVersion)
    {
        var ex = Assert.Throws<NotSupportedException>(() =>
            ProviderVersionRequirements.EnsureSupported("MySql.Data", Version.Parse(fileVersion)));

        Assert.Contains("MySql.Data is not supported by pengdows.crud", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MySqlData_WithNoFileVersion_IsRefused()
    {
        Assert.Throws<NotSupportedException>(() =>
            ProviderVersionRequirements.EnsureSupported("MySql.Data", (Version?)null));
    }

    [Fact]
    public void DatabaseContext_WithMySqlData_ThrowsBeforeConnecting()
    {
        var factory = FactoryFromAssembly("MySql.Data", "9.7.0.0");

        var ex = Assert.Throws<NotSupportedException>(() =>
            new DatabaseContext("Server=unreachable.invalid;Database=x", factory));

        Assert.Contains("MySql.Data is not supported by pengdows.crud", ex.Message, StringComparison.Ordinal);
    }

    // pengdows.flatfile previews all report file version 0.2.1.0, so the informational version is compared, with
    // prerelease ordering. 0.2.1-preview.5 cannot filter a DATE or TIME column (pengdows/pengdows.flatfile#1).
    [Theory]
    [InlineData("0.2.1-preview.2+9b7a2bab")]
    [InlineData("0.2.1-preview.5+c0b13e67")]
    [InlineData("0.2.1-preview.6+7e2dec6")]
    [InlineData("0.2.1-preview.10")]
    // preview.29 is the first release whose INTERVAL literal stores a TimeSpan (pengdows.flatfile daceb58): a DAY TO SECOND
    // literal written into an INTERVAL column was stored as "IntervalValue { ... }" and every later read failed.
    [InlineData("0.2.1-preview.28")]
    [InlineData("0.2.1-preview.28+a1b2c3d")]
    [InlineData("0.2.0")]
    // SemVer 11.4.3: a numeric identifier sorts below an alphanumeric one.
    [InlineData("0.2.1-1")]
    [InlineData("0.2.1-1.preview.9")]
    [InlineData("0.2.1-preview.5.alpha")]
    public void FlatFile_BeforePreview29_Throws(string informationalVersion)
    {
        var ex = Assert.Throws<NotSupportedException>(() =>
            ProviderVersionRequirements.EnsureSupported("pengdows.flatfile", informationalVersion));

        Assert.Contains("0.2.1-preview.29", ex.Message);
    }

    [Theory]
    [InlineData("0.2.1-preview.29+daceb58")]
    [InlineData("0.2.1-preview.29")]
    [InlineData("0.2.1-preview.30")]
    [InlineData("0.2.1")]
    [InlineData("0.3.0-alpha.1")]
    // SemVer 11.4.3: an alphanumeric identifier sorts above a numeric one, even one that begins
    // with a digit or a hyphen, which an ordinal comparison puts below "29".
    [InlineData("0.2.1-preview.rc")]
    [InlineData("0.2.1-preview.5a")]
    [InlineData("0.2.1-preview.-1")]
    [InlineData("0.2.1-preview.29.1")]
    public void FlatFile_Preview29OrLater_IsAccepted(string informationalVersion)
    {
        ProviderVersionRequirements.EnsureSupported("pengdows.flatfile", informationalVersion);
    }

    [Fact]
    public void DatabaseContext_WithOldFlatFile_ThrowsBeforeConnecting()
    {
        var factory = FactoryFromAssembly("pengdows.flatfile", "0.2.1.0", "0.2.1-preview.5+c0b13e67");

        var ex = Assert.Throws<NotSupportedException>(() => new DatabaseContext("path=unused", factory));

        Assert.Contains("0.2.1-preview.29", ex.Message);
    }

    [Fact]
    public void MySqlConnector_WithNoFileVersion_IsAccepted()
    {
        // Nothing to compare against; refusing would block a driver we cannot identify.
        ProviderVersionRequirements.EnsureSupported("MySqlConnector", (Version?)null);
    }

    [Fact]
    public void DatabaseContext_WithOldMySqlConnector_ThrowsBeforeConnecting()
    {
        var factory = FactoryFromAssembly("MySqlConnector", "2.4.0.0");

        var ex = Assert.Throws<NotSupportedException>(() =>
            new DatabaseContext("Server=unreachable.invalid;Database=x", factory));

        Assert.Contains("2.6.1", ex.Message);
    }

    // A DbProviderFactory from an in-memory assembly carrying the given name and file version, so the
    // check runs against what the real driver reports without loading an old driver.
    private static DbProviderFactory FactoryFromAssembly(string assemblyName, string fileVersion, string? informationalVersion = null)
    {
        var builder = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.Run);
        builder.SetCustomAttribute(new CustomAttributeBuilder(
            typeof(AssemblyFileVersionAttribute).GetConstructor(new[] { typeof(string) })!,
            new object[] { fileVersion }));
        if (informationalVersion != null)
        {
            builder.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(AssemblyInformationalVersionAttribute).GetConstructor(new[] { typeof(string) })!,
                new object[] { informationalVersion }));
        }
        var type = builder.DefineDynamicModule(assemblyName)
            .DefineType(assemblyName + ".FakeFactory", TypeAttributes.Public | TypeAttributes.Sealed, typeof(DbProviderFactory));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        return (DbProviderFactory)Activator.CreateInstance(type.CreateType()!)!;
    }
}
