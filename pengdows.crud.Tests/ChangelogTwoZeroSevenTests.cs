using System;
using System.IO;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// The 2.0.7 release notes must describe the code as it is: where the ISqlDialect reasons live, and which provider
/// drivers are refused. Pins the wording so the notes cannot drift back.
/// </summary>
public sealed class ChangelogTwoZeroSevenTests
{
    [Fact]
    public void Changelog207_PointsAtTheReasonsSidecar_NotAtItself()
    {
        var section = Section207();

        Assert.Contains("PublicAPI.Unshipped.reasons.txt", section);
        Assert.DoesNotContain("recorded here", section);
    }

    [Fact]
    public void Changelog207_RecordsTheMySqlDataRefusal()
    {
        var section = Section207();

        Assert.Contains("MySql.Data", section);
        Assert.Contains("refused", section);
    }

    [Fact]
    public void Changelog207_AnnouncesTheSystemDataSqlite3_0RefusalUnderDeprecated()
    {
        // 3.0 refuses System.Data.SQLite (SystemDataSqliteRemovedIn3_0Tests); 2.0.7 must say so before it happens.
        var section = Section207();
        var deprecated = Subsection(section, "### Deprecated");

        Assert.Contains("System.Data.SQLite", deprecated);
        Assert.Contains("3.0", deprecated);
    }

    [Fact]
    public void Changelog207_AnnouncesTheFactoryReturnTypeChangeUnderDeprecated()
    {
        // 3.0 changes IDatabaseContextFactory.CreateAsync to return IExecutionContext; implementers break on the type.
        var section = Section207();
        var deprecated = Subsection(section, "### Deprecated");

        Assert.Contains("IDatabaseContextFactory.CreateAsync", deprecated);
        Assert.Contains("IExecutionContext", deprecated);
    }

    [Fact]
    public void Readme_StatesWhichProvidersAreRefusedAndWhichAreOnlyUnsupported()
    {
        var readme = File.ReadAllText(Path.Combine(Root(), "README.md"));
        var line = Line(readme, "**Not supported providers:**");

        Assert.Contains("`MySql.Data` is refused", line);
        Assert.Contains("`System.Data.SQLite`", line);
        Assert.Contains("not refused", line);
    }

    private static string Section207()
    {
        var changelog = File.ReadAllText(Path.Combine(Root(), "CHANGELOG.md"));
        var start = changelog.IndexOf("## [2.0.7]", StringComparison.Ordinal);
        Assert.True(start >= 0, "CHANGELOG.md has no 2.0.7 section.");
        var next = changelog.IndexOf("\n## [", start + 1, StringComparison.Ordinal);
        return next < 0 ? changelog[start..] : changelog[start..next];
    }

    private static string Subsection(string section, string heading)
    {
        var start = section.IndexOf(heading, StringComparison.Ordinal);
        Assert.True(start >= 0, $"The 2.0.7 section has no '{heading}' subsection.");
        var next = section.IndexOf("\n### ", start + heading.Length, StringComparison.Ordinal);
        return next < 0 ? section[start..] : section[start..next];
    }

    private static string Line(string text, string startsWith)
    {
        foreach (var line in text.Split('\n'))
        {
            if (line.Contains(startsWith, StringComparison.Ordinal))
            {
                return line;
            }
        }

        throw new InvalidOperationException($"No line contains '{startsWith}'.");
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "pengdows.crud.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}
