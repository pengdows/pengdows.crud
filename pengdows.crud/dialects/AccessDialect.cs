// =============================================================================
// FILE: AccessDialect.cs
// PURPOSE: Microsoft Access (Jet/ACE) dialect implementation.
//
// Ported from pengdows.crud 3.0 and adapted to this 2.0.6 patch line, matching how
// Informix/SapHana/InterBase/Spanner were each already added here. Two pieces of 3.0's
// AccessDialect don't carry over because the corresponding ISqlDialect/SqlDialect hooks don't
// exist on this branch yet (2.0.6 predates 3.0's per-dialect isolation/natural-key-select hook
// refactor — see CLAUDE.md's "Adding a New Database" checklist items 7/10):
//   - GetSupportedIsolationLevels/GetIsolationProfileMapping: the same data (ReadUncommitted +
//     ReadCommitted only; SafeNonBlockingReads/StrictConsistency -> ReadCommitted, FastWithRisks
//     -> ReadUncommitted) is in this dialect's overrides, as on 3.0 (DEC-010).
//   - GetNaturalKeySelectClause/GetNaturalKeyFirstRowOnlyClause: the same "SELECT TOP 1, no
//     suffix" behavior is an inline SupportedDatabase.Access case in
//     SqlDialect.GetNaturalKeyLookupQuery instead (alongside the existing SqlServer/Sybase/
//     InterBase cases there).
// Everything else below is unchanged from 3.0 — CoerceConnectionMode, DescribeStandardModeRisk,
// TryClassifyProviderException's Access case (added to SqlDialect.cs's existing centralized
// switch, matching the Informix/SapHana/Spanner precedent already there), IsUniqueViolation/
// IsForeignKeyViolation/IsNotNullViolation/IsCheckConstraintViolation, and every other member all
// port directly since the hooks they depend on (IsClientServerDatabase,
// IsEmbeddedSingleWriterEngine, DetectInMemoryKind, CoerceConnectionMode,
// ReadOnlyPoolDiscriminatorSettingName/Value, CoerceEmbeddedSingleWriterMode's allowStandard
// parameter, DescribeStandardModeRisk) already exist as virtual members on this branch's
// SqlDialect base class.
//
// AI SUMMARY:
// - No native ADO.NET Jet/ACE client exists — this dialect targets
//   System.Data.OleDb.OleDbFactory/OleDbConnection with
//   Provider=Microsoft.ACE.OLEDB.16.0 in the connection string.
// - LIVE-VERIFIED this session against a real .accdb file, using BOTH the older
//   Microsoft.ACE.OLEDB.12.0 (~2010) and current Microsoft.ACE.OLEDB.16.0 providers — both
//   behave identically for everything below (DataSourceProductName/Version,
//   ParameterMarkerFormat, identifier quoting, @@IDENTITY, and even the exact constraint-
//   violation message text), so this dialect needs no provider-version-specific branching.
// - Detection: GetSchema("DataSourceInformation").DataSourceProductName returns "MS Jet" — see
//   DatabaseDetectionService.SchemaProductTokens. factory.GetType().FullName is
//   "System.Data.OleDb.OleDbFactory" for ANY OLE DB provider (SQLOLEDB, OraOLEDB, etc.), so no
//   FactoryTypeTokens entry was added — that would misdetect every other OLE DB connection as
//   Access.
// - Parameters: positional "?" only (ParameterMarkerFormat confirmed live); no named-parameter
//   support at all.
// - Identifier quoting: CONFIRMED live that both [brackets] and `backticks` are accepted by the
//   real ACE SQL parser, but ANSI double-quotes are rejected outright ("Syntax error in query.
//   Incomplete query clause."). Brackets chosen as the idiomatic, documented Access convention.
// - No MERGE/ON CONFLICT/ON DUPLICATE KEY of any kind — CONFIRMED live that TableGateway.
//   UpsertAsync correctly throws NotSupportedException as a result (BuildUpsert requires one of
//   SupportsMerge/SupportsInsertOnConflict/SupportsOnDuplicateKey; Access inherits all three as
//   false). Access has no server-side upsert mechanism at all, not just an unimplemented one —
//   this is expected, correct behavior, not a gap to fill in later.
// - No ADO.NET-invocable stored procedures — ProcWrappingStyle.None is a considered decision,
//   not an unexamined default.
// - Embedded, file-based engine — architecturally in SQLite's category, not a client-server
//   database. IsClientServerDatabase => false, coerced to DbMode.SingleWriter via the shared
//   CoerceEmbeddedSingleWriterMode helper (same call SqliteDialect/DuckDbDialect make). Access
//   has no in-memory mode at all (unlike SQLite's ":memory:"), so DetectInMemoryKind is always
//   InMemoryKind.None.
// - Concurrent-write locking: CONFIRMED live, both the hazard and the fix. Raw OleDb (bypassing
//   pengdows.crud entirely): while one connection holds an open, uncommitted write transaction,
//   a second connection's INSERT of a completely different row into the same table blocks, then
//   fails outright with "OleDbException: Could not update; currently locked." — a genuine, real
//   lock conflict surfaced to the caller, not a transient retry. Through pengdows.crud itself:
//   CoerceConnectionMode coerces DbMode.Best to SingleWriter, and with that governor active, 20
//   concurrent write tasks issued through one shared DatabaseContext all succeed with zero
//   lock-conflict exceptions and all 20 rows land correctly. This empirically justifies
//   SingleWriter as the safe default — it isn't just architecturally reasoned (Jet/ACE's
//   page-level/.laccdb-file locking model resembling SQLite's), the failure it prevents is real
//   and reproducible, and the governor genuinely prevents it for Access specifically.
//   An explicit DbMode.Standard request is honored rather than coerced (allowStandard: true on
//   CoerceEmbeddedSingleWriterMode) — Access is documented by Microsoft as supporting multiple
//   concurrent connections, and a caller who has read that documentation can choose to bypass the
//   governor deliberately; DescribeStandardModeRisk surfaces the CONFIRMED-live failure above as
//   a warning (not a block) when they do.
//   RE-VERIFIED LIVE end-to-end on a real Windows machine (see
//   docs/connection/access-concurrency-verification.md for the full run): the earlier finding
//   above was correct in substance but the connection-string bug described below (SupportsExternalPooling)
//   meant DbMode.Standard couldn't even open a connection until that was fixed. Once fixed:
//   (1) 20 concurrent single-statement auto-committing INSERTs into disjoint rows of the same
//   table via DbMode.Standard all succeeded, 20/20, three runs in a row — a bare INSERT holds its
//   implicit lock too briefly to collide even under real concurrency, so this alone is NOT
//   sufficient evidence the hazard doesn't exist.
//   (2) Rerun with the SAME contention shape the original raw-OleDb finding used — an explicitly
//   held transaction (INSERT, then an artificial 200ms delay, then Commit) via
//   Context.BeginTransaction() through the actual public API — reproduced the hazard clearly:
//   18/20, 18/20, and 14/20 failures across three runs, all
//   CommandTimeoutException("... Could not update; currently locked."), while the identical
//   workload under DbMode.SingleWriter stayed at 0/20 failures across three runs. Raw OleDb
//   (bypassing pengdows.crud) with the same disjoint-rows-same-table shape separately reproduced
//   3-8/20 failures across three runs. Raw OleDb with disjoint rows across TWO DIFFERENT tables in
//   the same file also failed (3-6/20 across three runs, including failures in a table no writer
//   assigned to it ever touched) — confirming the conflict is NOT table-scoped, matching (not
//   narrower than) this dialect's original "same table" framing; unlike DuckDB, no narrower
//   same-row framing applies here.
//   BOTTOM LINE (2026-09-18 re-verification): SingleWriter is the only DbMode confirmed both
//   correct AND fully concurrent for Access. Standard is a real, working opt-in (after the
//   connection-string fixes below) but is confirmed UNSAFE under any workload holding a
//   transaction open across more than one round trip. SingleConnection would also be
//   correctness-safe but serializes ALL access (including reads), so it is not a practical
//   alternative — just a strictly worse option for this engine's use case.
// - Connection-string bugs found and fixed this session (2026-09-18), all confirmed live on a
//   real Windows machine against a real .accdb — none of these were caught by the fakeDb-backed
//   unit-test suite, since fakeDb never constructs a real OleDbConnection:
//   (1) SupportsExternalPooling/PoolingSettingName: the SqlDialect base defaults (true/"Pooling")
//   caused ConnectionPoolingConfiguration.ApplyPoolingDefaults to inject an ADO.NET-style
//   "Pooling=True" into the connection string under DbMode.Standard/PreventDatabaseUnload
//   (SingleWriter's own StripPoolingSetting call was masking this). Jet/ACE has no such keyword
//   and throws "OleDbException: Could not find installable ISAM" for ANY unrecognized connection
//   property — confirmed both "Pooling=True" and "Pooling=False" fail identically, and separately
//   that "Application Name" fails the exact same way (so ApplicationNameSettingName correctly
//   stays at the base null). This was not a documented risk, it was a hard failure on EVERY
//   DbMode.Standard connection, including a single non-concurrent CREATE TABLE with zero
//   contention (5/5, then 7/7 reproductions across two isolated re-runs). Fixed by overriding both
//   to false/null, architecturally matching DuckDbDialect's "in-process, no external pooling
//   switch" rationale. CORRECTION (re-examined after a fair challenge to the original claim
//   here): the original justification — "System.Data.OleDb pools connections transparently by
//   default anyway, so nothing is lost" — was NOT actually supported by the evidence and has
//   been retracted. Fast repeat opens (50 sequential opens averaging 1.56ms after warmup) do NOT
//   by themselves prove pooling: a dedicated discriminating test (30 opens reusing one connection
//   string vs. 30 opens each against a freshly-created, never-before-seen connection string) came
//   back statistically indistinguishable (1.44ms vs. 1.64ms avg — a 1.14x ratio, not the multi-x
//   difference real string-keyed pooling would produce), and explicitly disabling native OLE DB
//   pooling/session services (OLE DB Services=-4) made opens marginally FASTER (0.93x), not
//   slower. The honest conclusion: pooling isn't providing any measurable benefit here, not
//   because it's transparently already happening, but because a local file attach with no
//   network handshake or auth negotiation has nothing expensive for pooling to amortize in the
//   first place — architecturally closer to why DuckDB/FlatFile treat external pooling as not a
//   meaningful concept at all, not because ACE secretly pools under the hood. The fix
//   (SupportsExternalPooling => false) is unchanged and still correct; only this reasoning was
//   wrong. The real, native OLE DB lever for connection-time services is "OLE DB Services=-N"
//   (confirmed recognized), a different mechanism entirely from ADO.NET's common "Pooling"
//   keyword — but confirmed to make no measurable difference either way for this provider.
//   (2) ReadOnlyPoolDiscriminatorSettingName/Value: without ApplicationNameSettingName, this
//   dialect had no way to differentiate its reader and writer connection strings, so
//   System.Data.OleDb's own pool (keyed by exact connection-string text) collapsed them into one
//   shared physical pool — mirrors the exact problem OracleDialect already solved via
//   ReadOnlyPoolDiscriminatorSettingName => "Metadata Pooling"/"false". Fixed using
//   "Jet OLEDB:Database Locking Mode" => "1" — confirmed live to be both recognized by ACE and
//   behaviorally inert (4 runs each of the same 20-writer held-transaction contention pattern
//   showed statistically indistinguishable failure rates with vs. without it explicitly set,
//   ~13-14/20 either way), because 1 (row-level locking) is already ACE's own documented default
//   for Access 2000+/.accdb.
// - Read-only connection mode: GetReadOnlyConnectionParameter() => "Mode=Read" — CONFIRMED live
//   this is a real, recognized OLE DB/Jet property (distinct from the unrecognized ADO.NET
//   keywords above) that genuinely enforces read-only at the driver level: a write against a
//   Mode=Read connection fails with "Operation must use an updateable query." (classified as
//   DbErrorCategory.ReadOnlyViolation below, producing a real ReadOnlyViolationException end to
//   end — confirmed via a live TableGateway CRUD round trip, not just fakeDb unit tests), while a
//   Mode=ReadWrite control connection succeeds normally. Also confirmed live (3/3 trials) that a
//   held-open Mode=Read connection actively issuing reads does NOT block a concurrent writer on
//   the same file.
// - Date/Time Extended (DATETIME2, DAO type 26) is NOT SUPPORTED: an upstream ACE defect, CONFIRMED live (2026-11-11).
//   The engine stores it correctly (its own Year/Month/Day and a DAO read both return the written value), but OLE DB
//   reports it as DBTYPE_DBTIMESTAMP with the month one early (Jun reads May, Dec 31 reads Nov 31, Jan reads month 0), a
//   garbled fraction, and a read can crash the process; CDate/CDbl/Format on it fail. No library fix exists: a faithful
//   read needs a per-column SELECT rewrite and the library does not know a column's type. Use DATETIME (about 1 ms).
//   A write is stored correctly; a result set holding such a column (provider type name DBTYPE_DBTIMESTAMP, where a plain
//   DATETIME is DBTYPE_DATE) is refused when its reader opens, before any value is read, with a DataMappingException naming the
//   column (UnreadableColumnTypes, SqlContainer), so the caller never gets a wrong date or a crashed process. The engine's own
//   Year(), Month(), Day(), Hour(), Minute() and Second() of the column read correctly and can be selected instead.
// - Isolation: CONFIRMED live that only ReadUncommitted and ReadCommitted are accepted by
//   OleDbConnection.BeginTransaction — RepeatableRead/Serializable/Snapshot all throw "Neither
//   the isolation level nor a strengthening of it is supported."
// - Generated keys: CONFIRMED live that SELECT @@IDENTITY works over OLE DB against a real
//   .accdb COUNTER (autoincrement) column, same T-SQL-family idiom SQL Server/Sybase use.
// - Parameter binding: CONFIRMED live (via a real AccessTestProvider CRUD round-trip, not the
//   fakeDb-only unit tests — fakeDb never constructs a real OleDbParameter) that
//   OleDbParameter's own automatic DbType-to-OleDbType mapping for DbType.DateTime does not
//   produce a type Access accepts — every INSERT into a DATETIME column failed with "Data type
//   mismatch in criteria expression" until OleDbType.Date was set explicitly. Fixed via
//   this dialect's RegisterAccessTypeMappings' RegisterMapping<DateTime>(SupportedDatabase.Access, ...)
//   entry (SetEnumProperty reflection-sets OleDbType.Date) — not a CreateDbParameter override
//   here, to avoid adding a
//   hard System.Data.OleDb reference to this library (matching SqliteDialect's own
//   reflection-based provider-namespace check for the same reason). DateTimeOffset has no OleDb
//   mapping at all (CONFIRMED live) — CreateDbParameter below converts it to a UTC DateTime.
// - Natural-key lookup: Access uses SELECT TOP n (confirmed live), not the base class's generic
//   LIMIT-based fallback — mirrors SybaseAseDialect's GetNaturalKeySelectClause override (on 3.0;
//   this branch inlines the equivalent case directly in SqlDialect.GetNaturalKeyLookupQuery).
// - Exception classification: OleDbException DOES derive from DbException (unlike Sybase's
//   AseException), so the DbException-typed IsXxxViolation overrides below apply directly.
//   AccessExceptionTranslator re-derives the same message-substring classification
//   independently (2.0.6's translators don't delegate to the dialect). CONFIRMED live that
//   OleDbException.ErrorCode is the identical generic COM HRESULT (-2147467259) and
//   OleDbException.Errors is empty for every constraint-violation kind (UNIQUE, NOT NULL, CHECK,
//   FK, PK-duplicate) — no numeric discrimination is possible at all, only English message-text
//   substring matching (mirrors FirebirdDialect's approach). CONFIRMED live that the
//   INSERT-blocked-by-missing-parent and DELETE-blocked-by-child-row FK messages use completely
//   different wording ("a related record is required" vs. "includes related records");
//   "related record" is a substring of both, deliberately chosen to cover both shapes.
// =============================================================================

