using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using pengdows.crud.enums;
using pengdows.crud.types.coercion;
using Xunit;

namespace pengdows.crud.Tests.CoercionPaths;

/// <summary>
/// Pins what a column value reads as through both coercion routes: <see cref="TypeCoercionHelper.Coerce"/>
/// (the general path) and the per-field delegate <c>ConverterResolution.ResolveCoercer</c> that mappers call.
/// Both routes must return the same value, or throw the same exception type and message, for every case.
/// The expected outcomes were recorded from the code before the coercion layer was unified; the only
/// disagreement at that point was blank text, which the per-field route did not refuse as Coerce does (COR-002).
/// </summary>
public class CoercionPathCharacterizationTests
{
    private enum Status { Active, Inactive }

    // (name, value, source type, target type, expected outcome). "V" = value, "E" = exception type and message.
    private static readonly (string Name, object? Value, Type Source, Type Target, string Expected)[] Cases =
    {
        ("empty->int", "", typeof(string), typeof(int), "E FormatException: Blank text can't be read as Int32."),
        ("ws->int", "   ", typeof(string), typeof(int), "E FormatException: Blank text can't be read as Int32."),
        ("empty->int?", "", typeof(string), typeof(int?), "E FormatException: Blank text can't be read as Int32."),
        ("empty->string", "", typeof(string), typeof(string), "V str''"),
        ("empty->object", "", typeof(string), typeof(object), "V str''"),
        ("empty->Guid", "", typeof(string), typeof(Guid), "E FormatException: Blank text can't be read as Guid."),
        ("empty->bool", "", typeof(string), typeof(bool), "E FormatException: Blank text can't be read as Boolean."),
        ("empty->decimal", "", typeof(string), typeof(decimal), "E FormatException: Blank text can't be read as Decimal."),
        ("empty->double", "", typeof(string), typeof(double), "E FormatException: Blank text can't be read as Double."),
        ("empty->DateTime", "", typeof(string), typeof(DateTime), "E FormatException: Blank text can't be read as DateTime."),
        ("empty->DateTimeOffset", "", typeof(string), typeof(DateTimeOffset), "E FormatException: Blank text can't be read as DateTimeOffset."),
        ("empty->List<int>", "", typeof(string), typeof(System.Collections.Generic.List<int>), "V List`1[]"),
        ("empty->int[]", "", typeof(string), typeof(int[]), "V Int32[][]"),
        ("empty->BitArray", "", typeof(string), typeof(System.Collections.BitArray), "V BitArray[]"),
        ("empty->byte[]", "", typeof(string), typeof(byte[]), "E FormatException: Blank text can't be read as Byte[]."),
        ("empty->enum", "", typeof(string), typeof(Status), "E EnumValueException: Cannot convert value to enum pengdows.crud.Tests.CoercionPaths.CoercionPathCharacterizationTests+Status"),
        ("A->char", "A", typeof(string), typeof(char), "V Char:A"),
        ("space->char", " ", typeof(string), typeof(char), "V Char: "),
        ("AB->char", "AB", typeof(string), typeof(char), "E FormatException: A char needs exactly one character; the stored text has 2."),
        ("empty->char", "", typeof(string), typeof(char), "E FormatException: A char needs exactly one character; the stored text has 0."),
        ("12->int", "12", typeof(string), typeof(int), "V Int32:12"),
        ("12.5->int", "12.5", typeof(string), typeof(int), "E InvalidCastException: Cannot convert value String from String to Int32."),
        ("abc->int", "abc", typeof(string), typeof(int), "E InvalidCastException: Cannot convert value String from String to Int32."),
        ("int 5->long", 5, typeof(int), typeof(long), "V Int64:5"),
        ("long 5->int", 5L, typeof(long), typeof(int), "V Int32:5"),
        ("long big->int", 5000000000L, typeof(long), typeof(int), "E InvalidCastException: Cannot convert value 5000000000 from Int64 to Int32."),
        ("double 2.7->int", 2.7, typeof(double), typeof(int), "E InvalidCastException: 2.7 has a fractional part; an integer can't hold it exactly."),
        ("decimal 2.7->int", 2.7m, typeof(decimal), typeof(int), "E InvalidCastException: 2.7 has a fractional part; an integer can't hold it exactly."),
        ("decimal 2.0->int", 2.0m, typeof(decimal), typeof(int), "V Int32:2"),
        ("decimal 1.5->long", 1.5m, typeof(decimal), typeof(long), "E InvalidCastException: 1.5 has a fractional part; an integer can't hold it exactly."),
        ("decimal huge->int", 10000000000000000000000m, typeof(decimal), typeof(int), "E InvalidCastException: Cannot convert value 10000000000000000000000 from Decimal to Int32."),
        ("decimal->decimal", 1.25m, typeof(decimal), typeof(decimal), "V Decimal:1.25"),
        ("int->decimal", 7, typeof(int), typeof(decimal), "V Decimal:7"),
        ("double->decimal", 0.1, typeof(double), typeof(decimal), "V Decimal:0.1"),
        ("float->decimal", 1.1f, typeof(float), typeof(decimal), "V Decimal:1.1"),
        ("decimal->double", 1.1234567890123456789m, typeof(decimal), typeof(double), "V Double:1.1234567890123457"),
        ("decimal->float", 1.1234567890123456789m, typeof(decimal), typeof(float), "V Single:1.1234568"),
        ("string->double NaN", "NaN", typeof(string), typeof(double), "V Double:NaN"),
        ("string->double Infinity", "Infinity", typeof(string), typeof(double), "V Double:Infinity"),
        ("string->float 1.5", "1.5", typeof(string), typeof(float), "V Single:1.5"),
        ("string->decimal", "3.25", typeof(string), typeof(decimal), "V Decimal:3.25"),
        ("string->bool true", "true", typeof(string), typeof(bool), "V Boolean:True"),
        ("string->bool 1", "1", typeof(string), typeof(bool), "E InvalidCastException: Cannot convert value String from String to Boolean."),
        ("int->bool", 1, typeof(int), typeof(bool), "V Boolean:True"),
        ("int->string", 5, typeof(int), typeof(string), "V str'5'"),
        ("decimal->string", 2.50m, typeof(decimal), typeof(string), "V str'2.50'"),
        ("bigint->long", new BigInteger(42), typeof(BigInteger), typeof(long), "V Int64:42"),
        ("bigint huge->long", BigInteger.Parse("99999999999999999999"), typeof(BigInteger), typeof(long), "E OverflowException: Value was either too large or too small for an Int64."),
        ("bigint->decimal", new BigInteger(42), typeof(BigInteger), typeof(decimal), "V Decimal:42"),
        ("string guid->Guid", "6f9619ff-8b86-d011-b42d-00c04fc964ff", typeof(string), typeof(Guid), "V Guid:6f9619ff-8b86-d011-b42d-00c04fc964ff"),
        ("bad string->Guid", "not-a-guid", typeof(string), typeof(Guid), "E InvalidCastException: Cannot convert value String from String to Guid."),
        ("bytes16->Guid", Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff").ToByteArray(), typeof(byte[]), typeof(Guid), "V Guid:6f9619ff-8b86-d011-b42d-00c04fc964ff"),
        ("Guid->bytes", Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff"), typeof(Guid), typeof(byte[]), "V bytes[FF19966F868B11D0B42D00C04FC964FF]"),
        ("Guid->string", Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff"), typeof(Guid), typeof(string), "V str'6f9619ff-8b86-d011-b42d-00c04fc964ff'"),
        ("DateTime->DateTimeOffset", new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc), typeof(DateTime), typeof(DateTimeOffset), "V DateTimeOffset:01/02/2024 03:04:05 +00:00"),
        ("DateTimeOffset->DateTime", new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)), typeof(DateTimeOffset), typeof(DateTime), "V DateTime:01/02/2024 01:04:05"),
        ("string->DateTime", "2024-01-02T03:04:05Z", typeof(string), typeof(DateTime), "V DateTime:01/02/2024 03:04:05"),
        ("string->DateTimeOffset", "2024-01-02T03:04:05+02:00", typeof(string), typeof(DateTimeOffset), "V DateTimeOffset:01/02/2024 03:04:05 +02:00"),
        ("bad string->DateTime", "yesterday", typeof(string), typeof(DateTime), "E InvalidCastException: Cannot convert value to DateTime."),
        ("DateOnly->string", new DateOnly(2024, 1, 2), typeof(DateOnly), typeof(string), "V str'2024-01-02'"),
        ("string->DateOnly", "2024-01-02", typeof(string), typeof(DateOnly), "V DateOnly:01/02/2024"),
        ("TimeSpan->string", TimeSpan.FromSeconds(61), typeof(TimeSpan), typeof(string), "V str'00:01:01'"),
        ("string->TimeSpan", "01:02:03", typeof(string), typeof(TimeSpan), "V TimeSpan:01:02:03"),
        ("string Active->enum", "Active", typeof(string), typeof(Status), "V enum.Status.Active"),
        ("string bogus->enum", "bogus", typeof(string), typeof(Status), "E EnumValueException: Cannot convert value to enum pengdows.crud.Tests.CoercionPaths.CoercionPathCharacterizationTests+Status"),
        ("int 1->enum", 1, typeof(int), typeof(Status), "V enum.Status.Inactive"),
        ("int->int?", 3, typeof(int), typeof(int?), "V Int32:3"),
        ("null->int", null, typeof(object), typeof(int), "V null"),
        ("DBNull->int?", DBNull.Value, typeof(object), typeof(int?), "V null"),
        ("string->object", "x", typeof(string), typeof(object), "V str'x'"),
        ("string->string", "x", typeof(string), typeof(string), "V str'x'"),
        ("char[]->string", new[] { 'h', 'i' }, typeof(char[]), typeof(string), "V str'hi'"),
        ("int[]->string", new[] { 1, 2 }, typeof(int[]), typeof(string), "E InvalidCastException: Cannot convert value Int32[] from Int32[] to String."),
        ("string 'x'->byte[]", "x", typeof(string), typeof(byte[]), "E FormatException: Expected a JSON array of numbers."),
        ("bytes->byte[]", new byte[] { 1, 2 }, typeof(byte[]), typeof(byte[]), "V bytes[0102]"),
        ("BitArray->string", new System.Collections.BitArray(new[] { true, false }), typeof(System.Collections.BitArray), typeof(string), "E InvalidCastException: Cannot convert value BitArray from BitArray to String."),
        ("DateTime->string", new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc), typeof(DateTime), typeof(string), "V str'2024-01-02T03:04:05.0000000Z'"),
        ("char->string", 'x', typeof(char), typeof(string), "V str'x'"),
        ("bool->string", true, typeof(bool), typeof(string), "V str'True'"),
        ("int->Guid", 5, typeof(int), typeof(Guid), "E InvalidCastException: Cannot convert value 5 from Int32 to Guid."),
        ("string maybe->bool", "maybe", typeof(string), typeof(bool), "E InvalidCastException: Cannot convert value String from String to Boolean."),
        ("decimal->Guid", 1.5m, typeof(decimal), typeof(Guid), "E InvalidCastException: Cannot convert value 1.5 from Decimal to Guid."),
        ("string list->List<int>", "1,2,3", typeof(string), typeof(System.Collections.Generic.List<int>), "E FormatException: Expected a JSON array of numbers."),
        ("List<int>->int[]", new System.Collections.Generic.List<int> { 1, 2 }, typeof(System.Collections.Generic.List<int>), typeof(int[]), "V Int32[][Int32:1,Int32:2]"),
        ("int[]->List<int>", new[] { 1, 2 }, typeof(int[]), typeof(System.Collections.Generic.List<int>), "V List`1[Int32:1,Int32:2]"),
        ("string list->int[]", "1,2", typeof(string), typeof(int[]), "V Int32[][Int32:1,Int32:2]"),
        ("string abc->decimal", "abc", typeof(string), typeof(decimal), "E InvalidCastException: Cannot convert value String from String to Decimal."),
        ("DateTime->int", new DateTime(2024, 1, 2), typeof(DateTime), typeof(int), "E InvalidCastException: Cannot convert value 01/02/2024 00:00:00 from DateTime to Int32."),
        ("DateTimeOffset->string", new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero), typeof(DateTimeOffset), typeof(string), "V str'2024-01-02T03:04:05.0000000+00:00'"),
        ("TimeSpan->int", TimeSpan.FromSeconds(5), typeof(TimeSpan), typeof(int), "E InvalidCastException: Cannot convert value 00:00:05 from TimeSpan to Int32."),
        ("double 1e300->decimal", 1e300, typeof(double), typeof(decimal), "E InvalidCastException: Cannot convert value 1E+300 from Double to Decimal."),
        ("string 1e3->int", "1e3", typeof(string), typeof(int), "E InvalidCastException: Cannot convert value String from String to Int32."),
        ("string thousands->decimal", "1,234.5", typeof(string), typeof(decimal), "V Decimal:1234.5"),
        ("bytes->string", new byte[] { 65, 66 }, typeof(byte[]), typeof(string), "E InvalidCastException: Cannot convert value Byte[] from Byte[] to String."),
        ("3 bytes->Guid", new byte[] { 1, 2, 3 }, typeof(byte[]), typeof(Guid), "E InvalidCastException: Cannot convert value Byte[] from Byte[] to Guid."),
        ("Guid->int", Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff"), typeof(Guid), typeof(int), "E InvalidCastException: Cannot convert value 6f9619ff-8b86-d011-b42d-00c04fc964ff from Guid to Int32."),
        ("long->bool", 1L, typeof(long), typeof(bool), "V Boolean:True"),
        ("BigInteger->int", new BigInteger(7), typeof(BigInteger), typeof(int), "V Int32:7"),
        ("double 2.0->int?", 2.0, typeof(double), typeof(int?), "V Int32:2"),
        ("boxed int->int", 3, typeof(object), typeof(int), "V Int32:3"),
    };

    // Cases whose outcome depends on the Guid byte order option (SqlDialect.StoresGuidBytesBigEndian).
    private static readonly Dictionary<string, string> BigEndianExpected = new()
    {
        ["bytes16->Guid"] = "V Guid:ff19966f-868b-11d0-b42d-00c04fc964ff",
        ["Guid->bytes"] = "V bytes[6F9619FF8B86D011B42D00C04FC964FF]",
    };

    public static IEnumerable<object?[]> Rows()
    {
        foreach (var (name, value, source, target, expected) in Cases)
        {
            yield return new object?[] { value, source, target, "default", expected };
            if (BigEndianExpected.TryGetValue(name, out var bigEndian))
            {
                yield return new object?[] { value, source, target, "bigendian", bigEndian };
            }
        }
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void Both_routes_read_the_value_as_pinned(
        object? value, Type source, Type target, string options, string expected)
    {
        var coerceOptions = OptionsFor(options);
        var name = $"{source.Name} {Show(value)} -> {target.Name} [{options}]";

        var coerced = Outcome(() => TypeCoercionHelper.Coerce(value, source, target, coerceOptions));
        Assert.True(expected == coerced, $"Coerce, {name}: expected <{expected}> but was <{coerced}>");

        var resolved = Outcome(() => ConverterResolution.ResolveCoercer(source, target, EnumParseFailureMode.Throw, coerceOptions)(value));
        Assert.True(expected == resolved, $"ResolveCoercer, {name}: expected <{expected}> but was <{resolved}>");
    }

    private static TypeCoercionOptions? OptionsFor(string key) =>
        key == "bigendian" ? TypeCoercionOptions.Default with { GuidBytesBigEndian = true } : null;

    private static string Outcome(Func<object?> read)
    {
        try
        {
            return "V " + Show(read());
        }
        catch (Exception ex)
        {
            return "E " + ex.GetType().Name + ": " + ex.Message;
        }
    }

    private static string Show(object? value) => value switch
    {
        null => "null",
        byte[] bytes => "bytes[" + Convert.ToHexString(bytes) + "]",
        string text => "str'" + text + "'",
        Enum e => "enum." + e.GetType().Name + "." + e,
        IFormattable f => value.GetType().Name + ":" + f.ToString(null, CultureInfo.InvariantCulture),
        System.Collections.BitArray bits => "BitArray[" + string.Join(",", bits.Cast<bool>()) + "]",
        System.Collections.IEnumerable items => value.GetType().Name + "[" + string.Join(",", items.Cast<object?>().Select(Show)) + "]",
        _ => value.GetType().Name + ":" + value
    };
}
