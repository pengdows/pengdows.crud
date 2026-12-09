// =============================================================================
// FILE: BasicCoercions.cs
// PURPOSE: Basic type coercions for common database types.
//
// AI SUMMARY:
// - RegisterAll(): Registers all basic coercions with a CoercionRegistry. The coercion classes live in four
//   family files next to this one:
//   * BasicCoercions.Scalars.cs: BooleanCoercion, DecimalCoercion, DecFloatDoubleCoercion
//   * BasicCoercions.Temporal.cs: TimeSpanCoercion, DateOnlyCoercion, TimeOnlyCoercion
//   * BasicCoercions.Identifiers.cs: GuidCoercion, ByteArrayCoercion, BitArrayCoercion
//   * BasicCoercions.Collections.cs: IntArrayCoercion, StringArrayCoercion, HStoreCoercion, JsonValueCoercion,
//     JsonElementCoercion (JsonDocument: JsonDocumentConverter)
// - PostgreSQL-specific: HStoreCoercion (ranges are AdvancedCoercions' PostgreSqlRange*Coercion)
// - DateTime/DateTimeOffset have no coercion: TypeCoercionHelper reads them before the registry.
// =============================================================================

using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using pengdows.crud.dialects;
using pengdows.crud.types.valueobjects;

namespace pengdows.crud.types.coercion;

/// <summary>
/// Basic type coercions for common database types.
/// </summary>
internal static class BasicCoercions
{
    public static void RegisterAll(CoercionRegistry registry)
    {
        // Primitive types
        registry.Register(new GuidCoercion());
        registry.Register(new BooleanCoercion());
        registry.Register(new TimeSpanCoercion());
        registry.Register(new DateOnlyCoercion());
        registry.Register(new TimeOnlyCoercion());
        registry.Register(new DecimalCoercion());
        registry.Register(new DecFloatDoubleCoercion());

        // Binary types
        registry.Register(new ByteArrayCoercion());
        registry.Register(new BitArrayCoercion());

        // Array types
        registry.Register(new IntArrayCoercion());
        registry.Register(new StringArrayCoercion());

        // JSON types
        registry.Register(new JsonValueCoercion());
        registry.Register(new JsonElementCoercion());

        // PostgreSQL types
        registry.Register(new HStoreCoercion());
    }
}
