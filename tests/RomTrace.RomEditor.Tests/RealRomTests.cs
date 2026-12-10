using Xunit.Abstractions;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Where the real ROMs and their definitions are, for the check that's off unless switched on.
/// They come from two environment variables, never from the user's settings, so the check
/// reads only the folders it's given.
/// </summary>
public static class RealRomFolders
{
    public const string RomsVariable = "ROMTRACE_REAL_ROMS";
    public const string DefinitionsVariable = "ROMTRACE_REAL_DEFS";

    public static string? Roms => Environment.GetEnvironmentVariable(RomsVariable);

    public static string? Definitions => Environment.GetEnvironmentVariable(DefinitionsVariable);

    /// <summary>
    /// Why the check can't run with these two folders, saying how to switch it on, or null when
    /// it can.
    /// </summary>
    public static string? WhyNotSwitchedOn(string? romFolder, string? definitionFolder)
    {
        return WhyNotSwitchedOn(romFolder, definitionFolder, RepositoryFolder());
    }

    /// <summary>
    /// The same, with the repository in <paramref name="repositoryFolder"/> (null when there's
    /// none to keep the folders out of).
    /// </summary>
    internal static string? WhyNotSwitchedOn(string? romFolder, string? definitionFolder, string? repositoryFolder)
    {
        if (string.IsNullOrWhiteSpace(romFolder) || string.IsNullOrWhiteSpace(definitionFolder))
        {
            return $"Off unless switched on. To run it, set {RomsVariable} to a folder of real ROMs and {DefinitionsVariable} to a folder of "
                + "their ECU definitions as RomTrace JSON, RomRaider XML or EcuFlash XML, both outside the repository. The README says what goes in the ROM folder.";
        }
        if (!Directory.Exists(romFolder))
        {
            return $"{RomsVariable} names a folder that isn't there.";
        }
        if (!Directory.Exists(definitionFolder))
        {
            return $"{DefinitionsVariable} names a folder that isn't there.";
        }
        // Real ROMs and definitions in the repository could be committed by accident, so the
        // check won't use them there. The folder isn't named: the reason is shown to others.
        if (IsInside(romFolder, repositoryFolder))
        {
            return $"{RomsVariable} names a folder inside the repository. Keep real ROMs outside it, so they can't be committed by accident.";
        }
        if (IsInside(definitionFolder, repositoryFolder))
        {
            return $"{DefinitionsVariable} names a folder inside the repository. Keep real definitions outside it, so they can't be committed by accident.";
        }
        return null;
    }

    /// <summary>
    /// The repository this test was built in: the first folder up from the test's own that
    /// holds the solution file. Null if there's none, as when the tests were copied elsewhere.
    /// </summary>
    internal static string? RepositoryFolder()
    {
        DirectoryInfo? folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null)
        {
            if (File.Exists(Path.Combine(folder.FullName, "RomTrace.slnx")))
            {
                return folder.FullName;
            }
            folder = folder.Parent;
        }
        return null;
    }

    /// <summary>
    /// True when <paramref name="folder"/> is <paramref name="repositoryFolder"/> or anywhere
    /// inside it. Capitals don't count, as on Windows they name the same folder.
    /// </summary>
    internal static bool IsInside(string folder, string? repositoryFolder)
    {
        if (repositoryFolder is null)
        {
            return false;
        }

        string fullFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string fullRepository = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repositoryFolder));
        if (string.Equals(fullFolder, fullRepository, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // With the separator on the end, so a folder beside it whose name only starts the same
        // (the repository's name with "Roms" after it, say) isn't taken as inside.
        string repositoryWithSeparator = Path.EndsInDirectorySeparator(fullRepository)
            ? fullRepository
            : fullRepository + Path.DirectorySeparatorChar;
        return fullFolder.StartsWith(repositoryWithSeparator, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// A test that needs the real ROMs: skipped, saying how to switch it on, unless both folders
/// are set and there.
/// </summary>
public sealed class RealRomsFactAttribute : FactAttribute
{
    public RealRomsFactAttribute()
    {
        string? why = RealRomFolders.WhyNotSwitchedOn(RealRomFolders.Roms, RealRomFolders.Definitions);
        if (why is not null)
        {
            Skip = why;
        }
    }
}

/// <summary>
/// The check of saving against real ROMs. No real ROM is in the repository, so it's off unless
/// the two folders are given.
/// </summary>
public sealed class RealRomTests(ITestOutputHelper output)
{
    [RealRomsFact]
    public async Task RealRoms_SaveUnchanged_AndSaveTheSameChangesAsRomRaider()
    {
        RealRomReport report = await RealRomChecker.CheckAsync(RealRomFolders.Roms!, RealRomFolders.Definitions!);

        // Shown whether it passes or not, so the skipped files are seen too.
        output.WriteLine(report.Summary());
        Assert.True(report.Failures.Count == 0, report.Summary());
    }
}
