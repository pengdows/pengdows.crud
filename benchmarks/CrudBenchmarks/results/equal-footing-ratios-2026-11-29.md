## Cross-Framework Ratios — CrudBenchmarks.EqualFootingCrudBenchmarks-20261129-153235

This report computes cross-framework ratios directly from `Mean` values.

- `P÷D` = `Mean(_Pengdows) / Mean(_Dapper)`
- `EF raw SQL ÷P` = `Mean(_EntityFramework) / Mean(_Pengdows)`: EF sending the same statement as Dapper (equal footing).
- `EF LINQ ÷P` = `Mean(_EntityFramework_Linq) / Mean(_Pengdows)`: how EF is normally written.
- `EF compiled ÷P` = `Mean(_EntityFramework_Compiled) / Mean(_Pengdows)`: EF's most optimized path (`EF.CompileAsyncQuery`).
- BenchmarkDotNet's built-in Ratio column is baseline-relative within each group.
- Rows requiring invalid framework results are excluded; a `-` means that tier was not run for the cell.

### RecordCount=1

| Scenario | Pengdows Mean | Dapper Mean | EF raw SQL Mean | EF LINQ Mean | EF compiled Mean | P÷D | EF raw SQL ÷P | EF LINQ ÷P | EF compiled ÷P |
|----------|--------------:|------------:|----------------:|-------------:|-----------------:|----:|--------------:|-----------:|---------------:|
| Aggregate | 60.45 us | 57.95 us | 107.09 us | - | - | 1.043 | 1.772 | - | - |
| Breakdown_BuildVsExecute | 27.83 us | 24.52 us | 114.00 us | - | - | 1.135 | 4.097 | - | - |
| ConnectionHoldTime | 25.86 us | 25.37 us | 109.28 us | - | - | 1.019 | 4.226 | - | - |
| Create | 25.60 us | 25.36 us | 81.19 us | - | - | 1.009 | 3.172 | - | - |
| DeleteInsertCycle | 48.80 us | 49.31 us | 157.11 us | - | - | 0.990 | 3.219 | - | - |
| DeleteOnly | 30.90 us | 26.37 us | 83.98 us | - | - | 1.172 | 2.718 | - | - |
| FilteredQuery | 36.82 us | 34.48 us | 111.96 us | - | - | 1.068 | 3.041 | - | - |
| ReadList | 33.77 us | 30.19 us | 108.85 us | - | - | 1.118 | 3.223 | - | - |
| ReadSingle | 26.14 us | 24.96 us | 109.39 us | 113.71 us | 78.47 us | 1.048 | 4.184 | 4.349 | 3.002 |
| Update | 24.73 us | 25.12 us | 78.64 us | - | - | 0.984 | 3.180 | - | - |

### RecordCount=10

| Scenario | Pengdows Mean | Dapper Mean | EF raw SQL Mean | EF LINQ Mean | EF compiled Mean | P÷D | EF raw SQL ÷P | EF LINQ ÷P | EF compiled ÷P |
|----------|--------------:|------------:|----------------:|-------------:|-----------------:|----:|--------------:|-----------:|---------------:|
| Aggregate | 620.43 us | 596.72 us | 1,120.25 us | - | - | 1.040 | 1.806 | - | - |
| Breakdown_BuildVsExecute | 285.23 us | 256.46 us | 1,115.23 us | - | - | 1.112 | 3.910 | - | - |
| ConnectionHoldTime | 26.74 us | 25.16 us | 111.54 us | - | - | 1.063 | 4.172 | - | - |
| Create | 258.29 us | 245.71 us | 819.69 us | - | - | 1.051 | 3.174 | - | - |
| DeleteInsertCycle | 494.70 us | 493.14 us | 1,584.34 us | - | - | 1.003 | 3.203 | - | - |
| DeleteOnly | 320.43 us | 274.23 us | 864.95 us | - | - | 1.168 | 2.699 | - | - |
| FilteredQuery | 46.61 us | 44.36 us | 123.74 us | - | - | 1.051 | 2.655 | - | - |
| ReadList | 41.65 us | 39.78 us | 117.46 us | - | - | 1.047 | 2.820 | - | - |
| ReadSingle | 260.21 us | 246.17 us | 1,104.75 us | 1,105.45 us | 770.16 us | 1.057 | 4.246 | 4.248 | 2.960 |
| Update | 235.86 us | 241.79 us | 805.92 us | - | - | 0.975 | 3.417 | - | - |

### RecordCount=100

