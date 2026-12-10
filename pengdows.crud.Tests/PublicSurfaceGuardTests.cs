using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using pengdows.crud.dialects;
using pengdows.crud.fakeDb;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// Public is permanent: adding an API later costs a minor version and removing one costs a major, so nothing is public
/// unless a consumer needs it. These pin what 2.0.6 pulled back before it shipped, and keep raw ADO.NET objects from
/// spreading further through the public surface than the three properties that already shipped in 2.0.5.
/// </summary>
public class PublicSurfaceGuardTests
{
    private static readonly Assembly Core = typeof(DatabaseContext).Assembly;
    private static readonly Assembly Abstractions = typeof(ISqlDialect).Assembly;
    private static readonly Assembly FakeDb = typeof(fakeDbFactory).Assembly;

    // The provider objects whose lifetime the library governs. Matched by exact type: the tracked wrappers that stand
    // in for them are the governed alternative, not a leak.
    private static readonly HashSet<Type> RawAdoNet = new()
    {
        typeof(DbConnection), typeof(DbCommand), typeof(DbDataReader), typeof(DbTransaction), typeof(DbDataSource),
        typeof(DbBatch), typeof(IDbConnection), typeof(IDbCommand), typeof(IDataReader), typeof(IDbTransaction)
    };

    public static TheoryData<string> ProviderShapedDoubles => new()
    {
        "fakeDbNpgsqlParameter",
        "fakeDbOracleParameter",
        "fakeDbInformixParameter",
        "fakeDbInterBaseParameter",
        "fakeNpgsqlDbType",
        "fakeOracleDbType",
        "fakeIfxType",
        "fakeIBDbType",
        "fakeDbProviderDecimal"
    };

    public static TheoryData<string> DialectPlumbing => new()
    {
        "IsEmbeddedSingleWriterEngine",
        "DetectInMemoryKind",
        "GetReleaseSavepointSql",
        "CoerceConnectionMode",
        "IsClientServerDatabase",
        "SupportsPaging",
        "SupportsSemicolonStatementSeparator",
        "JoinParenthesization"
    };

    // fakeDb imitates provider parameters so the library's reflection-based code has something of the right shape to
    // set. That is how fakeDb works, not something a consumer needs; what a test inspects is CapturedParameter, which
    // reports the provider type by name.
    [Theory]
    [MemberData(nameof(ProviderShapedDoubles))]
    public void FakeDb_ProviderShapedDoubles_ExistButAreNotPublic(string name)
    {
        var type = FakeDb.GetTypes().SingleOrDefault(t => t.Name == name);

        Assert.NotNull(type);
        Assert.False(type!.IsVisible, $"{name} is part of the public API of pengdows.crud.fakeDb.");
    }

    // How the context and its dialects divide the work between them is the library's own business.
    [Theory]
    [MemberData(nameof(DialectPlumbing))]
    public void ISqlDialect_DoesNotExposeTheContextsOwnPlumbing(string member)
    {
        Assert.Empty(typeof(ISqlDialect).GetMember(member));
    }

