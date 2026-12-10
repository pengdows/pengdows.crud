using System;
using System.IO;
using Xunit;

namespace pengdows.crud.Tests;

/// <summary>
/// The AI guidance files present IDatabaseContext as the official surface. Since 2.0.7 it is marked [Obsolete] (warning
/// only) and is renamed to IExecutionContext in 3.0, so each guidance file must say so. Otherwise an assistant follows
/// the guidance into a deprecated name with no warning in its context.
/// </summary>
public sealed class ObsoleteRenameGuidanceTests
{
    public static TheoryData<string> GuidanceFiles => new()
    {
        "CLAUDE.md",
        "AGENTS.md",
        "llms-full.txt",
    };

    [Theory]
    [MemberData(nameof(GuidanceFiles))]
    public void GuidanceFile_SaysIDatabaseContextIsObsoleteAndRenamedIn3_0(string file)
    {
        var text = File.ReadAllText(Path.Combine(Root(), file));

        Assert.Contains("[Obsolete]", text, StringComparison.Ordinal);
        Assert.Contains("IExecutionContext", text, StringComparison.Ordinal);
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
