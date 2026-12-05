# Performance and overload results, December 2026

This records what was measured on 1–2 December 2026 against the committed 2.0.6 library code (`6effe3d6`; the library
paths are unchanged since `6b2397af`). It supersedes the SQLite and PostgreSQL figures in
[`benchmark-evaluation.md`](benchmark-evaluation.md) and [`benchmarks/README.md`](../../benchmarks/README.md) for the
current code. Those older figures are kept as history.

**Read this first.** Almost every number here is from a single run, on one machine, with no reported variance. Treat
differences of about 10–20% as unproven. Where a result was repeated, the repeats are noted.

## Environment

- Ubuntu 26.04 (kernel 7.0), AMD Ryzen 9 5950X (8 cores visible), 46 GB RAM, Docker.
- .NET 8.0 and 10.0. BenchmarkDotNet 0.14.0 for the benchmark tables.
- Microsoft.Data.Sqlite 8.0.11, Npgsql 8.0.8, MySqlConnector 2.6.1 (2.4.0 is refused at startup), Dapper 2.1.89.
- Containers: `postgres:16-alpine`, `mysql:8.0` (8.0.46), `mcr.microsoft.com/mssql/server:2022-latest` (CU28).

## Method notes

- **Fresh database per run.** Every run creates a new database (or a new file) for each library and drops it at the end.
  The equal-footing benchmark uses a new in-memory database for each setup.
- **Matched durability settings.** The SQLite comparisons set `journal_mode=WAL` and `synchronous=NORMAL` on every
  library's database. pengdows applies these by default. Dapper and OrmLite don't unless the application does. Without
  matching them, a single create cost about 510 µs against 72 µs (see below).
- **Matched driver.** Pengdows, Dapper and OrmLite all run on Microsoft.Data.Sqlite. Results on System.Data.SQLite were
  roughly 2× slower for every library, and the earlier comparisons on that driver are invalid.
- **Matched waits.** Overload results compare libraries only when their wait-for-connection timeouts match. Pengdows'
  acquire timeout defaults to 5 s. Dapper's SqlClient and MySqlConnector connect timeout defaults to 15 s.

## 1. Single-operation cost, SQLite (same driver, fresh databases, one row)

Times per operation, Microsoft.Data.Sqlite, one run.

| Operation | pengdows | Dapper | OrmLite |
|---|---:|---:|---:|
| Read one | 16.4 µs | 21.9 µs | 24.0 µs |
| Update | 18.0 µs | 23.8 µs | 25.8 µs |
| Create, before matching durability | 72 µs | 513 µs | 527 µs |
| Create, after matching durability | 71 µs | 144 µs | 159 µs |
| Read list of 1,000 rows (one query) | 0.74 ms | 0.95 ms | 1.06 ms |

- On reads, updates and list reads, pengdows was about 20–30% faster than Dapper and OrmLite in this setup. That's from
  one run.
- Creates were about twice as fast once durability settings matched.
- In SingleConnection mode, where pengdows does not open a connection per call, a single read takes about 23 µs. With the
  default per-call open on System.Data.SQLite, the same kind of read took about 600–900 µs in other runs on this machine.
  Absolute numbers drift between runs, so compare within a run only.

## 2. Overload on SQLite (one file, pengdows SingleWriter, Dapper ungoverned)

30-second runs, fresh file each run, rows checked against successful writes.

| Writers | Mode | Successful writes | Errors | p50 | p99 | Max |
|---:|---|---:|---|---:|---:|---:|
| 1,024 | pengdows | 979,779 | 0 | 28 ms | 63 ms | 84 ms |
| 1,024 | Dapper | 286,279 | 343 "database is locked" | 0.1 ms* | 1.35 s | 30.1 s |
| 4,096 | pengdows | 655,084 | 0 | 169 ms | 340 ms | 441 ms |
| 4,096 | Dapper | 264,404 | 438 "database is locked" | 0.1 ms* | 12.3 s | 30.1 s |

\* Most Dapper writes fail or stall, so its median describes only the writes that completed quickly.

Rows matched successful writes in every run. Pengdows queues writers rather than failing them. Its throughput stays
roughly flat as writers increase, and latency grows with the queue.

## 3. PostgreSQL connection limits

Pengdows' writer pool defaults to the provider's `MaxPoolSize`, which is 100 for Npgsql. The limit it protects against
is the server's `max_connections`, which is not visible to the governor unless `ClampPoolsToServerConnectionLimit` is on.
That option defaults to off on the 2.0.x line.

