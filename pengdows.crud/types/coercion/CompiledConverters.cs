// =============================================================================
// FILE: CompiledConverters.cs
// PURPOSE: Converts a non-null value to a target type through a cached compiled delegate per (source, target) pair.
//
// AI SUMMARY:
// - ConvertWithCache: the converter for a type pair, compiled once with expression trees and then reused.
// - Owns the only conversion cache. It depends on nothing above it (no TypeCoercionHelper, no ConverterResolution), so
//   TypeCoercionHelper.CoerceCore can call it without a dependency cycle.
// =============================================================================

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using pengdows.crud;
using pengdows.crud.@internal;

namespace pengdows.crud.types.coercion;

internal static class CompiledConverters
{
    /// <summary>
    /// Cache of compiled type conversion delegates for faster Convert.ChangeType operations.
    /// Key: (sourceType, targetType), Value: compiled converter function.
    /// </summary>
    private static readonly ConcurrentDictionary<(Type source, Type target), Func<object, object>> _conversionCache =
        new();

    /// <summary>
    /// Converts a value to the specified target type using a cached compiled delegate.
    /// This is significantly faster than Convert.ChangeType for repeated conversions.
    /// </summary>
    /// <param name="value">The value to convert (must not be null).</param>
    /// <param name="targetType">The type to convert to.</param>
    /// <returns>The converted value.</returns>
    /// <exception cref="InvalidCastException">Thrown when the conversion fails.</exception>
    public static object ConvertWithCache(object value, Type targetType)
    {
        if (value == null)
        {
            throw new ArgumentNullException(nameof(value), "Value cannot be null for type conversion");
        }

        var sourceType = value.GetType();
        var actualTarget = Nullable.GetUnderlyingType(targetType) ?? targetType;

        // Fast path: already correct type
        if (sourceType == actualTarget)
        {
            return value;
        }

        // Get or create compiled converter
        var converter = _conversionCache.GetOrAdd(
            (sourceType, actualTarget),
            static key => CompileConverter(key.source, key.target)
        );

        try
        {
            return converter(value);
        }
        catch (Exception ex)
        {
            // The value is named when it can be formatted, so an overflow says which value didn't fit.
            var shown = value is IFormattable formattable
                ? formattable.ToString(null, CultureInfo.InvariantCulture)
                : sourceType.Name;
            throw new InvalidCastException(
                $"Cannot convert value {shown} from {sourceType.Name} to {actualTarget.Name}.",
                ex);
        }
    }

    /// <summary>
    /// Compiles a fast type converter delegate using expression trees.
    /// </summary>
    private static Func<object, object> CompileConverter(Type sourceType, Type targetType)
    {
        // Parameter: object value
        var param = Expression.Parameter(typeof(object), "value");

        // Cast input: (TSource)value
        var typedInput = Expression.Convert(param, sourceType);

        Expression conversion;

        // Special cases that Convert.ChangeType doesn't handle
        if (sourceType == typeof(string) && targetType == typeof(Guid))
        {
            // Guid.Parse(stringValue)
            var parseMethod = typeof(Guid).GetMethod(nameof(Guid.Parse), new[] { typeof(string) })!;
            conversion = Expression.Call(parseMethod, typedInput);
        }
        else if (sourceType == typeof(byte[]) && targetType == typeof(Guid))
        {
            // new Guid(bytes) — MySQL and similar providers store UUIDs as BINARY(16)
            var guidCtor = typeof(Guid).GetConstructor(new[] { typeof(byte[]) })!;
            conversion = Expression.New(guidCtor, typedInput);
        }
        else if (sourceType == typeof(DateTime) && targetType == typeof(DateTimeOffset))
        {
            // new DateTimeOffset(dateTimeValue)
            var constructor = typeof(DateTimeOffset).GetConstructor(new[] { typeof(DateTime) })!;
            conversion = Expression.New(constructor, typedInput);
        }
        else if (sourceType == typeof(DateTimeOffset) && targetType == typeof(DateTime))
        {
            // dateTimeOffsetValue.DateTime
            var property = typeof(DateTimeOffset).GetProperty(nameof(DateTimeOffset.DateTime))!;
            conversion = Expression.Property(typedInput, property);
        }
        else if (sourceType == typeof(string) && (targetType == typeof(double) || targetType == typeof(float)))
        {
            // The spellings a provider returns for the infinities and NaN (FloatingPointText).
            var parse = typeof(FloatingPointText).GetMethod(
                targetType == typeof(double) ? nameof(FloatingPointText.ParseDoubleOrThrow) : nameof(FloatingPointText.ParseSingleOrThrow),
                BindingFlags.NonPublic | BindingFlags.Static)!;
            conversion = Expression.Call(parse, typedInput);
        }
        else if (sourceType == typeof(float) && targetType == typeof(decimal))
        {
            // The float's own digits (DecimalCoercion.DecimalFromFloatOrThrow), not Convert.ChangeType's 7.
            var fromFloat = typeof(DecimalCoercion).GetMethod(nameof(DecimalCoercion.DecimalFromFloatOrThrow),
                BindingFlags.NonPublic | BindingFlags.Static)!;
            conversion = Expression.Call(fromFloat, typedInput);
        }
        else if (sourceType == typeof(double) && targetType == typeof(decimal))
        {
            // The double's own digits, not Convert.ChangeType's 15 (see DecimalCoercion.DecimalFromDoubleOrThrow).
            var method = typeof(DecimalCoercion).GetMethod(nameof(DecimalCoercion.DecimalFromDoubleOrThrow),
                BindingFlags.NonPublic | BindingFlags.Static)!;
            conversion = Expression.Call(method, typedInput);
        }
        else
        {
            // Use ChangeType method with InvariantCulture for standard conversions
            var changeTypeMethod = typeof(Convert).GetMethod(
                nameof(Convert.ChangeType),
                new[] { typeof(object), typeof(Type), typeof(IFormatProvider) })!;

            // A fractional number into an integer is refused here as on every other route (COR-009); ChangeType would round it.
            var wholeCheck = pengdows.crud.@internal.WholeNumber.RequireFor(sourceType, targetType);
            Expression checkedInput = wholeCheck is null ? typedInput : Expression.Call(wholeCheck, typedInput);
            conversion = Expression.Call(
                changeTypeMethod,
                Expression.Convert(checkedInput, typeof(object)),
                Expression.Constant(targetType),
                Expression.Constant(CultureInfo.InvariantCulture)
            );
        }

        // Cast result: (object)result
        var boxedResult = Expression.Convert(conversion, typeof(object));

        // Compile the lambda
        var lambda = Expression.Lambda<Func<object, object>>(boxedResult, param);
        return lambda.Compile();
    }
}