using System.Data;
using System.Data.Common;
using Microsoft.Extensions.Logging;
using pengdows.crud.enums;
using pengdows.crud.exceptions.translators;
using pengdows.crud.types;
using pengdows.crud.infrastructure;
using pengdows.crud.wrappers;

namespace pengdows.crud.dialects;

/// <summary>
/// Microsoft Access (Jet/ACE) dialect, accessed via <c>System.Data.OleDb</c> and the Microsoft
/// Access Database Engine Redistributable — there is no native ADO.NET Jet/ACE client.
/// </summary>
/// <remarks>
/// See the file-level AI SUMMARY for what has been confirmed live (against real
/// <c>Microsoft.ACE.OLEDB.12.0</c> and <c>Microsoft.ACE.OLEDB.16.0</c> providers) vs. reasoned
/// architecturally but not directly stress-tested. See <c>AccessDialectTests.cs</c> for the
/// dedicated capability-flag and exception-classification test coverage (CLAUDE.md's "Adding a
/// New Database" checklist item 6).
/// </remarks>
internal sealed class AccessDialect : SqlDialect
{
    internal AccessDialect(DbProviderFactory factory, ILogger logger)
        : base(factory, logger)
    {
    }

    public override SupportedDatabase DatabaseType => SupportedDatabase.Access;

