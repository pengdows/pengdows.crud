#region

using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using pengdows.crud.attributes;
using pengdows.crud.exceptions;
using pengdows.crud.types.valueobjects;
using Xunit;

#endregion

namespace pengdows.crud.Tests;

public class TypeMapRegistryTests
{
    [Fact]
    public void Register_AddsAndRetrievesTableInfo()
    {
        var registry = new TypeMapRegistry();
        registry.Register<MyEntity>();

        var info = registry.GetTableInfo<MyEntity>();
        Assert.NotNull(info);
        Assert.Equal("Id", info.Id?.Name);
    }

    [Fact]
    public void GetTableInfo_ThrowsIfMultipleVersions()
    {
        var registry = new TypeMapRegistry();
        Assert.Throws<TooManyColumns>(() => registry.GetTableInfo<MultipleVersions>());
    }

    [Fact]
    public void GetTableInfo_ThrowsIfMultipleCorrelationTokens()
    {
        var registry = new TypeMapRegistry();
        Assert.Throws<TooManyColumns>(() => registry.GetTableInfo<MultipleCorrelationTokens>());
    }

    [Fact]
    public void Clear_RemovesCachedTableInfo_SoANewRegistrationReplacesIt()
    {
        var registry = new TypeMapRegistry();
        var before = registry.GetTableInfo<MyEntity>();

        registry.Clear();
        var after = registry.GetTableInfo<MyEntity>();

        // Different TableInfo instances confirms the cache entry was actually dropped and rebuilt,
        // not just that GetTableInfo happens to return equal-looking data.
        Assert.NotSame(before, after);
    }

    [Fact]
    public void GetTableInfo_ThrowsIfIdMarkedPrimaryKey()
    {
        var registry = new TypeMapRegistry();
        Assert.Throws<PrimaryKeyOnRowIdColumn>(() => registry.GetTableInfo<IdWithPrimaryKey>());
    }

    [Fact]
    public void GetTableInfo_ThrowsIfMultipleIds()
    {
        var registry = new TypeMapRegistry();
        Assert.Throws<TooManyColumns>(() => registry.GetTableInfo<MultipleIds>());
    }

    [Fact]
    public void GetTableInfo_ThrowsIfNoColumnAttributes()
    {
        var registry = new TypeMapRegistry();
        var ex = Assert.Throws<NoColumnsFoundException>(() => registry.GetTableInfo<NoColumns>());
        Assert.Contains("no properties, marked as columns", ex.Message);
    }

    [Fact]
    public void GetTableInfo_ThrowsIfMissingTableAttribute()
    {
        var registry = new TypeMapRegistry();
        var ex = Assert.Throws<SqlGenerationException>(() => registry.GetTableInfo<NoTable>());
        Assert.Contains("does not have a TableAttribute", ex.Message);
    }

    [Fact]
    public void GetTableInfo_SetsHasAuditColumns_WhenPresent()
    {
        var registry = new TypeMapRegistry();
        registry.Register<AuditOnOnlyEntity>();

        var info = registry.GetTableInfo<AuditOnOnlyEntity>();

        Assert.True(info.HasAuditColumns);
    }

    [Fact]
    public void GetTableInfo_SetsHasAuditColumnsFalse_WhenAbsent()
    {
        var registry = new TypeMapRegistry();
        registry.Register<MyEntity>();

        var info = registry.GetTableInfo<MyEntity>();

        Assert.False(info.HasAuditColumns);
    }

    [Fact]
    public void GetTableInfo_StoresOrdinalAndPkOrder()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<OrderedEntity>();

        var columns1 = info.OrderedColumns;
        var columns2 = info.OrderedColumns;
        Assert.Same(columns1, columns2);
        Assert.Equal(new[] { "A", "B" }, columns1.Select(c => c.Name));

