// =============================================================================
// FILE: BasicCoercions.Collections.cs
// PURPOSE: Array, HStore and JSON coercions, registered by BasicCoercions.RegisterAll.
// =============================================================================

using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using pengdows.crud.dialects;
using pengdows.crud.types.valueobjects;

namespace pengdows.crud.types.coercion;

/// <summary>
/// Coercion for int arrays - handles int[] and comma-separated strings.
/// </summary>
internal class IntArrayCoercion : DbCoercion<int[]>
{
    public override bool TryRead(in DbValue src, out int[]? value)
    {
        if (src.IsNull)
        {
            value = null;
            return false;
        }

        switch (src.RawValue)
        {
            case int[] arr:
                value = arr;
                return true;
            case string str:
                try
                {
                    value = str.Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => int.Parse(s.Trim()))
                        .ToArray();
                    return true;
                }
                catch (Exception ex) when (ex is FormatException or OverflowException)
                {
                    // A non-integer or out-of-range element: the value doesn't convert.
                    value = null;
                    return false;
                }
            default:
                value = null;
                return false;
        }
    }
}

/// <summary>
/// Coercion for string arrays - handles string[].
/// </summary>
internal class StringArrayCoercion : DbCoercion<string[]>
{
    public override bool TryRead(in DbValue src, out string[]? value)
    {
        if (src.IsNull)
        {
            value = null;
            return false;
        }

        if (src.RawValue is string[] arr)
        {
            value = arr;
            return true;
        }

        value = null;
        return false;
    }
}

/// <summary>
/// Coercion for PostgreSQL HSTORE - handles key-value pairs.
/// </summary>
internal class HStoreCoercion : DbCoercion<HStore>
{
    public override bool TryRead(in DbValue src, out HStore value)
    {
        if (src.IsNull)
        {
            value = default;
            return false;
        }

        if (src.RawValue is string str)
        {
            try
            {
                value = HStore.Parse(str);
                return true;
            }
            catch (FormatException)
            {
                // Text that isn't key=>value pairs doesn't convert.
                value = default;
                return false;
            }
        }

        // Npgsql 9 hydrates a real hstore column as a structured Dictionary<string,string?>
        // (confirmed live), not the canonical "key=>value" text. IDictionary<string,string?> also
        // matches a plain Dictionary<string,string> at runtime (nullable annotations are erased).
        if (src.RawValue is IDictionary<string, string?> dict)
        {
            value = new HStore(dict);
            return true;
        }

        value = default;
        return false;
    }
}

// DRY-015: the three JSON targets read the same inputs: their own DOM types, and anything carrying JSON
// text through pengdows.crud.types.coercion.JsonCoercion.ExtractJsonString, blank as the JSON null (COR-007).
internal class JsonValueCoercion : DbCoercion<JsonValue>
{
    public override bool TryRead(in DbValue src, out JsonValue value)
    {
        value = default;
        try
        {
            switch (src.RawValue)
            {
                case null or DBNull:
                    return false;
                case JsonDocument doc:
                    value = new JsonValue(doc);
                    return true;
                case JsonElement element:
                    value = new JsonValue(element);
                    return true;
                case var raw when pengdows.crud.types.coercion.JsonCoercion.CarriesJsonText(raw):
                    value = JsonValue.Parse(pengdows.crud.types.coercion.JsonCoercion.JsonTextOrNullLiteral(
                        pengdows.crud.types.coercion.JsonCoercion.ExtractJsonString(raw, JsonSerializerOptions.Default)));
                    return true;
                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            value = default;
            return false;
        }
    }
}

internal class JsonElementCoercion : DbCoercion<JsonElement>
{
    public override bool TryRead(in DbValue src, out JsonElement value)
    {
        value = default;
        try
        {
            switch (src.RawValue)
            {
                case null or DBNull:
                    return false;
                case JsonElement element:
                    value = element;
                    return true;
                case JsonDocument doc:
                    value = doc.RootElement.Clone();
                    return true;
                case var raw when pengdows.crud.types.coercion.JsonCoercion.CarriesJsonText(raw):
                    using (var parsed = JsonDocument.Parse(pengdows.crud.types.coercion.JsonCoercion.JsonTextOrNullLiteral(
                               pengdows.crud.types.coercion.JsonCoercion.ExtractJsonString(raw, JsonSerializerOptions.Default))))
                    {
                        value = parsed.RootElement.Clone();
                    }

                    return true;
                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            value = default;
            return false;
        }
    }
}