    // Positional-only; confirmed live (ParameterMarkerFormat = "?" from GetSchema).
    public override string ParameterMarker => "?";
    // Access SQL has no CURRENT_TIMESTAMP and no UTC function: this is local time, which ISqlDialect documents.
    public override string CurrentUtcTimestampExpression => "NOW()";
    public override bool SupportsNamedParameters => false;

    // CONFIRMED live: ANSI double-quotes (SqlDialect's base default) are rejected outright
    // ("Syntax error in query. Incomplete query clause.") — unlike SQL Server, Access has no
    // QUOTED_IDENTIFIER-style session setting to normalize this. [brackets] and `backticks` both
    // work; brackets chosen as the idiomatic, documented Access convention.
    public override string QuotePrefix => "[";
    public override string QuoteSuffix => "]";

    // Embedded, file-based engine — not client-server. Coerced to SingleWriter the same way
    // SqliteDialect/DuckDbDialect are; see file-level AI SUMMARY for the CONFIRMED-live
    // concurrent-write numbers this rests on (re-verified 2026-09-18 — no longer unverified).
    public override bool IsClientServerDatabase => false;
    public override bool IsEmbeddedSingleWriterEngine => true;

    // CONFIRMED LIVE (re-verified on a real Windows machine, this session): the SqlDialect base
    // defaults (SupportsExternalPooling => true, PoolingSettingName => "Pooling") are wrong for
    // Access and were an outright bug, not merely a documented risk. ApplyPoolingDefaults only
    // runs for Standard/PreventDatabaseUnload/SingleWriter modes; SingleWriter's own
    // StripPoolingSetting call was masking the bug by removing the injected keyword again, so
    // every DbMode.Standard connection — including a single, non-concurrent CREATE TABLE with
    // zero contention — reproducibly (5/5, then 7/7 across two isolated re-runs) failed with
    // "OleDbException: Could not find installable ISAM" the instant it tried to open. Root cause,
    // confirmed by direct reproduction with a raw connection string: ApplyPoolingDefaults injects
    // an ADO.NET-style "Pooling=True" keyword that Jet/ACE's OLE DB provider does not recognize —
    // Jet/ACE surfaces ANY unrecognized connection property through this exact generic
    // ISAM-driver-selection error, unrelated to its literal meaning ("Pooling=False" reproduces
    // the identical error). Access has no ADO.NET-style external pooling switch at all —
    // architecturally identical to DuckDbDialect's SupportsExternalPooling => false ("in-process"),
    // not a client-server provider concept — so both must be false/null here.
    public override bool SupportsExternalPooling => false;
    public override string? PoolingSettingName => null;

