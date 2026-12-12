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
    public void FakeDbEnlistedTransaction_HasARecordedReason()
    {
        // Added in 2.0.7 (REVIEW_POLICY 4D: every entry added from 2.0.7 on needs its reason here).
        var root = Root();
        var unshipped = File.ReadAllLines(Path.Combine(root, "pengdows.crud.fakeDb", "PublicAPI.Unshipped.txt"));
        var reasons = File.ReadAllLines(Path.Combine(root, "pengdows.crud.fakeDb", "PublicAPI.Unshipped.reasons.txt"));
        const string member = "fakeDbConnection.EnlistedTransaction";

        Assert.Contains(unshipped, line => line.StartsWith("pengdows.crud.fakeDb." + member + ".get ", StringComparison.Ordinal));
        var reason = reasons.FirstOrDefault(r => r.StartsWith(member + ": ", StringComparison.Ordinal));
        Assert.True(reason != null && reason.Length > member.Length + 2, $"no recorded reason for {member}");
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
