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

    /// <summary>
    /// Proof that finding the checksum table in the ROM matches real ROMs: for every 32-bit ROM
    /// whose RomRaider definition says where its table is (and whose checksums are good), the
    /// search finds exactly that one table, with the same real entries. It also counts what the
    /// search finds for ROMs whose EcuFlash definition leaves the table out. Each ROM is named
    /// only by its number in the list, and the lines hold only counts and addresses, so the
    /// output names no car.
    /// </summary>
    [RealRomsFact]
    public void RealRoms_TheChecksumTableFoundInTheRom_IsRomRaidersTable()
    {
        var romRaider = new RomDefinitionFinder([new Definitions.RomRaider.RomRaiderDefinitionFormat()]);
        var ecuFlash = new RomDefinitionFinder([new Definitions.EcuFlash.EcuFlashDefinitionFormat()]);
        var lines = new List<string>();
        var failures = new List<string>();
        int compared = 0;
        int ecuFlashFound = 0;
        int ecuFlashNone = 0;
        int ecuFlashMoreThanOne = 0;

        List<string> romFiles = RealRomFiles(RealRomFolders.Roms!);
        for (int i = 0; i < romFiles.Count; i++)
        {
            string rom = $"ROM {i + 1}";
            byte[] bytes = File.ReadAllBytes(romFiles[i]);

            TableDefinition? romRaiderTable = GoodRomRaiderChecksumTable(romRaider, bytes);
            if (romRaiderTable is not null)
            {
                compared++;
                string? problem = HowFoundDiffersFrom(romRaiderTable, bytes);
                if (problem is null)
                {
                    lines.Add($"{rom} (RomRaider): found its table at 0x{romRaiderTable.SwitchAddress:X}, {RealEntries(bytes, romRaiderTable).Count} real entries.");
                }
                else
                {
                    failures.Add($"{rom} (RomRaider): {problem}");
                }
            }

            IReadOnlyList<TableDefinition>? found = SearchedWithEcuFlash(ecuFlash, bytes);
            if (found is not null)
            {
                string addresses = string.Join(", ", found.Select(table => $"0x{table.SwitchAddress:X} ({table.SwitchSize / SubaruChecksum.EntrySize} entries)"));
                lines.Add($"{rom} (EcuFlash): found {found.Count}. {addresses}");
                if (found.Count == 0)
                {
                    ecuFlashNone++;
                }
                else if (found.Count == 1)
                {
                    ecuFlashFound++;
                }
                else
                {
                    ecuFlashMoreThanOne++;
                }
            }
        }

        string summary = $"{romFiles.Count} ROMs. RomRaider tables compared: {compared}, wrong: {failures.Count}. "
            + $"EcuFlash-defined ROMs searched: one found {ecuFlashFound}, none {ecuFlashNone}, more than one {ecuFlashMoreThanOne}.";
        output.WriteLine(summary);
        foreach (string line in failures.Concat(lines))
        {
            output.WriteLine(line);
        }
        // With only EcuFlash definitions given, the counts are the result; a run that looked at
        // nothing at all mustn't pass.
        int ecuFlashSearched = ecuFlashFound + ecuFlashNone + ecuFlashMoreThanOne;
        Assert.True(compared > 0 || ecuFlashSearched > 0,
            "No ROM had a RomRaider definition with a checksum table and good checksums, or an EcuFlash one that was searched, so nothing was checked. " + summary);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    // Every original ROM file in the folder and its subfolders, in name order, so the numbers
    // stay the same from run to run. Files saved by RomRaider (with a change file) and files too
    // big to be a ROM are left out.
    private static List<string> RealRomFiles(string folder)
    {
        var romFiles = new List<string>();
        foreach (string file in RealRomChecker.RomFilesIn(folder))
        {
            if (!File.Exists(file + RealRomChecker.ChangeFileEnding) && new FileInfo(file).Length <= RomFiles.MaxRomFileLength)
            {
                romFiles.Add(file);
            }
        }
        return romFiles;
    }

    /// <summary>
    /// The checksum table the ROM's RomRaider definition gives, when it's a 32-bit ROM whose
    /// checksums are good with it, or null. Wrong or turned-off checksums can't be found.
    /// </summary>
    private static TableDefinition? GoodRomRaiderChecksumTable(RomDefinitionFinder finder, byte[] bytes)
    {
        FoundDefinition found;
        try
        {
            found = finder.Find(RealRomFolders.Definitions!, bytes);
        }
        catch (RomDefinitionException)
        {
            return null;
        }
        if (found.EcuKind == EcuKind.SixteenBit)
        {
            return null;
        }

        ResolvedTables resolved = TableResolver.Resolve(found.Chain, bytes.Length);
        List<TableDefinition> tables = resolved.Tables.Where(table => table.IsChecksum && table.Kind == TableKind.Switch).ToList();
        if (tables.Count != 1 || SubaruChecksum.Check(bytes, tables).Status != ChecksumStatus.Good)
        {
            return null;
        }
        return tables[0];
    }

    // What's wrong if the search doesn't find exactly the given table, or null if it does.
    private static string? HowFoundDiffersFrom(TableDefinition romRaiderTable, byte[] bytes)
    {
        IReadOnlyList<TableDefinition> found = SubaruChecksumFinder.Find(bytes);
        if (found.Count != 1)
        {
            string addresses = string.Join(", ", found.Select(table => $"0x{table.SwitchAddress:X}"));
            return $"its table is at 0x{romRaiderTable.SwitchAddress:X}, but {found.Count} were found. {addresses}"
                + WhyNotFoundAt(romRaiderTable, bytes);
        }
        if (found[0].SwitchAddress != romRaiderTable.SwitchAddress)
        {
            return $"its table is at 0x{romRaiderTable.SwitchAddress:X}, but one was found at 0x{found[0].SwitchAddress:X}."
                + WhyNotFoundAt(romRaiderTable, bytes);
        }

        List<(uint Start, uint End)> theirs = RealEntries(bytes, romRaiderTable);
        List<(uint Start, uint End)> ours = RealEntries(bytes, found[0]);
        if (!theirs.SequenceEqual(ours))
        {
            return $"its table at 0x{romRaiderTable.SwitchAddress:X} has {theirs.Count} real entries, but the one found has {ours.Count}, or they differ.";
        }
        return null;
    }

    /// <summary>
    /// Which of the search's rules refused RomRaider's table, then what each of its entries is
    /// (and the ones just before and after it), on lines of their own. Words, offsets and counts
    /// only, never the ROM's bytes.
    /// </summary>
    private static string WhyNotFoundAt(TableDefinition romRaiderTable, byte[] bytes)
    {
        int entries = romRaiderTable.SwitchSize / SubaruChecksum.EntrySize;
        string why = SubaruChecksumFinder.WhyNoTableAt(bytes, romRaiderTable.SwitchAddress)
            ?? "no rule refuses it there, so it was found but something else is different";
        var lines = new List<string> { $"Why not at 0x{romRaiderTable.SwitchAddress:X} ({entries} entries in RomRaider's table): {why}." };
        if (romRaiderTable.SwitchAddress >= SubaruChecksum.EntrySize)
        {
            lines.Add("  The 12 bytes before it: " + SubaruChecksumFinder.DescribeEntries(bytes, romRaiderTable.SwitchAddress - SubaruChecksum.EntrySize, 1).FirstOrDefault());
        }
        foreach (string entry in SubaruChecksumFinder.DescribeEntries(bytes, romRaiderTable.SwitchAddress, entries))
        {
            lines.Add("  " + entry);
        }
        lines.Add("  The 12 bytes after it: " + SubaruChecksumFinder.DescribeEntries(bytes, romRaiderTable.SwitchAddress + entries * SubaruChecksum.EntrySize, 1).FirstOrDefault());
        return Environment.NewLine + string.Join(Environment.NewLine, lines);
    }

    // The ranges of the table's entries that cover something.
    private static List<(uint Start, uint End)> RealEntries(byte[] bytes, TableDefinition table)
    {
        var entries = new List<(uint Start, uint End)>();
        for (int entry = table.SwitchAddress; entry + SubaruChecksum.EntrySize <= table.SwitchAddress + table.SwitchSize; entry += SubaruChecksum.EntrySize)
        {
            uint start = SubaruChecksum.ReadWord(bytes, entry);
            uint end = SubaruChecksum.ReadWord(bytes, entry + 4);
            if (start < end)
            {
                entries.Add((start, end));
            }
        }
        return entries;
    }

    /// <summary>
    /// What the search found for a ROM whose EcuFlash definition leaves its checksum table out,
    /// just as opening it would, or null if it has no such definition or isn't searched.
    /// </summary>
    private static IReadOnlyList<TableDefinition>? SearchedWithEcuFlash(RomDefinitionFinder finder, byte[] bytes)
    {
        FoundDefinition found;
        try
        {
            found = finder.Find(RealRomFolders.Definitions!, bytes);
        }
        catch (RomDefinitionException)
        {
            return null;
        }
        ResolvedTables resolved = TableResolver.Resolve(found.Chain, bytes.Length);
        RomImage rom = RomImage.Create("searched.bin", bytes, resolved.Tables, found.EcuKind, found.ChecksumModule);
        return (rom as ThirtyTwoBitRom)?.FoundChecksumTables;
    }
}