    // ApplicationNameSettingName stays at the base default (null) — CONFIRMED live that
    // "Application Name" is equally unrecognized by ACE as "Pooling" was, so no dialect could
    // ever set it here without reproducing the same "Could not find installable ISAM" failure.
    // Without an ApplicationNameSettingName, BuildReaderConnectionString's own fallback
    // (DatabaseContext.Initialization.cs) never fires for this dialect, so reader and writer
    // connection strings end up identical and System.Data.OleDb's own pool (keyed by exact
    // connection-string text) collapses them into one shared physical pool. Mirrors
    // OracleDialect.ReadOnlyPoolDiscriminatorSettingName's identical fix for ODP.NET — CONFIRMED
    // live that "Jet OLEDB:Database Locking Mode=1" is both recognized by ACE and behaviorally
    // inert (4 runs each of the same 20-writer contention pattern showed ~13-14/20 failures with
    // or without it explicitly set), because 1 (row-level locking) is already ACE's own
    // documented default for Access 2000+/.accdb — so setting it explicitly on the reader
    // connection string only, differentiates the pool key without changing real behavior.
    internal override string? ReadOnlyPoolDiscriminatorSettingName => "Jet OLEDB:Database Locking Mode";
    internal override string? ReadOnlyPoolDiscriminatorSettingValue => "1";

    public override InMemoryKind DetectInMemoryKind(string? connectionString) => InMemoryKind.None;

    // Unlike SqliteDialect, an explicit DbMode.Standard request is honored rather than coerced
    // (allowStandard: true) — Access is documented as supporting multiple concurrent connections,
    // so a caller who has read that documentation can opt in deliberately. DbMode.Best still
    // resolves to SingleWriter. See DescribeStandardModeRisk for the CONFIRMED-live risk warning
    // surfaced when this happens.
    public override (DbMode Mode, string Reason) CoerceConnectionMode(DbMode requested, string? connectionString,
        bool isLocalDb) =>
        CoerceEmbeddedSingleWriterMode(requested, InMemoryKind.None, allowStandard: true);

