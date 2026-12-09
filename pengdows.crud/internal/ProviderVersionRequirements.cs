// =============================================================================
// FILE: ProviderVersionRequirements.cs
// PURPOSE: Refuses ADO.NET driver versions with known defects pengdows.crud does not work around.
//
// AI SUMMARY:
// - MySqlConnector 2.3.0 through 2.6.0: on MariaDB, executing a prepared INSERT ... RETURNING a second
//   time on a connection fails ("Expected result set to have 0 columns, but it contains 1 columns") and
//   the driver closes the connection, whatever the parameter values. pengdows.crud prepares statements on
//   MySqlConnector, so every repeated insert hits it. 2.6.1 fixed it (confirmed live on MariaDB 11.4.13,
//   2026-10-22); the minimum is 2.6.1.
// - pengdows.flatfile before 0.2.1-preview.29 stores a day-time INTERVAL literal written into an INTERVAL
//   column as the engine's IntervalValue text, which every later read fails to parse (pengdows/pengdows.flatfile
//   daceb58, fixed in preview.29, confirmed live 2026-11-28). Earlier releases were checked against the DATE and TIME
//   filter defect (pengdows/pengdows.flatfile#1) at preview.6.
// - The version compared is the informational version without its "+commit" suffix, with SemVer
//   prerelease ordering (every MySqlConnector 2.x reports assembly version 2.0.0.0 and every flatfile
//   0.2.1 preview file version 0.2.1.0), else the file version.
// - MySql.Data is allowed (decision 2026-10-23; refused 2026-10-22 to 2026-10-23). It fails parts of the
//   ADO.NET contract (StateChange reports Open -> Open, reader access before Read does not throw,
//   parameter defaults, async command timeouts), but connection counts come from pool leases rather than
//   StateChange, and its one data-corrupting defect (backslash-escaped text parameters, BP-115) is worked
//   around in the MySQL-family dialects. The Refused list below stays for a provider that corrupts data.
// - Checked by DatabaseContext before it opens any connection. A driver with no version passes the
//   minimums (there is nothing to compare) but not the refusals.
// =============================================================================

using System.Data.Common;
using System.Globalization;
using System.Reflection;

namespace pengdows.crud.@internal;

internal static class ProviderVersionRequirements
{
    // Drivers refused at every version. Empty: MySql.Data was refused from 2026-10-22 to 2026-10-23.
    private static readonly (string Assembly, string Reason)[] Refused = Array.Empty<(string, string)>();

    private static readonly (string Assembly, string Minimum, string Reason)[] Minimums =
    {
        ("MySqlConnector", "2.6.1",
            "2.3.0 through 2.6.0 fail a prepared INSERT ... RETURNING run a second time on MariaDB and close the connection"),
        ("pengdows.flatfile", "0.2.1-preview.29",
            "earlier releases store a DAY TO SECOND INTERVAL literal written into an INTERVAL column as the text of the engine's IntervalValue, which no later read can parse (pengdows/pengdows.flatfile daceb58)")
    };

    public static void EnsureSupported(DbProviderFactory factory)
    {
        var assembly = factory.GetType().Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var version = informational != null && SemanticVersion.TryParse(informational, out _)
            ? informational
            : assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        EnsureSupported(assembly.GetName().Name, version);
    }

    public static void EnsureSupported(string? assemblyName, Version? fileVersion) =>
        EnsureSupported(assemblyName, fileVersion?.ToString());

    public static void EnsureSupported(string? assemblyName, string? version)
    {
        if (Refusal(assemblyName, version) is { } reason)
        {
            throw new NotSupportedException(reason);
        }
    }

    /// <summary>The reason a driver version is refused, or null when it is accepted.</summary>
    internal static string? Refusal(string? assemblyName, string? version)
    {
        foreach (var (name, reason) in Refused)
        {
            if (string.Equals(assemblyName, name, StringComparison.OrdinalIgnoreCase))
            {
                return $"{name} is not supported by pengdows.crud: {reason}.";
            }
        }

        if (version == null || !SemanticVersion.TryParse(version, out var actual))
        {
            return null;
        }

        foreach (var (name, minimum, reason) in Minimums)
        {
            if (string.Equals(assemblyName, name, StringComparison.OrdinalIgnoreCase)
                && SemanticVersion.TryParse(minimum, out var required) && actual.CompareTo(required) < 0)
            {
                return $"{name} {version} is not supported by pengdows.crud; {minimum} or later is required ({reason}).";
            }
        }

        return null;
    }

    /// <summary>
    /// A version as NuGet writes it: up to four numeric parts, then an optional "-prerelease" and "+build". A release
    /// sorts after its prereleases, and prerelease identifiers compare numerically when both are numbers (SemVer 2.0).
    /// </summary>
    private readonly struct SemanticVersion : IComparable<SemanticVersion>
    {
        private readonly int[] _numbers;
        private readonly string[] _prerelease;

        private SemanticVersion(int[] numbers, string[] prerelease)
        {
            _numbers = numbers;
            _prerelease = prerelease;
        }

        public static bool TryParse(string text, out SemanticVersion version)
        {
            version = default;
            var core = text.Split('+')[0];
            var dash = core.IndexOf('-');
            var numbers = (dash < 0 ? core : core[..dash]).Split('.');
            if (numbers.Length is < 1 or > 4)
            {
                return false;
            }

            var parsed = new int[4];
            for (var i = 0; i < numbers.Length; i++)
            {
                if (!int.TryParse(numbers[i], NumberStyles.None, CultureInfo.InvariantCulture, out parsed[i]))
                {
                    return false;
                }
            }

            version = new SemanticVersion(parsed, dash < 0 ? Array.Empty<string>() : core[(dash + 1)..].Split('.'));
            return true;
        }

        public int CompareTo(SemanticVersion other)
        {
            for (var i = 0; i < 4; i++)
            {
                var byNumber = _numbers[i].CompareTo(other._numbers[i]);
                if (byNumber != 0)
                {
                    return byNumber;
                }
            }

            if (_prerelease.Length == 0 || other._prerelease.Length == 0)
            {
                return other._prerelease.Length.CompareTo(_prerelease.Length);
            }

            for (var i = 0; i < Math.Min(_prerelease.Length, other._prerelease.Length); i++)
            {
                var byIdentifier = CompareIdentifiers(_prerelease[i], other._prerelease[i]);
                if (byIdentifier != 0)
                {
                    return byIdentifier;
                }
            }

            return _prerelease.Length.CompareTo(other._prerelease.Length);
        }

        // SemVer 11.4: numeric identifiers compare numerically (no leading zeros, so by length, then by
        // digits), alphanumeric ones in ASCII order, and a numeric identifier is always the lower.
        private static int CompareIdentifiers(string left, string right)
        {
            var leftNumeric = IsNumeric(left);
            var rightNumeric = IsNumeric(right);
            if (leftNumeric && rightNumeric)
            {
                var byLength = left.Length.CompareTo(right.Length);
                return byLength != 0 ? byLength : string.CompareOrdinal(left, right);
            }

            if (leftNumeric != rightNumeric)
            {
                return leftNumeric ? -1 : 1;
            }

            return string.CompareOrdinal(left, right);
        }

        private static bool IsNumeric(string identifier) =>
            identifier.Length > 0 && identifier.All(char.IsAsciiDigit);
    }
}
