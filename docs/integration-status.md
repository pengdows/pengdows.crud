# Integration run status

When each database last passed `run-integration-tests.sh`, per framework, and against which commit.
Maintained by `tools/record-integration-run.py`, which folds the latest `TestResults/integration/summary-*.md`
files in right after a run; a database that was not run keeps its previous cell. A trailing `+` on a commit
means the working tree had uncommitted changes when it was recorded.

Cells read `pass, fail, skip · time of the run (UTC) · commit`. A skip is a capability skip (a test that does
not apply to that database); the counts are that database's own tests only.

Ready to release means every always-on row is green on the commit being released, and every opt-in database
that was run for the release is green. Access runs only on Windows.

| Database | net8.0 | net10.0 |
|---|---|---|
| Sqlite | 159 pass, 0 fail, 0 skip · 2026-11-29 00:09Z · 7bfeeb96+ | 159 pass, 0 fail, 0 skip · 2026-11-29 00:58Z · 7bfeeb96+ |
| PostgreSql | 192 pass, 0 fail, 0 skip · 2026-11-29 00:09Z · 7bfeeb96+ | 192 pass, 0 fail, 0 skip · 2026-11-29 00:58Z · 7bfeeb96+ |
| SqlServer | 162 pass, 0 fail, 0 skip · 2026-11-29 00:07Z · 7bfeeb96+ | 162 pass, 0 fail, 0 skip · 2026-11-29 00:56Z · 7bfeeb96+ |
| MySql | 170 pass, 0 fail, 0 skip · 2026-11-29 00:09Z · 7bfeeb96+ | 170 pass, 0 fail, 0 skip · 2026-11-29 00:57Z · 7bfeeb96+ |
| MariaDb | 170 pass, 0 fail, 0 skip · 2026-11-29 00:09Z · 7bfeeb96+ | 170 pass, 0 fail, 0 skip · 2026-11-29 00:58Z · 7bfeeb96+ |
| Firebird | 158 pass, 0 fail, 0 skip · 2026-11-29 00:03Z · 7bfeeb96+ | 158 pass, 0 fail, 0 skip · 2026-11-29 00:52Z · 7bfeeb96+ |
| CockroachDb | 188 pass, 0 fail, 0 skip · 2026-11-29 00:07Z · 7bfeeb96+ | 188 pass, 0 fail, 0 skip · 2026-11-29 00:56Z · 7bfeeb96+ |
| DuckDB | 158 pass, 0 fail, 0 skip · 2026-11-29 00:09Z · 7bfeeb96+ | 158 pass, 0 fail, 0 skip · 2026-11-29 00:58Z · 7bfeeb96+ |
| Oracle | 160 pass, 0 fail, 0 skip · 2026-11-29 00:08Z · 7bfeeb96+ | 160 pass, 0 fail, 0 skip · 2026-11-29 00:57Z · 7bfeeb96+ |
| YugabyteDb | 192 pass, 0 fail, 0 skip · 2026-11-29 00:06Z · 7bfeeb96+ | 192 pass, 0 fail, 0 skip · 2026-11-29 00:54Z · 7bfeeb96+ |
| TiDb | 170 pass, 0 fail, 0 skip · 2026-11-29 00:10Z · 7bfeeb96+ | 170 pass, 0 fail, 0 skip · 2026-11-29 00:59Z · 7bfeeb96+ |
| FlatFile | 158 pass, 0 fail, 0 skip · 2026-11-29 00:25Z · 7bfeeb96+ | 158 pass, 0 fail, 0 skip · 2026-11-29 01:14Z · 7bfeeb96+ |
| Db2 | 158 pass, 0 fail, 0 skip · 2026-11-29 00:01Z · 7bfeeb96+ | 158 pass, 0 fail, 0 skip · 2026-11-29 00:50Z · 7bfeeb96+ |
| Informix | 159 pass, 0 fail, 0 skip · 2026-11-29 00:10Z · 7bfeeb96+ | 159 pass, 0 fail, 0 skip · 2026-11-29 00:59Z · 7bfeeb96+ |
| SybaseASE | 158 pass, 0 fail, 0 skip · 2026-11-29 00:07Z · 7bfeeb96+ | 158 pass, 0 fail, 0 skip · 2026-11-29 00:56Z · 7bfeeb96+ |
| Spanner | 158 pass, 0 fail, 0 skip · 2026-11-29 00:05Z · 7bfeeb96+ | 158 pass, 0 fail, 0 skip · 2026-11-29 00:54Z · 7bfeeb96+ |
| SingleStore | 170 pass, 0 fail, 0 skip · 2026-11-29 00:08Z · 7bfeeb96+ | 170 pass, 0 fail, 0 skip · 2026-11-29 00:57Z · 7bfeeb96+ |
| Snowflake | 158 pass, 0 fail, 0 skip · 2026-11-28 23:55Z · 7bfeeb96+ | 158 pass, 0 fail, 0 skip · 2026-11-29 00:44Z · 7bfeeb96+ |
| SapHana | 158 pass, 0 fail, 0 skip · 2026-11-28 23:58Z · 7bfeeb96+ | 158 pass, 0 fail, 0 skip · 2026-11-29 00:47Z · 7bfeeb96+ |
| InterBase | 158 pass, 0 fail, 0 skip · 2026-11-29 00:13Z · 7bfeeb96+ | 158 pass, 0 fail, 0 skip · 2026-11-29 01:01Z · 7bfeeb96+ |
| Access | 158 pass, 0 fail, 0 skip · 2026-11-28 14:22Z · 58652368 | 158 pass, 0 fail, 0 skip · 2026-11-28 14:24Z · 58652368 |
| AuroraPostgreSql | 193 pass, 0 fail, 0 skip · 2026-11-29 00:24Z · 7bfeeb96+ | 193 pass, 0 fail, 0 skip · 2026-11-29 01:14Z · 7bfeeb96+ |
| AuroraMySql | 171 pass, 0 fail, 0 skip · 2026-11-29 00:26Z · 7bfeeb96+ | 171 pass, 0 fail, 0 skip · 2026-11-29 01:15Z · 7bfeeb96+ |

Failing now: none.
