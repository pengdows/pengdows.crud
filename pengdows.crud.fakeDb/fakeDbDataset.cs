using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;

namespace pengdows.crud.fakeDb;

/// <summary>
/// A recorded result set: the columns a database reported and the typed values of its rows. A dataset is
/// the form a result is stored in (JSON, <see cref="ToJson"/>/<see cref="FromJson"/>) and the form fakeDb
/// replays it in (<see cref="CreateReader"/>), so a test reads a recorded result with the same metadata
/// and value types the database reported.
/// </summary>
/// <param name="Product">The database product the result was recorded from (e.g. <c>PostgreSql</c>).</param>
/// <param name="ProductVersion">The server version the result was recorded from.</param>
/// <param name="Columns">The result's columns, in order.</param>
/// <param name="Rows">Each row's values, one per column; <c>null</c> is a SQL NULL.</param>
public sealed record fakeDbDataset(
    string Product,
    string ProductVersion,
    IReadOnlyList<fakeDbColumn> Columns,
    IReadOnlyList<object?[]> Rows)
{
    // The value and field types a dataset can carry. Decoding resolves a type name only through this table, never
    // through Type.GetType, so a dataset file cannot name an arbitrary type.
    private static readonly Dictionary<string, System.Type> SupportedTypes = new[]
    {
        typeof(bool), typeof(byte), typeof(short), typeof(int), typeof(long), typeof(float), typeof(double),
        typeof(decimal), typeof(string), typeof(DateTime), typeof(DateTimeOffset), typeof(TimeSpan),
        typeof(DateOnly), typeof(TimeOnly), typeof(System.Guid), typeof(byte[]),
    }.ToDictionary(t => t.FullName!, t => t);

    /// <summary>Serializes the dataset to JSON. Every value carries its CLR type, so it decodes to the same type.</summary>
    public string ToJson()
    {
        var columns = new JsonArray();
        foreach (var column in Columns)
        {
            var node = new JsonObject
            {
                ["name"] = column.Name,
                ["fieldType"] = TypeName(column.FieldType),
                ["dataTypeName"] = column.DataTypeName,
            };
            if (column.NumericPrecision is { } precision)
            {
                node["numericPrecision"] = precision;
            }

            if (column.NumericScale is { } scale)
            {
                node["numericScale"] = scale;
            }

            columns.Add(node);
        }

        var rows = new JsonArray();
        foreach (var row in Rows)
        {
            var cells = new JsonArray();
            foreach (var value in row)
            {
                cells.Add(value is null ? null : EncodeCell(value));
            }

            rows.Add(cells);
        }

        return new JsonObject
        {
            ["product"] = Product,
            ["productVersion"] = ProductVersion,
            ["columns"] = columns,
            ["rows"] = rows,
        }.ToJsonString();
    }

    /// <summary>Reads a dataset written by <see cref="ToJson"/>.</summary>
    /// <exception cref="System.FormatException">A column or value names a type a dataset cannot carry.</exception>
    public static fakeDbDataset FromJson(string json)
    {
        var root = JsonNode.Parse(json)!.AsObject();

        var columns = new List<fakeDbColumn>();
        foreach (var node in root["columns"]!.AsArray())
        {
            var obj = node!.AsObject();
            columns.Add(new fakeDbColumn(
                obj["name"]!.GetValue<string>(),
                ResolveType(obj["fieldType"]!.GetValue<string>()),
                obj["dataTypeName"]!.GetValue<string>())
            {
                NumericPrecision = obj["numericPrecision"]?.GetValue<int>(),
                NumericScale = obj["numericScale"]?.GetValue<int>(),
            });
        }

        var rows = new List<object?[]>();
        foreach (var rowNode in root["rows"]!.AsArray())
        {
            var cells = rowNode!.AsArray();
            var values = new object?[cells.Count];
            for (var i = 0; i < cells.Count; i++)
            {
                values[i] = cells[i] is null ? null : DecodeCell(cells[i]!.AsObject());
            }

            rows.Add(values);
        }

        return new fakeDbDataset(
            root["product"]!.GetValue<string>(),
            root["productVersion"]!.GetValue<string>(),
            columns,
            rows);
    }

    /// <summary>
    /// A reader over the dataset's rows, with <see cref="fakeDbDataReader.Columns"/> set, ready to enqueue on a
    /// <see cref="fakeDbConnection"/>.
    /// </summary>
    public fakeDbDataReader CreateReader()
    {
        var rows = new List<Dictionary<string, object>>(Rows.Count);
        foreach (var row in Rows)
        {
            var dictionary = new Dictionary<string, object>(Columns.Count);
            for (var i = 0; i < Columns.Count; i++)
            {
                dictionary[Columns[i].Name] = row[i]!;
            }

            rows.Add(dictionary);
        }

        return new fakeDbDataReader(rows) { Columns = Columns };
    }

    private static string TypeName(System.Type type) =>
        SupportedTypes.ContainsValue(type)
            ? type.FullName!
            : throw new System.NotSupportedException($"A dataset cannot carry values of type {type.FullName}.");

    private static System.Type ResolveType(string name) =>
        SupportedTypes.TryGetValue(name, out var type)
            ? type
            : throw new System.FormatException($"Dataset type '{name}' is not supported.");

    private static JsonObject EncodeCell(object value)
    {
        var type = value.GetType();
        return new JsonObject
        {
            ["type"] = TypeName(type),
            ["value"] = FormatValue(value),
        };
    }

    private static object DecodeCell(JsonObject cell)
    {
        var type = ResolveType(cell["type"]!.GetValue<string>());
        return ParseValue(type, cell["value"]!.GetValue<string>());
    }

    private static string FormatValue(object value) => value switch
    {
        byte[] bytes => System.Convert.ToBase64String(bytes),
        DateTime dt => dt.ToString("o", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("o", CultureInfo.InvariantCulture),
        TimeSpan span => span.ToString("c", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("HH:mm:ss.fffffff", CultureInfo.InvariantCulture),
        System.Guid guid => guid.ToString("D", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    private static object ParseValue(System.Type type, string text)
    {
        var invariant = CultureInfo.InvariantCulture;
        if (type == typeof(byte[]))
        {
            return System.Convert.FromBase64String(text);
        }
        if (type == typeof(string))
        {
            return text;
        }
        if (type == typeof(bool))
        {
            return bool.Parse(text);
        }
        if (type == typeof(byte))
        {
            return byte.Parse(text, invariant);
        }
        if (type == typeof(short))
        {
            return short.Parse(text, invariant);
        }
        if (type == typeof(int))
        {
            return int.Parse(text, invariant);
        }
        if (type == typeof(long))
        {
            return long.Parse(text, invariant);
        }
        if (type == typeof(float))
        {
            return float.Parse(text, invariant);
        }
        if (type == typeof(double))
        {
            return double.Parse(text, invariant);
        }
        if (type == typeof(decimal))
        {
            return decimal.Parse(text, NumberStyles.Number, invariant);
        }
        if (type == typeof(DateTime))
        {
            return DateTime.ParseExact(text, "o", invariant, DateTimeStyles.RoundtripKind);
        }
        if (type == typeof(DateTimeOffset))
        {
            return DateTimeOffset.ParseExact(text, "o", invariant);
        }
        if (type == typeof(TimeSpan))
        {
            return TimeSpan.ParseExact(text, "c", invariant);
        }
        if (type == typeof(DateOnly))
        {
            return DateOnly.ParseExact(text, "yyyy-MM-dd", invariant);
        }
        if (type == typeof(TimeOnly))
        {
            return TimeOnly.ParseExact(text, "HH:mm:ss.fffffff", invariant);
        }
        if (type == typeof(System.Guid))
        {
            return System.Guid.ParseExact(text, "D");
        }
        throw new System.FormatException($"Dataset type '{type.FullName}' is not supported.");
    }
}
