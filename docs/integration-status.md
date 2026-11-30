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
| Sqlite | 159 pass, 0 fail, 0 skip · 2026-11-30 17:23Z · ea3f3102+ | 159 pass, 0 fail, 0 skip · 2026-11-30 17:01Z · fece552a+ |
| PostgreSql | 192 pass, 0 fail, 0 skip · 2026-11-30 16:40Z · fece552a+ | 192 pass, 0 fail, 0 skip · 2026-11-30 17:01Z · fece552a+ |
| SqlServer | 162 pass, 0 fail, 0 skip · 2026-11-30 16:31Z · fece552a+ | 162 pass, 0 fail, 0 skip · 2026-11-30 16:55Z · fece552a+ |
| MySql | 170 pass, 0 fail, 0 skip · 2026-11-30 16:39Z · fece552a+ | 170 pass, 0 fail, 0 skip · 2026-11-30 17:00Z · fece552a+ |
| MariaDb | 170 pass, 0 fail, 0 skip · 2026-11-30 16:39Z · fece552a+ | 170 pass, 0 fail, 0 skip · 2026-11-30 17:00Z · fece552a+ |
| Firebird | 158 pass, 0 fail, 0 skip · 2026-11-30 16:23Z · fece552a+ | 158 pass, 0 fail, 0 skip · 2026-11-30 16:51Z · fece552a+ |
| CockroachDb | 188 pass, 0 fail, 0 skip · 2026-11-30 16:32Z · fece552a+ | 188 pass, 0 fail, 0 skip · 2026-11-30 16:56Z · fece552a+ |
| DuckDB | 158 pass, 0 fail, 0 skip · 2026-11-30 16:38Z · fece552a+ | 158 pass, 0 fail, 0 skip · 2026-11-30 16:59Z · fece552a+ |
| Oracle | 160 pass, 0 fail, 0 skip · 2026-11-30 17:16Z · ea3f3102+ | 160 pass, 0 fail, 0 skip · 2026-11-30 15:51Z · fece552a+ |
| YugabyteDb | 192 pass, 0 fail, 0 skip · 2026-11-30 16:26Z · fece552a+ | 192 pass, 0 fail, 0 skip · 2026-11-30 16:54Z · fece552a+ |
| TiDb | 170 pass, 0 fail, 0 skip · 2026-11-30 16:41Z · fece552a+ | 170 pass, 0 fail, 0 skip · 2026-11-30 17:01Z · fece552a+ |
| FlatFile | 158 pass, 0 fail, 0 skip · 2026-11-30 16:42Z · fece552a+ | 158 pass, 0 fail, 0 skip · 2026-11-30 17:02Z · fece552a+ |
| Db2 | 158 pass, 0 fail, 0 skip · 2026-11-30 16:21Z · fece552a+ | 158 pass, 0 fail, 0 skip · 2026-11-30 16:49Z · fece552a+ |
| Informix | 159 pass, 0 fail, 0 skip · 2026-11-30 16:42Z · fece552a+ | 159 pass, 0 fail, 0 skip · 2026-11-30 17:02Z · fece552a+ |
| SybaseASE | 158 pass, 0 fail, 0 skip · 2026-11-30 16:34Z · fece552a+ | 158 pass, 0 fail, 0 skip · 2026-11-30 16:57Z · fece552a+ |
| Spanner | 158 pass, 0 fail, 0 skip · 2026-11-30 16:46Z · fece552a+ | 158 pass, 0 fail, 0 skip · 2026-11-30 17:15Z · ea3f3102 |
| SingleStore | 170 pass, 0 fail, 0 skip · 2026-11-30 16:36Z · fece552a+ | 170 pass, 0 fail, 0 skip · 2026-11-30 16:58Z · fece552a+ |
| Snowflake | 158 pass, 0 fail, 0 skip · 2026-11-28 23:55Z · 7bfeeb96+ | 158 pass, 0 fail, 0 skip · 2026-11-29 00:44Z · 7bfeeb96+ |
| SapHana | 158 pass, 0 fail, 0 skip · 2026-11-30 15:32Z · fece552a+ | 158 pass, 0 fail, 0 skip · 2026-11-30 15:36Z · fece552a+ |
| InterBase | 158 pass, 0 fail, 0 skip · 2026-11-30 17:00Z · fece552a+ | 158 pass, 0 fail, 0 skip · 2026-11-30 17:03Z · fece552a+ |
| Access | 158 pass, 0 fail, 0 skip · 2026-11-29 14:48Z · cc15354c | 158 pass, 0 fail, 0 skip · 2026-11-29 14:50Z · cc15354c |
| AuroraPostgreSql | 193 pass, 0 fail, 0 skip · 2026-11-29 00:24Z · 7bfeeb96+ | 193 pass, 0 fail, 0 skip · 2026-11-29 01:14Z · 7bfeeb96+ |
| AuroraMySql | 171 pass, 0 fail, 0 skip · 2026-11-29 00:26Z · 7bfeeb96+ | 171 pass, 0 fail, 0 skip · 2026-11-29 01:15Z · 7bfeeb96+ |

Failing now: none.
