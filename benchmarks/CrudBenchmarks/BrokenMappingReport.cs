using System.Globalization;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Mathematics;
using Perfolizer.Horology;

namespace CrudBenchmarks;

/// <summary>
/// Report for <see cref="BrokenMappingBenchmarks"/>. The class proves correctness, not speed: a broken arm returns wrong
/// results, so its time measures a failing path. The timing columns are hidden for this class, and each row shows
/// either its mean (zero correctness failures) or BROKEN with the number of wrong results.
/// </summary>
internal sealed class BrokenMappingConfig : ManualConfig
{
    public BrokenMappingConfig()
    {
        AddColumn(new BrokenMappingResultColumn());
    }
}

internal sealed class BrokenMappingResultColumn : IColumn
{
    public string Id => "BrokenMapping.Result";
    public string ColumnName => "Result";
    public bool IsDefault(Summary summary, BenchmarkCase benchmarkCase) => false;
    public bool IsAvailable(Summary summary) => true;
    public bool AlwaysShow => true;
    public ColumnCategory Category => ColumnCategory.Custom;
    public int PriorityInCategory => 0;
    public bool IsNumeric => false;
    public UnitType UnitType => UnitType.Dimensionless;
    public string Legend => "OK with the mean time, or BROKEN when the arm returned wrong results (the count is the failures recorded)";

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase) =>
        GetValue(summary, benchmarkCase, SummaryStyle.Default);

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase, SummaryStyle style)
    {
        var fails = new Program.CorrectnessColumn().GetValue(summary, benchmarkCase, style);
        if (!int.TryParse(fails, NumberStyles.Integer, CultureInfo.InvariantCulture, out var failures))
        {
            return fails;
        }

        if (failures > 0)
        {
            return $"BROKEN ({failures} wrong)";
        }

        var mean = summary[benchmarkCase]?.ResultStatistics?.Mean;
        return mean is null
            ? "-"
            : $"OK ({(mean.Value / 1000d).ToString("N2", CultureInfo.InvariantCulture)} us)";
    }

    public override string ToString() => ColumnName;
}