    // CONFIRMED LIVE, re-verified end-to-end through pengdows.crud's own public API (not just raw
    // OleDb) — see file-level AI SUMMARY for the full numbers and the fair-comparison methodology
    // (bare auto-committing INSERTs do NOT reproduce this; an explicitly held transaction does).
    internal override string DescribeStandardModeRisk() =>
        "Access documents support for multiple concurrent connections, but this was CONFIRMED LIVE " +
        "to fail under concurrent writers, reproduced through pengdows.crud's own transaction API " +
        "(not just raw OleDb): 20 concurrent writers each holding an open transaction produced " +
        "14-18/20 CommandTimeoutException failures (\"Could not update; currently locked.\") under " +
        "DbMode.Standard, vs. 0/20 under DbMode.SingleWriter for the identical workload. Unlike " +
        "DuckDB (whose Standard-mode risk has a genuine, confirmed safe zone — disjoint-row " +
        "writers proceed cleanly, only same-row contention fails), Access has no safe zone here: " +
        "concurrent writers touching completely disjoint rows in the same table, and even disjoint " +
        "rows across two different tables in the same file, still failed. \"Just avoid writing " +
        "the same row concurrently\" does not make Standard mode safe for Access the way it does " +
        "for DuckDB. Standard mode is honored here because it was explicitly requested, but expect " +
        "lock-conflict failures under real write concurrency (an open transaction spanning more " +
        "than one round trip) unless you serialize writes yourself.";

    // No MERGE/ON CONFLICT/ON DUPLICATE KEY of any kind.
    public override bool SupportsMerge => false;

    // CONFIRMED live (this session, via a real .accdb): Jet/ACE has no OFFSET/FETCH or
    // LIMIT/OFFSET paging syntax of any kind — its only paging idiom is SELECT TOP n (see the
    // inline SupportedDatabase.Access case in SqlDialect.GetNaturalKeyLookupQuery), which has no
    // "skip n rows" capability at all. The base AppendPaging's default (SupportsOffsetFetch=true)
    // generated an invalid "OFFSET n ROWS FETCH NEXT m ROWS ONLY" suffix that failed with a raw,
    // unhelpful OleDb "Unspecified error". Sybase ASE and InterBase likewise override both flags
    // to false.
    public override bool SupportsOffsetFetch => false;
    public override bool SupportsLimitOffset => false;

    // CONFIRMED live (this session, via a real .accdb): Jet/ACE rejects the ANSI multi-row
    // "INSERT INTO t (...) VALUES (...), (...)" syntax outright ("Syntax error (missing
    // operator)") — same limitation as Informix/SAP HANA/InterBase, all of which also override
    // this to false. Falls back to one INSERT per entity (BuildBatchCreate's SupportsBatchInsert
    // check).
    public override bool SupportsBatchInsert => false;

    // Jet/ACE SQL has no TRUNCATE TABLE statement; a caller must DELETE FROM the table instead.
    public override bool SupportsTruncateTable => false;

    // No ADO.NET-invocable stored procedures. Deliberate decision, not an unexamined default.
    public override ProcWrappingStyle ProcWrappingStyle => ProcWrappingStyle.None;

    // Access HAS a native GUID column type (a.k.a. ReplicationID / UNIQUEIDENTIFIER in DDL).
    // CONFIRMED live: `guid_col = ?` matches only when the parameter is a real Guid (OleDbType.Guid)
    // or a braced string; an unbraced string parameter matches 0 rows. So the Guid is passed
    // through as DbType.Guid (GuidStorageFormat.PassThrough, the base default). A Guid written to a text
    // column is stored braced ("{...}", 38 characters), so such a column must be TEXT(38) or
    // larger; TEXT(36) overflows (confirmed live). Also confirmed live that a decimal parameter binds correctly against a CURRENCY
    // column as either DbType.Decimal or DbType.Currency — neither has the DbType.DateTime-style
    // OleDbType-mapping problem found elsewhere in this file.

    // CONFIRMED live: a Mode=Read connection refuses a write ("Operation must use an updateable query."),
    // which AccessExceptionTranslator maps to ReadOnlyViolationException.
    internal override bool EnforcesReadOnlyTransactions => true;

    // Date/Time Extended (DATETIME2) comes through OLE DB as DBTYPE_DBTIMESTAMP, a plain DATETIME as DBTYPE_DATE. The
    // provider returns the extended value wrong (month one early) and a read can crash the process, so a result set holding one
    // is refused when its reader opens (see the file-level summary).
    internal override IReadOnlyDictionary<string, string>? UnreadableColumnTypes { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DBTYPE_DBTIMESTAMP"] =
                "an Access Date/Time Extended (DATETIME2) column, which OLE DB cannot read: it returns the date wrong (the month one " +
                "early) and a read can crash the process. Read it with a DATETIME column, or select Year(), Month(), Day(), Hour(), " +
                "Minute() and Second() of it instead"
        };

    // A long is bound as a Double when one holds it exactly (|v| <= 2^53) and as a Decimal beyond
    // that (see CreateDbParameter). The gateway clones a template and reassigns the value with
    // SetParameterValue, so the representation - and the parameter's DbType - must follow the new
    // value, not the one the template was created with.
    private const long ExactDoubleLimit = 1L << 53;

    private static bool FitsExactDouble(long value) => value is >= -ExactDoubleLimit and <= ExactDoubleLimit;

