using System.Collections.Generic;
using System.Linq;
using pengdows.crud.attributes;
using Xunit;

namespace pengdows.crud.Tests.Removals3_0;

/// <summary>
/// 3.0 removes the inert type-mapping attributes and the EnumStorage enum: each is marked
/// <c>[Obsolete(..., removed in 3.0)]</c>, does nothing at runtime, and has no replacement needed by the
/// library itself. These pins fail while the types still ship and pass once they are removed.
/// </summary>
public class InertTypeAttributesRemovedTests
{
    private static readonly string[] RemovedNames =
    {
        "EnumStorage",
        "DbEnumAttribute",
        "JsonContractAttribute",
        "ConcurrencyTokenAttribute",
        "RangeTypeAttribute",
        "ComputedAttribute",
        "CaseInsensitiveAttribute",
        "AsStringAttribute",
        "MaxLengthForInlineAttribute",
        "AllowZeroDateAttribute",
        "CaseFoldOnReadAttribute",
        "SpatialTypeAttribute",
        "CurrencyAttribute",
    };

    [Theory]
    [MemberData(nameof(Names))]
    public void InertType_IsNotShipped(string name)
    {
        var assembly = typeof(TableAttribute).Assembly;

        Assert.Null(assembly.GetType("pengdows.crud.types.attributes." + name));
    }

    public static IEnumerable<object[]> Names() => RemovedNames.Select(name => new object[] { name });
}
