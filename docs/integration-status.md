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
| Sqlite | 159 pass, 0 fail, 0 skip · 2026-11-30 22:57Z · 7700ba9f+ | 159 pass, 0 fail, 0 skip · 2026-11-30 22:59Z · 7700ba9f+ |
| PostgreSql | 192 pass, 0 fail, 0 skip · 2026-11-30 18:18Z · 6b2397af | 192 pass, 0 fail, 0 skip · 2026-11-30 18:47Z · 6b2397af |
| SqlServer | 162 pass, 0 fail, 0 skip · 2026-11-30 18:12Z · 6b2397af | 162 pass, 0 fail, 0 skip · 2026-11-30 18:41Z · 6b2397af |
| MySql | 170 pass, 0 fail, 0 skip · 2026-11-30 18:17Z · 6b2397af | 170 pass, 0 fail, 0 skip · 2026-11-30 18:46Z · 6b2397af |
| MariaDb | 170 pass, 0 fail, 0 skip · 2026-11-30 18:18Z · 6b2397af | 170 pass, 0 fail, 0 skip · 2026-11-30 18:46Z · 6b2397af |
| Firebird | 158 pass, 0 fail, 0 skip · 2026-11-30 18:08Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 18:37Z · 6b2397af |
| CockroachDb | 188 pass, 0 fail, 0 skip · 2026-11-30 18:13Z · 6b2397af | 188 pass, 0 fail, 0 skip · 2026-11-30 18:42Z · 6b2397af |
| DuckDB | 158 pass, 0 fail, 0 skip · 2026-11-30 22:59Z · 7700ba9f+ | 158 pass, 0 fail, 0 skip · 2026-11-30 23:01Z · 7700ba9f+ |
| Oracle | 160 pass, 0 fail, 0 skip · 2026-11-30 18:15Z · 6b2397af | 160 pass, 0 fail, 0 skip · 2026-11-30 18:43Z · 6b2397af |
| YugabyteDb | 192 pass, 0 fail, 0 skip · 2026-11-30 18:11Z · 6b2397af | 192 pass, 0 fail, 0 skip · 2026-11-30 18:39Z · 6b2397af |
| TiDb | 170 pass, 0 fail, 0 skip · 2026-11-30 18:19Z · 6b2397af | 170 pass, 0 fail, 0 skip · 2026-11-30 18:47Z · 6b2397af |
| FlatFile | 158 pass, 0 fail, 0 skip · 2026-11-30 22:58Z · 7700ba9f+ | 158 pass, 0 fail, 0 skip · 2026-11-30 23:00Z · 7700ba9f+ |
| Db2 | 158 pass, 0 fail, 0 skip · 2026-11-30 18:06Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 18:35Z · 6b2397af |
| Informix | 159 pass, 0 fail, 0 skip · 2026-11-30 18:19Z · 6b2397af | 159 pass, 0 fail, 0 skip · 2026-11-30 18:48Z · 6b2397af |
| SybaseASE | 158 pass, 0 fail, 0 skip · 2026-11-30 18:14Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 18:42Z · 6b2397af |
| Spanner | 158 pass, 0 fail, 0 skip · 2026-11-30 18:29Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 19:28Z · 6b2397af+ |
| SingleStore | 170 pass, 0 fail, 0 skip · 2026-11-30 18:15Z · 6b2397af | 170 pass, 0 fail, 0 skip · 2026-11-30 18:44Z · 6b2397af |
| Snowflake | 158 pass, 0 fail, 0 skip · 2026-11-30 21:12Z · 6b2397af+ | 158 pass, 0 fail, 0 skip · 2026-11-30 21:31Z · 6b2397af+ |
| SapHana | 158 pass, 0 fail, 0 skip · 2026-11-30 18:03Z · 6b2397af | 158 pass, 0 fail, 0 skip · 2026-11-30 18:32Z · 6b2397af |
| InterBase | 158 pass, 0 fail, 0 skip · 2026-11-30 22:14Z · 2f8b2fec | 158 pass, 0 fail, 0 skip · 2026-11-30 22:17Z · 2f8b2fec |
| Access | 158 pass, 0 fail, 0 skip · 2026-11-30 23:06Z · 7700ba9f+ | 158 pass, 0 fail, 0 skip · 2026-11-30 23:08Z · 7700ba9f+ |
| AuroraPostgreSql | 193 pass, 0 fail, 0 skip · 2026-11-30 19:49Z · 6b2397af+ | 193 pass, 0 fail, 0 skip · 2026-11-30 20:04Z · 6b2397af+ |
| AuroraMySql | 171 pass, 0 fail, 0 skip · 2026-11-30 19:54Z · 6b2397af+ | 171 pass, 0 fail, 0 skip · 2026-11-30 20:08Z · 6b2397af+ |

Failing now: none.
