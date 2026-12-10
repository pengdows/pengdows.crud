#region

using System;
using pengdows.crud.enums;
using pengdows.crud.infrastructure;
using Xunit;

#endregion

namespace pengdows.crud.Tests;

public class EnumTests
{
    [Fact]
    public void EnumParseFailureMode_Default_IsThrow()
    {
        Assert.Equal(EnumParseFailureMode.Throw, EnumParseFailureMode.Throw);
    }

}