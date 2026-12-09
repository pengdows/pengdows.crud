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
| Sqlite | 161 pass, 0 fail, 0 skip · 2026-12-08 01:31Z · 5140a3f1+ | 161 pass, 0 fail, 0 skip · 2026-12-08 01:31Z · 5140a3f1+ |
| PostgreSql | 194 pass, 0 fail, 0 skip · 2026-12-07 23:05Z · 5140a3f1+ | 194 pass, 0 fail, 0 skip · 2026-12-07 23:12Z · 5140a3f1+ |
| SqlServer | 164 pass, 0 fail, 0 skip · 2026-12-07 23:04Z · 5140a3f1+ | 164 pass, 0 fail, 0 skip · 2026-12-07 23:10Z · 5140a3f1+ |
| MySql | 172 pass, 0 fail, 0 skip · 2026-12-07 23:04Z · 5140a3f1+ | 172 pass, 0 fail, 0 skip · 2026-12-07 23:11Z · 5140a3f1+ |
| MariaDb | 172 pass, 0 fail, 0 skip · 2026-12-07 23:04Z · 5140a3f1+ | 172 pass, 0 fail, 0 skip · 2026-12-07 23:11Z · 5140a3f1+ |
| Firebird | 160 pass, 0 fail, 0 skip · 2026-12-07 23:02Z · 5140a3f1+ | 160 pass, 0 fail, 0 skip · 2026-12-07 23:08Z · 5140a3f1+ |
| CockroachDb | 190 pass, 0 fail, 0 skip · 2026-12-07 23:03Z · 5140a3f1+ | 190 pass, 0 fail, 0 skip · 2026-12-07 23:10Z · 5140a3f1+ |
| DuckDB | 160 pass, 0 fail, 0 skip · 2026-12-07 23:05Z · 5140a3f1+ | 160 pass, 0 fail, 0 skip · 2026-12-07 23:12Z · 5140a3f1+ |
| Oracle | 160 pass, 0 fail, 0 skip · 2026-12-01 19:41Z · 6effe3d6+ | 160 pass, 0 fail, 0 skip · 2026-11-30 18:43Z · 6b2397af |
| YugabyteDb | 194 pass, 0 fail, 0 skip · 2026-12-07 23:02Z · 5140a3f1+ | 194 pass, 0 fail, 0 skip · 2026-12-07 23:08Z · 5140a3f1+ |
| TiDb | 172 pass, 0 fail, 0 skip · 2026-12-07 23:05Z · 5140a3f1+ | 172 pass, 0 fail, 0 skip · 2026-12-07 23:12Z · 5140a3f1+ |
| FlatFile | 160 pass, 0 fail, 0 skip · 2026-12-07 23:06Z · 5140a3f1+ | 160 pass, 0 fail, 0 skip · 2026-12-07 23:12Z · 5140a3f1+ |
| Db2 | 158 pass, 0 fail, 0 skip · 2026-11-30 18:06Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 18:35Z · 6b2397af |
| Informix | 161 pass, 0 fail, 0 skip · 2026-12-07 23:06Z · 5140a3f1+ | 161 pass, 0 fail, 0 skip · 2026-12-07 23:12Z · 5140a3f1+ |
| SybaseASE | 158 pass, 0 fail, 0 skip · 2026-11-30 18:14Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 18:42Z · 6b2397af |
| Spanner | 158 pass, 0 fail, 0 skip · 2026-11-30 18:29Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 19:28Z · 6b2397af+ |
| SingleStore | 172 pass, 0 fail, 0 skip · 2026-12-07 23:04Z · 5140a3f1+ | 172 pass, 0 fail, 0 skip · 2026-12-07 23:10Z · 5140a3f1+ |
| Snowflake | 158 pass, 0 fail, 0 skip · 2026-12-01 20:07Z · 6effe3d6+ | 158 pass, 0 fail, 0 skip · 2026-12-01 20:28Z · 6effe3d6+ |
| SapHana | 158 pass, 0 fail, 0 skip · 2026-11-30 18:03Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 18:32Z · 6b2397af |
| InterBase | 158 pass, 0 fail, 0 skip · 2026-11-30 22:14Z · 2f8b2fec | 158 pass, 0 fail, 0 skip · 2026-11-30 22:17Z · 2f8b2fec |
| Access | 158 pass, 0 fail, 0 skip · 2026-11-30 23:35Z · 775381b2 | 158 pass, 0 fail, 0 skip · 2026-11-30 23:39Z · 775381b2 |
| AuroraPostgreSql | 193 pass, 0 fail, 0 skip · 2026-11-30 19:49Z · 6b2397af+ | 193 pass, 0 fail, 0 skip · 2026-11-30 20:04Z · 6b2397af+ |
| AuroraMySql | 171 pass, 0 fail, 0 skip · 2026-11-30 19:54Z · 6b2397af+ | 171 pass, 0 fail, 0 skip · 2026-11-30 20:08Z · 6b2397af+ |

Failing now: none.