    public override object? PrepareParameterValue(object? value, DbType dbType)
    {
        return value is long l && dbType is DbType.Double or DbType.Decimal
            ? FitsExactDouble(l) ? (double)l : (decimal)l
            : base.PrepareParameterValue(value, dbType);
    }

    // CONFIRMED live: a DATETIME holds 0100-01-01 to 9999-12-31 and a time of day is [0, 24h). Access
    // silently stored DateOnly.MinValue as 1899-12-30 and wrapped a TimeSpan of 24h to 00:00:00 - a
    // wrong value, never an error - so a value outside those ranges is refused here (TYPE-008).
    private static readonly DateTime s_accessMinDate = new(100, 1, 1);
    private static readonly DateOnly s_accessMinDay = new(100, 1, 1);

    internal override void ValidateCommandParameters(DbCommand command)
    {
        foreach (DbParameter parameter in command.Parameters)
        {
            RefuseValuesOutsideAccessRanges(parameter.Value);
        }
    }

    private static void RefuseValuesOutsideAccessRanges(object? value)
    {
        switch (value)
        {
            case DateOnly day when day < s_accessMinDay:
                throw new ArgumentOutOfRangeException(nameof(value), day,
                    "Access DATETIME cannot hold a date before 0100-01-01.");
            case DateTime dateTime when dateTime < s_accessMinDate:
                throw new ArgumentOutOfRangeException(nameof(value), dateTime,
                    "Access DATETIME cannot hold a date before 0100-01-01.");
            case DateTimeOffset offset when offset.UtcDateTime < s_accessMinDate:
                throw new ArgumentOutOfRangeException(nameof(value), offset,
                    "Access DATETIME cannot hold a date before 0100-01-01.");
            case TimeSpan span when span < TimeSpan.Zero || span >= TimeSpan.FromDays(1):
                throw new ArgumentOutOfRangeException(nameof(value), span,
                    "An Access time of day is from 00:00:00 up to, not including, 24:00:00.");
        }
    }

    internal override DbType? DbTypeForReassignedValue(object? newValue, object? preparedValue) =>
        newValue is long ? preparedValue is double ? DbType.Double : DbType.Decimal : null;

    public override DbParameter CreateDbParameter<T>(string? name, DbType type, T value)
    {
        // CONFIRMED live (testbed type matrix): System.Data.OleDb has no DbType.DateTimeOffset
        // mapping ("No mapping exists from DbType DateTimeOffset to a known OleDbType", thrown from
        // OleDbParameter.set_DbType before any later conversion can run), and Jet/ACE has no
        // offset-aware temporal type. Store the UTC instant as a plain DateTime, matching
        // Informix/Sybase/InterBase; the DateTime then picks up the OleDbType.Date mapping from
        // AdvancedTypeRegistry. Null is remapped too: the driver rejects the DbType itself.
        if (type == DbType.DateTimeOffset)
        {
            return base.CreateDbParameter<object?>(name, DbType.DateTime, UtcWallTime(value));
        }

        // CONFIRMED live (ACE with native Large Number): an OleDbType.BigInt parameter is rejected
        // ("data value could not be converted ...") against BIGINT and DECIMAL(19,0) columns. A
        // Decimal parameter writes and reads back the exact Int64 but never matches in `v = ?`; a
        // Double parameter matches, and is exact up to 2^53. So bind a Double when the value is
        // exactly representable and a Decimal beyond that (writes stay exact; an equality filter on
        // such a value cannot match through a parameter). Null is remapped too.
        if (type == DbType.Int64)
        {
            if (value is null || value is DBNull)
            {
                return base.CreateDbParameter<object?>(name, DbType.Double, DBNull.Value);
            }

            // Any integral value (and a whole decimal) is the Int64 it holds; anything else goes to
            // the base, which rejects it. It was bound as NULL unless it was a long (REV-053).
            if (AsInt64(value) is { } l)
            {
                return FitsExactDouble(l)
                    ? base.CreateDbParameter<object?>(name, DbType.Double, (double)l)
                    : base.CreateDbParameter<object?>(name, DbType.Decimal, (decimal)l);
            }
        }

        var parameter = base.CreateDbParameter(name, type, value);

        // Access is a positional provider, so the base class's common conversions rewrite a Guid
        // to a string; restore the native Guid (see the Guid note above - an unbraced string never
        // matches a GUID column).
        if (type == DbType.Guid && value is Guid guid)
        {
            parameter.DbType = DbType.Guid;
            parameter.Value = guid;
        }

        return parameter;
    }

    // Isolation-level data (CONFIRMED live: RepeatableRead/Serializable/Snapshot all throw
    // "Neither the isolation level nor a strengthening of it is supported."): this dialect's
    // GetSupportedIsolationLevels/GetIsolationProfileMapping, at the end of this file (DEC-010).

    // CONFIRMED live: "Mode=Read" is a real, recognized OLE DB/Jet connection-string property
    // (distinct from ADO.NET's own "Pooling"/"Application Name" keywords, both confirmed
    // unrecognized above) that genuinely enforces read-only at the driver level — a write
    // attempted against a Mode=Read connection fails with "Operation must use an updateable
    // query.", while a Mode=ReadWrite control connection succeeds normally. Mirrors
    // SqliteDialect's "Mode=ReadOnly" (a different provider's spelling of the same idea).
    public override string? GetReadOnlyConnectionParameter() => "Mode=Read";

    // CONFIRMED live (3/3 trials): a held-open Mode=Read connection, actively issuing reads,
    // does NOT block a concurrent writer on the same file.

