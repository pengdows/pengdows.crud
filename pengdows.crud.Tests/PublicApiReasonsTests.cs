using System;
using System.IO;
using System.Linq;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// REVIEW_POLICY 4D requires every new public member to carry a recorded reason. The Roslyn public API analyzer rejects
/// comments in PublicAPI.Unshipped.txt (RS0017), so the reasons live in PublicAPI.Unshipped.reasons.txt next to it, one
/// "ISqlDialect.Member: reason" line per member. This pins that every ISqlDialect entry in the unshipped file has one.
/// </summary>
public sealed class PublicApiReasonsTests
{
    private const string Prefix = "pengdows.crud.dialects.ISqlDialect.";

    [Fact]
    public void EveryUnshippedISqlDialectMember_HasARecordedReason()
    {
        var root = Root();
        var unshipped = File.ReadAllLines(Path.Combine(root, "pengdows.crud.abstractions", "PublicAPI.Unshipped.txt"));
        var reasons = File.ReadAllLines(Path.Combine(root, "pengdows.crud.abstractions", "PublicAPI.Unshipped.reasons.txt"));

        var members = unshipped
            .Where(line => line.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(line => line.Substring(Prefix.Length).Split('.')[0])
            .Distinct()
            .ToList();

        Assert.NotEmpty(members);
        foreach (var member in members)
        {
            var key = "ISqlDialect." + member + ": ";
            var line = reasons.FirstOrDefault(r => r.StartsWith(key, StringComparison.Ordinal));
            Assert.True(line != null && line.Length > key.Length, $"no recorded reason for {key.TrimEnd(' ', ':')}");
        }
    }

    [Fact]
    public void FakeDbEnlistedTransaction_IsNotPublic_BecauseTheMemberIsRemovedFromThePublicSurfaceIn3_0()
    {
        // Added in 2.0.7 and made internal before release: 3.0 does not ship it, so shipping it in 2.0.7 would be a
        // removal with no warning. It is a test-check helper; fakeDb's InternalsVisibleTo lets the tests read it.
        var root = Root();
        var unshipped = File.ReadAllLines(Path.Combine(root, "pengdows.crud.fakeDb", "PublicAPI.Unshipped.txt"));
        var reasons = File.ReadAllLines(Path.Combine(root, "pengdows.crud.fakeDb", "PublicAPI.Unshipped.reasons.txt"));
        const string member = "fakeDbConnection.EnlistedTransaction";

        Assert.DoesNotContain(unshipped, line => line.Contains(member, StringComparison.Ordinal));
        Assert.DoesNotContain(reasons, line => line.StartsWith(member + ":", StringComparison.Ordinal));
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "pengdows.crud.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}