    [Theory]
    [InlineData("InMemoryKind")]
    [InlineData("JoinParenthesization")]
    public void TheEnumsBehindThatPlumbing_AreNotPublic(string name)
    {
        var visible = new[] { Core, Abstractions, FakeDb }
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsVisible && t.Name == name)
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(visible);
    }

    // A nested protected type is API for every subclass of the gateway.
    [Fact]
    public void TheGatewaysAuditSnapshot_IsNotVisibleToSubclasses()
    {
        var nested = typeof(BaseTableGateway<>)
            .GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
            .SingleOrDefault(t => t.Name == "AuditFieldSnapshot");

        Assert.True(nested == null || nested.IsNestedPrivate || nested.IsNestedAssembly,
            "AuditFieldSnapshot is visible to subclasses of BaseTableGateway.");
    }

    // The constructor that takes a DbDataSource shipped in 2.0.5. A second way in is not needed, and a data source is
    // exactly the object that lets a caller bypass the governor.
    [Fact]
    public void DatabaseContext_HasNoNewPublicFactoryThatTakesADataSource()
    {
        var factories = typeof(DatabaseContext)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name == "CreateAsync" && m.GetParameters().Any(p => p.ParameterType == typeof(DbDataSource)))
            .Select(m => m.ToString())
            .ToList();

        Assert.Empty(factories);
    }

    // Pool governance (no leaked connections, readers or transactions) depends on callers never holding a raw
    // ADO.NET object. Three DataSource properties shipped in 2.0.5 and can only go in 3.0 (docs/FUTURE_WORK.md,
    // API-001); nothing may be added to them.
    [Fact]
    public void NoPublicOutputExposesARawAdoNetObject_BeyondTheThreeThatShippedIn205()
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in new[] { Core, Abstractions }.SelectMany(a => a.GetTypes()).Where(IsReachableFromOutside))
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                     BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var member in type.GetMembers(all))
            {
                if (OutputTypeOf(member) is { } output && IsRaw(output))
                {
                    found.Add($"{type.FullName}.{member.Name}");
                }
            }
        }

        Assert.Equal(
            new[]
            {
                "pengdows.crud.DatabaseContext.DataSource",
                "pengdows.crud.IDatabaseContext.DataSource",
                "pengdows.crud.TransactionContext.DataSource"
            },
            found.ToArray());
    }

    // The output guard above does not see inputs: a public method that accepts a raw connection or command hands the
    // caller a way to bypass governance just as a returned one does. Every such input shipped in 2.0.5 and goes in 3.0;
    // nothing may be added to this list.
    [Fact]
    public void NoPublicInputAcceptsARawAdoNetObject_BeyondTheListShippedIn205()
    {
        var found = RawInputMembersOf(new[] { Core, Abstractions }.SelectMany(a => a.GetTypes()).Where(IsReachableFromOutside));

        Assert.Equal(
            new[]
            {
                "pengdows.crud.DatabaseContext..ctor",
                "pengdows.crud.connection.ConnectionLocalState.ComputeShapeHash", // API-002 (3.0)
                "pengdows.crud.dialects.ISqlDialect.GetLastInsertedIdFromCommand"
            },
            found.ToArray());
    }

    // A public type that inherits a System.Data connection, command, reader or transaction type hands every caller
    // that type's whole surface. ITrackedReader (2.0.5) is the one governed wrapper that does so on purpose: it is a
    // lease that holds the connection lock until disposed and the provider's own reader never leaves the library, and
    // being an IDataReader is what lets it feed DataTable.Load and the mappers. Nothing else may; a second such type
    // needs a recorded reason (REVIEW_POLICY.md 4D) and an entry here.
    [Fact]
    public void NoPublicTypeInheritsARawAdoNetType_ExceptTheGovernedReaderLease()
    {
        var rawBases = new HashSet<Type>(RawAdoNet) { typeof(IDataRecord) };
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in new[] { Core, Abstractions }.SelectMany(a => a.GetTypes()).Where(IsReachableFromOutside))
        {
            var inheritsRaw = type.GetInterfaces().Any(rawBases.Contains) ||
                              Ancestors(type).Any(rawBases.Contains);
            if (inheritsRaw)
            {
                found.Add(type.FullName!);
            }
        }

        Assert.Equal(new[] { "pengdows.crud.wrappers.ITrackedReader" }, found.ToArray());
    }

    // A member that an interface inherits is still callable through the inheriting type, so an input that is not declared
    // on the type itself must still be reported on it.
    [Fact]
    public void RawInputInheritedFromABase_IsReported_OnTheInheritingType()
    {
        var found = RawInputMembersOf(new[] { typeof(IRawInputInheritor) });

        Assert.Contains($"{typeof(IRawInputInheritor).FullName}.Take", found);
    }

    public interface IRawInputBase
    {
        void Take(DbCommand? command);
    }

    public interface IRawInputInheritor : IRawInputBase
    {
    }

    private static SortedSet<string> RawInputMembersOf(IEnumerable<Type> types)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                     BindingFlags.Static | BindingFlags.DeclaredOnly;

            // Reflection reports an interface's inherited members only on the interface that declares them, so walk the
            // base interfaces and base classes too, and report each one under the type that exposes it.
            foreach (var declaringType in new[] { type }.Concat(type.GetInterfaces()).Concat(Ancestors(type)))
            {
                foreach (var method in declaringType.GetMethods(all).Where(m => ReachableAccessor(m) && !m.IsSpecialName))
                {
                    if (method.GetParameters().Any(p => IsRaw(p.ParameterType)))
                    {
                        found.Add($"{type.FullName}.{method.Name}");
                    }
                }
            }

            foreach (var ctor in type.GetConstructors(all).Where(c => c.IsPublic || c.IsFamily || c.IsFamilyOrAssembly))
            {
                if (ctor.GetParameters().Any(p => IsRaw(p.ParameterType)))
                {
                    found.Add($"{type.FullName}..ctor");
                }
            }
        }

        return found;
    }

    private static IEnumerable<Type> Ancestors(Type type)
    {
        for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            yield return baseType;
        }
    }

    private static bool IsReachableFromOutside(Type type) =>
        type.IsVisible || (type.IsNested && (type.IsNestedFamily || type.IsNestedFamORAssem));

    // What a member hands back: a property's or field's type, an event's handler, a method's return type.
    private static Type? OutputTypeOf(MemberInfo member)
    {
        switch (member)
        {
            case PropertyInfo p when ReachableAccessor(p.GetMethod) || ReachableAccessor(p.SetMethod):
                return p.PropertyType;
            case FieldInfo f when f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly:
                return f.FieldType;
            case EventInfo e when ReachableAccessor(e.AddMethod):
                return e.EventHandlerType;
            case MethodInfo m when !m.IsSpecialName && ReachableAccessor(m):
                return m.ReturnType;
            default:
                return null;
        }
    }

    private static bool ReachableAccessor(MethodInfo? method) =>
        method != null && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly);

    private static bool IsRaw(Type type)
    {
        if (RawAdoNet.Contains(type))
        {
            return true;
        }

        if (type.IsArray)
        {
            return IsRaw(type.GetElementType()!);
        }

        return type.IsGenericType && type.GetGenericArguments().Any(IsRaw);
    }
}
