using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using pengdows.crud.fakeDb;
using Xunit;

namespace pengdows.crud.Tests.fakeDb;

/// <summary>
/// Verifies FakeDataStore core operations work correctly without relying on
/// the broad catch blocks that were suppressing internal exceptions.
/// These regression tests confirm the catch blocks were dead defensive code —
/// removing them leaves all normal paths green.
/// </summary>
public class FakeDataStoreTests
{
    private static fakeDbConnection MakeConnection()
    {
        var store = new FakeDataStore();
        var conn = new fakeDbConnection(store);
        conn.EnableDataPersistence = true;
        conn.Open();
        return conn;
    }

    // ── INSERT ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Insert_ValidColumnsAndValues_ReturnsOneRowAffected()
    {
        using var conn = MakeConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO users (name) VALUES ('Alice')";

        var result = await cmd.ExecuteNonQueryAsync();

        Assert.Equal(1, result);
    }

    [Fact]
    public async Task Insert_ThenSelect_RowIsPersisted()
    {
        using var conn = MakeConnection();

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO things (name) VALUES ('hello')";
        await insertCmd.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM things";
        using var reader = await selectCmd.ExecuteReaderAsync();

        Assert.True(reader.Read());
        Assert.Equal("hello", reader["name"]?.ToString());
        Assert.False(reader.Read());
    }

    [Fact]
    public async Task Insert_WithParameter_RowIsPersisted()
    {
        using var conn = MakeConnection();

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO widgets (label) VALUES (@label)";
        var p = insertCmd.CreateParameter();
        p.ParameterName = "@label";
        p.Value = "widget-one";
        insertCmd.Parameters.Add(p);
        await insertCmd.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM widgets";
        using var reader = await selectCmd.ExecuteReaderAsync();

        Assert.True(reader.Read());
        Assert.Equal("widget-one", reader["label"]?.ToString());
    }

    // ── UPDATE ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Update_ValidSql_ReturnsAffectedRowCount()
    {
        using var conn = MakeConnection();

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO items (name) VALUES ('old')";
        await insertCmd.ExecuteNonQueryAsync();

        using var updateCmd = conn.CreateCommand();
        updateCmd.CommandText = "UPDATE items SET name = 'new'";
        var affected = await updateCmd.ExecuteNonQueryAsync();

        Assert.True(affected >= 1);
        Assert.Equal(1, affected);
    }

    [Fact]
    public async Task Update_WithWhereClause_UpdatesOnlyMatchingRows()
    {
        using var conn = MakeConnection();

        using var insert1 = conn.CreateCommand();
        insert1.CommandText = "INSERT INTO things (name) VALUES ('keep')";
        await insert1.ExecuteNonQueryAsync();

        using var insert2 = conn.CreateCommand();
        insert2.CommandText = "INSERT INTO things (name) VALUES ('change')";
        await insert2.ExecuteNonQueryAsync();

        using var updateCmd = conn.CreateCommand();
        updateCmd.CommandText = "UPDATE things SET name = 'changed' WHERE name = 'change'";
        var affected = await updateCmd.ExecuteNonQueryAsync();

        Assert.Equal(1, affected);

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM things WHERE name = 'keep'";
        using var reader = await selectCmd.ExecuteReaderAsync();
        Assert.True(reader.Read()); // 'keep' row unchanged
    }

