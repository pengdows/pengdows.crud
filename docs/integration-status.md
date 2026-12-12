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
| Sqlite | 159 pass, 0 fail, 0 skip · 2026-12-12 13:34Z · 821672e7+ | 159 pass, 0 fail, 0 skip · 2026-12-12 13:56Z · 821672e7+ |
| PostgreSql | 192 pass, 0 fail, 0 skip · 2026-12-12 13:34Z · 821672e7+ | 192 pass, 0 fail, 0 skip · 2026-12-12 13:56Z · 821672e7+ |
| SqlServer | 162 pass, 0 fail, 0 skip · 2026-12-12 13:24Z · 821672e7+ | 162 pass, 0 fail, 0 skip · 2026-12-12 13:50Z · 821672e7+ |
| MySql | 170 pass, 0 fail, 0 skip · 2026-12-12 13:32Z · 821672e7+ | 170 pass, 0 fail, 0 skip · 2026-12-12 13:55Z · 821672e7+ |
| MariaDb | 170 pass, 0 fail, 0 skip · 2026-12-12 13:33Z · 821672e7+ | 170 pass, 0 fail, 0 skip · 2026-12-12 13:55Z · 821672e7+ |
| Firebird | 158 pass, 0 fail, 0 skip · 2026-12-12 13:15Z · 821672e7+ | 158 pass, 0 fail, 0 skip · 2026-12-12 13:45Z · 821672e7+ |
| CockroachDb | 188 pass, 0 fail, 0 skip · 2026-12-12 13:25Z · 821672e7+ | 188 pass, 0 fail, 0 skip · 2026-12-12 13:51Z · 821672e7+ |
| DuckDB | 158 pass, 0 fail, 0 skip · 2026-12-12 13:31Z · 821672e7+ | 158 pass, 0 fail, 0 skip · 2026-12-12 13:54Z · 821672e7+ |
| Oracle | 161 pass, 0 fail, 0 skip · 2026-12-12 13:29Z · 821672e7+ | 161 pass, 0 fail, 0 skip · 2026-12-12 13:52Z · 821672e7+ |
| YugabyteDb | 192 pass, 0 fail, 0 skip · 2026-12-12 13:17Z · 821672e7+ | 192 pass, 0 fail, 0 skip · 2026-12-12 13:48Z · 821672e7+ |
| TiDb | 170 pass, 0 fail, 0 skip · 2026-12-12 13:34Z · 821672e7+ | 170 pass, 0 fail, 0 skip · 2026-12-12 13:56Z · 821672e7+ |
| FlatFile | 158 pass, 0 fail, 0 skip · 2026-12-12 13:35Z · 821672e7+ | 158 pass, 0 fail, 0 skip · 2026-12-12 14:00Z · 821672e7+ |
| Db2 | 158 pass, 0 fail, 0 skip · 2026-12-12 13:12Z · 821672e7+ | 158 pass, 0 fail, 0 skip · 2026-12-12 13:43Z · 821672e7+ |
| Informix | 159 pass, 0 fail, 0 skip · 2026-12-12 13:35Z · 821672e7+ | 159 pass, 0 fail, 0 skip · 2026-12-12 13:57Z · 821672e7+ |
| SybaseASE | 158 pass, 0 fail, 0 skip · 2026-12-12 13:27Z · 821672e7+ | 158 pass, 0 fail, 0 skip · 2026-12-12 13:51Z · 821672e7+ |
| Spanner | 158 pass, 0 fail, 0 skip · 2026-12-12 13:33Z · 821672e7+ | 158 pass, 0 fail, 0 skip · 2026-12-12 14:06Z · 821672e7+ |
| SingleStore | 170 pass, 0 fail, 0 skip · 2026-12-12 13:30Z · 821672e7+ | 170 pass, 0 fail, 0 skip · 2026-12-12 13:53Z · 821672e7+ |
| Snowflake | 158 pass, 0 fail, 0 skip · 2026-12-01 20:07Z · 6effe3d6+ | 158 pass, 0 fail, 0 skip · 2026-12-01 20:28Z · 6effe3d6+ |
| SapHana | 158 pass, 0 fail, 0 skip · 2026-12-12 13:09Z · 821672e7+ | 158 pass, 0 fail, 0 skip · 2026-12-12 13:41Z · 821672e7+ |
| InterBase | 158 pass, 0 fail, 0 skip · 2026-12-12 13:38Z · 821672e7+ | 158 pass, 0 fail, 0 skip · 2026-12-12 14:00Z · 821672e7+ |
| Access | 158 pass, 0 fail, 0 skip · 2026-12-11 17:19Z · 22a58461 | 158 pass, 0 fail, 0 skip · 2026-12-11 17:21Z · 22a58461 |
| AuroraPostgreSql | 193 pass, 0 fail, 0 skip · 2026-12-10 15:29Z · 6e28152d+ | 193 pass, 0 fail, 0 skip · 2026-12-10 15:44Z · 6e28152d+ |
| AuroraMySql | 171 pass, 0 fail, 0 skip · 2026-12-10 15:34Z · 6e28152d+ | 171 pass, 0 fail, 0 skip · 2026-12-10 15:48Z · 6e28152d+ |

Failing now: none.
