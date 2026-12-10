# Integration run status

When each database last passed `run-integration-tests.sh`, per framework, and against which commit.
Maintained by `tools/record-integration-run.py`, which folds the latest `TestResults/integration/summary-*.md`
files in right after a run; a database that was not run keeps its previous cell. A trailing `+` on a commit
means the working tree had uncommitted changes when it was recorded.

Cells read `pass, fail, skip · time of the run (UTC) · commit`. A skip is a capability skip (a test that does
not apply to that database); the counts are the progress records that database's run wrote to its summary file.
The `dotnet test` totals in the run logs are larger, because they count every test case, including each row of a
data-driven test, so they are not comparable to these counts.

Ready to release means every always-on row is green on the last commit that changed a library project
(`pengdows.crud`, `pengdows.crud.abstractions`, `pengdows.crud.fakeDb`), and every opt-in database that was run for
the release is green. Tests, the testbed, tools, docs and benchmarks may change without making a result stale.
Access runs only on Windows.

| Database | net8.0 | net10.0 |
|---|---|---|
| Sqlite | 159 pass, 0 fail, 0 skip · 2026-12-10 12:56Z · 6e28152d+ | 159 pass, 0 fail, 0 skip · 2026-12-10 13:24Z · 6e28152d+ |
| PostgreSql | 192 pass, 0 fail, 0 skip · 2026-12-10 12:56Z · 6e28152d+ | 192 pass, 0 fail, 0 skip · 2026-12-10 13:23Z · 6e28152d+ |
| SqlServer | 162 pass, 0 fail, 0 skip · 2026-12-10 12:50Z · 6e28152d+ | 162 pass, 0 fail, 0 skip · 2026-12-10 13:18Z · 6e28152d+ |
| MySql | 170 pass, 0 fail, 0 skip · 2026-12-10 12:55Z · 6e28152d+ | 170 pass, 0 fail, 0 skip · 2026-12-10 13:23Z · 6e28152d+ |
| MariaDb | 170 pass, 0 fail, 0 skip · 2026-12-10 12:55Z · 6e28152d+ | 170 pass, 0 fail, 0 skip · 2026-12-10 13:23Z · 6e28152d+ |
| Firebird | 158 pass, 0 fail, 0 skip · 2026-12-10 12:46Z · 6e28152d+ | 158 pass, 0 fail, 0 skip · 2026-12-10 13:14Z · 6e28152d+ |
| CockroachDb | 188 pass, 0 fail, 0 skip · 2026-12-10 12:52Z · 6e28152d+ | 188 pass, 0 fail, 0 skip · 2026-12-10 13:19Z · 6e28152d+ |
| DuckDB | 158 pass, 0 fail, 0 skip · 2026-12-10 12:55Z · 6e28152d+ | 158 pass, 0 fail, 0 skip · 2026-12-10 13:22Z · 6e28152d+ |
| Oracle | 160 pass, 0 fail, 0 skip · 2026-12-10 12:53Z · 6e28152d+ | 160 pass, 0 fail, 0 skip · 2026-12-10 13:21Z · 6e28152d+ |
| YugabyteDb | 192 pass, 0 fail, 0 skip · 2026-12-10 12:49Z · 6e28152d+ | 192 pass, 0 fail, 0 skip · 2026-12-10 13:16Z · 6e28152d+ |
| TiDb | 170 pass, 0 fail, 0 skip · 2026-12-10 12:57Z · 6e28152d+ | 170 pass, 0 fail, 0 skip · 2026-12-10 13:24Z · 6e28152d+ |
| FlatFile | 158 pass, 0 fail, 0 skip · 2026-12-10 12:57Z · 6e28152d+ | 158 pass, 0 fail, 0 skip · 2026-12-10 13:25Z · 6e28152d+ |
| Db2 | 158 pass, 0 fail, 0 skip · 2026-12-10 12:44Z · 6e28152d+ | 158 pass, 0 fail, 0 skip · 2026-12-10 13:12Z · 6e28152d+ |
| Informix | 159 pass, 0 fail, 0 skip · 2026-12-10 12:57Z · 6e28152d+ | 159 pass, 0 fail, 0 skip · 2026-12-10 13:25Z · 6e28152d+ |
| SybaseASE | 158 pass, 0 fail, 0 skip · 2026-12-10 12:52Z · 6e28152d+ | 158 pass, 0 fail, 0 skip · 2026-12-10 13:20Z · 6e28152d+ |
| Spanner | 158 pass, 0 fail, 0 skip · 2026-12-10 13:06Z · 6e28152d+ | 158 pass, 0 fail, 0 skip · 2026-12-10 13:35Z · 6e28152d+ |
| SingleStore | 170 pass, 0 fail, 0 skip · 2026-12-10 14:22Z · 6e28152d+ | 170 pass, 0 fail, 0 skip · 2026-12-10 14:23Z · 6e28152d+ |
| Snowflake | 158 pass, 0 fail, 0 skip · 2026-12-01 20:07Z · 6effe3d6+ | 158 pass, 0 fail, 0 skip · 2026-12-01 20:28Z · 6effe3d6+ |
| SapHana | 158 pass, 0 fail, 0 skip · 2026-12-10 12:41Z · 6e28152d+ | 158 pass, 0 fail, 0 skip · 2026-12-10 13:09Z · 6e28152d+ |
| InterBase | 158 pass, 0 fail, 0 skip · 2026-11-30 22:14Z · 2f8b2fec | 158 pass, 0 fail, 0 skip · 2026-11-30 22:17Z · 2f8b2fec |
| Access | 158 pass, 0 fail, 0 skip · 2026-11-30 23:35Z · 775381b2 | 158 pass, 0 fail, 0 skip · 2026-11-30 23:39Z · 775381b2 |
| AuroraPostgreSql | 193 pass, 0 fail, 0 skip · 2026-12-10 15:29Z · 6e28152d+ | 193 pass, 0 fail, 0 skip · 2026-12-10 15:44Z · 6e28152d+ |
| AuroraMySql | 171 pass, 0 fail, 0 skip · 2026-12-10 15:34Z · 6e28152d+ | 171 pass, 0 fail, 0 skip · 2026-12-10 15:48Z · 6e28152d+ |

Failing now: none.
