// =============================================================================
// FILE: BasicCoercions.Identifiers.cs
// PURPOSE: Guid, byte[] and BitArray coercions, registered by BasicCoercions.RegisterAll.
// =============================================================================

using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using pengdows.crud.dialects;
using pengdows.crud.types.valueobjects;

namespace pengdows.crud.types.coercion;

/// <summary>
/// Coercion for GUID values - handles Guid, byte[], ReadOnlyMemory, ArraySegment, char[], and string formats.
/// </summary>
internal class GuidCoercion : DbCoercion<Guid>
{
    public override bool TryRead(in DbValue src, out Guid value)
    {
        if (src.IsNull)
        {
            value = Guid.Empty;
            return false;
        }

        switch (src.RawValue)
        {
            case Guid g:
                value = g;
                return true;
            case byte[] bytes when bytes.Length == 16:
                value = new Guid(bytes);
                return true;
            case string str when Guid.TryParse(str, out var parsed):
                value = parsed;
                return true;
            case ReadOnlyMemory<byte> memory when memory.Length == 16:
                value = new Guid(memory.Span);
                return true;
            case ArraySegment<byte> segment when segment.Count == 16:
                value = new Guid(segment.AsSpan());
                return true;
            case char[] chars when chars.Length == 36 && Guid.TryParse(new string(chars), out var charGuid):
                value = charGuid;
                return true;
            default:
                value = Guid.Empty;
                return false;
        }
    }
}

/// <summary>
/// Coercion for byte arrays - handles byte[], ReadOnlyMemory, ArraySegment, and Stream.
/// </summary>
internal class ByteArrayCoercion : DbCoercion<byte[]>
{
    public override bool TryRead(in DbValue src, out byte[]? value)
    {
        if (src.IsNull)
        {
            value = null;
            return false;
        }

        switch (src.RawValue)
        {
            case byte[] bytes:
                value = bytes;
                return true;
            case ReadOnlyMemory<byte> memory:
                value = memory.ToArray();
                return true;
            case ArraySegment<byte> segment:
                value = segment.ToArray();
                return true;
            case Stream stream:
                // A read failure is the driver's I/O error, not a conversion failure: it propagates as the IOException it is.
                value = LargeObjectParameter.ReadAll(stream);
                return true;
            default:
                value = null;
                return false;
        }
    }
}

/// <summary>
/// BitArray from a BitArray (Npgsql BIT(n)/VARBIT) or a bit string (DuckDB BIT reads back as "10110").
/// Text that isn't bits doesn't convert.
/// </summary>
internal class BitArrayCoercion : DbCoercion<System.Collections.BitArray>
{
    public override bool TryRead(in DbValue src, out System.Collections.BitArray? value)
    {
        switch (src.RawValue)
        {
            case System.Collections.BitArray bits:
                value = bits;
                return true;
            case string text when @internal.BitStringFormat.TryParse(text, out var parsed):
                value = parsed;
                return true;
            default:
                value = null;
                return false;
        }
    }
}
