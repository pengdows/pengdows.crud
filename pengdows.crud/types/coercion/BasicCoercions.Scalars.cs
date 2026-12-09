// =============================================================================
// FILE: BasicCoercions.Scalars.cs
// PURPOSE: Boolean, decimal and double coercions, registered by BasicCoercions.RegisterAll.
// =============================================================================

using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using pengdows.crud.dialects;
using pengdows.crud.types.valueobjects;

namespace pengdows.crud.types.coercion;

/// <summary>
/// Coercion for Boolean - handles bool, string, char, and numeric representations.
/// </summary>
internal class BooleanCoercion : DbCoercion<bool>
{
    public override bool TryRead(in DbValue src, out bool value)
    {
        if (src.IsNull)
        {
            value = false;
            return false;
        }

        switch (src.RawValue)
        {
            case bool b:
                value = b;
                return true;
            case string s:
                return TryReadBooleanText(s, out value);
            case char c:
                return TryReadBooleanText(c.ToString(), out value);
            case ulong u:
                // Before the Int64 case: Convert.ToInt64 overflows above long.MaxValue.
                value = u != 0;
                return true;
            case sbyte or byte or short or ushort or int or uint or long:
                value = Convert.ToInt64(src.RawValue, CultureInfo.InvariantCulture) != 0;
                return true;
            case float f when !float.IsNaN(f):
                value = f != 0;
                return true;
            case double d when !double.IsNaN(d):
                value = d != 0;
                return true;
            case decimal m:
                value = m != decimal.Zero;
                return true;
            default:
                value = false;
                return false;
        }
    }

    // Text is a boolean if, once surrounding whitespace is removed, it is "true" or "false" (any case),
    // "y" (any case), or one of "0", "0.0", "f", "n", "no", "NaN" or "-NaN" (any case, the last six false).
    // Anything else, including blank text, fails the read instead of guessing a value.
    private static bool TryReadBooleanText(string text, out bool value)
    {
        // Fast path for the exact spellings that occur in practice. Each one is a token the full parser below also reads
        // as the same value, so the result cannot differ; anything else (padding, control characters, other casing)
        // goes through the full parser.
        switch (text)
        {
            case "true" or "True" or "TRUE":
                value = true;
                return true;
            case "false" or "False" or "FALSE":
                value = false;
                return true;
        }

        var parsed = ParseBooleanToken(text.AsSpan().Trim());
        value = parsed ?? false;
        return parsed.HasValue;
    }

    // null means the token is not a boolean token. It is kept separate from false so that "false" and an
    // unrecognised token can never be confused.
    private static bool? ParseBooleanToken(ReadOnlySpan<char> token)
    {
        switch (token.Length)
        {
            case 1:
                return token[0] switch
                {
                    'y' or 'Y' => true,
                    'f' or 'F' or 'n' or 'N' or '0' => false,
                    _ => null,
                };
            case 2:
                return AsciiEqualsIgnoreCase(token, "no") ? false : null;
            case 3:
                return AsciiEqualsIgnoreCase(token, "0.0") || AsciiEqualsIgnoreCase(token, "nan") ? false : null;
            case 4:
                if (AsciiEqualsIgnoreCase(token, "true"))
                {
                    return true;
                }

                return AsciiEqualsIgnoreCase(token, "-nan") ? false : null;
            case 5:
                return AsciiEqualsIgnoreCase(token, "false") ? false : null;
            default:
                return null;
        }
    }

    // expectedLowerAscii is lower-case ASCII: letters, digits, '.' or '-'. A letter matches its
    // upper- or lower-case form exactly. Any other character must match exactly, because OR-ing 0x20 would
    // fold control characters onto token characters (0x0D onto '-', 0x10 onto '0').
    private static bool AsciiEqualsIgnoreCase(ReadOnlySpan<char> token, string expectedLowerAscii)
    {
        for (var i = 0; i < expectedLowerAscii.Length; i++)
        {
            var expected = expectedLowerAscii[i];
            var actual = token[i];
            var matches = expected is >= 'a' and <= 'z'
                ? (actual | 0x20) == expected
                : actual == expected;
            if (!matches)
            {
                return false;
            }
        }

        return true;
    }

}

