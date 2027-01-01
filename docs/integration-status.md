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
| Sqlite | 160 pass, 0 fail, 0 skip · 2026-12-31 20:08Z · 916abc7c+ | 160 pass, 0 fail, 0 skip · 2026-12-31 20:15Z · 916abc7c+ |
| PostgreSql | 193 pass, 0 fail, 0 skip · 2027-01-01 00:05Z · 916abc7c+ | 193 pass, 0 fail, 0 skip · 2027-01-01 00:07Z · 916abc7c+ |
| SqlServer | 163 pass, 0 fail, 0 skip · 2026-12-31 20:11Z · 916abc7c+ | 163 pass, 0 fail, 0 skip · 2026-12-31 20:13Z · 916abc7c+ |
| MySql | 171 pass, 0 fail, 0 skip · 2027-01-01 00:04Z · 916abc7c+ | 171 pass, 0 fail, 0 skip · 2027-01-01 00:06Z · 916abc7c+ |
| MariaDb | 171 pass, 0 fail, 0 skip · 2027-01-01 00:04Z · 916abc7c+ | 171 pass, 0 fail, 0 skip · 2027-01-01 00:06Z · 916abc7c+ |
| Firebird | 159 pass, 0 fail, 0 skip · 2027-01-01 00:06Z · 916abc7c+ | 159 pass, 0 fail, 0 skip · 2027-01-01 00:08Z · 916abc7c+ |
| CockroachDb | 189 pass, 0 fail, 0 skip · 2026-12-31 23:58Z · 916abc7c+ | 189 pass, 0 fail, 0 skip · 2027-01-01 00:02Z · 916abc7c+ |
| DuckDB | 159 pass, 0 fail, 0 skip · 2026-12-31 23:58Z · 916abc7c+ | 159 pass, 0 fail, 0 skip · 2027-01-01 00:03Z · 916abc7c+ |
| Oracle | 162 pass, 0 fail, 0 skip · 2026-12-31 20:36Z · 916abc7c+ | 162 pass, 0 fail, 0 skip · 2026-12-31 21:05Z · 916abc7c+ |
| YugabyteDb | 193 pass, 0 fail, 0 skip · 2026-12-31 23:57Z · 916abc7c+ | 193 pass, 0 fail, 0 skip · 2027-01-01 00:01Z · 916abc7c+ |
| TiDb | 171 pass, 0 fail, 0 skip · 2026-12-31 23:57Z · 916abc7c+ | 171 pass, 0 fail, 0 skip · 2027-01-01 00:02Z · 916abc7c+ |
| FlatFile | 159 pass, 0 fail, 0 skip · 2026-12-31 23:58Z · 916abc7c+ | 159 pass, 0 fail, 0 skip · 2027-01-01 00:02Z · 916abc7c+ |
| Db2 | 159 pass, 0 fail, 0 skip · 2026-12-31 23:57Z · 916abc7c+ | 159 pass, 0 fail, 0 skip · 2027-01-01 00:02Z · 916abc7c+ |
| Informix | 160 pass, 0 fail, 0 skip · 2026-12-31 20:24Z · 916abc7c+ | 160 pass, 0 fail, 0 skip · 2026-12-31 20:27Z · 916abc7c+ |
| SybaseASE | 159 pass, 0 fail, 0 skip · 2026-12-31 20:24Z · 916abc7c+ | 159 pass, 0 fail, 0 skip · 2026-12-31 20:27Z · 916abc7c+ |
| Spanner | 159 pass, 0 fail, 0 skip · 2026-12-31 21:04Z · 916abc7c+ | 159 pass, 0 fail, 0 skip · 2026-12-31 21:32Z · 916abc7c+ |
| SingleStore | 171 pass, 0 fail, 0 skip · 2027-01-01 00:10Z · 916abc7c+ | 171 pass, 0 fail, 0 skip · 2027-01-01 00:10Z · 916abc7c+ |
| Snowflake | 158 pass, 0 fail, 0 skip · 2026-12-01 20:07Z · 6effe3d6+ | 158 pass, 0 fail, 0 skip · 2026-12-01 20:28Z · 6effe3d6+ |
| SapHana | 159 pass, 0 fail, 0 skip · 2026-12-31 23:57Z · 916abc7c+ | 159 pass, 0 fail, 0 skip · 2027-01-01 00:02Z · 916abc7c+ |
| InterBase | 159 pass, 0 fail, 0 skip · 2026-12-31 23:23Z · 916abc7c+ | 159 pass, 0 fail, 0 skip · 2026-12-31 23:26Z · 916abc7c+ |
| Access | 158 pass, 0 fail, 0 skip · 2026-12-11 17:19Z · 22a58461 | 158 pass, 0 fail, 0 skip · 2026-12-11 17:21Z · 22a58461 |
| AuroraPostgreSql | 193 pass, 0 fail, 0 skip · 2026-12-10 15:29Z · 6e28152d+ | 193 pass, 0 fail, 0 skip · 2026-12-10 15:44Z · 6e28152d+ |
| AuroraMySql | 171 pass, 0 fail, 0 skip · 2026-12-10 15:34Z · 6e28152d+ | 171 pass, 0 fail, 0 skip · 2026-12-10 15:48Z · 6e28152d+ |

Failing now: none.
