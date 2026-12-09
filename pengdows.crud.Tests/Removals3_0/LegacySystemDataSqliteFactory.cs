using pengdows.crud.enums;
using pengdows.crud.fakeDb;

// The SQLite dialect detects System.Data.SQLite from the factory's type namespace, so this test double
// lives in that namespace. It exists only to prove the provider is rejected at construction.
namespace System.Data.SQLite;

public sealed class LegacySystemDataSqliteFactory : fakeDbFactory
{
    public LegacySystemDataSqliteFactory() : base(SupportedDatabase.Sqlite)
    {
    }
}