    // CONFIRMED live: SELECT @@IDENTITY works over OLE DB against a real .accdb COUNTER column,
    // and is still used by TableGateway.Core.cs's PopulateGeneratedIdAsync fallback path.
    public override string GetLastInsertedIdQuery() => "SELECT @@IDENTITY";

    // "INSERT ...; SELECT @@IDENTITY" as one command is CONFIRMED rejected live ("Characters found
    // after end of SQL statement"), so this is GeneratedKeyPlan.SessionScopedFunction: the gateway
    // pins one connection for the INSERT and SELECT @@IDENTITY (GEN-001). Not tested live here
    // (Access is Windows-only); the pinned path itself is covered by GeneratedKeySameConnectionTests.
    public override GeneratedKeyPlan GetGeneratedKeyPlan() => GeneratedKeyPlan.SessionScopedFunction;

    // Natural-key-lookup SELECT clause (CONFIRMED live: SELECT TOP n, not the base class's
    // generic LIMIT-based fallback — mirrors SybaseAseDialect's own handling) is an inline
    // SupportedDatabase.Access case in SqlDialect.GetNaturalKeyLookupQuery on this branch, since
    // the GetNaturalKeySelectClause/GetNaturalKeyFirstRowOnlyClause hooks 3.0 uses don't exist
    // here yet (same reasoning as the isolation-data note above).

    public override string GetVersionQuery() => string.Empty;

    /// <summary>
    /// There is no SQL-queryable version function in Jet SQL at all (confirmed by this dialect
    /// having no <c>SET</c> statement support either — see the session-settings remarks below).
    /// CONFIRMED live: <c>OleDbConnection.ServerVersion</c> returns the same "04.00.0000"
    /// Jet-compatibility version string reported by <c>DataSourceProductVersion</c>, populated
    /// directly by the driver — same idiom as FlatFileDialect/InterBaseDialect's own
    /// ServerVersion-based override, for the identical reason (no version()-style SQL function).
    /// </summary>
    internal override Task<string> GetDatabaseVersionCoreAsync(ITrackedConnection connection, bool useAsync)
    {
        return Task.FromResult(connection.ServerVersion);
    }

    // CONFIRMED live: Jet SQL has no session-level SET statement mechanism at all — the parser
    // only recognizes DELETE/INSERT/PROCEDURE/SELECT/UPDATE as valid top-level statements ("SET
    // ANSI_NULLS ON"/"SET QUOTED_IDENTIFIER ON"/"SET TRANSACTION ISOLATION LEVEL READ COMMITTED"
    // all fail with "Invalid SQL statement; expected 'DELETE', 'INSERT', 'PROCEDURE', 'SELECT',
    // or 'UPDATE'."). Any engine-level behavior (locking mode, engine type) is controlled purely
    // via OLE DB connection-string properties at connect time, not runtime SQL — there is no
    // pooled-connection session-state hazard for GetBaseSessionSettings to guard against here.
    // Deliberately not overridden —
    // stays at the base class's empty-string default.

    public override string ExtractProductNameFromVersion(string versionString) => "MS Jet";

    // ---- Constraint-kind classification: pure message-substring matching (see file-level AI
    // SUMMARY — OleDbException carries no discriminable numeric error code for any violation
    // kind). Exact text captured live against a real .accdb, identical on ACE 12.0 and 16.0.

    public override bool IsUniqueViolation(DbException ex) =>
        ex.Message.Contains("duplicate values in the index, primary key, or relationship",
            StringComparison.OrdinalIgnoreCase);

    public override bool IsNotNullViolation(DbException ex) =>
        ex.Message.Contains("must enter a value", StringComparison.OrdinalIgnoreCase);

    public override bool IsCheckConstraintViolation(DbException ex) =>
        ex.Message.Contains("prohibited by the validation rule", StringComparison.OrdinalIgnoreCase);

    // Covers both real message shapes confirmed live: INSERT blocked by a missing parent row
    // ("a related record is required") and DELETE blocked by an existing child row ("includes
    // related records") — "related record" is a substring of both.
    public override bool IsForeignKeyViolation(DbException ex) =>
        ex.Message.Contains("related record", StringComparison.OrdinalIgnoreCase);

    // CONFIRMED live this session: a second connection writing to a row/page held by another
    // connection's open transaction blocks, then fails outright with this exact message once
    // contention resolves — a genuine lock-WAIT scenario (blocks, then gives up), not a detected
    // circular-wait deadlock. Matches HanaDialect's own "lock wait timeout" precedent (SAP error
    // 131 -> Timeout), not its "detected deadlock" one (error 133 -> Deadlock). Feeds both the
    // advisory AnalyzeException API and, via AccessExceptionTranslator's own message matching,
    // the actual thrown exception type (CommandTimeoutException, IsTransient = true) — so a
    // caller retrying on IsTransient does the right thing instead of this falling through to a
    // generic DatabaseOperationException. The category-classification side of this (feeding
    // ISqlDialect.AnalyzeException/ClassifyException) is an inline SupportedDatabase.Access case
    // in SqlDialect.TryClassifyProviderException on this branch, alongside the same-shaped
    // Informix/SapHana/Spanner cases already there — 2.0.6's TryClassifyProviderException is a
    // single centralized (and non-overridable) method, unlike 3.0's per-dialect virtual one.