| Scenario | Pengdows Mean | Dapper Mean | EF raw SQL Mean | EF LINQ Mean | EF compiled Mean | P÷D | EF raw SQL ÷P | EF LINQ ÷P | EF compiled ÷P |
|----------|--------------:|------------:|----------------:|-------------:|-----------------:|----:|--------------:|-----------:|---------------:|
| Aggregate | 6,236.53 us | 6,002.35 us | 11,248.27 us | - | - | 1.039 | 1.804 | - | - |
| Breakdown_BuildVsExecute | 2,935.23 us | 2,484.50 us | 11,136.08 us | - | - | 1.181 | 3.794 | - | - |
| ConnectionHoldTime | 26.25 us | 25.28 us | 107.19 us | - | - | 1.039 | 4.083 | - | - |
| Create | 2,648.12 us | 2,617.86 us | 8,216.03 us | - | - | 1.012 | 3.103 | - | - |
| DeleteInsertCycle | 4,949.01 us | 5,010.62 us | 15,992.65 us | - | - | 0.988 | 3.231 | - | - |
| DeleteOnly | 3,161.53 us | 2,622.61 us | 8,466.80 us | - | - | 1.205 | 2.678 | - | - |
| FilteredQuery | 130.35 us | 145.21 us | 210.55 us | - | - | 0.898 | 1.615 | - | - |
| ReadList | 113.71 us | 129.95 us | 199.60 us | - | - | 0.875 | 1.755 | - | - |
| ReadSingle | 2,646.84 us | 2,507.57 us | 11,067.89 us | 11,510.95 us | 7,965.56 us | 1.056 | 4.182 | 4.349 | 3.009 |
| Update | 2,516.04 us | 2,441.89 us | 7,989.44 us | - | - | 1.030 | 3.175 | - | - |

### RecordCount=1000

| Scenario | Pengdows Mean | Dapper Mean | EF raw SQL Mean | EF LINQ Mean | EF compiled Mean | P÷D | EF raw SQL ÷P | EF LINQ ÷P | EF compiled ÷P |
|----------|--------------:|------------:|----------------:|-------------:|-----------------:|----:|--------------:|-----------:|---------------:|
| Aggregate | 61,840.33 us | 59,853.05 us | 108,036.28 us | - | - | 1.033 | 1.747 | - | - |
| Breakdown_BuildVsExecute | 27,528.84 us | 24,640.90 us | 110,454.27 us | - | - | 1.117 | 4.012 | - | - |
| ConnectionHoldTime | 26.45 us | 24.93 us | 109.50 us | - | - | 1.061 | 4.140 | - | - |
| Create | 25,647.57 us | 25,157.38 us | 80,870.56 us | - | - | 1.019 | 3.153 | - | - |
| DeleteInsertCycle | 49,014.15 us | 48,355.84 us | 160,165.94 us | - | - | 1.014 | 3.268 | - | - |
| DeleteOnly | 31,102.69 us | 25,743.51 us | 84,897.49 us | - | - | 1.208 | 2.730 | - | - |
| FilteredQuery | 222.70 us | 263.39 us | 304.88 us | - | - | 0.846 | 1.369 | - | - |
| ReadList | 643.52 us | 799.97 us | 781.94 us | - | - | 0.804 | 1.215 | - | - |
| ReadSingle | 26,389.21 us | 23,964.73 us | 109,296.16 us | 114,476.62 us | 78,770.40 us | 1.101 | 4.142 | 4.338 | 2.985 |
| Update | 24,419.80 us | 23,990.29 us | 78,459.50 us | - | - | 1.018 | 3.213 | - | - |

### RecordCount=10000

| Scenario | Pengdows Mean | Dapper Mean | EF raw SQL Mean | EF LINQ Mean | EF compiled Mean | P÷D | EF raw SQL ÷P | EF LINQ ÷P | EF compiled ÷P |
|----------|--------------:|------------:|----------------:|-------------:|-----------------:|----:|--------------:|-----------:|---------------:|
| Aggregate | 596,084.66 us | 584,568.45 us | 1,085,906.07 us | - | - | 1.020 | 1.822 | - | - |
| Breakdown_BuildVsExecute | 276,172.98 us | 248,735.71 us | 1,085,913.90 us | - | - | 1.110 | 3.932 | - | - |
| ConnectionHoldTime | 27.11 us | 25.54 us | 109.76 us | - | - | 1.062 | 4.048 | - | - |
| Create | 265,022.89 us | 256,813.17 us | 822,898.10 us | - | - | 1.032 | 3.105 | - | - |
| DeleteInsertCycle | 475,161.61 us | 474,820.31 us | 1,542,472.13 us | - | - | 1.001 | 3.246 | - | - |
| DeleteOnly | 313,126.32 us | 256,571.92 us | 842,490.40 us | - | - | 1.220 | 2.691 | - | - |
| FilteredQuery | 221.95 us | 264.45 us | 306.23 us | - | - | 0.839 | 1.380 | - | - |
| ReadList | 650.74 us | 799.78 us | 750.27 us | - | - | 0.814 | 1.153 | - | - |
| ReadSingle | 261,406.69 us | 251,613.88 us | 1,072,207.33 us | 1,155,366.79 us | 782,608.04 us | 1.039 | 4.102 | 4.420 | 2.994 |
| Update | 254,454.60 us | 251,221.38 us | 812,228.46 us | - | - | 1.013 | 3.192 | - | - |