        var pks = info.PrimaryKeys;
        Assert.Equal(new[] { "A", "B" }, pks.Select(c => c.Name));
    }

    [Fact]
    public void GetTableInfo_AutoAssignsOrdinalWhenZero()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<MyEntity>();
        var ordinals = info.Columns.Values.Select(c => c.Ordinal).ToList();
        Assert.Equal(new[] { 1 }, ordinals);
    }

    [Fact]
    public void GetTableInfo_FillsMissingOrdinalsSequentially()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<MixedOrdinalEntity>();

        Assert.Equal(1, info.Columns["First"].Ordinal);
        Assert.Equal(3, info.Columns["Second"].Ordinal);
        Assert.Equal(2, info.Columns["Third"].Ordinal);
    }

    [Fact]
    public void GetTableInfo_SucceedsWithPrimaryKeysOnly()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<PkOnlyEntity>();
        Assert.NotNull(info);
        Assert.Single(info.PrimaryKeys);  // PkOnlyEntity has exactly one [PrimaryKey(1)] column
    }

    [Fact]
    public void ITableInfo_Columns_ReturnsReadOnlyDictionary_PreventingAccidentalMutation()
    {
        // P0-1 regression: ITableInfo.Columns must be typed as IReadOnlyDictionary so that
        // code holding ITableInfo cannot call .Clear(), .Add(), or the set indexer without
        // an explicit downcast. The compile-time type must not be Dictionary<,>.
        var registry = new TypeMapRegistry();
        ITableInfo info = registry.GetTableInfo<MixedOrdinalEntity>()!;

        // The interface property must expose IReadOnlyDictionary (not the mutable Dictionary).
        IReadOnlyDictionary<string, IColumnInfo> columns = info.Columns;
        Assert.NotNull(columns);
        Assert.True(columns.ContainsKey("First"));

        // Verify the read path works: ordinal lookup via IReadOnlyDictionary indexer.
        Assert.Equal(1, columns["First"].Ordinal);
    }

    [Fact]
    public void GetTableInfo_ThrowsIfNoKeyDefined()
    {
        var registry = new TypeMapRegistry();
        Assert.Throws<SqlGenerationException>(() => registry.GetTableInfo<NoKeyEntity>());
    }

    [Fact]
    public void GetTableInfo_SucceedsWithEnumColumn()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<EnumValidEntity>();
        Assert.True(info.Columns["State"].IsEnum);
    }

    [Fact]
    public void GetTableInfo_AllowsEnumColumnOnNonEnum()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<EnumAttrOnNonEnum>();
        var propType = typeof(EnumAttrOnNonEnum).GetProperty("Name")?.PropertyType;
        Assert.False(propType?.IsEnum);
        Assert.True(info.Columns["Name"].IsEnum);
    }

    [Fact]
    public void GetTableInfo_InfersEnumPropertyMissingAttribute()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<EnumMissingAttr>();
        var propType = typeof(EnumMissingAttr).GetProperty("State")?.PropertyType;
        Assert.True(propType?.IsEnum);
        Assert.True(info.Columns["State"].IsEnum);
    }

    [Fact]
    public void GetTableInfo_SucceedsWithJsonString()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<JsonValidEntity>();
        Assert.True(info.Columns["Data"].IsJsonType);
    }

    [Fact]
    public void GetTableInfo_AllowsJsonNotString()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<JsonInvalidEntity>();
        Assert.Equal(DbType.Int32, info.Columns["Data"].DbType);
        Assert.True(info.Columns["Data"].IsJsonType);
    }

    [Fact]
    public void GetTableInfo_InfersJsonWhenAttributeMissing()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<StringPayloadEntity>();

        Assert.True(info.Columns["Payload"].IsJsonType);
    }

    [Fact]
    public void GetTableInfo_TrimsColumnNames()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<WhitespaceColumnEntity>();

        Assert.True(info.Columns.ContainsKey("Clean"));
    }

    [Fact]
    public void GetTableInfo_InfersBinaryJson()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<BinaryJsonEntity>();

        Assert.True(info.Columns["Payload"].IsJsonType);
    }

    [Fact]
    public void GetTableInfo_ThrowsOnDuplicateColumnName()
    {
        var registry = new TypeMapRegistry();
        Assert.Throws<SqlGenerationException>(() => registry.GetTableInfo<DuplicateColumns>());
    }

    [Fact]
    public void GetTableInfo_ValidatesPrimaryKeyOrderingRules()
    {
        var registry = new TypeMapRegistry();
        Assert.Throws<SqlGenerationException>(() => registry.GetTableInfo<BadPkOrder>());

        var info = registry.GetTableInfo<ZeroPkOrder>();
        Assert.Single(info.PrimaryKeys);
        Assert.Equal(1, info.PrimaryKeys[0].PkOrder);

        Assert.Throws<SqlGenerationException>(() => registry.GetTableInfo<DuplicateExplicitPkOrder>());
        Assert.Throws<SqlGenerationException>(() => registry.GetTableInfo<MixedPkOrder>());
    }

    [Fact]
    public void GetTableInfo_ThrowsForInvalidVersionType()
    {
        var registry = new TypeMapRegistry();
        Assert.Throws<SqlGenerationException>(() => registry.GetTableInfo<InvalidVersionEntity>());
    }

    [Fact]
    public void GetTableInfo_ThrowsForInvalidLastUpdatedOnType()
    {
        var registry = new TypeMapRegistry();
        Assert.Throws<SqlGenerationException>(() => registry.GetTableInfo<InvalidLastUpdatedEntity>());
    }

    [Fact]
    public void GetTableInfo_ThrowsOnDuplicateOrdinal()
    {
        var registry = new TypeMapRegistry();
        Assert.Throws<SqlGenerationException>(() => registry.GetTableInfo<DuplicateOrdinalEntity>());
    }

    [Fact]
    public void Registries_DoNotShareTableInfo()
    {
        var registry1 = new TypeMapRegistry();
        var registry2 = new TypeMapRegistry();

        var info1 = registry1.GetTableInfo<MyEntity>();
        ((TableInfo)info1).Name = "Changed";

        var info2 = registry2.GetTableInfo<MyEntity>();

        Assert.Equal("Changed", info1.Name);
        Assert.Equal("MyEntity", info2.Name);
    }

    [Fact]
    public void GetTableInfo_CompiledFastGetterNeverNull()
    {
        // Arrange
        var registry = new TypeMapRegistry();

        // Act
        var info = registry.GetTableInfo<MyEntity>();

        // Assert - All readable, non-JSON columns should have compiled FastGetter
        foreach (var column in info.Columns.Values)
        {
            if (column.PropertyInfo.CanRead && !column.IsJsonType)
            {
                var columnInfo = (ColumnInfo)column;
                Assert.NotNull(columnInfo.FastGetter);
            }
        }
        // Guard against the loop passing vacuously: there must be readable, non-JSON columns to check.
        var checkedColumns = info.Columns.Values.Where(c => c.PropertyInfo.CanRead && !c.IsJsonType).ToList();
        Assert.NotEmpty(checkedColumns);
    }

    [Fact]
    public void GetTableInfo_EnumUnderlyingTypeAlwaysCached()
    {
        // Arrange
        var registry = new TypeMapRegistry();

        // Act
        var info = registry.GetTableInfo<EnumValidEntity>();

        // Assert - Enum columns should have EnumUnderlyingType cached to avoid reflection
        foreach (var column in info.Columns.Values)
        {
            if (column.IsEnum && column.EnumType != null)
            {
                Assert.NotNull(column.EnumUnderlyingType);
                Assert.Equal(Enum.GetUnderlyingType(column.EnumType), column.EnumUnderlyingType);
            }
        }
    }

    [Table("MultipleVersions")]
    private class MultipleVersions
    {
        [Column("V1", DbType.Int32)][Version] public int V1 { get; set; }

        [Column("V2", DbType.Int32)][Version] public int V2 { get; set; }
    }

    [Table("MultipleCorrelationTokens")]
    private class MultipleCorrelationTokens
    {
        [Column("C1", DbType.String)][CorrelationToken] public string C1 { get; set; } = string.Empty;

        [Column("C2", DbType.String)][CorrelationToken] public string C2 { get; set; } = string.Empty;
    }

    [Table("Invalid")]
    private class IdWithPrimaryKey
    {
        [Id]
        [PrimaryKey(1)]
        [Column("Id", DbType.Int32)]
        public int Id { get; set; }
    }

    [Table("MultipleIds")]
    private class MultipleIds
    {
        [Id][Column("Id1", DbType.Int32)] public int Id1 { get; set; }
        [Id][Column("Id2", DbType.Int32)] public int Id2 { get; set; }
    }

    [Table("NoColumns")]
    private class NoColumns
    {
        public int Unmapped { get; set; }
    }

    private class NoTable
    {
        [Column("Id", DbType.Int32)] public int Id { get; set; }
    }

    [Table("MyEntity")]
    private class MyEntity
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }
    }

    [Table("Ordered")]
    private class OrderedEntity
    {
        [PrimaryKey(2)]
        [Column("B", DbType.Int32, 2)]
        public int B { get; set; }

        [PrimaryKey(1)]
        [Column("A", DbType.Int32, 1)]
        public int A { get; set; }
    }

    [Table("PkOnly")]
    private class PkOnlyEntity
    {
        [PrimaryKey(1)]
        [Column("A", DbType.Int32)]
        public int A { get; set; }
    }

    [Table("NoKey")]
    private class NoKeyEntity
    {
        [Column("A", DbType.Int32)] public int A { get; set; }
    }

    private enum SampleEnum
    {
        One,
        Two
    }

    [Table("EnumValid")]
    private class EnumValidEntity
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }

        [Column("State", DbType.Int32)]
        [EnumColumn(typeof(SampleEnum))]
        public SampleEnum State { get; set; }
    }

    [Table("EnumAttrOnNonEnum")]
    private class EnumAttrOnNonEnum
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }

        [Column("Name", DbType.String)]
        [EnumColumn(typeof(SampleEnum))]
        public string Name { get; set; } = string.Empty;
    }

    [Table("EnumMissingAttr")]
    private class EnumMissingAttr
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }

        [Column("State", DbType.Int32)] public SampleEnum State { get; set; }
    }

    [Table("MixedOrdinals")]
    private class MixedOrdinalEntity
    {
        [Id][Column("First", DbType.String)] public string First { get; set; } = string.Empty;

        [Column("Second", DbType.String, 3)] public string Second { get; set; } = string.Empty;

        [Column("Third", DbType.String)] public string Third { get; set; } = string.Empty;
    }

    // AssignOrdinals's gap-skip loop only actually iterates more than zero times when an
    // unordered column's first candidate ordinal (1) is already taken by an explicit one —
    // MixedOrdinalEntity's own explicit ordinal is 3, so its unordered column never needs to skip
    // anything. This entity's explicit ordinal is 1, forcing the auto-assigned column to skip past
    // it.
    [Table("OrdinalGapEntity")]
    private class OrdinalGapEntity
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }

        [Column("A", DbType.String, 1)] public string A { get; set; } = string.Empty;

        [Column("B", DbType.String)] public string B { get; set; } = string.Empty;
    }

    [Fact]
    public void GetTableInfo_UnorderedColumnSkipsPastAnExplicitlyTakenOrdinal()
    {
        var registry = new TypeMapRegistry();
        var info = registry.GetTableInfo<OrdinalGapEntity>();

        // The Id column also occupies an ordinal slot ahead of A/B, so B's auto-assignment must
        // skip past both it and A's explicit ordinal — the specific numbers matter less than B
        // ending up distinct from, and after, A's explicitly-claimed ordinal.
        Assert.Equal(1, info.Columns["A"].Ordinal);
        Assert.True(info.Columns["B"].Ordinal > info.Columns["A"].Ordinal);
    }

    [Table("JsonValid")]
    private class JsonValidEntity
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }

        [Column("Data", DbType.String)][Json] public object Data { get; set; } = new();
    }

    [Table("JsonInvalid")]
    private class JsonInvalidEntity
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }

        [Column("Data", DbType.Int32)][Json] public int Data { get; set; }
    }

    [Table("JsonStringWithoutAttribute")]
    private class StringPayloadEntity
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }

        [Column("Payload", DbType.String)] public JsonValue Payload { get; set; }
    }

    [Table("WhitespaceColumns")]
    private class WhitespaceColumnEntity
    {
        [Id][Column("  Id  ", DbType.Int32)] public int Id { get; set; }

        [Column("  Clean  ", DbType.String)] public string Clean { get; set; } = string.Empty;
    }

    [Table("BinaryJson")]
    private class BinaryJsonEntity
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }

        [Column("Payload", DbType.Binary)] public JsonValue Payload { get; set; }
    }

    [Table("DuplicateColumns")]
    private class DuplicateColumns
    {
        [Id][Column("Name", DbType.String)] public string Name1 { get; set; } = string.Empty;

        [Column("name", DbType.String)] public string Name2 { get; set; } = string.Empty;
    }

    [Table("BadPkOrder")]
    private class BadPkOrder
    {
        [PrimaryKey(1)]
        [Column("A", DbType.Int32)]
        public int A { get; set; }

        [PrimaryKey(1)]
        [Column("B", DbType.Int32)]
        public int B { get; set; }
    }

    [Table("ZeroPkOrder")]
    private class ZeroPkOrder
    {
        [PrimaryKey(0)]
        [Column("A", DbType.Int32)]
        public int A { get; set; }
    }

    [Table("DuplicateExplicitPkOrder")]
    private class DuplicateExplicitPkOrder
    {
        [PrimaryKey(1)]
        [Column("A", DbType.Int32)]
        public int A { get; set; }

        [PrimaryKey(1)]
        [Column("B", DbType.Int32)]
        public int B { get; set; }
    }

    [Table("MixedPkOrder")]
    private class MixedPkOrder
    {
        [PrimaryKey(1)]
        [Column("A", DbType.Int32)]
        public int A { get; set; }

        [PrimaryKey(0)]
        [Column("B", DbType.Int32)]
        public int B { get; set; }
    }

    [Table("InvalidVersion")]
    private class InvalidVersionEntity
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }

        [Column("RowVersion", DbType.String)]
        [Version]
        public string RowVersion { get; set; } = string.Empty;
    }

    [Table("InvalidLastUpdated")]
    private class InvalidLastUpdatedEntity
    {
        [Id][Column("Id", DbType.Int32)] public int Id { get; set; }

        [Column("Timestamp", DbType.String)]
        [LastUpdatedOn]
        public string Timestamp { get; set; } = string.Empty;
    }

    [Table("DuplicateOrdinal")]
    private class DuplicateOrdinalEntity
    {
        [Id][Column("A", DbType.Int32, 1)] public int A { get; set; }

        [Column("B", DbType.Int32, 1)] public int B { get; set; }
    }
}