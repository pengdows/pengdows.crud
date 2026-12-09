#region

using pengdows.crud.enums;
using pengdows.crud.infrastructure;

#endregion

namespace pengdows.crud.dialects;

/// <summary>
/// Describes product information discovered from a database connection.
/// </summary>
public interface IDatabaseProductInfo
{
    /// <summary>
    /// Friendly name of the database product.
    /// </summary>
    [Obsolete("Undocumented and not supported application API; removed in 3.0. Use IExecutionContext.Product.", false)]
    string ProductName { get; set; }

    /// <summary>
    /// Raw version string reported by the database.
    /// </summary>
    [Obsolete("Undocumented and not supported application API; removed in 3.0.", false)]
    string ProductVersion { get; set; }

    /// <summary>
    /// Parsed representation of <see cref="ProductVersion"/>, when available.
    /// </summary>
    Version? ParsedVersion { get; set; }

    /// <summary>
    /// Detected database type.
    /// </summary>
    SupportedDatabase DatabaseType { get; set; }

    /// <summary>
    /// SQL feature capability tier indicating which features are available.
    /// <para>
    /// This is NOT a measure of ISO SQL standard conformance, but rather a heuristic
    /// for estimating feature availability based on database version.
    /// </para>
    /// </summary>
    [Obsolete("StandardCompliance is a coarse heuristic, removed in 3.0; query the specific Supports* capability instead.", false)]
    SqlStandardLevel StandardCompliance { get; set; }
}
