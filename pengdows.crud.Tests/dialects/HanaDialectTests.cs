#region

using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using pengdows.crud.dialects;
using pengdows.crud.enums;
using pengdows.crud.fakeDb;
using pengdows.crud.infrastructure;
using pengdows.crud.isolation;
using Xunit;

#endregion

namespace pengdows.crud.Tests.dialects;

/// <summary>
/// Locks down <see cref="HanaDialect"/>'s capability overrides. Every fact asserted here was
/// verified live against a real <c>saplabs/hanaexpress</c> 2.00.088.00 container (HXE) via Docker,
/// using both <c>hdbsql</c> and the real <c>Sap.Data.Hana.Net.v8.0</c> ADO.NET driver — see the
/// SAP HANA section of CLAUDE.md's "Adding a New Database" notes for the full research trail.
/// </summary>
public class HanaDialectTests
{
    private static HanaDialect CreateDialect()
    {
        return new HanaDialect(new fakeDbFactory(SupportedDatabase.SapHana), NullLogger<HanaDialect>.Instance);
    }

    private static IExecutionContext CreateContext()
    {
        return new DatabaseContext("Data Source=test;EmulatedProduct=SapHana", new fakeDbFactory(SupportedDatabase.SapHana));
    }

    [Fact]
    public void DatabaseType_IsSapHana()
    {
        Assert.Equal(SupportedDatabase.SapHana, CreateDialect().DatabaseType);
    }

    // Verified live: DataSourceInformation.ParameterMarkerFormat == "?" for the real driver, and
    // a real positional INSERT ("VALUES (?, ?)") bound with ordered HanaParameter objects executes
    // correctly. Sap.Data.Hana has no name-to-position mapping for "?" markers.
    [Fact]
    public void ParameterMarker_IsQuestionMark()
    {
        Assert.Equal("?", CreateDialect().ParameterMarker);
    }

    [Fact]
    public void SupportsNamedParameters_IsFalse()
    {
        Assert.False(CreateDialect().SupportsNamedParameters);
    }

    [Fact]
    public void QuotePrefix_And_Suffix_AreAnsiDoubleQuotes()
    {
        var d = CreateDialect();
        Assert.Equal("\"", d.QuotePrefix);
        Assert.Equal("\"", d.QuoteSuffix);
    }

    // Verified live: CREATE COLUMN TABLE CaseTest (unquoted) is stored as CASETEST; CREATE COLUMN
    // TABLE "CaseTest3" (quoted) preserves exact case. Identical fold-to-uppercase-when-unquoted
    // behavior to Oracle, confirmed independently rather than assumed from it.
    [Fact]
    public void SupportsNamespaces_IsTrue()
    {
        Assert.True(CreateDialect().SupportsNamespaces);
    }

    // Verified live: "OFFSET 1 ROWS FETCH NEXT 1 ROWS ONLY" is rejected outright
    // ("257: sql syntax error ... incorrect syntax near \"1\""), while
    // "LIMIT 1 OFFSET 1" executes correctly. HANA supports MySQL/PostgreSQL-style LIMIT/OFFSET
    // only, not SQL:2008 OFFSET/FETCH — do not assume Db2/SQL-Server-style paging.
    [Fact]
    public void SupportsOffsetFetch_IsFalse()
    {
        Assert.False(CreateDialect().SupportsOffsetFetch);
    }

    [Fact]
    public void SupportsLimitOffset_IsTrue()
    {
        Assert.True(CreateDialect().SupportsLimitOffset);
    }

