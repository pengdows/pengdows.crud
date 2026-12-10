using System.Reflection;
using pengdows.crud.dialects;
using Xunit;

namespace pengdows.crud.Tests.dialects;

/// <summary>
/// Dialect plumbing the core uses internally (capability flags and MERGE/whitespace details) lives on
/// IInternalSqlDialect, which is internal to pengdows.crud.abstractions, and must not sit on the public ISqlDialect.
/// The SQL fragments that hangfire and other consumers build hand-written SQL from (UTC clock expression, table-less
/// SELECT suffix, skip-locked clause and table hint) are public ISqlDialect members, so they must not be left internal.
/// </summary>
public class DialectPlumbingPlacementTests
{
    public static TheoryData<string> InternalPlumbingMembers => new()
    {
        "PreservesTrailingWhitespace",
        "RequiresMergeStatementTerminator",
    };

    public static TheoryData<string> PublicSqlFragmentMembers => new()
    {
        "CurrentUtcTimestampExpression",
        "SelectWithoutTableSuffix",
        "SkipLockedClause",
        "SkipLockedTableHint",
    };

    [Theory]
    [MemberData(nameof(InternalPlumbingMembers))]
    public void InternalPlumbingMember_IsNotOnThePublicISqlDialect(string member)
    {
        Assert.Null(typeof(ISqlDialect).GetProperty(member));
    }

    [Theory]
    [MemberData(nameof(InternalPlumbingMembers))]
    public void InternalPlumbingMember_IsOnTheInternalDialectInterface(string member)
    {
        var internalDialect = typeof(ISqlDialect).Assembly.GetType("pengdows.crud.dialects.IInternalSqlDialect");

        Assert.NotNull(internalDialect);
        Assert.NotNull(internalDialect!.GetProperty(member, BindingFlags.Public | BindingFlags.Instance));
    }

    [Theory]
    [MemberData(nameof(PublicSqlFragmentMembers))]
    public void PublicSqlFragmentMember_IsOnThePublicISqlDialect(string member)
    {
        Assert.NotNull(typeof(ISqlDialect).GetProperty(member, BindingFlags.Public | BindingFlags.Instance));
    }

    [Theory]
    [MemberData(nameof(PublicSqlFragmentMembers))]
    public void PublicSqlFragmentMember_HasADefaultSoExistingImplementersStillCompile(string member)
    {
        // A default interface member: implementers outside this assembly do not have to provide it.
        var getter = typeof(ISqlDialect).GetProperty(member, BindingFlags.Public | BindingFlags.Instance)!.GetMethod!;

        Assert.False(getter.IsAbstract);
    }

    [Theory]
    [MemberData(nameof(PublicSqlFragmentMembers))]
    public void PublicSqlFragmentMember_IsNotDuplicatedOnTheInternalDialectInterface(string member)
    {
        var internalDialect = typeof(ISqlDialect).Assembly.GetType("pengdows.crud.dialects.IInternalSqlDialect");

        Assert.NotNull(internalDialect);
        Assert.Null(internalDialect!.GetProperty(member, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));
    }
}
