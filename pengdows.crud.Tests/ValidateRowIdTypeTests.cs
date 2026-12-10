#region

using System;
using System.Data;
using pengdows.crud.attributes;
using Xunit;

#endregion

namespace pengdows.crud.Tests;

public class ValidateRowIdTypeTests : SqlLiteContextTestBase
{
    public ValidateRowIdTypeTests()
    {
        TypeMap.Register<SimpleEntity>();
    }

    [Fact]
    public void Constructor_UnsupportedType_Throws()
    {
        Assert.Throws<TypeInitializationException>(() => new TableGateway<SimpleEntity, DateTime>(Context));
    }

    [Table("Simple")]
    private class SimpleEntity
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }
    }
}