    // Every real ISqlDialect quotes column identifiers by default (WrapObjectName's ANSI
    // double-quote policy — see CLAUDE.md's "Do not hardcode identifier quoting" section), so an
    // UPDATE generated through the real pengdows.crud SQL-building path always looks like
    // UPDATE "table" SET "col" = @p0 WHERE "id" = @p1, never the bare `SET col = ...` shape every
    // other UPDATE test in this file uses. EvaluateWhereClause's regex already tolerates quoted
    // identifiers (its character class includes `[]"'), but ApplySetClause's did not — so a
    // real dialect-generated UPDATE reported the correct affected-row count while silently never
    // writing the new value, a "hide a failed operation behind a success result" defect that
    // every existing bare-column-name test here was structurally unable to catch.
    [Fact]
    public async Task Update_WithQuotedColumnNames_ActuallyPersistsNewValue()
    {
        using var conn = MakeConnection();

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO quoted_things (\"name\") VALUES ('old')";
        await insertCmd.ExecuteNonQueryAsync();

        using var updateCmd = conn.CreateCommand();
        updateCmd.CommandText = "UPDATE \"quoted_things\" SET \"name\" = 'new' WHERE \"name\" = 'old'";
        var affected = await updateCmd.ExecuteNonQueryAsync();
        Assert.Equal(1, affected);

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM quoted_things";
        using var reader = await selectCmd.ExecuteReaderAsync();
        Assert.True(reader.Read());
        Assert.Equal("new", reader["name"]?.ToString());
    }

    // The [Version] increment every gateway UPDATE emits ("version" = "version" + 1) used to be
    // stored as the literal expression text, so the next version-checked UPDATE or a retrieve of
    // that row could never see the real incremented number.
    [Fact]
    public async Task Update_WithSelfIncrementExpression_StoresIncrementedNumber()
    {
        using var conn = MakeConnection();

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO versioned (\"id\", \"version\") VALUES (1, 1)";
        await insertCmd.ExecuteNonQueryAsync();

        using var updateCmd = conn.CreateCommand();
        updateCmd.CommandText =
            "UPDATE \"versioned\" SET \"version\" = \"version\" + 1 WHERE \"id\" = 1 AND \"version\" = 1";
        Assert.Equal(1, await updateCmd.ExecuteNonQueryAsync());

        using var staleCmd = conn.CreateCommand();
        staleCmd.CommandText =
            "UPDATE \"versioned\" SET \"version\" = \"version\" + 1 WHERE \"id\" = 1 AND \"version\" = 1";
        Assert.Equal(0, await staleCmd.ExecuteNonQueryAsync());

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM versioned";
        using var reader = await selectCmd.ExecuteReaderAsync();
        Assert.True(reader.Read());
        Assert.Equal(2L, Convert.ToInt64(reader["version"]));
    }

    // ── DELETE ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Delete_ValidSql_RemovesRow()
    {
        using var conn = MakeConnection();

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO things (name) VALUES ('to-delete')";
        await insertCmd.ExecuteNonQueryAsync();

        using var deleteCmd = conn.CreateCommand();
        deleteCmd.CommandText = "DELETE FROM things WHERE name = 'to-delete'";
        var affected = await deleteCmd.ExecuteNonQueryAsync();

        Assert.Equal(1, affected);

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM things";
        using var reader = await selectCmd.ExecuteReaderAsync();
        Assert.False(reader.Read());
    }

    [Fact]
    public async Task Delete_WithoutWhere_DeletesAllRows()
    {
        using var conn = MakeConnection();

        using var insert1 = conn.CreateCommand();
        insert1.CommandText = "INSERT INTO things (name) VALUES ('a')";
        await insert1.ExecuteNonQueryAsync();

        using var insert2 = conn.CreateCommand();
        insert2.CommandText = "INSERT INTO things (name) VALUES ('b')";
        await insert2.ExecuteNonQueryAsync();

        using var deleteCmd = conn.CreateCommand();
        deleteCmd.CommandText = "DELETE FROM things";
        var affected = await deleteCmd.ExecuteNonQueryAsync();

        Assert.Equal(2, affected);
    }

    // ── SELECT ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Select_SpecificColumn_ReturnsOnlyRequestedColumn()
    {
        using var conn = MakeConnection();

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO products (name, price) VALUES ('Widget', 9)";
        await insertCmd.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT name FROM products";
        using var reader = await selectCmd.ExecuteReaderAsync();

        Assert.True(reader.Read());
        Assert.NotNull(reader["name"]);
        Assert.Equal(1, reader.FieldCount); Assert.Equal("name", reader.GetName(0)); Assert.Equal("Widget", reader.GetString(0));
    }

    // Gap found while writing an external DataReaderMapper reachability test (FEAT-004):
    // HandleSelect's specific-column branch split the select list on commas and treated each
    // token as a bare column name (via CleanIdentifier) with no "AS alias" parsing at all — unlike
    // HandleLiteralSelect (the no-FROM path), which already had this exact regex for
    // "value AS alias"/"value alias". A token like "order_id AS OrderId" silently failed
    // row.ContainsKey(...) and was dropped from the result entirely (no exception, no aliasing —
    // the column just vanished), which is a real capability gap for any test needing a query
    // result shaped by column aliases.
    [Fact]
    public async Task Select_WithColumnAliasUsingAs_ReturnsColumnUnderTheAliasName()
    {
        using var conn = MakeConnection();

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO orders (order_id, customer_name) VALUES (42, 'Acme Corp')";
        await insertCmd.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT order_id AS OrderId, customer_name AS CustomerName FROM orders";
        using var reader = await selectCmd.ExecuteReaderAsync();

        Assert.True(reader.Read());
        Assert.Equal(42L, Convert.ToInt64(reader["OrderId"]));
        Assert.Equal("Acme Corp", reader["CustomerName"]?.ToString());
        Assert.False(reader.Read());
    }

    [Fact]
    public async Task Select_WithImplicitColumnAlias_ReturnsColumnUnderTheAliasName()
    {
        using var conn = MakeConnection();

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO orders (order_id) VALUES (7)";
        await insertCmd.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT order_id OrderId FROM orders";
        using var reader = await selectCmd.ExecuteReaderAsync();

        Assert.True(reader.Read());
        Assert.Equal(7L, Convert.ToInt64(reader["OrderId"]));
    }

    [Fact]
    public async Task Select_MixOfAliasedAndPlainColumns_BothResolveCorrectly()
    {
        using var conn = MakeConnection();

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO orders (order_id, status) VALUES (1, 'shipped')";
        await insertCmd.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT order_id AS OrderId, status FROM orders";
        using var reader = await selectCmd.ExecuteReaderAsync();

        Assert.True(reader.Read());
        Assert.Equal(1L, Convert.ToInt64(reader["OrderId"]));
        Assert.Equal("shipped", reader["status"]?.ToString());
    }

    [Fact]
    public async Task Select_WithLikeWhere_ReturnsMatchingRowsOnly()
    {
        using var conn = MakeConnection();

        using var insert1 = conn.CreateCommand();
        insert1.CommandText = "INSERT INTO items (name) VALUES ('Apple')";
        await insert1.ExecuteNonQueryAsync();

        using var insert2 = conn.CreateCommand();
        insert2.CommandText = "INSERT INTO items (name) VALUES ('Banana')";
        await insert2.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM items WHERE name LIKE 'App%'";
        using var reader = await selectCmd.ExecuteReaderAsync();

        Assert.True(reader.Read());
        Assert.Equal("Apple", reader["name"]?.ToString());
        Assert.False(reader.Read()); // Banana must not appear
    }

    [Fact]
    public async Task Select_WithEqualityWhere_FiltersCorrectly()
    {
        using var conn = MakeConnection();

        using var insert1 = conn.CreateCommand();
        insert1.CommandText = "INSERT INTO colors (name) VALUES ('red')";
        await insert1.ExecuteNonQueryAsync();

        using var insert2 = conn.CreateCommand();
        insert2.CommandText = "INSERT INTO colors (name) VALUES ('blue')";
        await insert2.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM colors WHERE name = 'red'";
        using var reader = await selectCmd.ExecuteReaderAsync();

        Assert.True(reader.Read());
        Assert.Equal("red", reader["name"]?.ToString());
        Assert.False(reader.Read());
    }

    [Fact]
    public async Task Select_WithIsNullWhere_ReturnsNullRows()
    {
        using var conn = MakeConnection();

        using var insert1 = conn.CreateCommand();
        insert1.CommandText = "INSERT INTO things (name) VALUES (@n)";
        var p1 = insert1.CreateParameter();
        p1.ParameterName = "@n";
        p1.Value = null;
        insert1.Parameters.Add(p1);
        await insert1.ExecuteNonQueryAsync();

        using var insert2 = conn.CreateCommand();
        insert2.CommandText = "INSERT INTO things (name) VALUES ('not-null')";
        await insert2.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM things WHERE name IS NULL";
        using var reader = await selectCmd.ExecuteReaderAsync();

        Assert.True(reader.Read());
        Assert.False(reader.Read()); // only one null row
    }

    // ── IN clause ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Select_WithInClause_ReturnsOnlyMatchingRows()
    {
        using var conn = MakeConnection();

        using var i1 = conn.CreateCommand();
        i1.CommandText = "INSERT INTO colors (name) VALUES ('red')";
        await i1.ExecuteNonQueryAsync();

        using var i2 = conn.CreateCommand();
        i2.CommandText = "INSERT INTO colors (name) VALUES ('blue')";
        await i2.ExecuteNonQueryAsync();

        using var i3 = conn.CreateCommand();
        i3.CommandText = "INSERT INTO colors (name) VALUES ('green')";
        await i3.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM colors WHERE name IN (@p0, @p1)";
        var pa = selectCmd.CreateParameter();
        pa.ParameterName = "@p0";
        pa.Value = "red";
        selectCmd.Parameters.Add(pa);
        var pb = selectCmd.CreateParameter();
        pb.ParameterName = "@p1";
        pb.Value = "green";
        selectCmd.Parameters.Add(pb);
        using var reader = await selectCmd.ExecuteReaderAsync();

        var rows = new List<string>();
        while (reader.Read())
        {
            rows.Add(reader["name"]?.ToString() ?? "");
        }

        Assert.Equal(2, rows.Count);
        Assert.Contains("red", rows);
        Assert.Contains("green", rows);
        Assert.DoesNotContain("blue", rows);
    }

    [Fact]
    public async Task Select_WithInClause_SingleParam_ReturnsMatchingRow()
    {
        using var conn = MakeConnection();

        using var i1 = conn.CreateCommand();
        i1.CommandText = "INSERT INTO items (name) VALUES ('alpha')";
        await i1.ExecuteNonQueryAsync();

        using var i2 = conn.CreateCommand();
        i2.CommandText = "INSERT INTO items (name) VALUES ('beta')";
        await i2.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM items WHERE name IN (@w0)";
        var p = selectCmd.CreateParameter();
        p.ParameterName = "@w0";
        p.Value = "alpha";
        selectCmd.Parameters.Add(p);
        using var reader = await selectCmd.ExecuteReaderAsync();

        Assert.True(reader.Read());
        Assert.Equal("alpha", reader["name"]?.ToString());
        Assert.False(reader.Read()); // beta must not appear
    }

    // ── Comparison operators ───────────────────────────────────────────────────

    [Fact]
    public async Task Select_WithGreaterThanOrEqual_FiltersCorrectly()
    {
        using var conn = MakeConnection();

        for (var i = 1; i <= 5; i++)
        {
            using var ins = conn.CreateCommand();
            ins.CommandText = "INSERT INTO nums (val) VALUES (@val)";
            var p = ins.CreateParameter();
            p.ParameterName = "@val";
            p.Value = i;
            ins.Parameters.Add(p);
            await ins.ExecuteNonQueryAsync();
        }

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM nums WHERE val >= 3";
        using var reader = await selectCmd.ExecuteReaderAsync();

        var rows = new List<object?>();
        while (reader.Read())
        {
            rows.Add(reader["val"]);
        }

        Assert.Equal(3, rows.Count); // 3, 4, 5
    }

    [Fact]
    public async Task Select_WithNotEqual_FiltersCorrectly()
    {
        using var conn = MakeConnection();

        using var i1 = conn.CreateCommand();
        i1.CommandText = "INSERT INTO colors (name) VALUES ('red')";
        await i1.ExecuteNonQueryAsync();

        using var i2 = conn.CreateCommand();
        i2.CommandText = "INSERT INTO colors (name) VALUES ('blue')";
        await i2.ExecuteNonQueryAsync();

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM colors WHERE name != 'red'";
        using var reader = await selectCmd.ExecuteReaderAsync();

        Assert.True(reader.Read());
        Assert.Equal("blue", reader["name"]?.ToString());
        Assert.False(reader.Read());
    }

    // ── Unrecognized predicate ─────────────────────────────────────────────────

    [Fact]
    public async Task Select_WithUnsupportedPredicate_ThrowsNotSupportedException()
    {
        using var conn = MakeConnection();

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO things (name) VALUES ('x')";
        await insertCmd.ExecuteNonQueryAsync();

        // BETWEEN is not supported; verify it throws rather than silently matching everything
        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM things WHERE name BETWEEN 'a' AND 'z'";

        await Assert.ThrowsAsync<NotSupportedException>(
            () => selectCmd.ExecuteReaderAsync());
    }

    // ── StrictMode: unrecognized statement shape ────────────────────────────────
    //
    // FakeDataStore is a regex/prefix-based SQL parser, not a real SQL engine. By default
    // (StrictMode = false, unchanged from before this test class) a statement shape it doesn't
    // recognize silently "succeeds" instead of failing loudly: an unparseable INSERT format and
    // any other unrecognized nonquery SQL both return 1 affected row, and an unrecognized SELECT
    // returns zero rows — the main false-positive risk found in a fakeDb audit, since a test can
    // pass without FakeDataStore ever having understood the SQL it was handed. StrictMode is an
    // opt-in flag (default off, so nothing existing changes behavior) that makes all three throw
    // instead, for tests that want the stronger guarantee.

    [Fact]
    public async Task Default_UnrecognizedInsertFormat_ReturnsOneRowAffected()
    {
        using var conn = MakeConnection();
        using var cmd = conn.CreateCommand();
        // Not a shape HandleInsert's regexes recognize (no VALUES clause at all).
        cmd.CommandText = "INSERT INTO users DEFAULT VALUES";

        var result = await cmd.ExecuteNonQueryAsync();

        Assert.Equal(1, result);
    }

    [Fact]
    public async Task Default_UnrecognizedNonQuery_ReturnsOneRowAffected()
    {
        using var conn = MakeConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "TRUNCATE TABLE users";

        var result = await cmd.ExecuteNonQueryAsync();

        Assert.Equal(1, result);
    }

    [Fact]
    public async Task Default_UnrecognizedSelect_ReturnsEmptyRows()
    {
        using var conn = MakeConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM users JOIN orders ON users.id = orders.user_id";

        using var reader = await cmd.ExecuteReaderAsync();

        Assert.False(reader.Read());
    }

    [Fact]
    public async Task StrictMode_UnrecognizedInsertFormat_Throws()
    {
        using var conn = MakeConnection();
        conn.DataStore.StrictMode = true;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO users DEFAULT VALUES";

        await Assert.ThrowsAsync<NotSupportedException>(() => cmd.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task StrictMode_UnrecognizedNonQuery_Throws()
    {
        using var conn = MakeConnection();
        conn.DataStore.StrictMode = true;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "TRUNCATE TABLE users";

        await Assert.ThrowsAsync<NotSupportedException>(() => cmd.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task StrictMode_UnrecognizedSelect_Throws()
    {
        using var conn = MakeConnection();
        conn.DataStore.StrictMode = true;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM users JOIN orders ON users.id = orders.user_id";

        await Assert.ThrowsAsync<NotSupportedException>(() => cmd.ExecuteReaderAsync());
    }

    [Fact]
    public async Task StrictMode_UnrecognizedUpdateShape_Throws()
    {
        using var conn = MakeConnection();
        conn.DataStore.StrictMode = true;
        using var cmd = conn.CreateCommand();
        // No SET clause, so HandleUpdate's regex cannot parse it. Returning 0 would look like a
        // lost optimistic-lock race to pengdows, so strict mode must refuse it instead.
        cmd.CommandText = "UPDATE users WHERE id = 1";

        await Assert.ThrowsAsync<NotSupportedException>(() => cmd.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task StrictMode_UnrecognizedDeleteShape_Throws()
    {
        using var conn = MakeConnection();
        conn.DataStore.StrictMode = true;
        using var cmd = conn.CreateCommand();
        // No FROM keyword, so HandleDelete's regex cannot parse it.
        cmd.CommandText = "DELETE users WHERE id = 1";

        await Assert.ThrowsAsync<NotSupportedException>(() => cmd.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task StrictMode_RecognizedUpdate_StillWorksNormally()
    {
        using var conn = MakeConnection();
        conn.DataStore.StrictMode = true;
        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO users (id, name) VALUES (1, 'Alice')";
        Assert.Equal(1, await insertCmd.ExecuteNonQueryAsync());

        using var updateCmd = conn.CreateCommand();
        updateCmd.CommandText = "UPDATE users SET name = 'Bob' WHERE id = 1";
        Assert.Equal(1, await updateCmd.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task StrictMode_RecognizedStatements_StillWorkNormally()
    {
        using var conn = MakeConnection();
        conn.DataStore.StrictMode = true;

        using var insertCmd = conn.CreateCommand();
        insertCmd.CommandText = "INSERT INTO users (name) VALUES ('Alice')";
        Assert.Equal(1, await insertCmd.ExecuteNonQueryAsync());

        using var selectCmd = conn.CreateCommand();
        selectCmd.CommandText = "SELECT * FROM users";
        using var reader = await selectCmd.ExecuteReaderAsync();
        Assert.True(reader.Read());
    }
}
