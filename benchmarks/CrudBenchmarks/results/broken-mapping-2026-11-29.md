```

BenchmarkDotNet v0.14.0, Ubuntu 26.04.1 LTS (Resolute Raccoon)
AMD Ryzen 9 5950X, 1 CPU, 8 logical and 8 physical cores
.NET SDK 10.0.401
  [Host]     : .NET 10.0.12 (10.0.1226.42308), X64 RyuJIT AVX2
  Job-KSOLCC : .NET 10.0.12 (10.0.1226.42308), X64 RyuJIT AVX2

IterationCount=5  WarmupCount=2  

```
| Method                          | Fails | Result            | 
|-------------------------------- |------ |------------------ |
| Create_Pengdows                 | 0     | OK (29.41 us)     | 
| Create_Dapper                   | 42    | BROKEN (42 wrong) | 
| Create_EntityFramework          | 42    | BROKEN (42 wrong) | 
| ReadSingle_Pengdows             | 0     | OK (27.33 us)     | 
| ReadSingle_Dapper               | 42    | BROKEN (42 wrong) | 
| ReadSingle_EntityFramework      | 42    | BROKEN (42 wrong) | 
| ReadList_Pengdows               | 0     | OK (90.72 us)     | 
| ReadList_Dapper                 | 42    | BROKEN (42 wrong) | 
| ReadList_EntityFramework        | 42    | BROKEN (42 wrong) | 
| Update_Pengdows                 | 0     | OK (28.91 us)     | 
| Update_Dapper                   | 42    | BROKEN (42 wrong) | 
| Update_EntityFramework          | 42    | BROKEN (42 wrong) | 
| Delete_Pengdows                 | 0     | OK (55.49 us)     | 
| Delete_Dapper                   | 42    | BROKEN (42 wrong) | 
| Delete_EntityFramework          | 42    | BROKEN (42 wrong) | 
| FilteredQuery_Pengdows          | 0     | OK (51.42 us)     | 
| FilteredQuery_Dapper            | 42    | BROKEN (42 wrong) | 
| FilteredQuery_EntityFramework   | 42    | BROKEN (42 wrong) | 
| Upsert_Pengdows                 | 0     | OK (33.49 us)     | 
| Upsert_Dapper                   | 42    | BROKEN (42 wrong) | 
| Upsert_EntityFramework          | 42    | BROKEN (42 wrong) | 
| AggregateCount_Pengdows         | 0     | OK (28.88 us)     | 
| AggregateCount_Dapper           | 42    | BROKEN (42 wrong) | 
| AggregateCount_EntityFramework  | 42    | BROKEN (42 wrong) | 
| ReadWithKeyword_Pengdows        | 0     | OK (32.46 us)     | 
| ReadWithKeyword_Dapper          | 42    | BROKEN (42 wrong) | 
| ReadWithKeyword_EntityFramework | 42    | BROKEN (42 wrong) | 
| FilterByKeyword_Pengdows        | 0     | OK (78.79 us)     | 
| FilterByKeyword_Dapper          | 42    | BROKEN (42 wrong) | 
| FilterByKeyword_EntityFramework | 42    | BROKEN (42 wrong) | 
| UpdateKeyword_Pengdows          | 0     | OK (23.30 us)     | 
| UpdateKeyword_Dapper            | 42    | BROKEN (42 wrong) | 
| UpdateKeyword_EntityFramework   | 42    | BROKEN (42 wrong) | 
| BatchRead_Pengdows              | 0     | OK (280.56 us)    | 
| BatchRead_Dapper                | 42    | BROKEN (42 wrong) | 
| BatchRead_EntityFramework       | 42    | BROKEN (42 wrong) | 
| ReadAll_Pengdows                | 0     | OK (120.33 us)    | 
| ReadAll_Dapper                  | 42    | BROKEN (42 wrong) | 
| ReadAll_EntityFramework         | 42    | BROKEN (42 wrong) | 
| DeleteByKeyword_Pengdows        | 0     | OK (60.37 us)     | 
| DeleteByKeyword_Dapper          | 42    | BROKEN (42 wrong) | 
| DeleteByKeyword_EntityFramework | 42    | BROKEN (42 wrong) | 
