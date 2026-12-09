// =============================================================================
// FILE: BasicCoercions.Temporal.cs
// PURPOSE: TimeSpan, DateOnly and TimeOnly coercions, registered by BasicCoercions.RegisterAll.
// =============================================================================

using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using pengdows.crud.dialects;
using pengdows.crud.types.valueobjects;

namespace pengdows.crud.types.coercion;

/// <summary>
/// Coercion for TimeSpan - handles TimeSpan, double (seconds), and time strings.
/// </summary>
internal class TimeSpanCoercion : DbCoercion<TimeSpan>
{
    public override bool TryRead(in DbValue src, out TimeSpan value)
    {
        if (src.IsNull)
        {
            value = TimeSpan.Zero;
            return false;
        }

        switch (src.RawValue)
        {
            case TimeSpan ts:
                value = ts;
                return true;
            case double d:
                value = TimeSpan.FromSeconds(d);
                return true;
            // Some drivers (Snowflake.Data) return a TIME column as a DateTime anchored to a date.
            case DateTime dt:
                value = dt.TimeOfDay;
                return true;
            case TimeOnly t:
                value = t.ToTimeSpan();
                return true;
            case string str when TimeSpan.TryParse(str, out var parsed):
                value = parsed;
                return true;
            default:
                value = TimeSpan.Zero;
                return false;
        }
    }
}

/// <summary>
/// Coercion for DateOnly (TYPE-001). Providers return a DATE column as DateTime (most), DateTimeOffset,
/// an ISO string (SQLite, FlatFile) or DateOnly (DuckDB.NET, Npgsql on request). A DATE is a calendar
/// date, so the date is taken from the stored wall-clock value and never shifted through UTC.
/// </summary>
internal class DateOnlyCoercion : DbCoercion<DateOnly>
{
    public override bool TryRead(in DbValue src, out DateOnly value)
    {
        if (src.IsNull)
        {
            value = default;
            return false;
        }

        switch (src.RawValue)
        {
            case DateOnly d:
                value = d;
                return true;
            case DateTime dt:
                value = DateOnly.FromDateTime(dt);
                return true;
            case DateTimeOffset dto:
                value = DateOnly.FromDateTime(dto.DateTime);
                return true;
            case string s when DateOnly.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed):
                value = parsed;
                return true;
            // Keep the string's own wall-clock date: parsing to DateTime would convert an explicit
            // offset ("...Z", SQLite's stored form) to local time and move the date.
            case string s when pengdows.crud.types.coercion.DateTimeCoercion.TryParseTimestampText(s, out var dto):
                value = DateOnly.FromDateTime(dto.DateTime);
                return true;
            default:
                value = default;
                return false;
        }
    }
}

/// <summary>
/// Coercion for TimeOnly (TYPE-001). Providers return a TIME column as TimeSpan (most), DateTime
/// (some drivers anchor it to a date), an ISO string (SQLite, FlatFile) or TimeOnly (DuckDB.NET).
/// </summary>
internal class TimeOnlyCoercion : DbCoercion<TimeOnly>
{
    public override bool TryRead(in DbValue src, out TimeOnly value)
    {
        if (src.IsNull)
        {
            value = default;
            return false;
        }

        switch (src.RawValue)
        {
            case TimeOnly t:
                value = t;
                return true;
            case TimeSpan ts when ts >= TimeSpan.Zero && ts.Ticks < TimeSpan.TicksPerDay:
                value = TimeOnly.FromTimeSpan(ts);
                return true;
            case DateTime dt:
                value = TimeOnly.FromDateTime(dt);
                return true;
            case DateTimeOffset dto:
                value = TimeOnly.FromDateTime(dto.DateTime);
                return true;
            case string s when TimeOnly.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed):
                value = parsed;
                return true;
            case string s when TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out var ts)
                               && ts >= TimeSpan.Zero && ts.Ticks < TimeSpan.TicksPerDay:
                value = TimeOnly.FromTimeSpan(ts);
                return true;
            case string s when DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto):
                value = TimeOnly.FromDateTime(dto.DateTime);
                return true;
            default:
                value = default;
                return false;
        }
    }
}
