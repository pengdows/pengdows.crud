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
| Sqlite | 159 pass, 0 fail, 0 skip · 2026-12-01 19:12Z · 6effe3d6+ | 159 pass, 0 fail, 0 skip · 2026-11-30 23:37Z · 775381b2 |
| PostgreSql | 192 pass, 0 fail, 0 skip · 2026-11-30 18:18Z · 6b2397af | 192 pass, 0 fail, 0 skip · 2026-11-30 18:47Z · 6b2397af |
| SqlServer | 162 pass, 0 fail, 0 skip · 2026-11-30 18:12Z · 6b2397af | 162 pass, 0 fail, 0 skip · 2026-11-30 18:41Z · 6b2397af |
| MySql | 170 pass, 0 fail, 0 skip · 2026-11-30 18:17Z · 6b2397af | 170 pass, 0 fail, 0 skip · 2026-11-30 18:46Z · 6b2397af |
| MariaDb | 170 pass, 0 fail, 0 skip · 2026-11-30 18:18Z · 6b2397af | 170 pass, 0 fail, 0 skip · 2026-11-30 18:46Z · 6b2397af |
| Firebird | 158 pass, 0 fail, 0 skip · 2026-11-30 18:08Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 18:37Z · 6b2397af |
| CockroachDb | 188 pass, 0 fail, 0 skip · 2026-11-30 18:13Z · 6b2397af | 188 pass, 0 fail, 0 skip · 2026-11-30 18:42Z · 6b2397af |
| DuckDB | 158 pass, 0 fail, 0 skip · 2026-11-30 23:35Z · 775381b2 | 158 pass, 0 fail, 0 skip · 2026-11-30 23:39Z · 775381b2 |
| Oracle | 160 pass, 0 fail, 0 skip · 2026-12-01 19:41Z · 6effe3d6+ | 160 pass, 0 fail, 0 skip · 2026-11-30 18:43Z · 6b2397af |
| YugabyteDb | 192 pass, 0 fail, 0 skip · 2026-11-30 18:11Z · 6b2397af | 192 pass, 0 fail, 0 skip · 2026-11-30 18:39Z · 6b2397af |
| TiDb | 170 pass, 0 fail, 0 skip · 2026-11-30 18:19Z · 6b2397af | 170 pass, 0 fail, 0 skip · 2026-11-30 18:47Z · 6b2397af |
| FlatFile | 158 pass, 0 fail, 0 skip · 2026-11-30 23:36Z · 775381b2 | 158 pass, 0 fail, 0 skip · 2026-11-30 23:39Z · 775381b2 |
| Db2 | 158 pass, 0 fail, 0 skip · 2026-11-30 18:06Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 18:35Z · 6b2397af |
| Informix | 159 pass, 0 fail, 0 skip · 2026-11-30 18:19Z · 6b2397af | 159 pass, 0 fail, 0 skip · 2026-11-30 18:48Z · 6b2397af |
| SybaseASE | 158 pass, 0 fail, 0 skip · 2026-11-30 18:14Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 18:42Z · 6b2397af |
| Spanner | 158 pass, 0 fail, 0 skip · 2026-11-30 18:29Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 19:28Z · 6b2397af+ |
| SingleStore | 170 pass, 0 fail, 0 skip · 2026-11-30 18:15Z · 6b2397af | 170 pass, 0 fail, 0 skip · 2026-11-30 18:44Z · 6b2397af |
| Snowflake | 158 pass, 0 fail, 0 skip · 2026-12-01 20:07Z · 6effe3d6+ | 158 pass, 0 fail, 0 skip · 2026-12-01 20:28Z · 6effe3d6+ |
| SapHana | 158 pass, 0 fail, 0 skip · 2026-11-30 18:03Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 18:32Z · 6b2397af |
| InterBase | 158 pass, 0 fail, 0 skip · 2026-11-30 22:14Z · 2f8b2fec | 158 pass, 0 fail, 0 skip · 2026-11-30 22:17Z · 2f8b2fec |
| Access | 158 pass, 0 fail, 0 skip · 2026-11-30 23:35Z · 775381b2 | 158 pass, 0 fail, 0 skip · 2026-11-30 23:39Z · 775381b2 |
| AuroraPostgreSql | 193 pass, 0 fail, 0 skip · 2026-11-30 19:49Z · 6b2397af+ | 193 pass, 0 fail, 0 skip · 2026-11-30 20:04Z · 6b2397af+ |
| AuroraMySql | 171 pass, 0 fail, 0 skip · 2026-11-30 19:54Z · 6b2397af+ | 171 pass, 0 fail, 0 skip · 2026-11-30 20:08Z · 6b2397af+ |

Failing now: none.
