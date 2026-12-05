namespace testbed;

/// <summary>
/// Containers that have a standard Docker image but that CI cannot depend on, so each runs only when
/// its own INCLUDE_* variable is "true" (the testbed and pengdows.crud.IntegrationTests read the same
/// variables):
/// <list type="bullet">
///   <item><see cref="Oracle"/> (INCLUDE_ORACLE): the Free/XE images regularly fail to accept a
///   connection within 300s on a shared CI runner (ORA-50201), which failed the 2.0.6 release build.</item>
///   <item><see cref="Db2"/> (INCLUDE_DB2): <c>ibmcom/db2</c> on Docker Hub is deprecated by IBM in
///   favor of <c>icr.io/db2_community/db2</c>, and the container needs <c>--privileged</c> plus legacy
///   libxml2/ICU 72 libraries on the host.</item>
///   <item><see cref="Sybase"/> (INCLUDE_SYBASE): <c>nguoianphu/docker-sybase</c> is a third-party
///   repackage of SAP ASE Developer Edition, not distributed by SAP; its 2015 binary also needs a
///   SIGSEGV workaround at boot.</item>
///   <item><see cref="Spanner"/> (INCLUDE_SPANNER): Spanner Omni is a beta image under Google's
///   preview terms.</item>
///   <item><see cref="Fujitsu"/> (INCLUDE_FUJITSU): Fujitsu Enterprise Postgres is a commercial
///   product under Fujitsu's EULA; it is one image of the PostgreSQL matrix, not its own database.</item>
/// </list>
/// </summary>
public static class OptInContainers
{
    public const string Oracle = "Oracle";
    public const string Db2 = "Db2";
    public const string Sybase = "Sybase ASE";
    public const string Spanner = "Spanner";
    public const string Fujitsu = "Fujitsu Enterprise Postgres";

    /// <summary>Each opt-in container's testbed name and the variable that enables it.</summary>
    public static readonly IReadOnlyDictionary<string, string> Variables = new Dictionary<string, string>
    {
        [Oracle] = "INCLUDE_ORACLE",
        [Db2] = "INCLUDE_DB2",
        [Sybase] = "INCLUDE_SYBASE",
        [Spanner] = "INCLUDE_SPANNER",
        [Fujitsu] = "INCLUDE_FUJITSU"
    };

    /// <summary>The opt-in containers whose INCLUDE_* variable is "true" (case-insensitive).</summary>
    public static IReadOnlySet<string> FromEnvironment() =>
        Variables
            .Where(v => string.Equals(Environment.GetEnvironmentVariable(v.Value), "true", StringComparison.OrdinalIgnoreCase))
            .Select(v => v.Key)
            .ToHashSet(StringComparer.Ordinal);
}