| Server `max_connections` | Mode | Peak connections | Successful writes | Refusals (53300) | Median |
|---:|---|---:|---:|---:|---:|
| 100 (default) | pengdows, clamp off | 100 | 57,004 | 562 | 60 ms |
| 100 | Dapper (Npgsql pool 100) | about 73 | 390,422 | 0 | 9 ms |
| 200 | pengdows, clamp off | 102 | 351,692 | 0 | 9.3 ms |
| 25 | Dapper (ungoverned) | 23 | 18,321 | 28,015 errors | 50 ms |
| 25 | pengdows, clamp off | 25 | 17,396 | 30,594 errors | 152 ms |
| 25 | pengdows, clamp on | 13 | 607,682 | 0 | 12 ms |
| 100 (default) | Dapper, `Maximum Pool Size=25`, 1,024 writers | 27 | 748,340 | 0 | 37 ms |

- With the server limit equal to the pool size, a full pool takes every server slot, and the server refuses other
  clients. The governor keeps the pool at its size, but that isn't enough when the size equals the server's limit.
- Turning the clamp on, or raising the server limit above the pool size, removed the refusals in these runs.
- The clamp-on peak of 13 at a limit of 25 hasn't been explained.
- The PostgreSQL overload failures are refusals from the server, typed as `TooManyConnectionsException` (SQLSTATE 53300).
  No server restarts occurred in any run. Writers were refused, not dropped mid-write, and the server had recovered to
  one client connection within seconds of the load stopping.

## 4. Saturation on SQL Server and MySQL (every write holds its connection)

Writes held their connection for 2 seconds each, with 1,024 writers for 60 seconds.

| Server | Mode | Wait before failing | Successful writes | Errors |
|---|---|---:|---:|---|
| SQL Server | pengdows | 5 s (default) | 3,287 | 8,406 `PoolSaturatedException` |
| SQL Server | Dapper | 15 s (SqlClient) | 3,664 | 1,384 `InvalidOperationException` |
| SQL Server | pengdows | 16 s | 3,783 / 3,782 (2 runs) | 620 / 622 |
| SQL Server | Dapper | 16 s | 3,710 / 3,717 (2 runs) | 1,096 / 1,073 |
| MySQL | pengdows | 5 s (default) | 3,200 | 8,688 `PoolSaturatedException` |
| MySQL | Dapper | 15 s (MySqlConnector) | 3,700 | 896 "Connect Timeout expired" |
| MySQL | pengdows | 15 s | 3,700 | 896 `PoolSaturatedException` |

- With matched waits, MySQL gave identical results for both libraries.
- On SQL Server with matched 16-second waits, pengdows failed about 620 writes per run and Dapper about 1,085. The cause
  of that gap hasn't been established. Waiting order (FIFO queue against the provider's pool wait) is a candidate, not a
  finding.
- Both libraries' failures came from their own timeouts, and both preserved the row count (every successful write is in
  the table).

## 5. No-hold throughput (no saturation)

| Server | Writers | Mode | Successful writes | Errors | Median |
|---|---:|---|---:|---:|---:|
| SQL Server | 256 | pengdows | 147,467 (15 s) | 0 | 24 ms |
| SQL Server | 256 | Dapper | 157,942 (15 s) | 0 | 29 ms |
| MySQL | 256 | pengdows | 322,337 (20 s) | 0 | 15 ms |
| MySQL | 256 | Dapper | 351,769 (20 s) | 0 | 14 ms |

With no hold, neither library saturates its pool, and both show parity.

## 6. Known gaps

- **Governor queue count.** The saturation message reported `0 queued` when metrics were off, because it read a
  counter that is only maintained with metrics on. The fix (read the always-maintained queue depth) is written and tested
  but not committed; it's stashed for 3.0.
- **Clamp default.** The server-limit clamp is off on 2.0.x. A pool sized larger than the server's limit is not
  reported. Logging a warning is the minimum change being considered.
- **Read and write pools** are separate provider pools with separate governors, so the limit applies to each pool, not
  to the context as a whole.
- **Not measured:** the other libraries (RepoDb, ServiceStack) on the same workloads; PostgreSQL and SQL Server
  performance on the same-driver, fresh-database method above; repeated runs with reported variance; the connection-hold
  split inside pengdows (which is not exposed).