    [Fact]
    public void AppendPaging_UsesLimitOffsetSyntax()
    {
        var d = CreateDialect();
        var query = new SqlQueryBuilder();
        d.AppendPaging(query, 10, 5);
        var sql = query.ToString();
        Assert.Contains("LIMIT 5", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OFFSET 10", sql, StringComparison.OrdinalIgnoreCase);
    }

    // Verified live: the base RenderMergeSource's "USING (VALUES (...)) AS s (...)" row-constructor
    // shape is rejected ("257: sql syntax error ... incorrect syntax near \"VALUES\""), while
    // "USING (SELECT ... FROM DUMMY) AS s" executes correctly for both the WHEN MATCHED (update)
    // and WHEN NOT MATCHED (insert) branches of a real MERGE INTO. Same Oracle/DUAL-shaped pattern,
    // using HANA's DUMMY table instead.
    [Fact]
    public void SupportsMerge_IsTrue()
    {
        Assert.True(CreateDialect().SupportsMerge);
    }

    // RenderMergeSource's exact SQL shape ("USING (SELECT ? AS ..., ? AS ... FROM DUMMY) s") is
    // covered by SqlDialectBranchTests.RenderMergeSource_UsesProviderSyntax's SapHana case.

    // HANA-001, confirmed live 2026-10-04: an untyped "? AS col" in the MERGE source is typed as
    // text, so a byte[] fails into VARBINARY/BINARY ("invalid character encoding"). CAST(? AS BLOB)
    // round-trips into VARBINARY, BINARY and BLOB alike, with no 5000-byte VARBINARY cap.
    [Fact]
    public void RenderMergeSource_BinaryColumn_CastsThePlaceholderToBlob()
    {
        var columns = new TypeMapRegistry().GetTableInfo<BinaryMergeEntity>().OrderedColumns;

        var source = CreateDialect().RenderMergeSource(new[] { columns[0], columns[1] }, new[] { "i0", "i1" });

        Assert.Equal("USING (SELECT ? AS \"id\", CAST(? AS BLOB) AS \"payload\" FROM DUMMY) s", source);
    }

    // HANA-001, confirmed live 2026-10-04: bound spatial bytes go into ST_GEOMETRY/ST_POINT from a
    // plain INSERT but not from the MERGE source ("The geometry data is corrupt", even for a new
    // row); a constructor works for insert and update. DRY-023: EWKB, so the SRID survives.
    [Fact]
    public void RenderMergeSource_SpatialColumn_ReadsTheEwkbThroughStGeomFromEwkb()
    {
        var columns = new TypeMapRegistry().GetTableInfo<SpatialMergeEntity>().OrderedColumns;

        var source = CreateDialect().RenderMergeSource(new[] { columns[0], columns[1] }, new[] { "i0", "i1" });

        Assert.Equal("USING (SELECT ? AS \"id\", ST_GeomFromEWKB(?) AS \"shape\" FROM DUMMY) s", source);
    }

    [pengdows.crud.attributes.Table("spatial_merge")]
    private sealed class SpatialMergeEntity
    {
        [pengdows.crud.attributes.Id]
        [pengdows.crud.attributes.Column("id", DbType.Int32)]
        public int Id { get; set; }

        [pengdows.crud.attributes.Column("shape", DbType.Object)]
        public pengdows.crud.types.valueobjects.Geometry? Shape { get; set; }
    }

    [pengdows.crud.attributes.Table("binary_merge")]
    private sealed class BinaryMergeEntity
    {
        [pengdows.crud.attributes.Id]
        [pengdows.crud.attributes.Column("id", DbType.Int32)]
        public int Id { get; set; }

        [pengdows.crud.attributes.Column("payload", DbType.Binary)]
        public byte[] Payload { get; set; } = Array.Empty<byte>();
    }

    // Verified live: an ANSI multi-row VALUES clause ("INSERT INTO t VALUES (1,'a'), (2,'b')") is
    // rejected ("257: sql syntax error ... incorrect syntax near \",\""). Falls back to one
    // BuildCreate per entity, the same safe path SQLite/MySQL/MariaDB/Firebird/Informix use.
    [Fact]
    public void SupportsBatchInsert_IsFalse()
    {
        Assert.False(CreateDialect().SupportsBatchInsert);
    }

    // Verified live: CALL proc(?, ?) with an OUT parameter executes correctly via SQLSCRIPT
    // procedures.
    [Fact]
    public void ProcWrappingStyle_IsCall()
    {
        Assert.Equal(ProcWrappingStyle.Call, CreateDialect().ProcWrappingStyle);
    }

    // GEN-001: CURRENT_IDENTITY_VALUE() is session-scoped and HANA rejects multi-statement commands
    // (confirmed live), so the plan is SessionScopedFunction and the gateway pins one connection for
    // the INSERT and the id query (GeneratedKeySameConnectionTests).
    [Fact]
    public void GetGeneratedKeyPlan_IsSessionScopedFunction()
    {
        Assert.Equal(GeneratedKeyPlan.SessionScopedFunction, CreateDialect().GetGeneratedKeyPlan());
        Assert.Equal("SELECT CURRENT_IDENTITY_VALUE() FROM DUMMY", CreateDialect().GetLastInsertedIdQuery());
    }

    [Fact]
    public void SupportsIdentityColumns_IsTrue()
    {
        Assert.True(CreateDialect().SupportsIdentityColumns);
    }

    // Verified live: DROP TABLE IF EXISTS is rejected outright ("257: sql syntax error ...
    // incorrect syntax near \"IF\""), same limitation as Oracle.
    [Fact]
    public void SupportsDropTableIfExists_IsFalse()
    {
        Assert.False(CreateDialect().SupportsDropTableIfExists);
    }

    // Verified live: SAVEPOINT / ROLLBACK TO SAVEPOINT / RELEASE SAVEPOINT all execute correctly
    // inside a real transaction (unlike Oracle, which has no RELEASE SAVEPOINT at all).
    [Fact]
    public void SupportsSavepoints_IsTrue()
    {
        Assert.True(CreateDialect().SupportsSavepoints);
    }

    // SavepointCapabilities (granular Create/Rollback/Release flags) doesn't exist on this
    // branch's ISqlDialect - 2.0.6 predates that 3.0 addition and only has the single
    // SupportsSavepoints bool asserted above. HANA's real capability (all three operations work
    // live) is documented in HanaDialect.cs's file-level AI SUMMARY for when this branch someday
    // gains the granular model.

    // Verified live via HanaConnection.BeginTransaction(IsolationLevel): ReadUncommitted,
    // ReadCommitted, RepeatableRead, and Serializable are all accepted without error (Snapshot is
    // correctly rejected by the driver itself). Whether ReadUncommitted actually delivers dirty
    // reads on the server, versus a silent upgrade to ReadCommitted, was not verified (would
    // require a second concurrent session) — but unlike TiDB's documented
    // parses-but-silently-downgrades SERIALIZABLE case, nothing here contradicts the level being
    // genuinely honored.
    [Fact]
    public void IsolationResolver_SupportsAllFourAnsiLevels()
    {
        var resolver = new IsolationResolver(pengdows.crud.Tests.isolation.IsolationTestDialectFactory.Create(SupportedDatabase.SapHana), false, false);
        var levels = resolver.GetSupportedLevels();
        Assert.Contains(IsolationLevel.ReadUncommitted, levels);
        Assert.Contains(IsolationLevel.ReadCommitted, levels);
        Assert.Contains(IsolationLevel.RepeatableRead, levels);
        Assert.Contains(IsolationLevel.Serializable, levels);
    }

    [Fact]
    public void IsolationResolver_MapsSafeAndStrictAndFast()
    {
        var resolver = new IsolationResolver(pengdows.crud.Tests.isolation.IsolationTestDialectFactory.Create(SupportedDatabase.SapHana), false, false);
        Assert.Equal(IsolationLevel.ReadCommitted, resolver.Resolve(IsolationProfile.SafeNonBlockingReads));
        Assert.Equal(IsolationLevel.Serializable, resolver.Resolve(IsolationProfile.StrictConsistency));
        Assert.Equal(IsolationLevel.ReadUncommitted, resolver.Resolve(IsolationProfile.FastWithRisks));
    }

    // GUIDs: HanaDbType has no native UUID-style member (confirmed by enumerating the real
    // HanaDbType enum: AlphaNum, BigInt, Blob, Boolean, Clob, Date, Decimal, Double, Integer,
    // NClob, NVarChar, Real, RealVector, SecondDate, ShortText, SmallDecimal, SmallInt, Text,
    // Time, TimeStamp, TinyInt, VarBinary, VarChar, TableType) — stored as a client-generated
    // hyphenated string, matching every other dialect without a native GUID column type.
    [Fact]
    public void CreateDbParameter_Guid_IsSerializedAsString()
    {
        var d = CreateDialect();
        var guid = Guid.Parse("12345678-1234-1234-1234-123456789abc");
        var param = d.CreateDbParameter("p", DbType.Guid, guid);
        Assert.Equal(DbType.String, param.DbType);
        Assert.Equal("12345678-1234-1234-1234-123456789abc", param.Value?.ToString());
    }

    // ── Exception classification ────────────────────────────────────────────
    // Every code below was captured live from a real Sap.Data.Hana.HanaException thrown against
    // the HXE container. Critically, HanaException.SqlState is an EMPTY STRING for every violation
    // kind except unique (which the driver leaves at "23000"), and HanaException.ErrorCode is
    // *always* the generic COM HRESULT -2147467259 regardless of violation kind — neither is usable
    // for classification via the .NET driver. The only reliable discriminator is
    // HanaException.NativeError, which the framework's TryGetProviderErrorCode already finds via
    // reflection (it probes "Number" -> "SqliteErrorCode" -> "NativeError" in that order) with no
    // extra dialect code required.
    [Fact]
    public void IsUniqueViolation_NativeError301_ReturnsTrue()
    {
        using var ctx = CreateContext();
        var ex = new NativeErrorDbException(301, "unique constraint violated");
        Assert.True(ctx.GetDialect().IsUniqueViolation(ex));
    }

    [Fact]
    public void IsForeignKeyViolation_NativeError461_ReturnsTrue()
    {
        // 461: insert/update references a parent row that does not exist.
        using var ctx = CreateContext();
        var ex = new NativeErrorDbException(461, "foreign key constraint violation");
        Assert.True(ctx.GetDialect().IsForeignKeyViolation(ex));
    }

    [Fact]
    public void IsForeignKeyViolation_NativeError462_ReturnsTrue()
    {
        // 462: delete/update blocked because a dependent child row still exists.
        using var ctx = CreateContext();
        var ex = new NativeErrorDbException(462, "failed on update or delete by foreign key constraint violation");
        Assert.True(ctx.GetDialect().IsForeignKeyViolation(ex));
    }

    [Fact]
    public void IsNotNullViolation_NativeError287_ReturnsTrue()
    {
        using var ctx = CreateContext();
        var ex = new NativeErrorDbException(287, "cannot insert NULL or update to NULL");
        Assert.True(ctx.GetDialect().IsNotNullViolation(ex));
    }

    [Fact]
    public void IsCheckConstraintViolation_NativeError677_ReturnsTrue()
    {
        using var ctx = CreateContext();
        var ex = new NativeErrorDbException(677, "check constraint violation");
        Assert.True(ctx.GetDialect().IsCheckConstraintViolation(ex));
    }

    [Fact]
    public void TryClassifyProviderException_Deadlock133_ClassifiesAsDeadlock()
    {
        // NOT live-reproduced this session (requires two contending sessions) — sourced from SAP's
        // own HANA Lock Analysis FAQ (KBA 1999998): SQL error 133 = "transaction rolled back by
        // detected deadlock".
        using var ctx = CreateContext();
        var ex = new NativeErrorDbException(133, "transaction rolled back by detected deadlock");
        var info = ctx.GetDialect().AnalyzeException(ex);
        Assert.Equal(DbErrorCategory.Deadlock, info.Category);
    }

    [Fact]
    public void TryClassifyProviderException_LockTimeout131_ClassifiesAsTimeout()
    {
        // NOT live-reproduced this session — sourced from SAP KBA 1999998: SQL error 131 =
        // "transaction rolled back by lock wait timeout".
        using var ctx = CreateContext();
        var ex = new NativeErrorDbException(131, "transaction rolled back by lock wait timeout");
        var info = ctx.GetDialect().AnalyzeException(ex);
        Assert.Equal(DbErrorCategory.Timeout, info.Category);
    }

    [Fact]
    public void AnalyzeException_UniqueViolation_ClassifiesAsConstraintViolation()
    {
        using var ctx = CreateContext();
        var ex = new NativeErrorDbException(301, "unique constraint violated");
        var info = ctx.GetDialect().AnalyzeException(ex);
        Assert.Equal(DbErrorCategory.ConstraintViolation, info.Category);
    }

    [Fact]
    public void TryClassifyProviderException_ReadOnlyViolation129_ClassifiesAsReadOnlyViolation()
    {
        // CONFIRMED LIVE (2026-09-19, real saplabs/hanaexpress container): a write attempted
        // inside a transaction marked "SET TRANSACTION READ ONLY" fails with NativeError 129:
        // "transaction rolled back by an internal error: cannot change this transaction's access
        // mode from read-only to update directly: please use "SET TRANSACTION READ WRITE"
        // statement first." Feeds AnalyzeException/HanaExceptionTranslator's shared
        // TryCreateFromCategory path into a real ReadOnlyViolationException, mirroring Access/
        // Sqlite/DuckDb's identical classification for their own read-only rejections.
        using var ctx = CreateContext();
        var ex = new NativeErrorDbException(129,
            "transaction rolled back by an internal error: cannot change this transaction's " +
            "access mode from read-only to update directly: please use \"SET TRANSACTION READ WRITE\" statement first");
        var info = ctx.GetDialect().AnalyzeException(ex);
        Assert.Equal(DbErrorCategory.ReadOnlyViolation, info.Category);
    }

    [Fact]
    public void TryClassifyProviderException_129ForAnotherInternalError_IsNotReadOnlyViolation()
    {
        // HANA-001, CONFIRMED LIVE 2026-10-04: 129 is HANA's generic "transaction rolled back by an
        // internal error"; a MERGE updating an ST_GEOMETRY column fails with it for corrupt geometry
        // data, which was reported as a read-only connection. Only the access-mode message is one.
        using var ctx = CreateContext();
        var ex = new NativeErrorDbException(129,
            "transaction rolled back by an internal error: TrexColumnUpdate failed on table 'SYSTEM:type_rt' " +
            "with error: The geometry data is corrupt; $table$=SYSTEM:type_rt");
        var info = ctx.GetDialect().AnalyzeException(ex);
        Assert.NotEqual(DbErrorCategory.ReadOnlyViolation, info.Category);
    }

    [Fact]
    public void ReadOnlyPoolDiscriminatorSettingName_IsConnectionTimeout()
    {
        // No ApplicationName-equivalent keyword exists on the real Sap.Data.Hana.
        // HanaConnectionStringBuilder (confirmed via reflection, 72 properties inspected).
        // "ConnectionTimeout" was chosen and CONFIRMED LIVE (real container, 2026-09-19) via the
        // actual production mechanism (ConnectionPoolingConfiguration.ApplyPoolDiscriminator's
        // generic DbConnectionStringBuilder, not the HANA-specific typed builder — the typed
        // builder canonicalizes away any property set to its own default, which would silently
        // defeat a discriminator built that way): the resulting connection string genuinely
        // contains "ConnectionTimeout=15" as literal text, and HanaConnection connects
        // successfully with it. 15 is HanaConnectionStringBuilder's own compiled-in default for
        // this property, so setting it explicitly is guaranteed behaviorally inert by
        // construction, the same bar InterBaseDialect's "fetch size=200" fix meets.
        Assert.Equal("ConnectionTimeout", CreateDialect().ReadOnlyPoolDiscriminatorSettingName);
        Assert.Equal("15", CreateDialect().ReadOnlyPoolDiscriminatorSettingValue);
    }

    [Fact]
    public void GetBaseSessionSettings_ResetsReadOnlyTransactionMode()
    {
        // CONFIRMED LIVE (2026-09-19, real container): HANA's "SET TRANSACTION READ ONLY" is
        // STICKY at the session level — it persists past COMMIT and affects the NEXT transaction
        // on the same physical connection, requiring an explicit "SET TRANSACTION READ WRITE" to
        // undo (reproduced directly: mark read-only, commit with no write, then a fresh
        // transaction with NO explicit SET statement still rejected a write with the exact same
        // NativeError 129). This is a genuine pooled-connection-hygiene hazard (CLAUDE.md
        // checklist item 12): if TryEnterReadOnlyTransaction below ever marks a pooled physical
        // connection read-only and that connection is later reused for an unrelated WRITE
        // operation, the write could fail unpredictably depending on which pooled connection is
        // handed out. Also CONFIRMED LIVE that "SET TRANSACTION READ WRITE" is safe to run as a
        // bare preamble statement with no active transaction (on an already-read-write session,
        // it is a no-op), and that running it after a stuck read-only commit correctly resets the
        // session so a subsequent fresh transaction's write succeeds.
        var sql = CreateDialect().GetBaseSessionSettings();
        Assert.Contains("SET TRANSACTION READ WRITE", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryEnterReadOnlyTransaction_ExecutesSetTransactionReadOnly()
    {
        // CONFIRMED LIVE (2026-09-19, real container): "SET TRANSACTION READ ONLY" inside an
        // active transaction is accepted (parses fine) and genuinely enforces read-only — a
        // subsequent write fails with NativeError 129 (see TryClassifyProviderException test
        // above), while a read inside the same read-only transaction succeeds normally. Uses the
        // same ExecuteReadOnlySql shared helper Oracle/Informix use for their own identical
        // mechanism.
        var dialect = CreateDialect();
        var container = new Mock<ISqlContainer>(MockBehavior.Strict);
        container.Setup(c => c.ExecuteNonQueryAsync(CommandType.Text)).ReturnsAsync(0).Verifiable();
        container.Setup(c => c.Dispose()).Verifiable();

        var transaction = new Mock<ITransactionContext>(MockBehavior.Strict);
        transaction
            .Setup(t => t.CreateSqlContainer("SET TRANSACTION READ ONLY"))
            .Returns(container.Object)
            .Verifiable();

        dialect.TryEnterReadOnlyTransaction(transaction.Object);

        container.Verify();
        transaction.Verify();
    }

    [Fact]
    public async Task TryEnterReadOnlyTransactionAsync_ExecutesSetTransactionReadOnly()
    {
        var dialect = CreateDialect();
        var container = new Mock<ISqlContainer>(MockBehavior.Strict);
        container
            .Setup(c => c.ExecuteNonQueryAsync(CommandType.Text, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0)
            .Verifiable();
        container.Setup(c => c.DisposeAsync()).Returns(ValueTask.CompletedTask).Verifiable();

        var transaction = new Mock<ITransactionContext>(MockBehavior.Strict);
        transaction
            .Setup(t => t.CreateSqlContainer("SET TRANSACTION READ ONLY"))
            .Returns(container.Object)
            .Verifiable();

        await dialect.TryEnterReadOnlyTransactionAsync(transaction.Object, CancellationToken.None);

        container.Verify();
        transaction.Verify();
    }

    private sealed class NativeErrorDbException : DbException
    {
        public int NativeError { get; }

        public NativeErrorDbException(int nativeError, string message) : base(message)
        {
            NativeError = nativeError;
        }
    }

    // HANA's NUMBER and DECIMAL columns take a wide integer as its decimal text (the same binding as every dialect that
    // sets BindsWideIntegersAsText). Without it the SQL templates fail: "The parameter data type of BigInteger is invalid".
    [Fact]
    public void BigInteger_IsBoundAsItsDecimalText()
    {
        var dialect = CreateDialect();
        var value = System.Numerics.BigInteger.Parse("123456789012345678901234567890");

        var parameter = dialect.CreateDbParameter("p", DbType.Object, value);

        Assert.Equal("123456789012345678901234567890", Assert.IsType<string>(parameter.Value));
    }
}