    // CONFIRMED live this session: a second connection writing to a row/page held by another
    // connection's open transaction blocks, then fails outright with this exact message once
    // contention resolves — a genuine lock-WAIT scenario (blocks, then gives up), not a detected
    // circular-wait deadlock. Matches HanaDialect's own "lock wait timeout" precedent (SAP error
    // 131 -> Timeout), not its "detected deadlock" one (error 133 -> Deadlock). Feeds both the
    // advisory AnalyzeException API and, via AccessExceptionTranslator's
    // DbExceptionTranslationSupport.TryCreateFromCategory call, the actual thrown exception type
    // (CommandTimeoutException, IsTransient = true) — so a caller retrying on IsTransient does
    // the right thing instead of this falling through to a generic DatabaseOperationException.
    protected override bool TryClassifyProviderException(DbException ex, out DbErrorCategory category)
    {
        if (ex.Message.Contains("currently locked", StringComparison.OrdinalIgnoreCase))
        {
            category = DbErrorCategory.Timeout;
            return true;
        }

        // CONFIRMED live: the exact message a real ACE connection opened with "Mode=Read"
        // (GetReadOnlyConnectionParameter above) returns when a write is attempted against it.
        // Feeds both the advisory AnalyzeException API and, via AccessExceptionTranslator's
        // TryCreateFromCategory call, the actual thrown ReadOnlyViolationException — mirroring
        // SqliteDialect/DuckDbDialect's identical ReadOnlyViolation classification.
        if (ex.Message.Contains("must use an updateable query", StringComparison.OrdinalIgnoreCase))
        {
            category = DbErrorCategory.ReadOnlyViolation;
            return true;
        }

        category = DbErrorCategory.Unknown;
        return false;
    }

    private static long? AsInt64(object value) => value switch
    {
        long l => l,
        int i => i,
        short sh => sh,
        sbyte sb => sb,
        byte b => b,
        ushort us => us,
        uint ui => ui,
        ulong ul when ul <= long.MaxValue => (long)ul,
        decimal d when decimal.Truncate(d) == d && d is >= long.MinValue and <= long.MaxValue => (long)d,
        _ => null
    };

    // Isolation mapping (DEC-010; was IsolationResolver's per-database switch, same names as 3.0).
    internal override HashSet<IsolationLevel> GetSupportedIsolationLevels(bool allowSnapshotIsolation) =>
        new HashSet<IsolationLevel>
        {
            IsolationLevel.ReadUncommitted,
            IsolationLevel.ReadCommitted
        };

    internal override Dictionary<IsolationProfile, IsolationLevel> GetIsolationProfileMapping(bool allowSnapshotIsolation) =>
        new Dictionary<IsolationProfile, IsolationLevel>
        {
            [IsolationProfile.SafeNonBlockingReads] = IsolationLevel.ReadCommitted,
            [IsolationProfile.StrictConsistency] = IsolationLevel.ReadCommitted,
            [IsolationProfile.FastWithRisks] = IsolationLevel.ReadUncommitted
        };

    // ---- Instance-free traits (REV-039): exception translator, type mappings ----

    // OleDbParameter property names, set by reflection (no System.Data.OleDb reference).
    private static class OleDbNames
    {
        public const string DbTypeProperty = "OleDbType";
        public const string Date = "Date";
        public const string Boolean = "Boolean";
    }

    internal static DatabaseTraits CreateAccessTraits() =>
        new(SupportedDatabase.Access, new AccessExceptionTranslator())
        {
            RegisterTypeMappings = RegisterAccessTypeMappings
        };

    private static void RegisterAccessTypeMappings(AdvancedTypeRegistry registry)
    {
        // CONFIRMED live (via a real .accdb) that the generic positional-dialect bool->Int16(1/0)
        // conversion (SqlDialect's NeedsCommonConversions path, driven by !SupportsNamedParameters —
        // Access is positional, same as Informix/SAP HANA) does NOT round-trip correctly here: Jet's
        // native YESNO type stores True as -1 (classic Access/VBA convention: True = -1, all bits
        // set), not 1 — a parameterized "WHERE bool_val = ?" bound as Int16(1) matched zero rows
        // against a stored True value (COUNT: 0), while Int16(-1) and the native OleDbType.Boolean
        // both matched correctly (COUNT: 1). Rather than re-deriving Jet's internal -1/0 storage
        // convention by hand, this binds the real native OleDbType.Boolean directly via reflection
        // (same SetEnumProperty mechanism as the DateTime->OleDbType.Date mapping below), which
        // round-trips correctly for both INSERT and equality comparison without the framework
        // needing to know Jet's specific boolean encoding at all.
        registry.RegisterMapping<bool>(SupportedDatabase.Access, new ProviderTypeMapping
        {
            DbType = DbType.Boolean,
            ConfigureParameter = (param, value) =>
            {
                AdvancedTypeRegistry.SetEnumProperty(param, OleDbNames.DbTypeProperty, OleDbNames.Boolean);
            }
        });

        // CONFIRMED live (see the file-level AI SUMMARY) that OleDbParameter's own automatic
        // DbType-to-OleDbType mapping for DbType.DateTime does not produce a type Access accepts —
        // every INSERT into a DATETIME column failed with "Data type mismatch in criteria
        // expression" until OleDbType.Date was set explicitly. Reflection-based (SetEnumProperty),
        // not a CreateDbParameter override, to avoid a hard System.Data.OleDb reference in this
        // library — matching SqliteDialect's own reflection-based provider-namespace check for the
        // same reason.
        registry.RegisterMapping<DateTime>(SupportedDatabase.Access, new ProviderTypeMapping
        {
            DbType = DbType.DateTime,
            ConfigureParameter = (param, value) =>
            {
                AdvancedTypeRegistry.SetEnumProperty(param, OleDbNames.DbTypeProperty, OleDbNames.Date);
            }
        });
    }
}