/// <summary>
/// Coercion for Decimal - handles all numeric conversions with culture invariance.
/// </summary>
internal class DecimalCoercion : DbCoercion<decimal>
{
    public override bool TryRead(in DbValue src, out decimal value)
    {
        if (src.IsNull)
        {
            value = 0m;
            return false;
        }

        switch (src.RawValue)
        {
            case decimal d:
                value = d;
                return true;
            // TYPE-005: FirebirdClient's DECFLOAT; exact or throws (see dialects/FirebirdDecFloat.cs).
            case { } decFloat when FirebirdDecFloat.Is(decFloat):
                value = FirebirdDecFloat.ToDecimal(decFloat);
                return true;
            // Decimal text may carry an exponent ("-1.23456789012346e+15", as SQLite held a decimal
            // bound as a double before TYPE-002); Convert.ToDecimal rejects it.
            case string text when decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed):
                value = parsed;
                return true;
            // A double keeps the digits it carries (DecimalFromDouble); Convert.ToDecimal(double) keeps only 15.
            case double dbl:
                return DecimalFromDouble(dbl, out value);
            // A float keeps the digits it carries (DecimalFromFloat); Convert.ToDecimal(float) keeps only 7.
            case float flt:
                return DecimalFromFloat(flt, out value);
            // BigInteger/Int128/UInt128 aren't IConvertible, so Convert would throw on every value;
            // decline and let the general path convert them (TypeCoercionHelper.TryCoerceWideInteger).
            case not IConvertible:
                value = 0m;
                return false;
            default:
                try
                {
                    value = Convert.ToDecimal(src.RawValue, CultureInfo.InvariantCulture);
                    return true;
                }
                catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
                {
                    // Text or a value Convert can't read as a decimal: it doesn't convert.
                    value = 0m;
                    return false;
                }
        }
    }

    /// <summary>
    /// The decimal a finite double denotes at its shortest round-trip text, which is the digits the double carries (up to 17).
    /// <c>Convert.ToDecimal(double)</c> keeps only 15 significant digits, so 1.2345678901234567 came back as
    /// 1.23456789012346. NaN and the infinities have no decimal value and are refused.
    /// </summary>
    internal static decimal DecimalFromDoubleOrThrow(double value) =>
        DecimalFromDouble(value, out var result)
            ? result
            : throw new OverflowException($"{value.ToString("R", CultureInfo.InvariantCulture)} has no decimal value.");

    /// <summary>The Convert-style failure for a float: NaN and the infinities have no decimal value, and neither does one too large.</summary>
    internal static decimal DecimalFromFloatOrThrow(float value) =>
        DecimalFromFloat(value, out var result)
            ? result
            : throw new OverflowException($"{value.ToString("R", CultureInfo.InvariantCulture)} has no decimal value.");

    // Formats into a stack buffer: this runs once per value on the read path, and a string here was an allocation per row.
    internal static bool DecimalFromDouble(double value, out decimal result)
    {
        if (!double.IsFinite(value))
        {
            result = 0m;
            return false;
        }

        return TryDecimalFromShortestText(value, out result);
    }

    /// <summary>The decimal a finite float denotes at its shortest round-trip text: the digits the float carries (up to 9).</summary>
    internal static bool DecimalFromFloat(float value, out decimal result)
    {
        if (!float.IsFinite(value))
        {
            result = 0m;
            return false;
        }

        return TryDecimalFromShortestText(value, out result);
    }

    private static bool TryDecimalFromShortestText<T>(T value, out decimal result)
        where T : ISpanFormattable
    {
        Span<char> text = stackalloc char[32];
        if (!value.TryFormat(text, out var written, "R", CultureInfo.InvariantCulture))
        {
            result = 0m;
            return false;
        }

        return decimal.TryParse(text[..written], NumberStyles.Float, CultureInfo.InvariantCulture, out result);
    }

    /// <summary>True when the decimal reads back unchanged through a float's shortest round-trip text.</summary>
    internal static bool SurvivesAsFloat(decimal source)
    {
        var single = (float)source;
        Span<char> text = stackalloc char[32];
        return single.TryFormat(text, out var written, "R", CultureInfo.InvariantCulture)
               && decimal.TryParse(text[..written], NumberStyles.Float, CultureInfo.InvariantCulture, out var back)
               && back == source;
    }
}

/// <summary>
/// TYPE-005: FirebirdClient reads DECFLOAT as FbDecFloat, which isn't IConvertible (see
/// dialects/FirebirdDecFloat.cs); other values keep the general conversion path.
/// </summary>
internal sealed class DecFloatDoubleCoercion : DbCoercion<double>
{
    public override bool TryRead(in DbValue src, out double value)
    {
        value = 0d;
        if (src.IsNull)
        {
            return false;
        }

        if (FirebirdDecFloat.Is(src.RawValue))
        {
            value = FirebirdDecFloat.ToDouble(src.RawValue!);
            return true;
        }

        if (src.RawValue is double d)
        {
            value = d;
            return true;
        }

        // Anything else keeps the general conversion path.
        return false;
    }
}
