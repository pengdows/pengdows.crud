// =============================================================================
// FILE: ConverterResolution.cs
// PURPOSE: Resolves the per-field delegate a mapper calls for a column (ResolveCoercer).
//
// AI SUMMARY:
// - ResolveCoercer: the delegate for one field: enum and assignable are decided once; everything else runs
//   TypeCoercionHelper.CoerceCore with the registered coercion looked up at plan time. A DbNull or null gives null.
// =============================================================================

using System;
using pengdows.crud;
using pengdows.crud.enums;
using pengdows.crud.@internal;

namespace pengdows.crud.types.coercion;

internal static class ConverterResolution
{
    internal static Func<object?, object?> ResolveCoercer(
        Type sourceType,
        Type targetType,
        EnumParseFailureMode parseMode,
        TypeCoercionOptions? options)
    {
        var coerceOptions = options ?? TypeCoercionOptions.Default;
        var runtimeTarget = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (EnumCoercion.TryGetEnumType(targetType, out var enumType))
        {
            return value => Utils.IsNullOrDbNull(value) ? null : EnumCoercion.CoerceEnum(value!, enumType, parseMode, targetType);
        }

        if (runtimeTarget.IsAssignableFrom(sourceType) &&
            runtimeTarget != typeof(DateTime) &&
            runtimeTarget != typeof(DateTimeOffset))
        {
            return value => Utils.IsNullOrDbNull(value) ? null : value;
        }

        // The lookup is the plan-time part; every per-value step is TypeCoercionHelper.CoerceCore, the same pipeline
        // Coerce runs, so the two routes cannot disagree.
        var registered = types.coercion.CoercionRegistry.Shared.GetCoercion(runtimeTarget, coerceOptions.Provider);
        return value => Utils.IsNullOrDbNull(value)
            ? null
            : TypeCoercionHelper.CoerceCore(value!, sourceType, targetType, coerceOptions, registered,
                lookUpRegistered: false);
    }
}
